using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Core;

namespace MaxWorlds.Rendering
{
    /// <summary>MV-1515: small flat-polygon mesh helpers shared by the City barrier's hazard cap and the
    /// ricochet wedge's bounce face. Every piece is a collider-free child wearing an exact flat colour
    /// (<see cref="FlatColorMaterial"/>), so a yellow stays yellow under any lighting.</summary>
    public static class HazardMesh
    {
        /// <summary>Clips a convex polygon in (x, y) space to <paramref name="min"/> &lt;= x &lt;= <paramref name="max"/>.</summary>
        public static List<Vector2> ClipX(List<Vector2> poly, float min, float max)
        {
            List<Vector2> Clip(List<Vector2> input, bool keepGreater, float edge)
            {
                var output = new List<Vector2>();
                for (int i = 0; i < input.Count; i++)
                {
                    Vector2 cur = input[i], prev = input[(i + input.Count - 1) % input.Count];
                    bool curIn = keepGreater ? cur.x >= edge : cur.x <= edge;
                    bool prevIn = keepGreater ? prev.x >= edge : prev.x <= edge;
                    if (curIn != prevIn)
                        output.Add(Vector2.Lerp(prev, cur, (edge - prev.x) / (cur.x - prev.x)));
                    if (curIn) output.Add(cur);
                }
                return output;
            }
            var r = Clip(poly, true, min);
            return r.Count < 3 ? r : Clip(r, false, max);
        }

        /// <summary>Appends a convex polygon, fan-triangulated and wound to face <paramref name="n"/>.</summary>
        public static void AddPoly(List<Vector3> verts, List<int> tris, List<Vector3> normals, Vector3[] pts, Vector3 n)
        {
            int i = verts.Count;
            foreach (Vector3 q in pts) { verts.Add(q); normals.Add(n); }
            bool ccw = Vector3.Dot(Vector3.Cross(pts[1] - pts[0], pts[2] - pts[0]), n) > 0f;
            for (int k = 1; k < pts.Length - 1; k++)
            {
                if (ccw) { tris.Add(i); tris.Add(i + k); tris.Add(i + k + 1); }
                else { tris.Add(i); tris.Add(i + k + 1); tris.Add(i + k); }
            }
        }

        public static GameObject MakeChild(Transform parent, string name, string meshName,
            List<Vector3> verts, List<int> tris, List<Vector3> normals, Color tone)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent, false);
            var m = new Mesh { name = meshName };
            m.SetVertices(verts);
            m.SetNormals(normals);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            child.AddComponent<MeshFilter>().sharedMesh = m;
            child.AddComponent<MeshRenderer>().sharedMaterial = FlatColorMaterial.Get(tone);
            child.AddComponent<KeepsOwnMaterial>();
            return child;
        }
    }
}
