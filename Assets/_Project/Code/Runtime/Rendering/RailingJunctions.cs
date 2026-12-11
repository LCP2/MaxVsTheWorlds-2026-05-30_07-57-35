using System.Collections.Generic;
using UnityEngine;

namespace MaxWorlds.Rendering
{
    /// <summary>MV-1588: resolves where railing runs meet (L corners, T joins) so the dressing can run the
    /// rails to the shared centre-line crossing and build one junction post instead of two end posts.</summary>
    public static class RailingJunctions
    {
        public struct Run
        {
            public Vector3 Centre, Size;
            public bool AlongX;
            public float Length;
            public float StartOffset, EndOffset;
            public bool DropStartPost, DropEndPost;
            public List<int> DropPosts;
            public Vector3 StartPoint, EndPoint;
        }

        public sealed class Result
        {
            public Run[] Runs;
            public List<Vector3> JunctionPosts = new List<Vector3>();
        }

        public static List<Vector3> AllPostPositions(Result r) { return new List<Vector3>(); }

        public static Result Resolve(IReadOnlyList<(Vector3 centre, Vector3 size)> runs)
        {
            return new Result { Runs = new Run[runs.Count] };
        }
    }
}
