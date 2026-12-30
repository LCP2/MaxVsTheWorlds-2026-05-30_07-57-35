using UnityEngine;

// Detonator pylon visual (design sheet v1, signed off by Lee 2026-12-26).
// Drive it with SetHealth01(0..1). Damaged < 0.66, critical < 0.33, dead at 0.
// Purely visual: the game's Pylon health/cable logic calls into this.
public class PylonVisual : MonoBehaviour
{
    public Renderer lens;
    public Color lensLive = new Color(1f, 0.71f, 0.22f);
    public Color lensCritical = new Color(0.89f, 0.27f, 0.18f);
    public float lensIntensity = 2.2f;
    public GameObject[] guns;            // A, B, C mounts (null = empty slot)
    public Transform[] turrets;          // rotating part of each gun
    public GameObject intactPanel, blownPanel;
    public Transform body;               // scaled to a husk on death
    public GameObject deck;
    public Renderer[] scorch;            // darkened on death
    public Transform cableStart, cableEnd;
    public Transform[] sparks;
    public float sparkSpeed = 1f;        // m/s, matches the City cable
    public Vector3? aimAt;               // world point the guns track; null = slow sweep

    public float Health { get; private set; } = 1f;
    public bool Dead => Health <= 0f;
    public float DeathTime { get; private set; } = -1f;
    public const float HuskHeight = 0.35f;
    // MV-1699: the wreck is a flat plate Max walks over - nothing visible after death rises above this (m) off the floor.
    public const float WreckPlateHeight = 0.05f;
    Vector3 _rootBaseScale = Vector3.one;
    bool _rootBaseCaptured;
    MaterialPropertyBlock _mpb;
    float _sweep;

    void Awake() { _mpb = new MaterialPropertyBlock(); SetHealth01(1f); }

    public void SetHealth01(float h)
    {
        bool wasDead = Dead;
        Health = Mathf.Clamp01(h);
        bool damaged = Health < 0.66f, dead = Dead;
        if (intactPanel) intactPanel.SetActive(!damaged);
        if (blownPanel) blownPanel.SetActive(damaged);
        if (guns != null)
            for (int i = 0; i < guns.Length; i++)
                if (guns[i]) guns[i].SetActive(!dead && !(damaged && i == LastGunIndex()));
        if (deck) deck.SetActive(!dead);
        if (lens) lens.gameObject.SetActive(!dead);
        if (body) body.localScale = new Vector3(1f, dead ? HuskHeight : 1f, 1f);
        FlattenWreck(dead);
        if (dead && !wasDead)
        {
            DeathTime = Time.time;
            if (scorch != null) foreach (var r in scorch) if (r) { r.GetPropertyBlock(_mpb); _mpb.SetColor("_BaseColor", r.sharedMaterial.GetColor("_BaseColor") * 0.35f); r.SetPropertyBlock(_mpb); }
        }
    }

    // MV-1699: squash the whole visual (its pivot is the floor) so every renderer left visible after death tops out at
    // WreckPlateHeight; the husk body scale and scorch look are unchanged. Rebuild restores the captured base scale.
    void FlattenWreck(bool dead)
    {
        if (!_rootBaseCaptured) { _rootBaseScale = transform.localScale; _rootBaseCaptured = true; }
        transform.localScale = _rootBaseScale;
        if (!dead) return;
        float floor = transform.position.y, top = floor;
        foreach (var r in GetComponentsInChildren<Renderer>(false))
        {
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            top = Mathf.Max(top, r.bounds.max.y);
        }
        float h = top - floor;
        if (h <= WreckPlateHeight) return;
        var s = _rootBaseScale;
        transform.localScale = new Vector3(s.x, s.y * WreckPlateHeight / h, s.z);
    }

    int LastGunIndex()
    {
        int last = -1;
        if (guns != null) for (int i = 0; i < guns.Length; i++) if (guns[i]) last = i;
        return last;
    }

    // 0..1 progress of the death spark racing down the cable (1 = reached the device).
    public float DeathSparkProgress(float raceSeconds = 0.5f) =>
        DeathTime < 0 ? 0f : Mathf.Clamp01((Time.time - DeathTime) / raceSeconds);

    void Update()
    {
        // turrets
        _sweep += Time.deltaTime * 40f;
        if (turrets != null && !Dead)
            foreach (var t in turrets)
            {
                if (!t || !t.gameObject.activeInHierarchy) continue;
                Quaternion want = aimAt.HasValue
                    ? Quaternion.LookRotation(Vector3.ProjectOnPlane(aimAt.Value - t.position, Vector3.up).normalized + Vector3.forward * 1e-4f)
                    : Quaternion.Euler(0, _sweep, 0);
                t.rotation = Quaternion.RotateTowards(t.rotation, want, 180f * Time.deltaTime);
            }
        // lens
        if (lens && !Dead)
        {
            bool crit = Health < 0.33f;
            float k = crit ? (Mathf.PerlinNoise(Time.time * 9f, 0.3f) > 0.45f ? 1f : 0.15f) : 1f;
            Color c = (crit ? lensCritical : lensLive) * lensIntensity * k;
            lens.GetPropertyBlock(_mpb); _mpb.SetColor("_EmissionColor", c); _mpb.SetColor("_BaseColor", crit ? lensCritical : lensLive); lens.SetPropertyBlock(_mpb);
        }
        // cable sparks
        if (sparks != null && cableStart && cableEnd)
        {
            float len = Vector3.Distance(cableStart.position, cableEnd.position);
            for (int i = 0; i < sparks.Length; i++)
            {
                var s = sparks[i]; if (!s) continue;
                float u;
                if (Dead) { u = DeathSparkProgress(); s.gameObject.SetActive(i == 0 && u < 1f); s.localScale = Vector3.one * 0.3f; }
                else { u = Mathf.Repeat(Time.time * sparkSpeed / Mathf.Max(len, 0.01f) + (float)i / sparks.Length, 1f); s.gameObject.SetActive(true); }
                s.position = Vector3.Lerp(cableStart.position, cableEnd.position, u);
            }
        }
    }
}
