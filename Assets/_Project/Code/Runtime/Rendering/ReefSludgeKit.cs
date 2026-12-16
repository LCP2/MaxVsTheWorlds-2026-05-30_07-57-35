using System.Collections.Generic;
using UnityEngine;

namespace MaxWorlds.Rendering
{
    /// <summary>Marks one merged Reef sludge patch (MV-1648): the single body mesh object built for a
    /// connected set of authored sludge rects. Visual only — the damage/slow footprint still reads the
    /// authored rects (MapSludgeDamage / MapSlowZones), never this mesh.</summary>
    public sealed class ReefSludgePatch : MonoBehaviour
    {
        public string[] SourceIds { get; private set; }
        public Vector2[] Outline { get; private set; }

        public void Configure(string[] sourceIds, Vector2[] outline)
        {
            SourceIds = sourceIds;
            Outline = outline;
        }
    }

    /// <summary>
    /// MV-1648: Reef sludge as one organic oily blob per connected patch instead of one flat cube per
    /// authored rect. Rects that touch or overlap (4-connected) merge into one patch; the patch outline
    /// is traced, every corner is rounded with a true arc, and the edge wobbles; the body, an acid-green
    /// rim band and a soft outer glow are each ONE mesh. All materials are unlit so the colour holds
    /// under the Reef's dark blue lighting.
    /// </summary>
    public static class ReefSludgeKit
    {
        public const float BodyY = 0.05f;
        public const float SheenY = 0.055f;
        public const float RimY = 0.06f;
        public const float GlowY = 0.03f;

        public const float CornerRadius = 0.4f;
        public const float WobbleAmplitude = 0.08f;
        public const float RimWidth = 0.2f;
        public const float GlowWidth = 0.25f;
        public const float SampleSpacing = 0.25f;

        public static readonly Color BodyColor = new Color(34f / 255f, 46f / 255f, 14f / 255f);
        public static readonly Color SheenColor = new Color(66f / 255f, 88f / 255f, 26f / 255f);
        public static readonly Color RimColor = new Color(150f / 255f, 205f / 255f, 40f / 255f);
        public static readonly Color BubbleColor = new Color(185f / 255f, 230f / 255f, 80f / 255f);

        private const float Eps = 1e-3f;
        private static Material s_glow;

        /// <summary>Groups rects into 4-connected patches: two rects join when they overlap or share an
        /// edge of positive length (touching only at a corner does not join them).</summary>
        public static List<List<int>> MergePatches(IList<Rect> rects)
        {
            int n = rects.Count;
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }

            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    Rect a = rects[i], b = rects[j];
                    float ox = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
                    float oz = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
                    if (ox >= -Eps && oz >= -Eps && (ox > Eps || oz > Eps))
                        parent[Find(i)] = Find(j);
                }

