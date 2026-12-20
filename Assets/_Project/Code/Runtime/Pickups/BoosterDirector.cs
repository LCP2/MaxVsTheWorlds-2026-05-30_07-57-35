using UnityEngine;
using MaxWorlds.Player;
using MaxWorlds.UI;
using MaxWorlds.VFX;

namespace MaxWorlds.Pickups
{
    /// <summary>
    /// MV-1510: runs the active booster each frame - ticks <see cref="BoosterState"/>, clears it on death,
    /// drives the HUD's booster icon + health-bar plating (MV-1509's API), and dresses Max in OVERSHIELD gold
    /// (metallic tint, a specular sheen sweeping once a second, gold sparks off every blocked hit).
    /// Self-installing like every director here. A fresh scene load (world change / run end) installs a fresh
    /// director and clears the state and the drop cycle.
    /// </summary>
    [DisallowMultipleComponent]
    [MaxWorlds.Core.PerfSection("pickups")]
    public sealed class BoosterDirector : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        private const float GoldBlend = 0.6f;
        private const float SheenHz = 1f;
        private const float FlickerHz = 8f;

        private static VfxBurst s_sparks;
        private static VfxBurst s_flash;

        private HudController _hud;
        private PlayerHealth _health;
        private bool _hudShown;
        private bool _tinted;
        private MaterialPropertyBlock _mpb;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            BoosterState.ClearActive();   // MV-1526: held boosters persist across areas and worlds
            BoosterState.ResetCycle();
            EmpPulse.ResetSilence();   // MV-1664
            if (FindFirstObjectByType<BoosterDirector>() == null)
                new GameObject("BoosterDirector").AddComponent<BoosterDirector>();
        }

        private static void EnsureBursts()
        {
            if (s_sparks != null) return;
            Material additive = VfxMaterials.Additive(VfxMaterials.Glow());
            s_sparks = new VfxBurst("BoosterSparks", additive, 120, 0f, perFrameCap: 12, stretched: true);
            s_flash = new VfxBurst("BoosterFlash", additive, 30, 0f, perFrameCap: 6);
        }

        /// <summary>The 0.3 s flash and ring in the booster's colour at a collect point.</summary>
        public static void PlayCollectFx(Vector3 pos, BoosterKind kind)
        {
            EnsureBursts();
            Color c = BoosterState.ColorOf(kind);
            s_flash.Emit(pos, 1, Vector3.up, 0f, 0f, 0f, 2.4f, 2.4f, 0.3f, 0.3f, c, c);
            s_sparks.Emit(pos, 12, Vector3.up, 90f, 4f, 5f, 0.25f, 0.25f, 0.3f, 0.3f, c, Color.white);
        }

        private void OnEnable()
        {
            BoosterState.OvershieldBlocked += OnBlocked;
            BoosterState.Activated += OnCollected;
            BoosterState.HeldChanged += PersistHeld;
        }

        /// <summary>MV-1581: held counts live with the save slot - write them on every change while a slot is active.</summary>
        private static void PersistHeld()
        {
            if (MaxWorlds.Save.SaveSystem.ActiveSlot >= 0) MaxWorlds.Save.SaveSystem.SaveHeldBoosters(MaxWorlds.Save.SaveSystem.ActiveSlot);
        }

        /// <summary>MV-1511/MV-1526: USING EMP PULSE fires the shock ring from Max (not picking it up).</summary>
        private void OnCollected(BoosterKind kind)
        {
            if (kind != BoosterKind.EmpPulse) return;
            if (_health == null)
            {
                var g = GameObject.FindGameObjectWithTag("Player");
                if (g != null) _health = g.GetComponent<PlayerHealth>();
            }
            Vector3 origin = _health != null ? _health.transform.position : Vector3.zero;
            EmpPulse.Trigger(origin);
        }

        private void OnDisable()
        {
            BoosterState.OvershieldBlocked -= OnBlocked;
            BoosterState.Activated -= OnCollected;
            BoosterState.HeldChanged -= PersistHeld;
            BoosterState.ClearActive();
        }

        private static void OnBlocked(Vector3 point)
        {
            EnsureBursts();
            Color gold = BoosterState.ColorOf(BoosterKind.Overshield);
            int count = Random.Range(6, 9);   // 6-8 streaks, 0.25 s
            s_sparks.Emit(point, count, Vector3.up, 180f, 4f, 7f, 0.22f, 0.22f, 0.25f, 0.25f, gold, Color.white);
            s_flash.Emit(point, 1, Vector3.up, 0f, 0f, 0f, 0.9f, 0.9f, 0.25f, 0.25f, gold, gold);
        }

        private void Update()
        {
            if (_health == null)
            {
                var g = GameObject.FindGameObjectWithTag("Player");
                if (g != null) _health = g.GetComponent<PlayerHealth>();
            }
            if (_health != null && !_health.IsAlive) BoosterState.ClearActive();   // MV-1581: death ends the active booster only; held counts are kept

            BoosterState.Tick(Time.deltaTime);
            EmpPulse.Tick(Time.deltaTime);   // MV-1664
            DriveHud();
            DriveOverdriveEmbers();
            DriveBottomlessRing();
        }

        private Transform _ring;
        private Material _ringMat;

        /// <summary>MV-1513: BOTTOMLESS cyan ring rotating slowly at Max's feet (flickers in the last 5 s).</summary>
        private void DriveBottomlessRing()
        {
            bool want = BoosterState.IsActive(BoosterKind.Bottomless) && _health != null && !FlashDim(4f);
            if (!want)
            {
                if (_ring != null) _ring.gameObject.SetActive(false);
                return;
            }
            if (_ring == null)
            {
                var go = new GameObject("BottomlessRing");
                go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.loop = true;
                lr.widthMultiplier = 0.09f;
                lr.positionCount = 48;
                for (int i = 0; i < 48; i++)
                {
                    float a = i / 48f * Mathf.PI * 2f;
                    // a dashed look: radius wobble would be overkill - a plain ring plus a bright tick marks rotation
                    lr.SetPosition(i, new Vector3(Mathf.Cos(a) * 0.9f, 0f, Mathf.Sin(a) * 0.9f));
                }
                _ringMat = VfxMaterials.Additive(VfxMaterials.Glow());
                lr.sharedMaterial = _ringMat;
                Color c = BoosterState.ColorOf(BoosterKind.Bottomless);
                lr.startColor = lr.endColor = c;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                var tick = new GameObject("Tick").AddComponent<LineRenderer>();
                tick.transform.SetParent(go.transform, false);
                tick.useWorldSpace = false;
                tick.widthMultiplier = 0.2f;
                tick.positionCount = 2;
                tick.SetPosition(0, new Vector3(0.78f, 0f, 0f));
                tick.SetPosition(1, new Vector3(1.05f, 0f, 0f));
                tick.sharedMaterial = _ringMat;
                tick.startColor = tick.endColor = Color.white;
                tick.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _ring = go.transform;
            }
            _ring.gameObject.SetActive(true);
            _ring.position = _health.transform.position + Vector3.up * 0.06f;
            _ring.rotation = Quaternion.Euler(0f, Time.unscaledTime * 60f, 0f);
        }

        private void LateUpdate() => DriveBody();

        private float _emberCarry;

        /// <summary>MV-1512: OVERDRIVE heat aura - small embers rising off Max's weapon arm side (flickers out in the last 5 s).</summary>
        private void DriveOverdriveEmbers()
        {
            if (!BoosterState.IsActive(BoosterKind.Overdrive) || _health == null || FlashDim(4f)) { _emberCarry = 0f; return; }
            EnsureBursts();
            _emberCarry += Time.deltaTime * 30f;
            int n = Mathf.FloorToInt(_emberCarry);
            if (n <= 0) return;
            _emberCarry -= n;
            Transform t = _health.transform;
            Vector3 p = t.position + t.right * 0.45f + Vector3.up * 1.0f;
            Color c = BoosterState.ColorOf(BoosterKind.Overdrive);
            s_sparks.Emit(p, n, Vector3.up, 25f, 0.8f, 1.6f, 0.08f, 0.08f, 0.5f, 0.7f, c, Color.white);
        }

        /// <summary>true when the 4 Hz warning flash is in its dim half (last 5 s only).</summary>
        private static bool FlashDim(float rateHz) =>
            BoosterState.Remaining <= BoosterState.WarningSeconds
            && Mathf.FloorToInt(Time.unscaledTime * rateHz * 2f) % 2 == 1;

        private void DriveHud()
        {
            if (_hud == null) _hud = FindFirstObjectByType<HudController>();
            if (_hud == null) return;

            _hud.SetWeaponBottomless(BoosterState.IsActive(BoosterKind.Bottomless), FlashDim(4f));
            if (!BoosterState.Active.HasValue)
            {
                if (_hudShown)
                {
                    _hud.SetHealthPlating(0f, Color.white);
                    _hudShown = false;
                }
                return;
            }

            _hudShown = true;
            BoosterKind kind = BoosterState.Active.Value;
            Color c = BoosterState.ColorOf(kind);

            if (kind == BoosterKind.Overshield)
            {
                float health = _health != null ? Mathf.Clamp01(_health.Normalized) : 1f;
                Color plate = FlashDim(FlickerHz * 0.5f) ? new Color(c.r, c.g, c.b, 0.4f) : c;
                _hud.SetHealthPlating(health * BoosterState.Fraction, plate);
            }
            else _hud.SetHealthPlating(0f, c);
        }

        private void DriveBody()
        {
            bool want = BoosterState.IsActive(BoosterKind.Overshield);
            if (!want && !_tinted) return;
            var rig = MaxRig.Instance;
            Renderer[] rs = rig != null ? rig.BodyRenderers : null;
            if (rs == null) return;
            _mpb ??= new MaterialPropertyBlock();
            Color gold = BoosterState.ColorOf(BoosterKind.Overshield);

            float flicker = FlashDim(FlickerHz * 0.5f) ? 0.35f : 1f;
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                if (r == null) continue;
                Material m = r.sharedMaterial;
                if (m == null) continue;
                r.GetPropertyBlock(_mpb);

                if (want)
                {
                    // sheen: a bright band sweeping across Max once a second (phase from the renderer's x).
                    float phase = Mathf.Repeat(Time.unscaledTime * SheenHz - r.bounds.center.x * 0.6f, 1f);
                    float sheen = Mathf.Clamp01(1f - Mathf.Abs(phase - 0.5f) * 6f);
                    Color emit = gold * ((0.25f + 1.1f * sheen) * flicker);
                    if (m.HasProperty(BaseColorId)) _mpb.SetColor(BaseColorId, Color.Lerp(m.GetColor(BaseColorId), gold, GoldBlend * flicker));
                    if (m.HasProperty(ColorId)) _mpb.SetColor(ColorId, Color.Lerp(m.GetColor(ColorId), gold, GoldBlend * flicker));
                    if (m.HasProperty(MetallicId)) _mpb.SetFloat(MetallicId, 1f);
                    if (m.HasProperty(SmoothnessId)) _mpb.SetFloat(SmoothnessId, 0.9f);
                    _mpb.SetColor(EmissionId, emit);
                }
                else
                {
                    // restore the material's own values (Max's world-compensation emission lives on the material).
                    if (m.HasProperty(BaseColorId)) _mpb.SetColor(BaseColorId, m.GetColor(BaseColorId));
                    if (m.HasProperty(ColorId)) _mpb.SetColor(ColorId, m.GetColor(ColorId));
                    if (m.HasProperty(MetallicId)) _mpb.SetFloat(MetallicId, m.GetFloat(MetallicId));
                    if (m.HasProperty(SmoothnessId)) _mpb.SetFloat(SmoothnessId, m.GetFloat(SmoothnessId));
                    _mpb.SetColor(EmissionId, m.HasProperty(EmissionId) ? m.GetColor(EmissionId) : Color.black);
                }
                r.SetPropertyBlock(_mpb);
            }
            _tinted = want;
        }
    }
}
