using UnityEngine;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// MV-1611: Max's toon material (<c>MaxWorlds/MaxToon</c>: 2-band cel, camera-side rim, inverted-hull
    /// outline, hair sway in the vertex shader) plus the pure sway maths. <see cref="HairWeight"/> and
    /// <see cref="HairOffset"/> mirror the shader's functions of the same names, so EditMode can assert the
    /// resolved offset without a rasteriser. Max's skinned renderer is one mesh with this one material:
    /// two passes (outline + lit) = two draw calls, within the iOS budget of 2.
    /// </summary>
    public static class MaxToon
    {
        public const string ShaderName = "MaxWorlds/MaxToon";
        public const string OutlinePass = "Outline";

        public const float OutlineMetres = 0.012f;
        public const float IdleAmplitude = 0.03f;
        public const float IdleHz = 0.6f;
        public const float MoveAmplitude = 0.06f;

        private static readonly int HairId = Shader.PropertyToID("_MaxHair");
        private static readonly int WindId = Shader.PropertyToID("_MaxWind");
        private static readonly int MoveId = Shader.PropertyToID("_MaxMove");

        /// <summary>Sway weight of a vertex: 0 at or below the eyebrow line, 1 at the hair tips, and only for
        /// near-black albedo (<paramref name="luma"/>), so skin, face and cloth never move.</summary>
        public static float HairWeight(float worldY, float eyebrowY, float tipY, float luma)
        {
            float h = Mathf.Clamp01((worldY - eyebrowY) / Mathf.Max(tipY - eyebrowY, 1e-4f));
            float mask = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.10f, 0.22f, luma));
            return h * mask;
        }

        /// <summary>World offset of a hair vertex: wind direction x the idle sway (0.03 m at 0.6 Hz), plus the
        /// trailing term (0.06 m x speed01 along <paramref name="trailDir"/>, which is opposite the move).</summary>
        public static Vector3 HairOffset(float weight, float time, Vector3 windDir, Vector3 trailDir, float speed01)
        {
            float idle = IdleAmplitude * Mathf.Sin(time * Mathf.PI * 2f * IdleHz - weight * 1.5f);
            return weight * (windDir * idle + trailDir * (MoveAmplitude * speed01));
        }

        public static Material CreateMaterial(Texture2D baseMap, Texture2D normal)
        {
            var shader = Shader.Find(ShaderName);
            if (shader == null) return null;
            var m = new Material(shader) { name = "Max_Toon" };
            if (baseMap != null) m.SetTexture("_BaseMap", baseMap);
            if (normal != null) m.SetTexture("_BumpMap", normal);
            return m;
        }

        /// <summary>Publishes the hair band and the wind / move state to the shader (Max is the only user).</summary>
        public static void SetGlobals(float eyebrowY, float tipY, Vector3 windDir, Vector3 trailDir, float speed01)
        {
            Shader.SetGlobalVector(HairId, new Vector4(eyebrowY, tipY, 0f, 0f));
            Shader.SetGlobalVector(WindId, new Vector4(windDir.x, windDir.y, windDir.z, 0f));
            Shader.SetGlobalVector(MoveId, new Vector4(trailDir.x, trailDir.y, trailDir.z, speed01));
        }
    }
}
