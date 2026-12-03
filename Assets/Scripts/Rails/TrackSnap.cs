using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>A joint with an open side: where a new piece can be snapped on.</summary>
    public struct OpenEnd
    {
        public Joint joint;
        /// <summary>The existing end at the joint.</summary>
        public SegmentEnd end;
        /// <summary>The joint in world grid units (tiles; column c spans c .. c + 1).</summary>
        public Vector2 point;
        public int level;
        /// <summary>Axis pointing away from the existing piece, into the free space.</summary>
        public Vector2Int dir;
        public Vector3 worldPosition;
    }

    /// <summary>
    /// Snapping (docs/TrackBuilding.md section 4): the ways a piece can join an open end, and which of them is
    /// nearest the mouse. Only maths over <see cref="TrackPiece"/> data and open ends.
    /// </summary>
    public static class TrackSnap
    {
        /// <summary>Open ends this close to the mouse (tiles, XZ) are considered.</summary>
        public const float EndRange = 8f;
        /// <summary>A candidate snaps when the mouse is this close to its centreline (tiles).</summary>
        public const float SnapRange = 1.5f;
        /// <summary>Taken off the distance of a candidate that also closes onto a second open end.</summary>
        public const float LoopBonus = 0.5f;

        /// <summary>One way a piece can join an open end.</summary>
        public struct Candidate
        {
            /// <summary>The piece end that sits on the open end.</summary>
            public int endIndex;
            public int rotation;
            /// <summary>The pivot tile in world columns.</summary>
            public Vector2Int pivot;
            public int level;
        }

        /// <summary>
        /// The ways <paramref name="piece"/> joins an open end, written into <paramref name="result"/>: one per piece
        /// end, turned so that end faces back into the existing piece. Candidates covering the same joints (a
        /// straight joined by either end) count once.
        /// </summary>
        public static void Candidates(VoxelPlaceable piece, OpenEnd open, List<Candidate> result)
        {
            result.Clear();
            if (piece == null || !piece.TryGetComponent(out TrackPiece data)) return;
            var seen = new HashSet<string>();
            for (int k = 0; k < data.Ends.Count; k++)
            {
                TrackEnd end = data.Ends[k];
                for (int r = 0; r < 4; r++)
                {
                    if (VoxelPlaceable.RotateCell(end.outward, r) != new Vector2Int(-open.dir.x, -open.dir.y)) continue;
                    Vector2 pivotCentre = open.point - TrackPaths.Rotate(end.point, r);
                    var candidate = new Candidate
                    {
                        endIndex = k,
                        rotation = r,
                        pivot = new Vector2Int(Mathf.RoundToInt(pivotCentre.x - 0.5f), Mathf.RoundToInt(pivotCentre.y - 0.5f)),
                        level = open.level - end.rise,
                    };
                    if (!seen.Add(Joints(data, candidate))) continue;
                    result.Add(candidate);
                }
            }
        }

        private static readonly List<Vector3Int> keyBuffer = new List<Vector3Int>();

        /// <summary>The joint keys of every end of a candidate, sorted, as one key (docs/RailNetwork.md R3).</summary>
        private static string Joints(TrackPiece data, Candidate c)
        {
            keyBuffer.Clear();
            for (int k = 0; k < data.Ends.Count; k++)
                keyBuffer.Add(RailNetwork.JointKey(c.pivot, data.Ends[k], c.rotation, c.level));
            keyBuffer.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y != b.y ? a.y.CompareTo(b.y) : a.z.CompareTo(b.z));
            var text = new System.Text.StringBuilder();
            foreach (Vector3Int k in keyBuffer) text.Append(k.x).Append(',').Append(k.y).Append(',').Append(k.z).Append(';');
            return text.ToString();
        }

        /// <summary>
        /// The XZ distance, in tiles, from a world grid point to a candidate's centreline (sampled every 1/8 tile).
        /// </summary>
        public static float Distance(VoxelPlaceable piece, Candidate c, Vector2 point)
        {
            var data = piece.GetComponent<TrackPiece>();
            Vector2 pivot = (Vector2)c.pivot + new Vector2(0.5f, 0.5f);
            float best = float.PositiveInfinity;
            for (int route = 0; route < data.Routes.Count; route++)
            {
                ITrackPath path = data.CreatePath(route);
                int steps = Mathf.Max(1, Mathf.CeilToInt(path.Length * 8f));
                for (int i = 0; i <= steps; i++)
                {
                    path.Sample(path.Length * i / steps, out Vector3 p, out _);
                    Vector2 at = pivot + TrackPaths.Rotate(new Vector2(p.x, p.z), c.rotation);
                    best = Mathf.Min(best, Vector2.Distance(at, point));
                }
            }
            return best;
        }

        /// <summary>
        /// The other open end a candidate's far side would close onto (same level, facing), or -1.
        /// </summary>
        public static int ClosesOnto(VoxelPlaceable piece, Candidate c, IReadOnlyList<OpenEnd> ends, int joinedEnd)
        {
            var data = piece.GetComponent<TrackPiece>();
            for (int k = 0; k < data.Ends.Count; k++)
            {
                if (k == c.endIndex) continue;
                Vector3Int key = RailNetwork.JointKey(c.pivot, data.Ends[k], c.rotation, c.level);
                Vector2Int outward = VoxelPlaceable.RotateCell(data.Ends[k].outward, c.rotation);
                for (int i = 0; i < ends.Count; i++)
                {
                    if (i == joinedEnd || ends[i].joint == null || ends[i].joint.Key != key) continue;
                    if (ends[i].dir == new Vector2Int(-outward.x, -outward.y)) return i;
                }
            }
            return -1;
        }
    }
}
