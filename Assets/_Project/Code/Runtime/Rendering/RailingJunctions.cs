using System.Collections.Generic;
using UnityEngine;

namespace MaxWorlds.Rendering
{
    /// <summary>MV-1588: resolves where railing runs meet (L corners, T joins) so the dressing can run the
    /// rails to the shared centre-line crossing and build one junction post instead of two end posts.
    /// Run axis u maps to world +X for runs along X, and to world -Z for runs along Z (the same rotation
    /// <c>CityKit.BuildRailing</c> applies), so "start" is the -u end: min X, or max Z.</summary>
    public static class RailingJunctions
    {
        public const float Reach = 0.75f;  // MV-1674: was 0.35        // how far a rail may be extended / trimmed, and the join tolerance
        public const float MergePosts = 0.05f;   // junction posts closer than this are one post
        public const float MinRun = 0.5f;        // MV-1674: a join may never trim a run shorter than this (no authored rail vanishes)
        public const float PostClear = 0.3f;     // a regular post this close to a junction post is dropped

        public struct Run
        {
            public Vector3 Centre, Size;
            public bool AlongX;
            public float Length;                 // authored length
            public float StartOffset, EndOffset; // + lengthens the rail at that end
            public bool DropStartPost, DropEndPost;
            public List<int> DropPosts;          // interior post indices crowded by a junction post
            public Vector3 StartPoint, EndPoint; // world rail ends after adjustment
        }

        public sealed class Result
        {
            public Run[] Runs;
            public List<Vector3> JunctionPosts = new List<Vector3>();
        }

        public static int PostCount(float length) { return Mathf.Max(2, Mathf.RoundToInt(length) + 1); }

        private static Vector3 Dir(bool alongX) { return alongX ? Vector3.right : Vector3.back; }

        /// <summary>World position of post <paramref name="i"/> of the adjusted run.</summary>
        public static Vector3 PostAt(in Run r, int i)
        {
            float len = r.Length + r.StartOffset + r.EndOffset;
            int n = PostCount(len);
            float u = -r.Length * 0.5f - r.StartOffset + len * i / (n - 1);
            return new Vector3(r.Centre.x, 0f, r.Centre.z) + Dir(r.AlongX) * u;
        }

        public static List<Vector3> AllPostPositions(Result res)
        {
            var list = new List<Vector3>();
            foreach (Run r in res.Runs)
            {
                int n = PostCount(r.Length + r.StartOffset + r.EndOffset);
                for (int i = 0; i < n; i++)
                {
                    if (i == 0 && r.DropStartPost) continue;
                    if (i == n - 1 && r.DropEndPost) continue;
                    if (r.DropPosts != null && r.DropPosts.Contains(i)) continue;
                    list.Add(PostAt(r, i));
                }
            }
            list.AddRange(res.JunctionPosts);
            return list;
        }

        public static Result Resolve(IReadOnlyList<(Vector3 centre, Vector3 size)> runs)
        {
            int count = runs.Count;
            var res = new Result { Runs = new Run[count] };
            for (int i = 0; i < count; i++)
            {
                Vector3 c = runs[i].centre, s = runs[i].size;
                bool alongX = s.x >= s.z;
                res.Runs[i] = new Run
                {
                    Centre = c, Size = s, AlongX = alongX, Length = alongX ? s.x : s.z, DropPosts = new List<int>(),
                };
            }

            for (int i = 0; i < count; i++)
            {
                for (int end = 0; end < 2; end++)
                {
                    Run a = res.Runs[i];
                    Vector3 dirA = Dir(a.AlongX);
                    Vector3 p = new Vector3(a.Centre.x, 0f, a.Centre.z) + dirA * ((end == 0 ? -1f : 1f) * a.Length * 0.5f);

                    int best = -1; float bestDist = float.MaxValue; Vector3 bestJ = default;
                    for (int j = 0; j < count; j++)
                    {
                        if (j == i) continue;
                        Run b = res.Runs[j];
                        if (b.AlongX == a.AlongX) continue; // only perpendicular runs form a corner / T
                        // Junction = crossing of the two centre lines.
                        Vector3 jp = a.AlongX ? new Vector3(b.Centre.x, 0f, a.Centre.z) : new Vector3(a.Centre.x, 0f, b.Centre.z);
                        float along = Mathf.Abs(Vector3.Dot(jp - p, dirA)); // how far a's rail must move
                        float onB = b.AlongX ? jp.x - b.Centre.x : jp.z - b.Centre.z;
                        if (along > Reach || Mathf.Abs(onB) > b.Length * 0.5f + Reach) continue;
                        if (along < bestDist) { best = j; bestDist = along; bestJ = jp; }
                    }
                    if (best < 0) continue;

                    float ext = Vector3.Dot(bestJ - p, dirA) * (end == 0 ? -1f : 1f); // + lengthens
                    if (a.Length + a.StartOffset + a.EndOffset + ext < Mathf.Min(MinRun, a.Length)) continue;
                    if (end == 0) { a.StartOffset = ext; a.DropStartPost = true; }
                    else { a.EndOffset = ext; a.DropEndPost = true; }
                    res.Runs[i] = a;

                    bool dup = false;
                    foreach (Vector3 q in res.JunctionPosts)
                        if (Vector3.Distance(q, bestJ) < MergePosts) { dup = true; break; }
                    if (!dup) res.JunctionPosts.Add(bestJ);
                }
            }

            for (int i = 0; i < count; i++)
            {
                Run r = res.Runs[i];
                Vector3 d = Dir(r.AlongX);
                Vector3 c0 = new Vector3(r.Centre.x, 0f, r.Centre.z);
                r.StartPoint = c0 + d * (-r.Length * 0.5f - r.StartOffset);
                r.EndPoint = c0 + d * (r.Length * 0.5f + r.EndOffset);
                int n = PostCount(r.Length + r.StartOffset + r.EndOffset);
                // A junction post standing on this run (a T) crowds any regular post within PostClear.
                foreach (Vector3 q in res.JunctionPosts)
                {
                    for (int k = 1; k < n - 1; k++)
                    {
                        if (Vector3.Distance(PostAt(r, k), q) < PostClear && !r.DropPosts.Contains(k)) r.DropPosts.Add(k);
                    }
                }
                res.Runs[i] = r;
            }
            return res;
        }
    }
}
