using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Core;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.UI
{
    /// <summary>
    /// Teleport's joystick input (MV-338: "Teleport's button needs to work the same way as Water
    /// Balloon — a direction and distance joystick"). Mirrors
    /// <see cref="WaterBalloonJoystickControl"/> beat for beat — press-and-hold shows a destination
    /// reticle, the drag aims it, release blinks — except there is no arc to draw: a blink isn't
    /// thrown, so only a landing circle marks where Max will land. MV-1589: the drag sets direction AND
    /// distance (drag fraction x the level's max reach, min 2 m); the reticle shows the resolved landing
    /// from <see cref="PlayerAbilities.ResolveTeleportLanding"/>, the same function
    /// <see cref="PlayerAbilities.TryTeleport"/> blinks with.
    ///
    /// The press/drag/release input and the arm/disarm abort (MV-372) live in
    /// <see cref="AbilityJoystickControlBase"/>, the same shared layer Water Balloon uses.
    /// </summary>
    [RequireComponent(typeof(Image))]
    public sealed class TeleportJoystickControl : AbilityJoystickControlBase
    {
        /// <summary>The reticle radius, world metres — roughly Max's own footprint, so it reads as
        /// "you will stand here", not an arbitrary ring.</summary>
        private const float LandingRadius = 0.6f;

        private Transform _origin;
        private PlayerAbilities _abilities;

        private GameObject _circleGo;

        /// <summary>Wired by <c>HudController</c> right after construction — the same self-attach
        /// hand-off shape <see cref="WaterBalloonJoystickControl"/> uses.</summary>
        public void Init(RectTransform knob, Transform origin, PlayerAbilities abilities, Image rings = null)
        {
            _origin = origin;
            _abilities = abilities;
            InitBase(knob, origin, rings);
        }

        /// <summary>True while the landing circle is actually showing — the same test hook
        /// <see cref="WaterBalloonJoystickControl.LandingCircleVisible"/> exposes (MV-356: a control can
        /// read as "aiming" via <see cref="AbilityJoystickControlBase.IsAiming"/> while the mesh it's
        /// supposed to show never actually went active, and only checking the flag would miss that).
        /// MV-385: Lee's playtest found no landing-target indicator during Teleport aim — this lets a
        /// test assert the circle itself, not just the aiming flag, closing the same gap for Teleport
        /// that Water Balloon already had covered.</summary>
        public bool LandingCircleVisible => _circleGo != null && _circleGo.activeSelf;

        /// <summary>Vertex count of the landing circle's current mesh — "active but empty" reads as
        /// invisible to the player exactly like "not active" does, same reasoning as
        /// <see cref="WaterBalloonJoystickControl.LandingCircleVertexCount"/>.</summary>
        public int LandingCircleVertexCount
        {
            get
            {
                if (_circleGo == null) return 0;
                var mesh = _circleGo.GetComponent<MeshFilter>().sharedMesh;
                return mesh != null ? mesh.vertexCount : 0;
            }
        }

        /// <summary>The circle's resolved world position — a test can read where the player would
        /// actually see it land (MV-1100).</summary>
        public Vector3 LandingCirclePosition => _circleGo != null ? _circleGo.transform.position : Vector3.zero;

        /// <summary>The landing circle's resolved material render queue (MV-1385).</summary>
        public int LandingCircleRenderQueue
        {
            get
            {
                if (_circleGo == null) return -1;
                var mat = _circleGo.GetComponent<MeshRenderer>().sharedMaterial;
                return mat != null ? mat.renderQueue : -1;
            }
        }

        protected override bool IsOwned => WeaponSystemState.IsAcquired(AbilityKind.Teleport);

        protected override bool AbilityReady => _abilities != null && _abilities.TeleportReady;

        // MV-1589: direction x drag fraction — the same aim vector RebuildAimVisual resolves the reticle from.
        protected override void Fire(Vector3 direction) => _abilities?.TryTeleport(direction * DistanceFraction);

        private float _lastZoomRange = -1f;

        private void OnDestroy()
        {
            DestroyAimVisual(_circleGo);
        }

        protected override void ShowAimVisuals()
        {
            EnsureVisuals();
            _circleGo.SetActive(true);
            // MV-371: announce the ability's full blink range so the camera can zoom out to fit it,
            // if it doesn't already. Decoupled hand-off — see HudSignals.TeleportAimStarted.
            _lastZoomRange = PlayerAbilities.TeleportDistanceFor(DistanceFraction);
            HudSignals.EmitTeleportAimStarted(_lastZoomRange);
        }

        protected override void HideAimVisuals()
        {
            if (_circleGo != null) _circleGo.SetActive(false);
            HudSignals.EmitTeleportAimEnded();
        }

        private void EnsureVisuals()
        {
            if (_circleGo == null) _circleGo = NewAimMesh("Teleport Landing Circle");
        }

        private static GameObject NewAimMesh(string name)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            // Marks the renderer as owned so neither RuntimeSurfaceDirector nor CharacterSkinDirector
            // repaints it — same guard WaterBalloonJoystickControl's own aim meshes carry.
            go.AddComponent<KeepsOwnMaterial>();
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = VfxMaterials.AlphaBlend(VfxMaterials.Solid());
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(false);
            return go;
        }

        /// <summary>The ability's REAL blink distance at the current level — what both the reticle
        /// preview (scaled by drag) and the MV-371 camera-zoom signal (unscaled, the ability's full
        /// reach) size themselves from.</summary>
        /// <summary>Rebuilds the landing reticle for the current drag — distance previews toward the
        /// ability's REAL blink distance at the current level, scaled by how far the drag has come, so
        /// the picture never promises a blink further than the ability actually goes. Also tints the
        /// reticle to the current armed state (MV-372 AC5).</summary>
        protected override void RebuildAimVisual()
        {
            if (_origin == null || _circleGo == null) return;

            // MV-1589: one shared resolver (PlayerAbilities.ResolveTeleportLanding) for reticle AND blink.
            float distance = PlayerAbilities.TeleportDistanceFor(DistanceFraction);
            Vector3 landing = _abilities != null
                ? _abilities.ResolveTeleportLanding(Direction * DistanceFraction)
                : _origin.position + Direction * distance;

            // MV-1589: camera zoom follows the current drag distance (re-signalled when it moves ~0.5 m).
            if (IsAiming && Mathf.Abs(distance - _lastZoomRange) > 0.5f)
            {
                _lastZoomRange = distance;
                HudSignals.EmitTeleportAimStarted(distance);
            }
            // MV-1100: drawn on the surface the landing point itself sits on — the deck top when it's
            // over one, the area floor otherwise — not a fixed y=0.01, which used to draw the circle
            // on the floor below a raised World 2 deck Max was aiming from.
            float surfaceY = GroundMarkHeights.SurfaceAt(landing).y;
            _circleGo.transform.SetPositionAndRotation(
                new Vector3(landing.x, surfaceY + GroundMarkHeights.TeleportLandingLift, landing.z), Quaternion.identity);
            WaterBalloonAimMesh.BuildLandingCircleInto(RetainedMesh(_circleGo), LandingRadius);

            ApplyArmedTint(_circleGo, IsArmed, AbilityReady);
        }
    }
}
