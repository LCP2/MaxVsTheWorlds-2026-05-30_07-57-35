using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Player;
using MaxWorlds.UI;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Factories
{
    /// <summary>
    /// A repair bay (MV-1319) — a player-triggered, full heal that RECHARGES (MV-1507: Ready -> Used -> Recharging -> Ready): Max standing inside the ring
    /// while READY heals him to full HP and tops the Force Field's absorb budget back to its current cap
    /// (never charges a field that isn't already up — ticket: "refill only what the existing force field
    /// state supports"), plays a green upward pulse and the pickup-style "REPAIRED" flyup, then goes dark and
    /// recharges. Same "one attempt, saved used" shape as <see cref="ChallengePad"/> (MV-1318), but with no
    /// wave/reward machinery — a bay has exactly one thing to do and does it on contact.
    /// </summary>
    [MaxWorlds.Core.PerfSection("factories")]
    public sealed class RepairBay : MonoBehaviour
    {
        public enum RepairState { Ready, Used, Recharging }

        // --- Ticket's own numbers ---
        private const float BayRadius = 2f;                  // "radius 2.0 m"
        private const float IconHeight = 2f;                  // "2 m above it"
        private const float IconDiameter = 0.8f;               // ">= 32 px" at 48 px/m (docs/DECISIONS.md), same constant ChallengePad uses
        private const float OuterRingRadiusFraction = 1f;
        private const float InnerRingRadiusFraction = 0.65f;   // the image's double-ring look
        private const float PulseLifeSeconds = 0.3f;           // "a green upward pulse (>= 10 frames)" — 18 frames at 60fps
        private const float PulseWidth = 1.2f;
        private const float PulseHeight = 2.5f;

        private static readonly Color ReadyColor = new Color(0.22f, 0.92f, 0.42f);  // green, matches the design image
        /// <summary>MV-1698: the ready disc's centre - brighter than the old dark green, darker than <see cref="ArcGreen"/> so the rim still reads as the edge.</summary>
        public static readonly Color ReadyDiscColor = new Color(0.25f, 0.80f, 0.40f);
        private static readonly Color UsedColor = new Color(0.22f, 0.22f, 0.24f);    // dark grey, same as ChallengePad.UsedColor
        private static readonly Color DimGreen = new Color(0.14f, 0.27f, 0.19f);     // MV-1507: unfilled part of the recharge ring
        private static readonly Color ArcGreen = new Color(0.22f, 0.95f, 0.42f);     // MV-1507: filled part of the recharge ring
        private static readonly Color HeadLight = new Color(0.85f, 1f, 0.9f);        // MV-1507: bright white-green light leading the arc
        private static readonly Color FlashBright = new Color(0.60f, 1f, 0.66f);
        private static readonly Color FlashNormal = new Color(0.22f, 0.92f, 0.42f);

        /// <summary>MV-1507: seconds a used bay takes to recharge (Settings slider "Repair bay recharge (s)").</summary>
        public const float DefaultRechargeSeconds = 90f;
        public static float RechargeSeconds => Mathf.Clamp(DevTuning.Or(DevTuning.RepairBayRecharge, DefaultRechargeSeconds), 1f, 600f);

        private const float FlashPeriod = 1.5f;                // MV-1507: "1.5 s period"
        private const float VisualInterval = 0.1f;             // MV-1507: arc/material updates at most 10x a second
        private const float ArcInnerRadius_ = 1.80f;          // MV-1590: the arc IS the disc's rim, 1.80..2.00 m
        private const float ArcOuterRadius_ = 2.00f;
        private const float InnerRingWidth = 0.08f;
        private const float HaloOuterRadius = 2.6f;
        private const float HeadDiameter = 0.55f;
        private const float HaloFraction = 1.3f;

        private RepairBayArc _ringOuter;   // MV-1590: the filled disc (radial mesh, no quad)
        private RepairBayArc _ringInner;
        private RepairBayArc _rim;         // MV-1590: the unfilled part of the rim while recharging
        private CameraFacingFlare _icon;
        private RepairBayArc _halo;
        private CameraFacingFlare _head;
        private RepairBayArc _arc;

        private RepairState _state = RepairState.Ready;
        private float _remaining;       // MV-1507: seconds of recharge left (Used/Recharging)
        private float _visualTimer;
        private float _clock;
        private Transform _player;

        /// <summary>This bay's stable id (MV-1319) — same "a checkpoint can persist/restore by id"
        /// reasoning as <see cref="ChallengePad.Id"/>.</summary>
        public string Id { get; private set; } = string.Empty;

        public void SetId(string id) => Id = id ?? string.Empty;

        /// <summary>Post-build readout, never an authored constant — same "Tier 2" idiom as
        /// <see cref="ChallengePad.State"/>.</summary>
        public RepairState State => _state;

        /// <summary>MV-1507: 0..1 recharge progress (1 when Ready), a resolved readout — Tier 2.</summary>
        public float Progress => _state == RepairState.Ready ? 1f : 1f - Mathf.Clamp01(_remaining / RechargeSeconds);

        /// <summary>MV-1507: seconds of recharge left (0 when Ready).</summary>
        public float RemainingSeconds => _state == RepairState.Ready ? 0f : _remaining;

        // --- Static registry — same "the map builds them, Build() registers them, a fresh level wipes
        // them" shape as ChallengePad.Registered. ---
        private static readonly List<RepairBay> Registered = new List<RepairBay>(4);

        public static void ResetRegistry() => Registered.Clear();

        /// <summary>MV-1507: the stable ids and remaining recharge seconds of every registered bay that is
        /// NOT ready — what a mid-run checkpoint capture persists (parallel arrays, same length).</summary>
        public static void CaptureRecharging(out string[] ids, out float[] remaining)
        {
            var idList = new List<string>();
            var remList = new List<float>();
            foreach (RepairBay b in Registered)
            {
                if (b == null || b._state == RepairState.Ready || string.IsNullOrEmpty(b.Id)) continue;
                idList.Add(b.Id);
                remList.Add(b._remaining);
            }
            ids = idList.ToArray();
            remaining = remList.ToArray();
        }

        /// <summary>MV-1507: re-applies a checkpoint's recharge state onto whichever currently-registered,
        /// still-READY bays carry a matching <see cref="Id"/>. <paramref name="legacyUsedIds"/> is the old
        /// "used for good" list (MV-1319); such a bay loads as Recharging from 0 (full recharge time left).</summary>
        public static void ApplyCheckpointStates(IReadOnlyList<string> ids, IReadOnlyList<float> remaining,
            IReadOnlyList<string> legacyUsedIds)
        {
            foreach (RepairBay b in Registered)
            {
                if (b == null || b._state != RepairState.Ready || string.IsNullOrEmpty(b.Id)) continue;

                float rem = -1f;
                if (ids != null && remaining != null)
                    for (int i = 0; i < ids.Count && i < remaining.Count; i++)
                        if (ids[i] == b.Id) { rem = remaining[i]; break; }
                if (rem < 0f && legacyUsedIds != null)
                    for (int i = 0; i < legacyUsedIds.Count; i++)
                        if (legacyUsedIds[i] == b.Id) { rem = RechargeSeconds; break; }
                if (rem < 0f) continue;

                b._remaining = Mathf.Min(rem, RechargeSeconds);
                b._state = RepairState.Recharging;
                b.UpdateVisual();
            }
        }

        private void Awake() => Build();

        /// <summary>Construct the greybox ring/icon visuals. Exposed publicly, same reasoning as
        /// <see cref="ChallengePad.Build"/> — <c>Awake</c> never runs as a side effect of
        /// <c>AddComponent</c> outside Play mode, so an EditMode test calls this directly.</summary>
        public void Build()
        {
            if (_ringOuter != null) return; // already built

            _ringOuter = RepairBayArc.Create($"{name} Ring Outer", transform, 0f, queue: 2002);
            _ringInner = RepairBayArc.Create($"{name} Ring Inner", transform, 0.002f, queue: 2003);
            _icon = CameraFacingFlare.Create($"{name} Icon");
            _halo = RepairBayArc.Create($"{name} Halo", transform, -0.002f, additive: true, queue: 2001);
            _head = CameraFacingFlare.Create($"{name} Arc Head");
            _rim = RepairBayArc.Create($"{name} Rim", transform, 0.003f, queue: 2004);
            _arc = RepairBayArc.Create($"{name} Arc", transform, 0.004f, queue: 2005);

            if (!Registered.Contains(this)) Registered.Add(this);
            UpdateVisual();
        }

        private void OnDestroy() => Registered.Remove(this);

        private void Update() => Tick(Time.deltaTime);

        /// <summary>The per-frame step, pulled out of <see cref="Update"/> with an explicit <paramref name="dt"/>
        /// — same "Tick(dt), not a bare Update()" shape as <see cref="ChallengePad.Tick"/>, so an EditMode
        /// test can drive this with no live Unity frame loop. <paramref name="dt"/> is unused today (the
        /// repair itself is instantaneous), kept for the same signature/shape as every other factory's
        /// tick.</summary>
        public void Tick(float dt)
        {
            _clock += dt;

            if (_state != RepairState.Ready)
            {
                // Used -> Recharging on the first tick after the heal; the timer runs whether or not Max is near.
                if (_state == RepairState.Used) { _state = RepairState.Recharging; UpdateVisual(); }

                _remaining -= dt;
                if (_remaining <= 0f)
                {
                    _remaining = 0f;
                    _state = RepairState.Ready;
                    UpdateVisual();
                    return;
                }

                _visualTimer += dt;
                if (_visualTimer >= VisualInterval) UpdateVisual();
                return;
            }

            Transform player = ResolvePlayer();
            if (player != null)
            {
                float d = Vector3.Distance(Flat(player.position), Flat(transform.position));
                if (d <= BayRadius) { Repair(player); return; }
            }

            _visualTimer += dt;
            if (_visualTimer >= VisualInterval) UpdateVisual();   // the slow ready-flash
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private Transform ResolvePlayer()
        {
            if (_player != null) return _player;
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            _player = p != null ? p.transform : null;
            return _player;
        }

        private void Repair(Transform player)
        {
            _state = RepairState.Used;
            _remaining = RechargeSeconds;

            PlayerHealth health = player.GetComponentInParent<PlayerHealth>();
            health?.Revive(); // full heal — same shape as a fresh Awake (PlayerHealth.Revive's own doc comment)

            PlayerAbilities abilities = player.GetComponentInParent<PlayerAbilities>();
            abilities?.RefillForceField();

            PlayPulse();
            HudSignals.EmitPickup(IconCenter, "REPAIRED", ReadyColor);

            UpdateVisual();
        }

        private void PlayPulse()
        {
            LightPillar pillar = LightPillar.Create($"{name} Pulse");
            pillar.Show(transform.position, PulseWidth, PulseHeight, ReadyColor);
            pillar.gameObject.AddComponent<PulseLifetimeVfx>().Begin(pillar, PulseLifeSeconds);
        }

        // ---------------------------------------------------------------- Visual (ticket Change 2)

        private void UpdateVisual()
        {
            _visualTimer = 0f;
            Vector3 pos = transform.position;
            switch (_state)
            {
                case RepairState.Ready:
                {
                    // Slow flash between bright and normal green, 1.5 s period; the full rim glows.
                    float k = 0.5f + 0.5f * Mathf.Sin(_clock * (2f * Mathf.PI / FlashPeriod));
                    Color c = Color.Lerp(FlashNormal, FlashBright, k);
                    ShowDisc(pos, ReadyDiscColor);
                    _arc.Show(pos, ArcInnerRadius_, ArcOuterRadius_, 1f, c);
                    _halo.Show(pos, ArcOuterRadius_, HaloOuterRadius, 1f, new Color(0.22f, 0.92f, 0.42f, 0.18f + 0.14f * k));
                    _head.Hide(); _rim.Hide();
                    _icon.Show(IconCenter, IconDiameter, ReadyColor);
                    break;
                }
                case RepairState.Used:
                    ShowDisc(UsedColor * 0.6f);
                    _arc.Show(pos, ArcInnerRadius_, ArcOuterRadius_, 1f, UsedColor);
                    _halo.Hide(); _head.Hide(); _rim.Hide();
                    _icon.Hide();
                    break;
                case RepairState.Recharging:
                {
                    float p = Progress;
                    ShowDisc(UsedColor * 0.6f);
                    _rim.Show(pos, ArcInnerRadius_, ArcOuterRadius_, 1f, DimGreen);   // unfilled rim
                    _arc.Show(pos, ArcInnerRadius_, ArcOuterRadius_, p, ArcGreen);
                    _halo.Hide();
                    // Head light at the arc end: clockwise from 12 o'clock (+Z) seen from above.
                    float ang = p * 2f * Mathf.PI;
                    float r = (ArcInnerRadius_ + ArcOuterRadius_) * 0.5f;
                    _head.Show(pos + new Vector3(Mathf.Sin(ang) * r, 0.1f, Mathf.Cos(ang) * r), HeadDiameter, HeadLight);
                    _icon.Hide();
                    break;
                }
            }
        }

        /// <summary>MV-1590: every ground-pad renderer (rings, arc, halo) — a resolved readout, Tier 2.</summary>
        public IEnumerable<MeshRenderer> PadRenderers()
        {
            foreach (RepairBayArc a in new[] { _ringOuter, _ringInner, _rim, _halo, _arc })
                if (a != null) yield return a.Renderer;
        }

        /// <summary>MV-1590: the progress arc's inner radius, read from its mesh (Tier 2).</summary>
        public float ArcInnerRadius => _arc != null ? _arc.InnerRadius : 0f;
        /// <summary>MV-1590: the progress arc's outer radius, read from its mesh (Tier 2).</summary>
        public float ArcOuterRadius => _arc != null ? _arc.OuterRadius : 0f;
        /// <summary>MV-1590: the progress arc's filled sweep in degrees, read from its mesh (Tier 2).</summary>
        public float ArcSweepDegrees => _arc != null ? _arc.SweepDegrees : 0f;

        private Vector3 IconCenter => transform.position + Vector3.up * IconHeight;

        /// <summary>MV-1590: the pad body — a filled disc out to the rim's inner edge plus the subtle inner ring.</summary>
        private void ShowDisc(Color c) => ShowDisc(transform.position, c);

        private void ShowDisc(Vector3 pos, Color c)
        {
            _ringOuter.Show(pos, 0f, ArcInnerRadius_, 1f, c);
            float ri = BayRadius * InnerRingRadiusFraction;
            _ringInner.Show(pos, ri - InnerRingWidth, ri, 1f, new Color(c.r + 0.1f, c.g + 0.1f, c.b + 0.1f, 1f));
        }

        /// <summary>MV-1507: a flat annulus sector (the recharge arc), clockwise from 12 o'clock. One mesh,
        /// fixed vertex arrays, rewritten in place at most 10x a second — no per-update allocation.</summary>
        private sealed class RepairBayArc : MonoBehaviour
        {
            private const int Segments = 72;
            private Mesh _mesh;
            private MeshRenderer _renderer;
            private MaterialPropertyBlock _mpb;
            private readonly Vector3[] _verts = new Vector3[(Segments + 1) * 2];
            private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
            private static Texture2D s_white;

            private float _lift, _inner, _outer, _fraction;
            public MeshRenderer Renderer => _renderer;
            public float InnerRadius => _inner;
            public float OuterRadius => _outer;
            /// <summary>Filled sweep, summed from the mesh's own inner-edge vertices.</summary>
            public float SweepDegrees
            {
                get
                {
                    float sum = 0f;
                    for (int i = 0; i < Segments; i++)
                    {
                        Vector3 a = _verts[i * 2 + 1], b = _verts[i * 2 + 3];
                        sum += Vector3.Angle(a, b);
                    }
                    return sum;
                }
            }

            public static RepairBayArc Create(string name, Transform parent, float lift, bool additive = false, int queue = 0)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                var arc = go.AddComponent<RepairBayArc>();
                var mf = go.AddComponent<MeshFilter>();
                arc._renderer = go.AddComponent<MeshRenderer>();
                arc._mpb = new MaterialPropertyBlock();

                if (s_white == null)
                {
                    s_white = new Texture2D(1, 1) { name = "repairbay-arc-white", hideFlags = HideFlags.HideAndDontSave };
                    s_white.SetPixel(0, 0, Color.white);
                    s_white.Apply();
                }
                arc._lift = lift;
                arc._renderer.sharedMaterial = additive ? VfxMaterials.Additive(s_white) : VfxMaterials.AlphaBlend(s_white);
                // MV-1698: pad layers draw in the opaque range (after the floor, before Max) in a fixed order.
                if (queue > 0) arc._renderer.sharedMaterial = VfxMaterials.WithQueue(arc._renderer.sharedMaterial, queue);
                arc._renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                arc._renderer.receiveShadows = false;

                arc._mesh = new Mesh { name = "RepairBayArc" };
                var uv = new Vector2[(Segments + 1) * 2];
                var tris = new int[Segments * 6];
                for (int i = 0; i < Segments; i++)
                {
                    int v = i * 2, t = i * 6;
                    tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                    tris[t + 3] = v + 2; tris[t + 4] = v + 1; tris[t + 5] = v + 3;
                }
                arc._mesh.vertices = arc._verts;
                arc._mesh.uv = uv;
                arc._mesh.triangles = tris;
                arc._mesh.MarkDynamic();
                mf.sharedMesh = arc._mesh;
                go.SetActive(false);
                return arc;
            }

            public void Show(Vector3 center, float inner, float outer, float fraction, Color color)
            {
                if (!gameObject.activeSelf) gameObject.SetActive(true);
                transform.position = new Vector3(center.x, center.y + GroundRing.GroundLift + 0.004f + _lift, center.z);
                transform.rotation = Quaternion.identity;
                fraction = Mathf.Clamp01(fraction);
                _inner = inner; _outer = outer; _fraction = fraction;
                for (int i = 0; i <= Segments; i++)
                {
                    float a = fraction * 2f * Mathf.PI * i / Segments;
                    float sn = Mathf.Sin(a), cs = Mathf.Cos(a);   // 0 = +Z (12 o'clock), increasing clockwise from above
                    _verts[i * 2] = new Vector3(sn * inner, 0f, cs * inner);
                    _verts[i * 2 + 1] = new Vector3(sn * outer, 0f, cs * outer);
                }
                _mesh.vertices = _verts;
                _mesh.RecalculateBounds();

                _renderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(BaseColorId, color);
                _renderer.SetPropertyBlock(_mpb);
            }

            public void Hide()
            {
                if (gameObject.activeSelf) gameObject.SetActive(false);
            }
        }

        /// <summary>Grows/fades an upward column of green light then destroys its own GameObject —
        /// self-contained, same shape as <see cref="ChallengePad"/>'s own <c>BeamLifetimeVfx</c>.</summary>
        [MaxWorlds.Core.PerfSection("factories")]
        private sealed class PulseLifetimeVfx : MonoBehaviour
        {
            private LightPillar _pillar;
            private float _life;
            private float _t;

            public void Begin(LightPillar pillar, float life)
            {
                _pillar = pillar;
                _life = life;
            }

            private void Update()
            {
                _t += Time.deltaTime;
                if (_t >= _life)
                {
                    if (_pillar != null) _pillar.Hide();
                    Destroy(gameObject);
                }
            }
        }
    }
}
