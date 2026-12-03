using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>One end of a track piece: where it can join another piece.</summary>
    [System.Serializable]
    public struct TrackEnd
    {
        [Tooltip("Piece units at rotation 0 (tile offsets from the pivot tile centre).")]
        public Vector2 point;
        [Tooltip("Unit axis pointing out of the piece across the tile edge.")]
        public Vector2Int outward;
        [Tooltip("Height of the end above the piece's level, in voxels (0 except on ramps).")]
        public int rise;
    }

    /// <summary>A way through a piece, from one end to another along a path.</summary>
    [System.Serializable]
    public struct TrackRoute
    {
        [Tooltip("Index into Ends: where the path starts (s = 0).")]
        public int from;
        [Tooltip("Index into Ends: where the path ends (s = Length).")]
        public int to;
        public TrackPathKind kind;
        [Tooltip("Length of a Straight, Ramp or SCurve, radius of a CurveRight or CurveLeft, in tiles.")]
        public float size;
        [Tooltip("Quarter turns applied to the path (piece units, like the placement rotation).")]
        public int turn;
        [Tooltip("Piece units the turned path is moved by.")]
        public Vector2 shift;
        [Tooltip("SCurve only: how far it shifts sideways, in tiles (+ right).")]
        public float lateral;
        [Tooltip("Which points setting the route needs, plus one: 0 any, 1 normal, 2 reverse (stored offset so " +
                 "pieces saved before the field existed read as 'any').")]
        public int pointsSetting;
        [Tooltip("Bit mask of the other routes of this piece that share rails or bed with this one.")]
        public int conflicts;
        [Tooltip("Highest speed on this route, tiles per second; 0 = none (docs/RailNetwork.md section 11).")]
        public float speedLimit;

        /// <summary>Which points setting the route needs: -1 any (plain pieces, the crossing), 0 normal, 1 reverse.</summary>
        public int Points
        {
            get => pointsSetting - 1;
            set => pointsSetting = value + 1;
        }

        /// <summary>A plain route: the defaults of the new fields keep older pieces as they were.</summary>
        public static TrackRoute Plain(int from, int to, TrackPathKind kind, float size) =>
            new TrackRoute { from = from, to = to, kind = kind, size = size };
    }

    /// <summary>
    /// The connection data of a track piece, next to its <see cref="VoxelPlaceable"/>: where its ends are and which
    /// paths run between them. The <see cref="RailNetwork"/> builds the track graph from it. A plain piece has two
    /// ends and one route; switches will have three ends and two routes, crossings four and two.
    /// </summary>
    [DisallowMultipleComponent]
    public class TrackPiece : MonoBehaviour
    {
        [Tooltip("Where the piece can join others, at rotation 0.")]
        [SerializeField] private TrackEnd[] ends = new TrackEnd[0];
        [Tooltip("The paths through the piece.")]
        [SerializeField] private TrackRoute[] routes = new TrackRoute[0];

        public IReadOnlyList<TrackEnd> Ends => ends;
        public IReadOnlyList<TrackRoute> Routes => routes;

        /// <summary>The centreline of a route, in piece units at rotation 0.</summary>
        public ITrackPath CreatePath(int route) => CreatePath(routes[route], ends);

        /// <summary>The centreline of route data (the menu uses this before the piece exists).</summary>
        public static ITrackPath CreatePath(TrackRoute r, IReadOnlyList<TrackEnd> ends)
        {
            ITrackPath path = TrackPaths.Create(r.kind, r.size, ends[r.to].rise - ends[r.from].rise, r.lateral);
            return r.turn % 4 != 0 || r.shift != Vector2.zero ? new TransformedPath(path, r.turn, r.shift) : path;
        }

        /// <summary>Whether the piece has points (a switch, a junction or a crossover).</summary>
        public bool HasPoints
        {
            get
            {
                foreach (TrackRoute r in routes)
                    if (r.Points >= 0) return true;
                return false;
            }
        }

        /// <summary>Whether two routes of this piece share rails or bed (a train on one blocks the other).</summary>
        public bool Conflicts(int a, int b) => a != b && a >= 0 && a < routes.Length && (routes[a].conflicts & (1 << b)) != 0;

        /// <summary>Sets the data (used by the sample pieces menu).</summary>
        public void Set(TrackEnd[] ends, TrackRoute[] routes)
        {
            this.ends = ends ?? new TrackEnd[0];
            this.routes = routes ?? new TrackRoute[0];
        }
    }
}
