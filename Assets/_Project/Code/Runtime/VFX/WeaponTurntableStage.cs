using UnityEngine;
using MaxWorlds.Feel;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// MV-1613: the live weapon close-up in THE RIG's detail panel. Mounts one MV-1612 model
    /// (<see cref="WeaponModelCatalog"/>) on a tiny stage far below the world and renders it, with its own
    /// camera and a key / fill / rim light rig, into a <see cref="RenderTexture"/> the screen shows in a
    /// RawImage.
    ///
    ///  * Turntable: 12 deg/s about the vertical axis with a 2 deg pitch bob.
    ///  * Upgrade flourish (<see cref="Flourish"/>): a 0.6 s <see cref="AnimSequence"/> - 1.15x scale punch,
    ///    a bright emissive pulse and a fast 180 deg spin that eases back onto the turntable.
    ///  * Emissive steps with level: <c>BaseEmission + level / maxLevel</c> (0.2 + 0..1).
    ///  * Cost: the camera is rendered by hand at 30 fps and only between <see cref="Show"/> and
    ///    <see cref="Release"/>; the texture is 512 px on iPhone, 768 px elsewhere.
    /// Everything runs on UNSCALED time - THE RIG pauses the game under it.
    /// </summary>
    [DisallowMultipleComponent]
    [MaxWorlds.Core.PerfSection("vfx")]
    public sealed class WeaponTurntableStage : MonoBehaviour
    {
        public const float StageY = -1200f;
        public const float DegreesPerSecond = 12f, BobDegrees = 2f, BobHz = 0.35f;
        public const float FlourishSeconds = 0.6f, PunchScale = 1.15f, FlourishSpinDegrees = 180f;
        public const float BaseEmission = 0.2f;
        public const float RenderHz = 30f;
        public const int PhoneTexSize = 512, DefaultTexSize = 768;

        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        private Camera _cam;
        private RenderTexture _rt;
        private Transform _pivot, _spin, _bob;
        private Transform _model;
        private Light _rim, _key, _fill;
        private Material[] _mats = new Material[0];
        private string _modelName;
        private Color _accent = Color.white;
        private float _level01;
        private float _spinAngle, _clock, _sinceRender;
        private AnimSequence _flourish;
        private bool _active;

        /// <summary>The texture the screen's RawImage shows; null until a model is shown / after release.</summary>
        public RenderTexture Texture => _rt;
        /// <summary>The mounted weapon model (null when nothing is shown).</summary>
        public Transform Model => _model;
        public Camera StageCamera => _cam;
        public bool IsActive => _active;
        /// <summary>How many times the stage camera has been rendered since the model was shown (diagnostics / capture).</summary>
        public int RenderCount { get; private set; }
        public string ModelName => _modelName;
        public bool IsFlourishing => _flourish != null && !_flourish.IsComplete;
        /// <summary>Emission intensity currently applied (base + level step), before any flourish pulse.</summary>
        public float EmissionIntensity => BaseEmission + _level01;

        public static int TextureSizeForDevice()
        {
#if UNITY_IOS && !UNITY_EDITOR
            if (SystemInfo.deviceModel.StartsWith("iPhone")) return PhoneTexSize;
#endif
            return DefaultTexSize;
        }

        public static WeaponTurntableStage Create(Transform parent)
        {
            var go = new GameObject("WeaponTurntableStage");
            go.transform.SetParent(parent, false);
            return go.AddComponent<WeaponTurntableStage>();
        }

        /// <summary>Shows <paramref name="entry"/> lit with an <paramref name="accent"/> rim, emission stepped to
        /// <paramref name="level"/> of <paramref name="maxLevel"/>. Re-showing the same model only updates the
        /// accent and emission. Creates the stage and RenderTexture on first use.</summary>
        public bool Show(in WeaponModelEntry entry, Color accent, int level, int maxLevel)
        {
            _accent = accent;
            _level01 = maxLevel > 0 ? Mathf.Clamp01((float)level / maxLevel) : 0f;
            if (_model != null && _modelName == entry.Name) { _active = true; ApplyLook(0f); return true; }

            EnsureStage();
            DestroyModel();
            _model = WeaponModelCatalog.Mount(entry, _bob, Quaternion.Euler(entry.Euler) * (entry.Muzzle * entry.Scale));
            if (_model == null) { _active = false; return false; }
            _modelName = entry.Name;
            CollectMaterials();
            FrameModel(entry.Length);
            _active = true;
            _flourish = null;
            ApplyLook(0f);
            return true;
        }

        /// <summary>Plays the 0.6 s upgrade flourish.</summary>
        public void Flourish()
        {
            if (_model == null) return;
            _flourish = new AnimSequence(new[]
            {
                new AnimStep(0f, FlourishSeconds, AnimEase.Linear),      // 0: scale punch (sine, peaks mid-way, returns)
                new AnimStep(0f, FlourishSeconds, AnimEase.OutQuad),     // 1: emissive pulse (1 -> 0)
                new AnimStep(0f, FlourishSeconds, AnimEase.InOutQuad),   // 2: fast 180 deg spin, easing back to the turntable
            });
        }

        /// <summary>Destroys the model and every Unity object the stage owns, releasing the RenderTexture.</summary>
        public void Release()
        {
            _active = false;
            _flourish = null;
            DestroyModel();
            if (_cam != null) _cam.targetTexture = null;
            if (_rt != null)
            {
                _rt.Release();
                DestroyObj(_rt);
                _rt = null;
            }
            if (_pivot != null) DestroyObj(_pivot.gameObject);
            _pivot = _spin = _bob = null; _cam = null; _key = _fill = _rim = null;
        }

        private void OnDestroy() => Release();

        private void Update()
        {
            if (!_active || _model == null) return;
            float dt = Time.unscaledDeltaTime;
            Tick(dt);
            _sinceRender += dt;
            if (_sinceRender >= 1f / RenderHz)
            {
                _sinceRender = 0f;
                if (_cam != null && _rt != null && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                { _cam.Render(); RenderCount++; }
            }
        }

        /// <summary>Advances the turntable and flourish by <paramref name="dt"/> seconds (public so a test can
        /// step it without a frame loop).</summary>
        public void Tick(float dt)
        {
            if (_spin == null) return;
            _clock += dt;
            _spinAngle += DegreesPerSecond * dt;
            float pulse = 0f, punch = 0f, extraSpin = 0f;
            if (_flourish != null)
            {
                _flourish.Tick(dt);
                pulse = 1f - _flourish.Progress(1);
                punch = Mathf.Sin(_flourish.Progress(0) * Mathf.PI);   // 0 -> 1 -> 0 over the 0.6 s
                extraSpin = _flourish.Progress(2) * FlourishSpinDegrees;
                if (_flourish.IsComplete)
                {
                    _spinAngle += FlourishSpinDegrees;   // the 180 is absorbed into the turntable angle: no snap back
                    _flourish = null; pulse = 0f; punch = 0f; extraSpin = 0f;
                }
            }
            _spin.localRotation = Quaternion.Euler(0f, _spinAngle + extraSpin, 0f);
            _bob.localRotation = Quaternion.Euler(BobDegrees * Mathf.Sin(_clock * Mathf.PI * 2f * BobHz), 0f, 0f);
            _spin.localScale = Vector3.one * (1f + (PunchScale - 1f) * punch);
            ApplyLook(pulse);
        }

        private void ApplyLook(float pulse)
        {
            Color e = _accent * (BaseEmission + _level01 + 2f * pulse);
            e.a = 1f;
            for (int i = 0; i < _mats.Length; i++)
                if (_mats[i] != null && _mats[i].HasProperty(EmissionId)) _mats[i].SetColor(EmissionId, e);
            if (_rim != null) _rim.color = _accent;
        }

        private void CollectMaterials()
        {
            var list = new System.Collections.Generic.List<Material>();
            foreach (var r in _model.GetComponentsInChildren<Renderer>(true))
            {
                // Instance the shared catalog material so this stage's emission never leaks onto Max's weapon.
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    mats[i] = new Material(mats[i]) { name = mats[i].name + "_Stage", hideFlags = HideFlags.DontSave };
                    list.Add(mats[i]);
                }
                r.sharedMaterials = mats;
            }
            _mats = list.ToArray();
        }

        private void EnsureStage()
        {
            if (_pivot != null && _rt != null) return;
            int size = TextureSizeForDevice();
            _rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32)
            {
                name = "WeaponTurntableRT",
                antiAliasing = 2,
                hideFlags = HideFlags.HideAndDontSave,
            };
            _rt.Create();

            _pivot = new GameObject("TurntablePivot").transform;
            _pivot.SetParent(transform, false);
            _pivot.position = new Vector3(0f, StageY, 0f);
            _spin = new GameObject("Spin").transform; _spin.SetParent(_pivot, false);
            _bob = new GameObject("Bob").transform; _bob.SetParent(_spin, false);

            var camGo = new GameObject("StageCam");
            camGo.transform.SetParent(_pivot, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _cam.fieldOfView = 24f;
            _cam.nearClipPlane = 0.05f;
            _cam.farClipPlane = 12f;
            _cam.targetTexture = _rt;
            _cam.enabled = false;   // rendered by hand at 30 fps

            _key = MakeLight("Key", new Vector3(-1.4f, 1.2f, -1.8f), new Color(1f, 0.96f, 0.9f), 6f);
            _fill = MakeLight("Fill", new Vector3(1.6f, 0.2f, -1.4f), new Color(0.75f, 0.82f, 1f), 2f);
            _rim = MakeLight("Rim", new Vector3(0.9f, 1.0f, 1.8f), _accent, 7f);
        }

        private Light MakeLight(string n, Vector3 local, Color c, float intensity)
        {
            var go = new GameObject(n);
            go.transform.SetParent(_pivot, false);
            go.transform.localPosition = local;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = c; l.intensity = intensity; l.range = 6f; l.shadows = LightShadows.None;
            return l;
        }

        private void FrameModel(float length)
        {
            float dist = Mathf.Max(0.6f, length * 1.9f / Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 0.34f);
            Vector3 from = Quaternion.Euler(14f, -28f, 0f) * new Vector3(0f, 0f, -dist);
            _cam.transform.localPosition = from;
            _cam.transform.localRotation = Quaternion.LookRotation(-from, Vector3.up);
        }

        private void DestroyModel()
        {
            if (_model != null) DestroyObj(_model.gameObject);
            _model = null; _modelName = null;
            foreach (var m in _mats) if (m != null) DestroyObj(m);
            _mats = new Material[0];
        }

        private static void DestroyObj(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }
    }
}
