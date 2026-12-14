using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Rendering;
using MaxWorlds.Upgrades;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Pickups
{
    /// <summary>
    /// A walk-over collectible dropped by a robot (YT-131) — a power cell or a part. Greybox stand-in:
    /// a small hovering, spinning shape (a sphere for a cell, a cube for a part) so it reads on the
    /// lawn at the ~72° camera. It carries no collection logic itself; the <see cref="PickupDirector"/>
    /// pools it and does the walk-over check, so there is one Max lookup and one pool, not one per drop.
    /// </summary>
    [DisallowMultipleComponent]
    [MaxWorlds.Core.PerfSection("pickups")]
    public sealed class Pickup : MonoBehaviour
    {
        private static readonly Color CellColor = new Color(0.31f, 0.86f, 0.98f); // cyan power cell

        // One shared, non-brown colour for every part box (YT-180): the old gold (0.98, 0.72, 0.22) is
        // exactly the warm mid-value WeaponPartArt's Chrome fix (YT-146) already found reads as a muddy
        // brown once the sunlit-albedo ceiling scales it down in shade — a near-neutral chrome can't.
        private static readonly Color PartColor = new Color(0.80f, 0.83f, 0.88f); // chrome part

        /// <summary>MV-698: World 1's finale drop — a brighter, more saturated cyan than the ordinary
        /// power cell's, so the two never read as the same tier of pickup even sharing the same hue
        /// family.</summary>
        private static readonly Color WeaponCoreColor = new Color(0.35f, 0.95f, 1f);

        /// <summary>MV-698: the Weapon Core's own greybox is bigger than an ordinary part (0.6 m
        /// diameter) and carries a 2 m ground glow — a rare, one-per-run drop reading unmistakably
        /// different from the routine cell/part/device trio.</summary>
        private const float WeaponCoreDiameter = 0.6f;
        private const float WeaponCoreRingRadius = 1f;   // 2 m across

        /// <summary>How high the collectible hovers over the ground.</summary>
        private const float FloatHeight = 0.6f;
        /// <summary>MV-1571: how far above the ground a resting pickup floats (the tower builder needs it).</summary>
        public const float RestHeight = FloatHeight;

        public PickupKind Kind { get; private set; }

        /// <summary>For a part pickup (YT-133), which of the five it is — set by the director from the
        /// unique drop table when it's placed. Meaningless for a power cell.</summary>
        public PartKind Part { get; set; }

        /// <summary>For a device pickup (WV-229), the ability it grants on collection — set by the
        /// director from <see cref="MaxWorlds.Weapons.WeaponSystemState.Unacquired"/> when it's placed.
        /// Meaningless for any other kind.</summary>
        public AbilityKind Ability { get; set; }

        /// <summary>For a Supercell that is a secret's own cache (MV-1320), the owning
        /// <see cref="MaxWorlds.Factories.DestructibleCover.Id"/> — null/empty for every ordinary
        /// pickup. Set by the director from <see cref="PickupDirector.PlacePickupAt(PickupKind, Vector3, string)"/>
        /// when it's placed, and reset on every <see cref="PickupDirector"/> drop (fresh or pooled reuse)
        /// so a pooled Supercell never carries a stale id forward, same reasoning as <see cref="Part"/>/
        /// <see cref="Ability"/> always being re-set on every <c>SpawnDrop</c> call.</summary>
        public string SecretId { get; set; }

        /// <summary>For a VaultKey (MV-1321), the owning <see cref="MaxWorlds.Factories.Vault.Id"/> it
        /// opens — null/empty for every other kind. Set by the director from
        /// <see cref="PickupDirector.PlaceVaultKeyAt"/> when it's placed, and reset on every
        /// <see cref="PickupDirector"/> drop (fresh or pooled reuse) so a pooled VaultKey never carries a
        /// stale id forward, same reasoning as <see cref="SecretId"/>.</summary>
        public string VaultId { get; set; }

        /// <summary>For a Rocket Crate (MV-1448), its authored map id - what a checkpoint records as
        /// collected. Null/empty for every other kind; reset on every placement.</summary>
        public string CrateId { get; set; }

        /// <summary>MV-1532: true while this Device is sealed in its shed's shield - walking over it does
        /// nothing until the shed dies. Reset on every placement (a pooled pickup never keeps it).</summary>
        public bool IsSealed { get; set; }

        /// <summary>MV-1448: true while this Rocket Crate is LIT (collectable). Always true for any other kind.</summary>
        public bool IsCrateLit { get; private set; } = true;

        private const float CrateBobAmplitude = 0.1f;        // MV-1448: "bobs 0.1 m"
        private const float CrateSpinDegreesPerSecond = 40f; // MV-1448: "spins slowly"
        private const float CrateScale = 1.6f;
        private const float CrateRingRadius = 0.95f;
        private const float CrateLabelHeight = 0.95f;

        private Transform _spin;
        private Transform _crateArt;
        private TMPro.TextMeshPro _rackFullLabel;
        private float _bobAmplitude = 0.12f;
        private float _spinSpeed = 140f;
        private float _baseY = FloatHeight;
        private GroundRing _glowRing;   // MV-698: only the Weapon Core carries one of its own

        /// <summary>MV-1101: true while this pickup is in the "hidden" half of its ground-lifetime
        /// warning blink. See <see cref="SetBlinkHidden"/>.</summary>
        private bool _blinkHidden;

        /// <summary>MV-1101: true while this pickup is in the "hidden" half of its warning blink —
        /// public so an EditMode test can assert the resolved blink state directly, no reflection.</summary>
        public bool IsBlinkHidden => _blinkHidden;

        /// <summary>MV-1101: toggles this pickup's prop AND ground ring together — every <see
        /// cref="Renderer"/> under it, since a ring (<c>PickupArtDirector.DressGroundRing</c>) and any
        /// extra dressed art are children of this transform. Renderer.enabled, not GameObject.SetActive:
        /// the pickup must stay "alive" (still walk-over/Magneto-collidable, still ticking its own
        /// spin/bob) through the whole blink — only its visibility toggles.</summary>
        public void SetBlinkHidden(bool hidden)
        {
            if (_blinkHidden == hidden) return;
            _blinkHidden = hidden;
            foreach (var r in GetComponentsInChildren<Renderer>(true)) r.enabled = !hidden;
        }

        // MV-527: PickupArtDirector used to find every currently-placed pickup with a per-frame
        // FindObjectsByType<Pickup>(Include) scan — same idiom RobotEnemy._active already replaces for
        // enemies. A pickup only needs animating (spin/glisten/ring pulse) while it's actually placed on
        // the ground, so this registry IS exactly the set PickupArtDirector's Update should walk.
        private static readonly List<Pickup> _active = new List<Pickup>(16);

        /// <summary>Every currently-PLACED pickup — walked by <c>PickupArtDirector</c> instead of a
        /// scene-wide scan (MV-527).</summary>
        public static IReadOnlyList<Pickup> Active => _active;

        /// <summary>Fires exactly once per placement — a fresh drop or a pooled reuse, both always via
        /// <see cref="Place"/> (see below for why it is raised there and not from <see cref="OnEnable"/>).
        /// <c>PickupArtDirector</c> listens for this instead of polling an active/inactive transition
        /// itself every frame (MV-527) — same null-safe static-event idiom as
        /// <c>DropSignals</c>/<c>HudSignals</c>.</summary>
        public static event System.Action<Pickup> Registered;

        /// <summary>Test isolation only (mirrors <c>RobotEnemy.ResetRegistry</c>) — a fixture that
        /// builds and destroys pickups without going through <see cref="OnDisable"/> would otherwise
        /// leak stale entries into the next test.</summary>
        public static void ResetRegistry() => _active.Clear();

        private void OnEnable() => _active.Add(this);

        private void OnDisable() => _active.Remove(this);

        /// <summary>Build a pooled pickup of the given kind (its visual never changes, so the director
        /// pools per kind and reuses it as-is).</summary>
        public static Pickup Create(PickupKind kind)
        {
            var go = new GameObject($"Pickup ({kind})");
            var p = go.AddComponent<Pickup>();
            p.Kind = kind;
            p.BuildVisual();
            return p;
        }

        private void BuildVisual()
        {
            // KeepsOwnMaterial on the root so the surface sweep leaves the tinted pickup alone (it is
            // not scenery). The child renderer gets a real URP material via MaterialLibrary — a raw
            // runtime primitive would draw magenta in a player build.
            gameObject.AddComponent<KeepsOwnMaterial>();

            if (Kind == PickupKind.WeaponCore)
            {
                BuildWeaponCoreVisual();
                return;
            }

            if (Kind == PickupKind.VaultKey)
            {
                BuildVaultKeyVisual();
                return;
            }

            if (Kind == PickupKind.RocketCrate)
            {
                BuildRocketCrateVisual();
                return;
            }

            if (Kind == PickupKind.Booster)
            {
                BuildBoosterVisual();
                return;
            }

            bool cell = Kind == PickupKind.PowerCell;
            var prim = GameObject.CreatePrimitive(cell ? PrimitiveType.Sphere : PrimitiveType.Cube);
            prim.name = "Visual";
            // walk-over is a distance check, not physics. Destroy() is illegal outside Play mode
            // (MV-439: EditMode tests now build a real Pickup via PickupDirector.SpawnDrop), so this
            // must switch to DestroyImmediate there — same idiom as everywhere else in the project
            // that builds objects reachable from both a live run and an EditMode test.
            var collider = prim.GetComponent<Collider>();
            if (Application.isPlaying) Destroy(collider);
            else DestroyImmediate(collider);
            prim.transform.SetParent(transform, worldPositionStays: false);
            prim.transform.localScale = Vector3.one * (cell ? 0.32f : 0.5f);
            prim.transform.localPosition = Vector3.zero;

            var mr = prim.GetComponent<MeshRenderer>();
            mr.sharedMaterial = MaterialLibrary.Tinted(SurfaceKind.Metal, cell ? CellColor : PartColor);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _spin = prim.transform;
        }

        /// <summary>MV-1404: the dropped vault key reads as a KEY — a large gold key (bow ring + 1.2 m shaft
        /// + two teeth, so over 1 m long at the play camera) that spins and bobs like every pickup, plus a
        /// 3 m gold light beam so it can be seen across the area. Primitives, no colliders.</summary>
        public const float VaultKeyLength = 1.2f;
        public const float VaultKeyBeamHeight = 3f;

        private void BuildVaultKeyVisual()
        {
            Color gold = new Color(1f, 0.82f, 0.25f);
            Material goldMat = MaterialLibrary.Tinted(SurfaceKind.Metal, gold);

            var spin = new GameObject("Visual").transform; // no MeshRenderer: PickupArtDirector.HideGreybox leaves it alone
            spin.SetParent(transform, worldPositionStays: false);
            spin.localPosition = Vector3.zero;
            _spin = spin;

            AddKeyPart(spin, "Bow", PrimitiveType.Cylinder, new Vector3(-VaultKeyLength * 0.5f + 0.25f, 0f, 0f), new Vector3(0.5f, 0.06f, 0.5f), goldMat);
            AddKeyPart(spin, "Shaft", PrimitiveType.Cube, new Vector3(0.1f, 0f, 0f), new Vector3(VaultKeyLength - 0.35f, 0.14f, 0.14f), goldMat);
            AddKeyPart(spin, "ToothA", PrimitiveType.Cube, new Vector3(VaultKeyLength * 0.5f - 0.1f, 0f, -0.14f), new Vector3(0.14f, 0.14f, 0.3f), goldMat);
            AddKeyPart(spin, "ToothB", PrimitiveType.Cube, new Vector3(VaultKeyLength * 0.5f - 0.36f, 0f, -0.11f), new Vector3(0.14f, 0.14f, 0.22f), goldMat);

            // The beam stands on the pickup (so it bobs a hair with it) and does not spin.
            var beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beam.name = "KeyBeam";
            var bc = beam.GetComponent<Collider>();
            if (Application.isPlaying) Destroy(bc); else DestroyImmediate(bc);
            beam.transform.SetParent(transform, worldPositionStays: false);
            beam.transform.localScale = new Vector3(0.5f, VaultKeyBeamHeight * 0.5f, 0.5f); // a Cylinder is 2 m tall
            beam.transform.localPosition = new Vector3(0f, VaultKeyBeamHeight * 0.5f - FloatHeight, 0f);
            var bmr = beam.GetComponent<MeshRenderer>();
            bmr.sharedMaterial = VfxMaterials.AlphaBlendTinted(VfxMaterials.Glow(), new Color(1f, 0.85f, 0.3f, 0.35f));
            bmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            bmr.receiveShadows = false;
        }

        // ---------- MV-1510: booster capsule ----------
        public const float BoosterHeight = 0.8f;
        public const float BoosterPillarHeight = 3f;
        private const float BoosterBobAmplitude = 0.1f;        // +-0.1 m
        private const float BoosterBobOmega = Mathf.PI * 2f;   // 1 Hz
        private const float BoosterSpinDegreesPerSecond = 90f;

        /// <summary>For a <see cref="PickupKind.Booster"/>: which booster it grants. Set on every placement.</summary>
        public BoosterKind Booster { get; private set; }

        private float _bobOmega = 3f;
        private MeshRenderer _boosterCapsule;
        private MeshRenderer _boosterPillar;
        private TMPro.TextMeshPro _boosterGlyph;
        private SpriteRenderer _boosterGlyphIcon;   // MV-1554: the Bottomless infinity mark

        /// <summary>Which kind of booster this pickup is - re-skins the capsule, pillar and glyph.</summary>
        public void SetBooster(BoosterKind kind)
        {
            Booster = kind;
            if (_boosterCapsule == null) return;
            Color c = BoosterState.ColorOf(kind);
            // MV-1632: unlit, so the capsule is the same apparent brightness in every world (a lit metal
            // capsule reads dark under World 2's dim LDR key light). The pillar below is already unlit.
            _boosterCapsule.sharedMaterial = StormdrainKit.Unlit(c, "Booster_" + kind);
            _boosterPillar.sharedMaterial = VfxMaterials.AlphaBlendTinted(VfxMaterials.Glow(), new Color(c.r, c.g, c.b, 0.3f));
            _boosterGlyph.text = BoosterState.GlyphOf(kind);
            if (_boosterGlyphIcon != null)
            {
                _boosterGlyphIcon.gameObject.SetActive(BoosterState.UsesSprite(kind));
                _boosterGlyphIcon.color = Color.black;
            }
        }

        private static Mesh _hexPrism;

        /// <summary>A flat-topped hexagonal prism, 0.8 m tall, 0.6 m across.</summary>
        private static Mesh HexPrism()
        {
            if (_hexPrism != null) return _hexPrism;
            const float r = 0.3f, h = BoosterHeight * 0.5f;
            var v = new List<Vector3>();
            var t = new List<int>();
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.PI / 3f;
                v.Add(new Vector3(Mathf.Cos(a) * r, -h, Mathf.Sin(a) * r));
                v.Add(new Vector3(Mathf.Cos(a) * r, h, Mathf.Sin(a) * r));
            }
            for (int i = 0; i < 6; i++)
            {
                int a0 = i * 2, a1 = i * 2 + 1, b0 = ((i + 1) % 6) * 2, b1 = ((i + 1) % 6) * 2 + 1;
                t.AddRange(new[] { a0, a1, b1, a0, b1, b0 });
            }
            int bc = v.Count; v.Add(new Vector3(0, -h, 0));
            int tc = v.Count; v.Add(new Vector3(0, h, 0));
            for (int i = 0; i < 6; i++)
            {
                int n = (i + 1) % 6;
                t.AddRange(new[] { bc, i * 2, n * 2 });
                t.AddRange(new[] { tc, n * 2 + 1, i * 2 + 1 });
            }
            _hexPrism = new Mesh { name = "BoosterHex" };
            _hexPrism.SetVertices(v);
            _hexPrism.SetTriangles(t, 0);
            _hexPrism.RecalculateNormals();
            _hexPrism.RecalculateBounds();
            return _hexPrism;
        }

        private void BuildBoosterVisual()
        {
            _bobAmplitude = BoosterBobAmplitude;
            _bobOmega = BoosterBobOmega;
            _spinSpeed = BoosterSpinDegreesPerSecond;

            var cap = new GameObject("Visual");   // the spinning hex capsule (no collider: walk-over is a distance check)
            cap.transform.SetParent(transform, false);
            cap.AddComponent<MeshFilter>().sharedMesh = HexPrism();
            _boosterCapsule = cap.AddComponent<MeshRenderer>();
            _boosterCapsule.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _spin = cap.transform;

            var pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pillar.name = "BoosterPillar";
            var pc = pillar.GetComponent<Collider>();
            if (Application.isPlaying) Destroy(pc); else DestroyImmediate(pc);
            pillar.transform.SetParent(transform, false);
            pillar.transform.localScale = new Vector3(0.45f, BoosterPillarHeight * 0.5f, 0.45f);   // a Cylinder is 2 m tall
            pillar.transform.localPosition = new Vector3(0f, BoosterPillarHeight * 0.5f - FloatHeight, 0f);
            _boosterPillar = pillar.GetComponent<MeshRenderer>();
            _boosterPillar.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _boosterPillar.receiveShadows = false;

            var glyph = new GameObject("BoosterGlyph");
            glyph.transform.SetParent(transform, false);
            glyph.transform.localPosition = new Vector3(0f, 0.55f, 0f);
            glyph.transform.localRotation = Quaternion.Euler(72f, 0f, 0f);
            _boosterGlyph = MaxWorlds.UI.CrispUi.WorldText(glyph, "S", 96, 0.12f, Color.black);
            var icon = new GameObject("BoosterGlyphIcon");
            icon.transform.SetParent(glyph.transform, false);
            _boosterGlyphIcon = icon.AddComponent<SpriteRenderer>();
            _boosterGlyphIcon.sprite = MaxWorlds.UI.HudTextures.Infinity(64);
            icon.transform.localScale = Vector3.one * (0.4f / _boosterGlyphIcon.sprite.bounds.size.x);   // ~0.4 m wide mark

            SetBooster(Booster);
        }

        /// <summary>MV-1448: the Rocket Crate - <see cref="WeaponPartArt.BuildRocketCrate"/> as the spinning
        /// art, a floor ring in the rocket-cell colour (lit only), and a "RACK FULL" label floating above it
        /// (dim only) that does not spin. Lit by default; <see cref="SetCrateLit"/> switches the look.</summary>
        private void BuildRocketCrateVisual()
        {
            var art = WeaponPartArt.BuildRocketCrate(transform);
            art.name = "PartArt:" + WeaponPartArt.Keys.RocketCrate;
            art.transform.localScale = Vector3.one * CrateScale;   // chunky: legible on a 6-inch screen at the play camera
            _crateArt = art.transform;
            _spin = art.transform;
            _bobAmplitude = CrateBobAmplitude;
            _spinSpeed = CrateSpinDegreesPerSecond;

            var label = new GameObject("RackFullLabel");
            label.transform.SetParent(transform, false);
            label.transform.localPosition = new Vector3(0f, CrateLabelHeight, 0f);
            label.transform.localRotation = Quaternion.Euler(72f, 0f, 0f);
            _rackFullLabel = MaxWorlds.UI.CrispUi.WorldText(label, "RACK FULL", 64, 0.07f, new Color(0.92f, 0.36f, 0.27f));

            _glowRing = GroundRing.Create("CrateRing");
            _glowRing.transform.SetParent(transform, false);
            _glowRing.Lift = 0.016f;   // the pickup-ring lift (PickupArtDirector.RingLift), below every danger telegraph
            ApplyCrateLook(true);
        }

        /// <summary>MV-1448: lit (collectable, glowing, spinning) or dim (greyed, "RACK FULL", still). No-op
        /// for any other kind or when already in that state.</summary>
        public void SetCrateLit(bool lit)
        {
            if (Kind != PickupKind.RocketCrate || _crateArt == null || IsCrateLit == lit) return;
            ApplyCrateLook(lit);
        }

        private void ApplyCrateLook(bool lit)
        {
            IsCrateLit = lit;
            WeaponPartArt.SetRocketCrateLit(_crateArt, lit);
            _spinSpeed = lit ? CrateSpinDegreesPerSecond : 0f;
            if (_rackFullLabel != null) _rackFullLabel.gameObject.SetActive(!lit);
            ShowCrateRing();
        }

        private void ShowCrateRing()
        {
            if (_glowRing == null || Kind != PickupKind.RocketCrate) return;
            if (!IsCrateLit) { _glowRing.gameObject.SetActive(false); return; }
            _glowRing.gameObject.SetActive(true);
            Vector3 g = GroundMarkHeights.SurfaceAt(transform.position);
            _glowRing.Show(new Vector3(transform.position.x, g.y, transform.position.z), CrateRingRadius, WeaponPartArt.PowerCellSecondaryGlow);
        }

        private static void AddKeyPart(Transform parent, string partName, PrimitiveType type, Vector3 localPos, Vector3 scale, Material mat)
        {
            var part = GameObject.CreatePrimitive(type);
            part.name = partName;
            var c = part.GetComponent<Collider>();
            if (Application.isPlaying) Destroy(c); else DestroyImmediate(c);
            part.transform.SetParent(parent, worldPositionStays: false);
            part.transform.localPosition = localPos;
            part.transform.localScale = scale;
            var mr = part.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>MV-698: World 1's finale drop wears its own greybox rather than the ordinary
        /// sphere/cube pair — a larger cyan-cored sphere plus a 2 m ground glow ring
        /// (<see cref="WeaponCoreRingRadius"/>) it carries for itself (no other kind gets one from
        /// <c>Pickup</c> directly; <c>PickupArtDirector</c> dresses everyone else's). A native primitive,
        /// not a hand-authored mesh — this is a once-per-run drop with no screenshot harness watching
        /// it, so reliability beats a fancier silhouette.</summary>
        private void BuildWeaponCoreVisual()
        {
            var prim = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            prim.name = "Visual";
            var collider = prim.GetComponent<Collider>();
            if (Application.isPlaying) Destroy(collider);
            else DestroyImmediate(collider);
            prim.transform.SetParent(transform, worldPositionStays: false);
            prim.transform.localScale = Vector3.one * WeaponCoreDiameter;
            prim.transform.localPosition = Vector3.zero;

            var mr = prim.GetComponent<MeshRenderer>();
            mr.sharedMaterial = MaterialLibrary.Tinted(SurfaceKind.Metal, WeaponCoreColor);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _spin = prim.transform;

            _glowRing = GroundRing.Create("WeaponCoreGlow");
            _glowRing.transform.SetParent(transform, worldPositionStays: false);
        }

        /// <summary>Drop the pickup at a ground position and switch it on (the director calls this).
        /// <see cref="Registered"/> fires from here, not from <see cref="OnEnable"/> (MV-685): a fresh
        /// <see cref="Create"/> calls <c>AddComponent&lt;Pickup&gt;()</c> on a GameObject that starts
        /// active, and Unity fires a freshly-added component's <c>OnEnable</c> synchronously, inside that
        /// call — before <c>Create</c> has assigned <see cref="Kind"/> or built the "Visual" greybox
        /// child. Raising <see cref="Registered"/> from <c>OnEnable</c> back then meant
        /// <c>PickupArtDirector</c> saw a pickup with no kind and no greybox to hide yet, so the greybox
        /// was built moments later and never got hidden, and (for every kind but the enum's zero value,
        /// PowerCell) the wrong art got built too. <c>Place</c> is always called after both are ready —
        /// for a fresh drop, at the end of the same <c>Create</c>-then-<c>Place</c> call the director's
        /// own doc comment already promised; for a pooled reuse, <see cref="Kind"/> never changes and the
        /// art/greybox were already built the first time — so raising it here instead is unconditionally
        /// safe and fixes both without depending on Unity's OnEnable timing at all.</summary>
        /// <summary>MV-1481: extra height above the resting bob, set by the director while a Parts Cache burst pickup is in
        /// flight or bouncing. Reset to 0 on every <see cref="Place"/>.</summary>
        public float FlightLift { get; set; }

        /// <summary>MV-1571: lifts a sealed booster onto its mini tower - raises the resting height by
        /// <paramref name="lift"/> metres and hides the 3 m beacon pillar (the tower is the landmark). Undone by the next
        /// <see cref="Place"/>.</summary>
        public void MountOnTower(float lift)
        {
            _baseY += lift;
            Vector3 p = transform.position; p.y = _baseY; transform.position = p;
            if (_boosterPillar != null) _boosterPillar.enabled = false;
        }

        public void Place(Vector3 groundPos)
        {
            if (_boosterPillar != null) _boosterPillar.enabled = true;
            FlightLift = 0f;
            SetBlinkHidden(false);   // MV-1101: a pooled pickup must never pop back out mid-blink-hidden

            // MV-1001: the old code hard-coded _baseY = FloatHeight, so every drop hovered above the
            // FLOOR regardless of groundPos.y — a robot killed on an upper deck dropped loot that hung
            // in the air over the ground level underneath it. GroundMarkHeights.SurfaceAt reads the
            // same deck-vs-floor surface every other ground mark already resolves against (MV-898/
            // MV-1000), keyed off groundPos.y itself, so a drop from a deck death lands on that deck.
            _baseY = GroundMarkHeights.SurfaceAt(groundPos).y + FloatHeight;
            transform.position = new Vector3(groundPos.x, _baseY, groundPos.z);
            gameObject.SetActive(true);
            // MV-698: the glow ring is a flat ground quad, not a child riding the pickup's own
            // transform (see GroundRing's own doc comment on why — it must not inherit the bob) — so it
            // needs its own explicit re-place on every placement, fresh drop or pooled reuse alike.
            if (Kind == PickupKind.RocketCrate) { ShowCrateRing(); }
            else if (_glowRing != null)
                _glowRing.Show(new Vector3(groundPos.x, 0f, groundPos.z), WeaponCoreRingRadius, WeaponCoreColor);
            Registered?.Invoke(this);
        }

        private void Update()
        {
            // A slow spin + gentle bob is the whole reason a small greybox reads as "pick me up" from
            // above rather than as a bit of dropped debris.
            if (_spin != null && _spinSpeed > 0f) _spin.Rotate(0f, _spinSpeed * Time.deltaTime, 0f, Space.Self);
            Vector3 pos = transform.position;
            pos.y = _baseY + FlightLift + Mathf.Sin(Time.unscaledTime * _bobOmega) * _bobAmplitude;
            transform.position = pos;
            // MV-1448: the crate's floor ring is a child of this bobbing transform but must stay pinned to
            // the ground (a ring that bobs dips under the floor and vanishes) - re-pin it every frame, the
            // same way PickupArtDirector re-pins every other pickup's ring.
            if (Kind == PickupKind.RocketCrate) ShowCrateRing();
        }
    }
}
