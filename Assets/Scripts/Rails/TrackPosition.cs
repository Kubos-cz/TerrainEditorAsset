using UnityEngine;

namespace TerrainEditor
{
    /// <summary>A point on the track network with a direction of travel: a segment and the distance along it.</summary>
    public struct TrackPosition
    {
        public Segment Segment;
        /// <summary>Distance along the segment's path, 0 .. Length.</summary>
        public float S;
        /// <summary>+1 = towards s = Length, -1 = towards s = 0.</summary>
        public int Dir;

        /// <summary>False when empty, or once the piece under it is gone.</summary>
        public bool IsValid => Segment != null && Segment.IsValid;

        /// <summary>World position (only while <see cref="IsValid"/>).</summary>
        public Vector3 Position
        {
            get { Segment.Sample(S, out Vector3 p, out _); return p; }
        }

        /// <summary>World direction of travel (only while <see cref="IsValid"/>).</summary>
        public Vector3 Forward
        {
            get { Segment.Sample(S, out _, out Vector3 f); return Dir > 0 ? f : -f; }
        }

        /// <summary>The same point, heading the other way.</summary>
        public TrackPosition Reversed => new TrackPosition { Segment = Segment, S = S, Dir = -Dir };
    }
}

namespace TerrainEditor
{
    /// <summary>A segment travelled one way: +1 towards s = Length, -1 towards 0.</summary>
    public struct TrackStep : System.IEquatable<TrackStep>
    {
        public Segment Segment;
        public int Dir;

        public TrackStep(Segment segment, int dir)
        {
            Segment = segment;
            Dir = dir;
        }

        /// <summary>The same segment the other way.</summary>
        public TrackStep Reversed => new TrackStep(Segment, -Dir);

        /// <summary>The end the step leaves through (0 = s = 0, 1 = s = Length).</summary>
        public int ExitEnd => Dir > 0 ? 1 : 0;
        /// <summary>The end the step comes in through.</summary>
        public int EntryEnd => Dir > 0 ? 0 : 1;

        public bool Equals(TrackStep other) => Segment == other.Segment && Dir == other.Dir;
        public override bool Equals(object obj) => obj is TrackStep other && Equals(other);
        public override int GetHashCode() => (Segment != null ? Segment.GetHashCode() : 0) * 3 + Dir;
        public override string ToString() => $"{(Segment != null && Segment.Instance != null ? Segment.Instance.name : "?")}#{Segment?.Route}{(Dir > 0 ? "+" : "-")}";
    }
}