            var byRoot = new Dictionary<int, List<int>>();
            var order = new List<List<int>>();
            for (int i = 0; i < n; i++)
            {
                int r = Find(i);
                if (!byRoot.TryGetValue(r, out List<int> list)) { byRoot[r] = list = new List<int>(); order.Add(list); }
                list.Add(i);
            }
            return order;
        }

        /// <summary>Builds one patch: root GameObject (carries the body mesh + <see cref="ReefSludgePatch"/>)
        /// with Sheen/Rim/Glow children. Returns null if the rects trace to no outer loop.</summary>
        public static GameObject BuildPatch(Transform parent, string name, IList<Rect> rects, string[] sourceIds, int seed)
        {
            List<Vector2> outline = BuildOutline(rects, seed);
            if (outline == null || outline.Count < 3) return null;

            Rect bounds = rects[0];
            for (int i = 1; i < rects.Count; i++)
            {
                Rect r = rects[i];
                bounds = Rect.MinMaxRect(Mathf.Min(bounds.xMin, r.xMin), Mathf.Min(bounds.yMin, r.yMin),
                    Mathf.Max(bounds.xMax, r.xMax), Mathf.Max(bounds.yMax, r.yMax));
            }
            Vector2 origin = bounds.center;

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(origin.x, 0f, origin.y);
            go.isStatic = true;
            go.AddComponent<MaxWorlds.Core.KeepsOwnMaterial>();

            var local = new List<Vector2>(outline.Count);
            foreach (Vector2 p in outline) local.Add(p - origin);

            go.AddComponent<MeshFilter>().sharedMesh = BodyMesh(local);
            var bodyRenderer = go.AddComponent<MeshRenderer>();
            bodyRenderer.sharedMaterial = FlatMaterial(BodyColor, "ReefSludgeBody");
            go.AddComponent<ReefSludgePatch>().Configure(sourceIds, outline.ToArray());

            AddChild(go.transform, "Sheen", SheenMesh(rects, origin, seed), FlatMaterial(SheenColor, "ReefSludgeSheen"));
            AddChild(go.transform, "Rim", RingMesh(local, -RimWidth, 0f, RimY, false), FlatMaterial(RimColor, "ReefSludgeRim"));
            AddChild(go.transform, "Glow", RingMesh(local, 0f, GlowWidth, GlowY, true), GlowMaterial());
            return go;
        }

        private static void AddChild(Transform parent, string name, Mesh mesh, Material mat)
        {
            if (mesh == null) return;
            var c = new GameObject(name);
            c.transform.SetParent(parent, false);
            c.isStatic = true;
            c.AddComponent<MaxWorlds.Core.KeepsOwnMaterial>();
            c.AddComponent<MeshFilter>().sharedMesh = mesh;
            c.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }

        // ---- outline ------------------------------------------------------------------------------

        /// <summary>Union of the rects traced to its outer boundary (CCW in x/z), corners rounded, edge
        /// wobbled. A hole inside a patch is not outlined (the body fills it) — no authored Reef patch has one.</summary>
        public static List<Vector2> BuildOutline(IList<Rect> rects, int seed)
        {
            List<Vector2> corners = TraceOuterLoop(rects);
            if (corners == null || corners.Count < 4) return null;
            List<Vector2> rounded = Round(corners);
            return Wobble(rounded, seed);
        }

        private static List<Vector2> TraceOuterLoop(IList<Rect> rects)
        {
            var xs = new List<float>(); var zs = new List<float>();
            foreach (Rect r in rects) { AddUnique(xs, r.xMin); AddUnique(xs, r.xMax); AddUnique(zs, r.yMin); AddUnique(zs, r.yMax); }
            xs.Sort(); zs.Sort();
            int nx = xs.Count - 1, nz = zs.Count - 1;
            if (nx < 1 || nz < 1) return null;

            var occ = new bool[nx, nz];
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    var c = new Vector2((xs[i] + xs[i + 1]) * 0.5f, (zs[j] + zs[j + 1]) * 0.5f);
                    foreach (Rect r in rects) if (r.Contains(c)) { occ[i, j] = true; break; }
                }
            bool Occ(int i, int j) => i >= 0 && j >= 0 && i < nx && j < nz && occ[i, j];

            var edges = new Dictionary<(int, int), List<(int, int)>>();
            void Add((int, int) a, (int, int) b)
            {
                if (!edges.TryGetValue(a, out List<(int, int)> l)) edges[a] = l = new List<(int, int)>(2);
                l.Add(b);
            }
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    if (!occ[i, j]) continue;
                    if (!Occ(i, j - 1)) Add((i, j), (i + 1, j));
                    if (!Occ(i + 1, j)) Add((i + 1, j), (i + 1, j + 1));
                    if (!Occ(i, j + 1)) Add((i + 1, j + 1), (i, j + 1));
                    if (!Occ(i - 1, j)) Add((i, j + 1), (i, j));
                }

            List<Vector2> best = null; float bestArea = 0f;
            while (edges.Count > 0)
            {
                (int, int) start = default;
                foreach (var kv in edges) { start = kv.Key; break; }
                var loop = new List<(int, int)>();
                (int, int) cur = start;
                int guard = 100000;
                do
                {
                    loop.Add(cur);
                    List<(int, int)> outs = edges[cur];
                    (int, int) next = outs[outs.Count - 1];
                    outs.RemoveAt(outs.Count - 1);
                    if (outs.Count == 0) edges.Remove(cur);
                    cur = next;
                } while (cur != start && edges.ContainsKey(cur) && --guard > 0);

                var pts = new List<Vector2>();
                foreach (var v in loop) pts.Add(new Vector2(xs[v.Item1], zs[v.Item2]));
                pts = DropCollinear(pts);
                float area = SignedArea(pts);
                if (area > bestArea) { bestArea = area; best = pts; }
            }
            return best;
        }

        private static void AddUnique(List<float> list, float v)
        {
            foreach (float f in list) if (Mathf.Abs(f - v) < Eps) return;
            list.Add(v);
        }

        private static List<Vector2> DropCollinear(List<Vector2> p)
        {
            var o = new List<Vector2>();
            int n = p.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = p[(i + n - 1) % n], b = p[i], c = p[(i + 1) % n];
                if (Mathf.Abs(Cross(b - a, c - b)) > 1e-6f) o.Add(b);
            }
            return o;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static float SignedArea(List<Vector2> p)
        {
            float a = 0f;
            for (int i = 0; i < p.Count; i++) a += Cross(p[i], p[(i + 1) % p.Count]);
            return a * 0.5f;
        }

        /// <summary>Replaces every (right-angle) corner with a true circular arc of radius
        /// <see cref="CornerRadius"/> (shrunk only when an adjoining edge is shorter than twice that).</summary>
        private static List<Vector2> Round(List<Vector2> c)
        {
            const int arcSteps = 6;
            var o = new List<Vector2>();
            int n = c.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 prev = c[(i + n - 1) % n], cur = c[i], next = c[(i + 1) % n];
                Vector2 din = (cur - prev), dout = (next - cur);
                float lin = din.magnitude, lout = dout.magnitude;
                din /= lin; dout /= lout;
                float r = Mathf.Min(CornerRadius, 0.5f * Mathf.Min(lin, lout));
                Vector2 a = cur - din * r;
                float turn = Mathf.Sign(Cross(din, dout));       // +1 left (convex for CCW), -1 right (concave)
                Vector2 normal = turn > 0 ? new Vector2(-din.y, din.x) : new Vector2(din.y, -din.x);
                Vector2 center = a + normal * r;
                for (int s = 0; s <= arcSteps; s++)
                {
                    float ang = turn * (Mathf.PI * 0.5f) * s / arcSteps;
                    float cs = Mathf.Cos(ang), sn = Mathf.Sin(ang);
                    Vector2 v = a - center;
                    o.Add(center + new Vector2(v.x * cs - v.y * sn, v.x * sn + v.y * cs));
                }
            }
            return o;
        }

        /// <summary>Densifies to <see cref="SampleSpacing"/> and pushes each sample along its outward normal by a smooth,
        /// deterministic, loop-periodic wobble of at most <see cref="WobbleAmplitude"/>.</summary>
        private static List<Vector2> Wobble(List<Vector2> p, int seed)
        {
            var dense = new List<Vector2>();
            int n = p.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = p[i], b = p[(i + 1) % n];
                int k = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / SampleSpacing));
                for (int s = 0; s < k; s++) dense.Add(Vector2.Lerp(a, b, (float)s / k));
            }

            int m = dense.Count;
            var cum = new float[m + 1];
            for (int i = 0; i < m; i++) cum[i + 1] = cum[i] + (dense[(i + 1) % m] - dense[i]).magnitude;
            float len = cum[m];
            int k1 = Mathf.Max(1, Mathf.RoundToInt(len / 3.7f));
            int k2 = Mathf.Max(1, Mathf.RoundToInt(len / 1.3f));
            float ph1 = Hash01(seed, 1) * Mathf.PI * 2f, ph2 = Hash01(seed, 2) * Mathf.PI * 2f;

            var o = new List<Vector2>(m);
            for (int i = 0; i < m; i++)
            {
                Vector2 t = (dense[(i + 1) % m] - dense[(i + m - 1) % m]).normalized;
                Vector2 outward = new Vector2(t.y, -t.x);
                float u = cum[i] / len * Mathf.PI * 2f;
                float d = WobbleAmplitude * (0.6f * Mathf.Sin(k1 * u + ph1) + 0.4f * Mathf.Sin(k2 * u + ph2));
                o.Add(dense[i] + outward * d);
            }
            return o;
        }

        private static float Hash01(int seed, int i)
        {
            unchecked
            {
                int h = seed * 374761393 + i * 668265263;
                h = (h ^ (h >> 13)) * 1274126177;
                h ^= h >> 16;
                return (h & 0xFFFF) / 65535f;
            }
        }

        // ---- meshes -------------------------------------------------------------------------------

        private static Mesh BodyMesh(List<Vector2> p)
        {
            var verts = new Vector3[p.Count];
            var normals = new Vector3[p.Count];
            var uv = new Vector2[p.Count];
            for (int i = 0; i < p.Count; i++) { verts[i] = new Vector3(p[i].x, BodyY, p[i].y); normals[i] = Vector3.up; uv[i] = p[i]; }

            List<int> tris = Triangulate(p);
            var mesh = new Mesh { name = "ReefSludgeBody", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.triangles = FlipToUp(tris).ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static List<int> FlipToUp(List<int> ccwTris)
        {
            var o = new List<int>(ccwTris.Count);
            for (int i = 0; i < ccwTris.Count; i += 3) { o.Add(ccwTris[i]); o.Add(ccwTris[i + 2]); o.Add(ccwTris[i + 1]); }
            return o;
        }

        /// <summary>Ear-clipping of a simple CCW polygon.</summary>
        private static List<int> Triangulate(List<Vector2> p)
        {
            var idx = new List<int>(p.Count);
            for (int i = 0; i < p.Count; i++) idx.Add(i);
            var tris = new List<int>();
            int guard = p.Count * 4;
            while (idx.Count > 3 && guard-- > 0)
            {
                int m = idx.Count; int clip = -1;
                for (int k = 0; k < m && clip < 0; k++)
                {
                    int a = idx[(k + m - 1) % m], b = idx[k], c = idx[(k + 1) % m];
                    if (Cross(p[b] - p[a], p[c] - p[b]) <= 1e-9f) continue;
                    bool blocked = false;
                    for (int q = 0; q < m; q++)
                    {
                        int v = idx[q];
                        if (v == a || v == b || v == c) continue;
                        if (InTri(p[v], p[a], p[b], p[c])) { blocked = true; break; }
                    }
                    if (!blocked) clip = k;
                }
                if (clip < 0) clip = 0;   // numerically degenerate: drop a vertex rather than loop forever
                int ia = idx[(clip + m - 1) % m], ib = idx[clip], ic = idx[(clip + 1) % m];
                tris.Add(ia); tris.Add(ib); tris.Add(ic);
                idx.RemoveAt(clip);
            }
            if (idx.Count == 3) { tris.Add(idx[0]); tris.Add(idx[1]); tris.Add(idx[2]); }
            return tris;
        }

        private static bool InTri(Vector2 pt, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(b - a, pt - a), d2 = Cross(c - b, pt - b), d3 = Cross(a - c, pt - c);
            return d1 >= 0f && d2 >= 0f && d3 >= 0f;
        }

        /// <summary>A strip along the outline between offsets <paramref name="from"/> and <paramref name="to"/>
        /// (negative = inside, positive = outside). UV.x runs 0 at the outer edge to 1 at the inner edge.</summary>
        private static Mesh RingMesh(List<Vector2> p, float from, float to, float y, bool uvFade)
        {
            int n = p.Count;
            var verts = new Vector3[n * 2];
            var uv = new Vector2[n * 2];
            var normals = new Vector3[n * 2];
            for (int i = 0; i < n; i++)
            {
                Vector2 t = (p[(i + 1) % n] - p[(i + n - 1) % n]).normalized;
                Vector2 outward = new Vector2(t.y, -t.x);
                Vector2 inner = p[i] + outward * from;
                Vector2 outer = p[i] + outward * to;
                verts[i * 2] = new Vector3(inner.x, y, inner.y);
                verts[i * 2 + 1] = new Vector3(outer.x, y, outer.y);
                uv[i * 2] = new Vector2(1f, 0f);
                uv[i * 2 + 1] = new Vector2(0f, 0f);
                normals[i * 2] = normals[i * 2 + 1] = Vector3.up;
            }
            var tris = new List<int>(n * 6);
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                int a = i * 2, b = i * 2 + 1, c = j * 2, d = j * 2 + 1;
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(c); tris.Add(b); tris.Add(d);
            }
            var mesh = new Mesh { name = uvFade ? "ReefSludgeGlow" : "ReefSludgeRim", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.triangles = tris.ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Faint lighter oily streaks: thin diamond slivers scattered well inside the larger rects.</summary>
        private static Mesh SheenMesh(IList<Rect> rects, Vector2 origin, int seed)
        {
            var verts = new List<Vector3>(); var tris = new List<int>(); var normals = new List<Vector3>();
            int sid = 0;
            foreach (Rect r in rects)
            {
                if (Mathf.Min(r.width, r.height) < 1.8f) continue;
                int count = Mathf.Clamp(Mathf.RoundToInt(r.width * r.height / 5f), 1, 12);
                for (int k = 0; k < count; k++, sid++)
                {
                    float x = Mathf.Lerp(r.xMin + 0.8f, r.xMax - 0.8f, Hash01(seed, sid * 3 + 10));
                    float z = Mathf.Lerp(r.yMin + 0.8f, r.yMax - 0.8f, Hash01(seed, sid * 3 + 11));
                    float ang = Hash01(seed, sid * 3 + 12) * Mathf.PI;
                    Vector2 d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 0.35f;
                    Vector2 s = new Vector2(-d.y, d.x) * 0.16f;
                    Vector2 c = new Vector2(x, z) - origin;
                    int b = verts.Count;
                    verts.Add(new Vector3(c.x - d.x, SheenY, c.y - d.y));
                    verts.Add(new Vector3(c.x + s.x, SheenY, c.y + s.y));
                    verts.Add(new Vector3(c.x + d.x, SheenY, c.y + d.y));
                    verts.Add(new Vector3(c.x - s.x, SheenY, c.y - s.y));
                    for (int q = 0; q < 4; q++) normals.Add(Vector3.up);
                    tris.AddRange(new[] { b, b + 2, b + 1, b, b + 3, b + 2 });
                }
            }
            if (verts.Count == 0) return null;
            var mesh = new Mesh { name = "ReefSludgeSheen", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(normals); mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        // ---- materials ----------------------------------------------------------------------------

        private static Material FlatMaterial(Color tone, string name)
        {
            Material m = StormdrainKit.Unlit(tone, name);
            if (m != null && m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            return m;
        }

        /// <summary>Soft acid-green outer glow: transparent unlit, alpha ramps from 0 at the outer edge to
        /// ~0.55 at the blob edge via a tiny gradient texture on UV.x.</summary>
        private static Material GlowMaterial()
        {
            if (s_glow != null) return s_glow;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null || !shader.isSupported) return FlatMaterial(RimColor, "ReefSludgeGlowFallback");

            const int w = 16;
            var tex = new Texture2D(w, 1, TextureFormat.RGBA32, false)
            {
                name = "ReefSludgeGlowRamp", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            for (int i = 0; i < w; i++)
            {
                float t = i / (w - 1f);
                float a = 0.55f * t * t * (3f - 2f * t);
                tex.SetPixel(i, 0, new Color(RimColor.r, RimColor.g, RimColor.b, a));
            }
            tex.Apply(false, true);

            var m = new Material(shader) { name = "M_ReefSludgeGlow", hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = ReefCurrentLaneKit.CausticsRenderQueue - 5;
            s_glow = m;
            return m;
        }
    }
}
