using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Feel;
using MaxWorlds.UI;
using MaxWorlds.VFX;

namespace MaxWorlds.Weapons
{
    /// <summary>
    /// MV-1605: the numbers and pure maths behind ZERO POINT's look. Everything is a function of the
    /// <see cref="ZeroPointStep"/> and its 0..1 progress that MV-1604's <see cref="ZeroPointSequence"/> exposes,
    /// so the visuals can never drift from the gameplay timeline.
    /// </summary>
    public static class ZeroPointLook
    {
        public static readonly Color Orange = new Color(1f, 0.541f, 0.122f);       // #FF8A1F
        public static readonly Color OrangeLight = new Color(1f, 0.690f, 0.290f);  // #FFB04A
        public static readonly Color WhiteHot = new Color(1f, 0.945f, 0.839f);     // #FFF1D6

        public const float BarrelLength = 0.6f, BarrelDiameter = 0.22f;
        public const float SeamRecharging = 0.15f, SeamRaised = 0.6f, SeamFull = 1f;
        public const float ReadyPulseSeconds = 1.5f;
        public const float ArcRingRadius = 5f, ShimmerEndRadius = 0.8f;
        public const int ArcCount = 12;
        public const float ArcLife = 0.12f, DrawSeconds = 0.7f;
        public const int CrackCount = 10;
        public const float CrackFadeSeconds = 1.5f, FlashSeconds = 0.25f, FlashRadius = 1.6f;
        public const float BandWidth = 1.2f, EdgeWidth = 0.15f;
        public const float HitStopSeconds = 0.07f, KickMetres = 0.25f;

        /// <summary>Seam brightness 0..1: 0.15 while recharging rising with Recharge01, a slow pulse once ready,
        /// and the timeline's own ramps while a run is going.</summary>
        public static float SeamIntensity(bool running, ZeroPointStep step, float stepProgress, float recharge01, float time)
        {
            if (running)
            {
                float p = Mathf.Clamp01(stepProgress);
                switch (step)
                {
                    case ZeroPointStep.Raise: return Mathf.Lerp(0f, SeamRaised, p);
                    case ZeroPointStep.Draw: return Mathf.Lerp(SeamRaised, SeamFull, p);
                    case ZeroPointStep.Slam:
                    case ZeroPointStep.Wave: return SeamFull;
                    case ZeroPointStep.Settle: return Mathf.Lerp(SeamFull, SeamRecharging, p);
                    default: return SeamRecharging;
                }
            }
            float r = Mathf.Clamp01(recharge01);
            if (r >= 1f)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(time / ReadyPulseSeconds * Mathf.PI * 2f);
                return Mathf.Lerp(0.75f, 1f, pulse);
            }
            return SeamRecharging + (1f - SeamRecharging) * r;
        }

        /// <summary>Outer edge of the molten ring, metres: tracks Z1's front (R * wave progress) exactly.</summary>
        public static float RingRadius(ZeroPointStep step, float stepProgress, float radius)
        {
            if (step == ZeroPointStep.Wave) return radius * Mathf.Clamp01(stepProgress);
            return step == ZeroPointStep.Settle || step == ZeroPointStep.Done ? radius : 0f;
        }

        /// <summary>The shimmer ring that contracts 5 m -> 0.8 m over DRAW.</summary>
        public static float ShimmerRadius(float drawProgress) => Mathf.Lerp(ArcRingRadius, ShimmerEndRadius, Mathf.Clamp01(drawProgress));

