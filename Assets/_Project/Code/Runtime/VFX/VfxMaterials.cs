using System.Collections.Generic;
using UnityEngine;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// Particle materials + their textures, built in code and cached by key — the
    /// <see cref="MaxWorlds.UI.HudTextures"/> idiom applied to VFX, per the
    /// code-driven / no-committed-art rule.
    ///
    /// This exists because a ParticleSystem created with AddComponent gets
    /// <c>sharedMaterial == null</c> (Unity only assigns the default material when a
    /// component is added through the Inspector). Every effect must therefore assign
    /// its own material or it renders as nothing. The shader is resolved by name at
    /// runtime, so the URP particle shader is kept in Graphics Settings' Always
    /// Included Shaders (see MaxWorlds.Editor.VfxShaderInclude) — otherwise the
    /// player build strips it and Shader.Find returns null.
    /// </summary>
    public static class VfxMaterials
    {
        /// <summary>Shader used for every particle material, resolved once. Falls back down a
        /// chain so a stripped/renamed URP shader degrades to something visible rather than
        /// to the magenta error shader.</summary>
        private static readonly string[] ShaderChain =
        {
            "Universal Render Pipeline/Particles/Unlit",
            "Sprites/Default",
            "Unlit/Transparent",
        };

        private static readonly Dictionary<string, Material> s_materials = new Dictionary<string, Material>();
        private static readonly Dictionary<string, Texture2D> s_textures = new Dictionary<string, Texture2D>();
        private static Shader s_shader;

        /// <summary>The particle shader in use. Null only if every fallback is missing.</summary>
        public static Shader ParticleShader
        {
            get
            {
                if (s_shader != null) return s_shader;
                foreach (var name in ShaderChain)
                {
                    var sh = Shader.Find(name);
                    if (sh != null && sh.isSupported) { s_shader = sh; break; }
                }
                // Logged once: this is the line that tells you, from a player log alone,
                // whether the build kept the particle shader or stripped it.
                Debug.Log($"[VfxMaterials] particle shader: {(s_shader == null ? "NONE (VFX will not render)" : s_shader.name)}");
                return s_shader;
            }
        }

        /// <summary>Additive, soft-edged — glows, foam, the muzzle flash. Reads bright against
        /// the Backyard's golden/grass palette.</summary>
        public static Material Additive(Texture2D tex) => Get("add:" + tex.name, tex, additive: true);

        /// <summary>MV-1698: a clone of <paramref name="source"/> pinned to an explicit render queue, cached per
        /// (source, queue). Ground pads (Repair Bay, Challenge Pad) use queues 2001..2005 - after the opaque
        /// floor (2000) and BEFORE every character (Max sits at <see cref="CharacterQueue"/>) - so a pad layer can
        /// never be composited over a character. Other ground decals keep the shared Transparent-queue material.</summary>
        public static Material WithQueue(Material source, int queue)
        {
            if (source == null) return null;
            string key = "q" + queue + ":" + source.name;
            if (s_materials.TryGetValue(key, out var cached) && cached != null) return cached;
            var m = new Material(source) { name = key, hideFlags = HideFlags.HideAndDontSave, renderQueue = queue };
            s_materials[key] = m;
            return m;
        }

        /// <summary>MV-1698: Max's body material queue (Max_B_Bright.mat) - above every ground-pad layer queue.</summary>
        public const int CharacterQueue = 2010;

        /// <summary>Alpha-blended — droplets and spray that should read as water volume, not light.</summary>
        public static Material AlphaBlend(Texture2D tex) => Get("alpha:" + tex.name, tex, additive: false);

        /// <summary>MV-770: a flat, unlit, additive material carrying its own baked colour — for a
        /// persistent mesh (a bolt, an exhaust flame) rather than a one-shot particle burst, where
        /// <see cref="Additive"/>'s shared-per-texture cache would mean every tint fought over the
        /// same instance. Keyed by the quantised colour, same idiom as
        /// <see cref="MaxWorlds.Rendering.MaterialLibrary.Tinted"/> — a weapon's bolt colour is fixed,
        /// so this mints one material per distinct tone, not one per bolt.</summary>
        public static Material AdditiveTinted(Color color)
        {
            string key = $"addtint:{Mathf.RoundToInt(color.r * 255f):X2}{Mathf.RoundToInt(color.g * 255f):X2}" +
                         $"{Mathf.RoundToInt(color.b * 255f):X2}";
            if (s_materials.TryGetValue(key, out var cached) && cached != null) return cached;

            Material m = Get(key, Solid(), additive: true);
            if (m == null) return null;

            m.SetColor("_BaseColor", color);
            m.SetColor("_Color", color);
            return m;
        }

        /// <summary>MV-969: the alpha-blended sibling of <see cref="AdditiveTinted"/> — one material
        /// per (texture, colour) pair, tint AND alpha baked in rather than pushed through a
        /// MaterialPropertyBlock. Only for a mark whose colour is fixed for its whole life
        /// (<see cref="GroundAnchorVfx"/>'s always-on player/enemy/shadow anchors, never eased or
        /// flashed) — ninety live anchors sharing three baked materials is what lets the SRP batcher
        /// fold them into a handful of draws; ninety per-renderer property blocks is what was costing
        /// ~180 non-batched transparent draws. Never use this for a colour that animates: that still
        /// needs <see cref="AlphaBlend"/> plus a property block, or this mints a new material every
        /// frame the colour moves.</summary>
        public static Material AlphaBlendTinted(Texture2D tex, Color color)
        {
            string key = $"alphatint:{tex.name}:{Mathf.RoundToInt(color.r * 255f):X2}" +
                         $"{Mathf.RoundToInt(color.g * 255f):X2}{Mathf.RoundToInt(color.b * 255f):X2}" +
                         $"{Mathf.RoundToInt(color.a * 255f):X2}";
            if (s_materials.TryGetValue(key, out var cached) && cached != null) return cached;

            Material m = Get(key, tex, additive: false);
            if (m == null) return null;

            m.SetColor("_BaseColor", color);
            m.SetColor("_Color", color);
            return m;
        }

        // --- textures ---

        /// <summary>Round droplet: opaque core, soft falloff. The workhorse water particle.</summary>
        public static Texture2D Droplet(int size = 64)
        {
            return Tex($"droplet{size}", size, (nx, ny) =>
            {
                float d = Mathf.Sqrt(nx * nx + ny * ny) * 2f;   // 0 centre -> 1 edge
                if (d >= 1f) return 0f;
                // Solid core out to 55%, then a smooth shoulder — keeps droplets legible
                // when they are only a few pixels across at the ~72° camera distance.
                return d <= 0.55f ? 1f : Mathf.SmoothStep(1f, 0f, (d - 0.55f) / 0.45f);
            });
        }

        /// <summary>
        /// A filled danger disc with a bright rim — the ground telegraph (YT-53).
        /// The rim is what makes it legible at a glance: a plain soft disc on grass reads as a
        /// smudge, while a hard edge reads as a boundary you can stand outside of.
        /// </summary>
        public static Texture2D Ring(int size = 128)
        {
            return Tex($"ring{size}", size, (nx, ny) =>
            {
                float d = Mathf.Sqrt(nx * nx + ny * ny) * 2f;   // 0 centre -> 1 edge
                if (d >= 1f) return 0f;

                // Dim interior wash, faded out before the boundary. Without the fade the disc
                // would hard-cut from 0.3 alpha to 0 at d=1 and the outer edge would alias badly.
                float fill = 0.3f * (1f - Edge(0.62f, 0.98f, d));

                // Bright rim, comfortably inside the boundary so it too has room to fall off.
                float rim = Edge(0.66f, 0.84f, d) * (1f - Edge(0.84f, 0.96f, d));

                return Mathf.Clamp01(fill + rim);
            });
        }

        /// <summary>
        /// The always-on ground anchor under an actor (YT-85): a clean annulus — a bright rim and an
        /// almost-empty middle.
        ///
        /// Deliberately NOT <see cref="Ring"/>, even though a ring is a ring. Ring is the DANGER
        /// telegraph: it is filled, and it means "an attack is landing here, move". If every actor
        /// in the arena wore one permanently, that meaning would be worn away within a minute of
        /// play, and the one indicator whose whole job is to make you flinch would stop working.
        /// So the anchor is hollow and the telegraph is filled, and they never read as each other.
        ///
        /// The hollow middle is also what lets this sit under an actor without tinting the ground it
        /// is standing on — an anchor should separate the figure from the ground, not paint it.
        /// </summary>
        public static Texture2D Annulus(int size = 128)
        {
            return Tex($"annulus{size}", size, (nx, ny) =>
            {
                float d = Mathf.Sqrt(nx * nx + ny * ny) * 2f;   // 0 centre -> 1 edge
                if (d >= 1f) return 0f;

                // A trace of fill, so the ring still reads as enclosing something rather than as a
                // loose hoop lying on the grass — but nowhere near enough to wash the ground out.
                float fill = 0.08f * (1f - Edge(0.55f, 0.9f, d));

                // The rim does the work. Feathered on both sides: a hard edge aliases into a dashed
                // line once the actor is small on screen, which is exactly the case this is for.
                float rim = Edge(0.70f, 0.86f, d) * (1f - Edge(0.86f, 0.99f, d));

                return Mathf.Clamp01(fill + rim);
            });
        }

        /// <summary>Flat white. For surfaces whose colour comes entirely from _BaseColor — e.g. the
        /// boss's damage zones, which set their own tint and alpha.</summary>
        public static Texture2D Solid(int size = 4)
        {
            return Tex($"solid{size}", size, (nx, ny) => 1f);
        }

        /// <summary>
        /// A soft, irregular blob — ground scorch and wet patches (YT-56). Irregular on purpose:
        /// a perfect circle on the ground reads as a decal someone stamped there, an uneven one
        /// reads as a mark something left behind.
        /// </summary>
        public static Texture2D Splat(int size = 128)
        {
            return Tex($"splat{size}", size, (nx, ny) =>
            {
                float d = Mathf.Sqrt(nx * nx + ny * ny) * 2f;
                float angle = Mathf.Atan2(ny, nx);

                // Wobble the radius with a couple of harmonics so the edge is lumpy, not round.
                float wobble = 0.82f
                             + 0.12f * Mathf.Sin(angle * 3f)
                             + 0.06f * Mathf.Sin(angle * 7f + 1.3f);

                if (d >= wobble) return 0f;
                return 1f - Edge(wobble * 0.45f, wobble, d);   // solid centre, feathered edge
            });
        }

        /// <summary>MV-1576: a filled round disc with a soft rim (water sheet, highlight). Alpha 1 to
        /// 90% of the radius, feathered to 0 at the quad edge.</summary>
        public static Texture2D Disc(int size = 128)
        {
            return Tex($"disc{size}", size, (nx, ny) =>
            {
                float d = Mathf.Sqrt(nx * nx + ny * ny) * 2f;
                return d >= 1f ? 0f : 1f - Edge(0.88f, 1f, d);
            });
        }

        /// <summary>MV-1576: a thin bright foam ring peaking at 92% of the radius, hollow inside
        /// (splash foam rim and ripples).</summary>
        public static Texture2D FoamRing(int size = 128)
        {
            return Tex($"foamring{size}", size, (nx, ny) =>
            {
                float d = Mathf.Sqrt(nx * nx + ny * ny) * 2f;
                if (d >= 1f) return 0f;
                return Edge(0.80f, 0.92f, d) * (1f - Edge(0.92f, 1f, d));
            });
        }

        /// <summary>MV-1617: the water sheet - an irregular (lumpy, never a perfect circle) soft-edged
        /// disc, no radial structure. Lumps are low harmonics so the outline stays a puddle.</summary>
        public static Texture2D WaterSheet(int size = 128)
        {
            return Tex($"watersheet{size}", size, (nx, ny) =>
            {
                float d = Mathf.Sqrt(nx * nx + ny * ny) * 2f;
                float r = WaterOutline(Mathf.Atan2(ny, nx));
                if (d >= r) return 0f;
                return 1f - Edge(r * 0.55f, r, d);
            });
        }

        /// <summary>MV-1617: a thin, brighter, soft rim following the same irregular outline as
        /// <see cref="WaterSheet"/>; hollow inside.</summary>
        public static Texture2D WaterRim(int size = 128)
        {
            return Tex($"waterrim{size}", size, (nx, ny) =>
            {
                float d = Mathf.Sqrt(nx * nx + ny * ny) * 2f;
                float r = WaterOutline(Mathf.Atan2(ny, nx));
                if (d >= r) return 0f;
                return Edge(r * 0.80f, r * 0.92f, d) * (1f - Edge(r * 0.92f, r, d));
            });
        }

        private static float WaterOutline(float angle)
        {
            return 0.93f + 0.04f * Mathf.Sin(angle * 3f + 0.7f) + 0.025f * Mathf.Sin(angle * 5f + 2.1f);
        }

        /// <summary>Soft radial glow, no hard core — additive flashes and the muzzle bloom.</summary>
        public static Texture2D Glow(int size = 64)
        {
            return Tex($"glow{size}", size, (nx, ny) =>
            {
                float d = Mathf.Clamp01(Mathf.Sqrt(nx * nx + ny * ny) * 2f);
                float a = 1f - d;
                return a * a;                                   // quadratic falloff
            });
        }

        /// <summary>MV-1121: soft ACROSS a line, constant ALONG it — alpha depends only on distance
        /// from the texture's own vertical centre (ny), never on horizontal position (nx). <see cref="Glow"/>
        /// is a RADIAL blob: a <see cref="LineRenderer"/> stretches that one blob from its first point to
        /// its last (Stretch texture mode), so brightness reads full at mid-beam and fades to nothing at
        /// both pinned ends — UNDERTOW's own "thick in the middle, wispy at the gun and the tip" defect.
        /// This keeps a line at the same brightness along its entire length while still falling off
        /// softly across its width, the way a line light actually reads.</summary>
        public static Texture2D LineGlow(int size = 64)
        {
            return Tex($"lineglow{size}", size, (nx, ny) =>
            {
                float d = Mathf.Clamp01(Mathf.Abs(ny) * 2f);     // 0 centre -> 1 edge, ACROSS only
                float a = 1f - d;
                return a * a;                                   // quadratic falloff, same shape as Glow's
            });
        }

        // --- internals ---

        private static Material Get(string key, Texture2D tex, bool additive)
        {
            if (s_materials.TryGetValue(key, out var m) && m != null) return m;

            var shader = ParticleShader;
            if (shader == null)
            {
                Debug.LogWarning("[VfxMaterials] no usable particle shader found; VFX will not render.");
                return null;
            }

            m = new Material(shader)
            {
                name = key,
                hideFlags = HideFlags.HideAndDontSave,
                // Transparent, never depth-writing: particles must not occlude each other
                // or punch holes in the scene.
                renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent,
            };

            // URP's particle shader is configured through properties + keywords rather
            // than through a preset blend mode, so set both or the surface stays opaque.
            SetTexture(m, tex);
            m.SetColor("_BaseColor", Color.white);   // white base: startColor drives the tint
            m.SetColor("_Color", Color.white);       // legacy fallback shaders
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);          // 0 opaque, 1 transparent
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f); // 2 additive, 0 alpha
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            // MV-1617: always depth-tested, so robots/props/Max in front of a ground mark hide it.
            if (m.HasProperty("_ZTest")) m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            if (m.HasProperty("_SrcBlend"))
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend"))
                m.SetFloat("_DstBlend", additive
                    ? (float)UnityEngine.Rendering.BlendMode.One
                    : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);

            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.SetOverrideTag("RenderType", "Transparent");

            s_materials[key] = m;
            return m;
        }

        private static void SetTexture(Material m, Texture2D tex)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);   // URP
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);   // built-in fallbacks
        }

        /// <summary>
        /// The GLSL-style smoothstep edge function: 0 below <paramref name="e0"/>, 1 above
        /// <paramref name="e1"/>, smoothly ramped between.
        ///
        /// NOT the same as UnityEngine.Mathf.SmoothStep(from, to, t), which interpolates BETWEEN
        /// from and to — passing edges to that returns a value in [from, to] rather than in [0, 1],
        /// which is a very easy way to get a shape that looks nothing like the one you drew.
        /// </summary>
        private static float Edge(float e0, float e1, float x)
        {
            if (e1 <= e0) return x >= e1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private delegate float Falloff(float nx, float ny);

        /// <summary>Draws a white texture whose alpha is <paramref name="f"/> evaluated over
        /// normalised centred coords (-0.5..0.5). Cached; never written to disk.</summary>
        private static Texture2D Tex(string key, int size, Falloff f)
        {
            if (s_textures.TryGetValue(key, out var t) && t != null) return t;

            t = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = key,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float nx = (x + 0.5f) / size - 0.5f;
                float ny = (y + 0.5f) / size - 0.5f;
                float a = Mathf.Clamp01(f(nx, ny));
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
            t.SetPixels32(px);
            t.Apply();
            s_textures[key] = t;
            return t;
        }
    }
}
