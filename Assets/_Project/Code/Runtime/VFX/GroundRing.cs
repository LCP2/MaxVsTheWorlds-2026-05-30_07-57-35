using UnityEngine;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// A flat, ground-hugging danger indicator (YT-53) — the thing that makes an incoming attack
    /// readable at the fixed ~72° camera.
    ///
    /// It's a single quad laid flat, not a particle: it has to sit still on the ground and hold a
    /// crisp edge, which is exactly what particles are bad at. Colour and alpha are driven through
    /// a MaterialPropertyBlock so every ring in the arena shares one material and one draw setup —
    /// at 20–30 enemies, a material instance per ring would be the perf spike the AC forbids.
    /// </summary>
    public sealed class GroundRing : MonoBehaviour
    {
        /// <summary>Default lift: clear of the ground plane, because co-planar with it, it z-fights.
        /// The danger telegraph keeps this height and therefore always draws OVER the always-on
        /// anchors (YT-85), which sit lower — if a ground anchor could cover a telegraph, the anchor
        /// would be hiding the one mark the player has to react to. See
        /// <see cref="GroundMarkHeights"/> (MV-866) for the full gameplay ladder.</summary>
        public const float GroundLift = GroundMarkHeights.DangerTelegraphLift;

        /// <summary>Height above the ground this ring draws at. Ground marks are coplanar quads, so
        /// what stacks on top of what is decided here and nowhere else.</summary>
        public float Lift { get; set; } = GroundLift;

        private MeshRenderer _renderer;
        private MaterialPropertyBlock _mpb;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        /// <summary>Create a ground-hugging quad. <paramref name="texture"/> defaults to the filled
        /// danger disc (YT-53); pass another to make a different kind of mark. <paramref name="additive"/>
        /// (MV-770) swaps the alpha-blended danger-mark material for an additive one — a glow that
        /// tracks something (the LPPE's own ground glow under a flying bolt) has to read as LIGHT, the
        /// same reason every other "this is a light source" mark in the project is additive.</summary>
        public static GroundRing Create(string name, Texture2D texture = null, bool additive = false)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;

            var col = quad.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);   // a telegraph must never be something you collide with
            }

            var ring = quad.AddComponent<GroundRing>();
            ring._renderer = quad.GetComponent<MeshRenderer>();
            ring._mpb = new MaterialPropertyBlock();
            ring._renderer.sharedMaterial = additive
                ? VfxMaterials.Additive(texture != null ? texture : VfxMaterials.Glow())
                : VfxMaterials.AlphaBlend(texture != null ? texture : VfxMaterials.Ring());
            ring._renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ring._renderer.receiveShadows = false;
            quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // lie flat
            ring.Hide();
            return ring;
        }

        /// <summary>MV-969: a ring/shadow whose tint never changes for its whole life — build it from
        /// an already-baked material (<see cref="VfxMaterials.AlphaBlendTinted"/>) instead of the
        /// shared, colourless one <see cref="Create"/> uses. Pair with the colourless <see cref="Show"/>
        /// overload below. This is for <see cref="GroundAnchorVfx"/>'s per-actor anchors specifically —
        /// always exactly one of three fixed colours (<see cref="GroundAnchorTuning.PlayerRing"/>,
        /// <see cref="GroundAnchorTuning.EnemyRing"/>, <see cref="GroundAnchorTuning.ContactShadow"/>)
        /// — never for a mark that eases or flashes (a danger telegraph, a pickup glow): those still
        /// need <see cref="Create"/> plus the colour-taking <see cref="Show"/>, which drives its tint
        /// through a MaterialPropertyBlock every frame it changes.</summary>
        public static GroundRing CreateFixedTint(string name, Material tintedMaterial)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;

            var col = quad.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }

            var ring = quad.AddComponent<GroundRing>();
            ring._renderer = quad.GetComponent<MeshRenderer>();
            ring._renderer.sharedMaterial = tintedMaterial;
            ring._renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ring._renderer.receiveShadows = false;
            quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            ring.Hide();
            return ring;
        }

        /// <summary>MV-1698: pin this ring to an explicit render queue (a ground pad's layer), so it draws
        /// before characters. Call once, right after <see cref="Create"/>.</summary>
        public GroundRing SetQueue(int queue)
        {
            _renderer.sharedMaterial = VfxMaterials.WithQueue(_renderer.sharedMaterial, queue);
            return this;
        }

        public bool Visible => gameObject.activeSelf;

        /// <summary>MV-1380: the ring's resolved material tint (a fixed-tint ring), Tier 2.</summary>
        public Color ResolvedTint => _renderer != null && _renderer.sharedMaterial != null
            ? _renderer.sharedMaterial.GetColor(BaseColorId) : Color.clear;

        /// <summary>Place and tint the ring. <paramref name="radius"/> is in world units.</summary>
        public void Show(Vector3 groundPos, float radius, Color color)
        {
            if (!gameObject.activeSelf) gameObject.SetActive(true);

            transform.position = new Vector3(groundPos.x, groundPos.y + Lift, groundPos.z);
            transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            transform.localScale = new Vector3(radius * 2f, radius * 2f, 1f);

            _renderer.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, color);
            _renderer.SetPropertyBlock(_mpb);
        }

        /// <summary>MV-1649: place and tint the quad as a flat rectangle <paramref name="sizeX"/> by
        /// <paramref name="sizeZ"/> metres (world X / Z), centred on <paramref name="groundPos"/>.</summary>
        public void ShowRect(Vector3 groundPos, float sizeX, float sizeZ, Color color)
        {
            if (!gameObject.activeSelf) gameObject.SetActive(true);

            transform.position = new Vector3(groundPos.x, groundPos.y + Lift, groundPos.z);
            transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            transform.localScale = new Vector3(sizeX, sizeZ, 1f);

            _renderer.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, color);
            _renderer.SetPropertyBlock(_mpb);
        }

        /// <summary>MV-969: place-only, for a ring built with <see cref="CreateFixedTint"/> — its
        /// colour is already baked into <see cref="_renderer"/>'s material, so there is no property
        /// block to write every frame.</summary>
        public void Show(Vector3 groundPos, float radius)
        {
            if (!gameObject.activeSelf) gameObject.SetActive(true);

            transform.position = new Vector3(groundPos.x, groundPos.y + Lift, groundPos.z);
            transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            transform.localScale = new Vector3(radius * 2f, radius * 2f, 1f);
        }

        public void Hide()
        {
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }
    }
}