        /// <summary>Unit-space (Max-local) canister pose hanging at his side. MV-1610: while a run is going the
        /// canister rides in the right hand instead (MaxRig.SetZeroPointCanister) and the arm is the slam clip's.</summary>
        public static void CanisterRestPose(out Vector3 pos, out Quaternion rot)
        {
            pos = new Vector3(0.34f, 0.56f, 0.04f);
            rot = Quaternion.Euler(0f, 0f, -14f);
        }

    }

    /// <summary>
    /// MV-1605: ZERO POINT's look, on Max: the banded canister with glowing seams, and the draw arcs, embers,
    /// shimmer, slam flash, molten ring and floor cracks. Created by <see cref="PlayerAbilities"/> once
    /// <c>e_zp</c> is owned; driven by <see cref="Drive"/> (explicit dt, so EditMode can step it) from the
    /// sequence's step and progress - it owns no timing of its own beyond the fixed-length flash, arc lives
    /// and crack fade. Every glowing element is unlit.
    /// </summary>
    [PerfSection("vfx")]
    public sealed class ZeroPointVfx : MonoBehaviour
    {
        private PlayerAbilities _abilities;
        private Transform _canister;
        private Transform _model;   // MV-1612: the mounted Meshy canister
        private Material _seamMat;
        private Renderer[] _seamRenderers;
        private Vector3 _lastPos;

        private LineRenderer[] _arcs;
        private float[] _arcStart;
        private bool[] _arcLit;
        private LineRenderer _shimmer, _band, _bandMid, _edge;
        private LineRenderer[] _cracks;
        private Vector3[][] _crackPts;
        private Transform _flash;
        private MaterialPropertyBlock _mpb;
        private VfxBurst _embers;
        private Renderer _flashRenderer;

        private ZeroPointStep _lastStep = ZeroPointStep.Done;
        private float _clock, _flashAge = 99f, _crackFadeFrom = -1f;
        private Vector3 _origin;
        private float _ringR;
        private float _frontRadius;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private const int RingSegments = 64;

        /// <summary>The canister root (a child of Max).</summary>
        public Transform Canister => _canister;
        /// <summary>MV-1612: the mounted Meshy canister model.</summary>
        public Transform CanisterModel => _model;

        /// <summary>The material both seam strips share.</summary>
        public Material SeamMaterial => _seamMat;

        /// <summary>Seam colour now, = #FF8A1F x intensity.</summary>
        public Color SeamColor => _seamMat != null ? _seamMat.GetColor(BaseColorId) : Color.black;

        /// <summary>Outer edge of the molten ring as DRAWN (the edge line's own radius plus half its width), metres.</summary>
        public float WaveFrontRadius => _frontRadius;

        /// <summary>World centre of Max's raised hand this frame while a run is going, for the arm.</summary>
        public Vector3 HandWorld => _canister != null ? _canister.position : transform.position;

        public static ZeroPointVfx EnsureOn(PlayerAbilities abilities)
        {
            var v = abilities.GetComponent<ZeroPointVfx>();
            if (v == null) v = abilities.gameObject.AddComponent<ZeroPointVfx>();
            v._abilities = abilities;
            v.Build();
            return v;
        }

        private static Material Unlit(Color c, string name)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Unlit");
            if (s == null || !s.isSupported) s = Shader.Find("Sprites/Default");
            var m = new Material(s) { name = name, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, c);
            if (m.HasProperty(ColorId)) m.SetColor(ColorId, c);
            return m;
        }

        private void Build()
        {
            if (_canister != null) return;
            _mpb = new MaterialPropertyBlock();

            // --- the canister: gunmetal barrel, three brass bands, two seam strips (barrel axis = local Y) ---
            var root = new GameObject("ZeroPointCanister");
            _canister = root.transform;
            MaxRig rig = GetComponentInChildren<MaxRig>();
            _canister.SetParent(transform, false);
            float len = ZeroPointLook.BarrelLength, dia = ZeroPointLook.BarrelDiameter;

            Material gunmetal = Unlit(new Color(0.26f, 0.28f, 0.31f), "ZPGunmetal");
            Material brass = Unlit(new Color(0.78f, 0.58f, 0.22f), "ZPBrass");
            _seamMat = Unlit(ZeroPointLook.Orange * ZeroPointLook.SeamRecharging, "ZPSeam");

            Part(PrimitiveType.Cylinder, "Barrel", Vector3.zero, new Vector3(dia, len * 0.5f, dia), gunmetal);
            for (int i = 0; i < 3; i++)
            {
                float y = (i - 1) * len * 0.34f;
                Part(PrimitiveType.Cylinder, "Band" + i, new Vector3(0f, y, 0f), new Vector3(dia * 1.08f, 0.035f, dia * 1.08f), brass);
            }
            var seams = new List<Renderer>();
            for (int i = 0; i < 2; i++)
            {
                float x = i == 0 ? 1f : -1f;
                seams.Add(Part(PrimitiveType.Cube, "Seam" + i, new Vector3(x * dia * 0.5f, 0f, 0f), new Vector3(0.02f, len * 0.96f, 0.045f), _seamMat));
            }
            // MV-1612: the Meshy canister model replaces the code-built barrel, bands and strips (they stay,
            // undrawn: the seam ramp drives a glowing cap on the model's top instead - the model has no
            // emissive region of its own).
            seams.Add(Part(PrimitiveType.Cylinder, "SeamCap", new Vector3(0f, len * 0.5f + 0.006f, 0f), new Vector3(dia * 0.9f, 0.006f, dia * 0.9f), _seamMat));
            foreach (var old in _canister.GetComponentsInChildren<Renderer>(true))
                if (old.name != "SeamCap") old.enabled = false;
            _model = WeaponModelCatalog.Mount(WeaponModelCatalog.ZeroPoint, _canister, new Vector3(0f, len * 0.5f, 0f));
            _seamRenderers = seams.ToArray();
            _ = rig;

            // --- draw arcs ---
            Material add = VfxMaterials.Additive(VfxMaterials.Glow());
            _arcs = new LineRenderer[ZeroPointLook.ArcCount];
            _arcStart = new float[ZeroPointLook.ArcCount];
            _arcLit = new bool[ZeroPointLook.ArcCount];
            for (int i = 0; i < _arcs.Length; i++)
            {
                _arcs[i] = MakeLine("ZPArc" + i, add, ZeroPointLook.Orange * 2f, 0.07f, 8, loop: false, world: true);
                _arcs[i].enabled = false;
                _arcStart[i] = i * (ZeroPointLook.DrawSeconds - ZeroPointLook.ArcLife) / (_arcs.Length - 1);
            }

            // --- floor rings (flat, additive, world space) ---
            _shimmer = MakeLine("ZPShimmer", add, ZeroPointLook.Orange * 0.35f, 0.12f, RingSegments, loop: true, world: true, flat: true);
            _band = MakeLine("ZPBand", add, ZeroPointLook.Orange, ZeroPointLook.BandWidth, RingSegments, loop: true, world: true, flat: true);
            _bandMid = MakeLine("ZPBandMid", add, ZeroPointLook.OrangeLight * 0.35f, ZeroPointLook.BandWidth * 0.4f, RingSegments, loop: true, world: true, flat: true);
            _edge = MakeLine("ZPEdge", add, ZeroPointLook.WhiteHot, ZeroPointLook.EdgeWidth, RingSegments, loop: true, world: true, flat: true);
            _shimmer.enabled = _band.enabled = _bandMid.enabled = _edge.enabled = false;

            _cracks = new LineRenderer[ZeroPointLook.CrackCount];
            _crackPts = new Vector3[ZeroPointLook.CrackCount][];
            for (int i = 0; i < _cracks.Length; i++)
            {
                _cracks[i] = MakeLine("ZPCrack" + i, add, ZeroPointLook.OrangeLight, 0.1f, 2, loop: false, world: true);
                _cracks[i].enabled = false;
            }

            // --- slam flash: a flat glow disc on the floor ---
            var flash = GameObject.CreatePrimitive(PrimitiveType.Quad);
            flash.name = "ZPFlash";
            Discard(flash.GetComponent<Collider>());
            _flash = flash.transform;
            _flash.SetParent(transform, false);
            _flashRenderer = flash.GetComponent<Renderer>();
            _flashRenderer.sharedMaterial = add;
            _flashRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _flashRenderer.receiveShadows = false;
            _flashRenderer.enabled = false;

            _embers = new VfxBurst("ZPEmbers", add, 200, 0f, perFrameCap: 8);
            _lastPos = transform.position;
        }

        private static void Discard(Object o)
        {
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        private Renderer Part(PrimitiveType type, string name, Vector3 localPos, Vector3 scale, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) Discard(col);
            go.transform.SetParent(_canister, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        private LineRenderer MakeLine(string name, Material m, Color c, float width, int points, bool loop, bool world, bool flat = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.loop = loop;
            lr.useWorldSpace = world;
            lr.positionCount = points;
            lr.widthMultiplier = width;
            if (flat) { lr.alignment = LineAlignment.TransformZ; lr.transform.rotation = Quaternion.Euler(90f, 0f, 0f); }
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = m;
            lr.startColor = c;
            lr.endColor = c;
            return lr;
        }

        private void OnDestroy()
        {
            if (_seamMat != null) Discard(_seamMat);
            if (_embers != null && _embers.GameObject != null) Discard(_embers.GameObject);
        }

        /// <summary>One frame of the look. Called from <see cref="PlayerAbilities.Tick"/>.</summary>
        public void Drive(float dt)
        {
            if (_canister == null || _abilities == null) return;
            _clock += dt;
            _embers.EndFrame();

            bool running = _abilities.ZeroPointRunning;
            ZeroPointStep step = running ? _abilities.ZeroPointStepNow : ZeroPointStep.Done;
            float p = running ? _abilities.ZeroPointStepProgress : 0f;
            _canister.gameObject.SetActive(_abilities.ZeroPointOwned);

            // --- seams: unlit emissive orange, intensity from the state ---
            float k = ZeroPointLook.SeamIntensity(running, step, p, _abilities.ZeroPointRecharge01, _clock);
            Color seam = ZeroPointLook.Orange * k;
            seam.a = 1f;
            if (_seamMat.HasProperty(BaseColorId)) _seamMat.SetColor(BaseColorId, seam);
            if (_seamMat.HasProperty(ColorId)) _seamMat.SetColor(ColorId, seam);

            // --- canister: in the right hand while running (MaxRig places it), at his side otherwise ---
            MaxRig rigRef = MaxRig.Instance;
            MaxSockets sockets = MaxSockets.Active;
            if (running && rigRef != null && rigRef.RightHand != null)
            {
                rigRef.SetZeroPointCanister(_canister);
                // MV-1612: RAISE start -> PrimarySocket (MaxRig lands it in the hand each frame)
                if (sockets != null && sockets.PrimarySocket != null && _canister.parent != sockets.PrimarySocket)
                    _canister.SetParent(sockets.PrimarySocket, true);
            }
            else
            {
                if (rigRef != null) rigRef.SetZeroPointCanister(null);
                if (sockets != null && sockets.HipSocket != null)
                {
                    // MV-1612: SETTLE end -> back on the HipSocket at Max's left hip
                    if (_canister.parent != sockets.HipSocket)
                    {
                        _canister.SetParent(sockets.HipSocket, false);
                    }
                    _canister.localPosition = Vector3.zero;
                    _canister.localRotation = Quaternion.Euler(0f, 0f, -8f);
                }
                else
                {
                    if (_canister.parent != transform) _canister.SetParent(transform, false);
                    ZeroPointLook.CanisterRestPose(out Vector3 pos, out Quaternion rot);
                    _canister.localPosition = pos;
                    _canister.localRotation = rot;
                }
            }

            // --- step entry events (cues, slam feel) ---
            if (step != _lastStep)
            {
                OnEnterStep(step);
                _lastStep = step;
            }

            Vector3 canisterTop = _canister.position + _canister.up * (ZeroPointLook.BarrelLength * 0.5f);
            if (step == ZeroPointStep.Draw) TickDraw(p, canisterTop);
            else HideDraw();

            TickSlamFlash(dt);
            TickWave(step, p);
            TickCracks(step, running);
        }

        private void OnEnterStep(ZeroPointStep step)
        {
            switch (step)
            {
                case ZeroPointStep.Draw:
                    HudSignals.EmitZeroPointDraw(transform.position);
                    break;
                case ZeroPointStep.Slam:
                    _origin = transform.position;
                    _ringR = ZeroPointTuning.Radius();
                    _flashAge = 0f;
                    BuildCracks(_origin, _ringR);
                    _crackFadeFrom = -1f;
                    HudSignals.EmitZeroPointSlam(_origin);
                    var stop = FindFirstObjectByType<HitStop>();
                    if (stop != null) stop.Request(ZeroPointLook.HitStopSeconds, 0.05f);
                    var cam = Camera.main;
                    var shake = cam != null ? cam.GetComponent<ScreenShake>() : null;
                    if (shake != null) { shake.Kick(Vector3.down, ZeroPointLook.KickMetres); shake.AddTrauma(0.35f); }
                    break;
                case ZeroPointStep.Wave:
                    HudSignals.EmitZeroPointWave(_origin);
                    break;
                case ZeroPointStep.Settle:
                    _crackFadeFrom = _clock;   // the cracks fade over 1.5 s from the wave's end
                    break;
            }
        }

        // --- DRAW: arcs, embers, shimmer ---
        private void TickDraw(float p, Vector3 top)
        {
            float t = p * ZeroPointLook.DrawSeconds;
            Vector3 c = transform.position;
            for (int i = 0; i < _arcs.Length; i++)
            {
                bool lit = t >= _arcStart[i] && t < _arcStart[i] + ZeroPointLook.ArcLife;
                _arcs[i].enabled = lit;
                if (!lit) { _arcLit[i] = false; continue; }
                if (!_arcLit[i] || Time.frameCount % 2 == 0) { Jag(_arcs[i], RingPoint(c, i), top); _arcLit[i] = true; }
            }

            // embers spiral inward from the 5 m ring
            for (int n = 0; n < 2; n++)
            {
                float ang = Random.value * Mathf.PI * 2f;
                float r = Random.Range(1.5f, ZeroPointLook.ArcRingRadius);
                Vector3 from = c + new Vector3(Mathf.Cos(ang) * r, 0.2f + Random.value * 1.2f, Mathf.Sin(ang) * r);
                Vector3 inward = (top - from);
                Vector3 tangent = Vector3.Cross(Vector3.up, inward).normalized * 0.6f;
                Vector3 dir = (inward.normalized + tangent).normalized;
                _embers.Emit(from, 1, dir, 12f, r / 0.5f, r / 0.4f, 0.06f, 0.1f, 0.4f, 0.5f, ZeroPointLook.Orange * 1.5f, ZeroPointLook.OrangeLight);
            }

            float sr = ZeroPointLook.ShimmerRadius(p);
            SetRing(_shimmer, c + Vector3.up * 0.06f, sr, ZeroPointLook.Orange * 0.35f);
            _shimmer.enabled = true;
        }

        private void HideDraw()
        {
            for (int i = 0; i < _arcs.Length; i++) { _arcs[i].enabled = false; _arcLit[i] = false; }
            if (_shimmer != null) _shimmer.enabled = false;
        }

        private Vector3 RingPoint(Vector3 c, int i)
        {
            float ang = (i + Random.value * 0.8f) / _arcs.Length * Mathf.PI * 2f;
            return c + new Vector3(Mathf.Cos(ang) * ZeroPointLook.ArcRingRadius, 0.1f, Mathf.Sin(ang) * ZeroPointLook.ArcRingRadius);
        }

        private static void Jag(LineRenderer lr, Vector3 a, Vector3 b)
        {
            int n = lr.positionCount;
            Vector3 d = b - a;
            Vector3 side = Vector3.Cross(d, Vector3.up).normalized;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1);
                Vector3 p = a + d * t;
                if (i != 0 && i != n - 1)
                    p += side * Random.Range(-0.35f, 0.35f) * (1f - t * 0.5f) + Vector3.up * Random.Range(-0.2f, 0.3f);
                lr.SetPosition(i, p);
            }
        }

        // --- SLAM: white-to-orange flash, 1.6 m, fading over 0.25 s ---
        private void TickSlamFlash(float dt)
        {
            _flashAge += dt;
            bool on = _flashAge < ZeroPointLook.FlashSeconds;
            _flashRenderer.enabled = on;
            if (!on) return;
            float f = _flashAge / ZeroPointLook.FlashSeconds;
            Color c = Color.Lerp(Color.white, ZeroPointLook.Orange, f) * (1f - f);
            c.a = 1f;
            _mpb.SetColor(BaseColorId, c);
            _mpb.SetColor(ColorId, c);
            _flashRenderer.SetPropertyBlock(_mpb);
            _flash.position = _origin + Vector3.up * 0.1f;
            _flash.rotation = Quaternion.Euler(90f, 0f, 0f);
            float d = ZeroPointLook.FlashRadius * 2f;
            _flash.localScale = new Vector3(d, d, 1f);
        }

        // --- WAVE: the molten band tracking Z1's front ---
        private void TickWave(ZeroPointStep step, float p)
        {
            bool on = step == ZeroPointStep.Wave;
            _band.enabled = _bandMid.enabled = _edge.enabled = on;
            if (!on) return;
            float front = ZeroPointLook.RingRadius(step, p, _ringR);
            Vector3 c = _origin + Vector3.up * 0.08f;
            float w = Mathf.Min(ZeroPointLook.BandWidth, front);
            SetRing(_band, c, front - w * 0.5f, ZeroPointLook.Orange, w);
            SetRing(_bandMid, c + Vector3.up * 0.005f, front - w * 0.55f, ZeroPointLook.OrangeLight * 0.35f, w * 0.4f);
            float ew = Mathf.Min(ZeroPointLook.EdgeWidth, front);
            SetRing(_edge, c + Vector3.up * 0.01f, front - ew * 0.5f, ZeroPointLook.WhiteHot, ew);
            // the front as DRAWN: the edge line's own centre radius + half its width
            Vector3 q = _edge.GetPosition(0) - c;
            q.y = 0f;
            _frontRadius = q.magnitude + _edge.widthMultiplier * 0.5f;
        }

        private static void SetRing(LineRenderer lr, Vector3 centre, float radius, Color c, float width = -1f)
        {
            radius = Mathf.Max(0.01f, radius);
            if (width > 0f) lr.widthMultiplier = width;
            lr.startColor = c; lr.endColor = c;
            for (int i = 0; i < lr.positionCount; i++)
            {
                float a = i / (float)lr.positionCount * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(centre.x + Mathf.Cos(a) * radius, centre.y, centre.z + Mathf.Sin(a) * radius));
            }
        }

        // --- cracks: 10 jagged lines slam point -> front, fading over 1.5 s after the wave ---
        private void BuildCracks(Vector3 o, float radius)
        {
            for (int i = 0; i < _cracks.Length; i++)
            {
                float ang = (i + Random.Range(-0.3f, 0.3f)) / _cracks.Length * Mathf.PI * 2f;
                Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 side = new Vector3(-dir.z, 0f, dir.x);
                int n = Mathf.Max(6, Mathf.CeilToInt(radius * 2f));
                var pts = new Vector3[n + 1];
                for (int j = 0; j <= n; j++)
                {
                    float t = j / (float)n;
                    pts[j] = o + dir * (radius * t) + side * (j == 0 ? 0f : Random.Range(-0.3f, 0.3f)) + Vector3.up * 0.05f;
                }
                _crackPts[i] = pts;
            }
        }

        private void TickCracks(ZeroPointStep step, bool running)
        {
            bool waving = step == ZeroPointStep.Wave;
            float fade = 1f;
            if (_crackFadeFrom >= 0f) fade = 1f - Mathf.Clamp01((_clock - _crackFadeFrom) / ZeroPointLook.CrackFadeSeconds);
            bool show = (waving || _crackFadeFrom >= 0f) && fade > 0f && _crackPts[0] != null;
            float front = waving ? ZeroPointLook.RingRadius(step, _abilities.ZeroPointStepProgress, _ringR) : _ringR;
            for (int i = 0; i < _cracks.Length; i++)
            {
                _cracks[i].enabled = show;
                if (!show) continue;
                var pts = _crackPts[i];
                int count = 0;
                for (int j = 0; j < pts.Length; j++)
                {
                    float dist = Vector3.Distance(new Vector3(pts[j].x, _origin.y, pts[j].z), _origin);
                    if (dist <= front || j == 0) count++; else break;
                }
                count = Mathf.Max(2, count);
                _cracks[i].positionCount = count;
                for (int j = 0; j < count; j++) _cracks[i].SetPosition(j, pts[Mathf.Min(j, pts.Length - 1)]);
                Color c = ZeroPointLook.OrangeLight * fade;
                _cracks[i].startColor = c; _cracks[i].endColor = c;
            }
            if (_crackFadeFrom >= 0f && fade <= 0f) _crackFadeFrom = -2f;   // spent
            if (!running && _crackFadeFrom == -2f) _crackFadeFrom = -1f;
        }
    }

    /// <summary>MV-1605: the orange "fried" look's one-shot bursts - sparks and grey smoke puffs on a robot that
    /// ZERO POINT stunned (the EMP look's blue sparks, recoloured; smoke is new).</summary>
    public static class ZeroPointFry
    {
        private static VfxBurst s_sparks, s_smoke;
        private static int s_frame = -1;

        public static readonly Color SparkColor = ZeroPointLook.Orange;

        private static void Frame()
        {
            if (s_frame == Time.frameCount) return;
            s_frame = Time.frameCount;
            s_sparks?.EndFrame();
            s_smoke?.EndFrame();
        }

        public static void Spark(Vector3 pos)
        {
            Frame();
            if (s_sparks == null || s_sparks.GameObject == null)
                s_sparks = new VfxBurst("ZeroPointSparks", VfxMaterials.Additive(VfxMaterials.Glow()), 120, 0f, perFrameCap: 12, stretched: true);
            s_sparks.Emit(pos, 4, Vector3.up, 180f, 2f, 4f, 0.12f, 0.12f, 0.2f, 0.2f, ZeroPointLook.Orange, ZeroPointLook.WhiteHot);
        }

        public static void Smoke(Vector3 pos)
        {
            Frame();
            if (s_smoke == null || s_smoke.GameObject == null)
                s_smoke = new VfxBurst("ZeroPointSmoke", VfxMaterials.AlphaBlend(VfxMaterials.Glow()), 60, -0.15f, perFrameCap: 6, expanding: true);
            var grey = new Color(0.45f, 0.45f, 0.47f, 0.55f);
            s_smoke.Emit(pos, 1, Vector3.up, 12f, 0.7f, 1.1f, 0.35f, 0.5f, 0.9f, 1.3f, grey, new Color(0.3f, 0.3f, 0.32f, 0.5f));
        }
    }
}
