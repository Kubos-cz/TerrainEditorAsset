using UnityEngine;

namespace TerrainEditor
{
    /// <summary>A track centreline on the face plane (y = 0), starting at the near (-Z) edge of the pivot tile.</summary>
    public interface ITrackPath
    {
        float Length { get; }
        /// <summary>Point and direction at distance <paramref name="s"/> along the centreline, in piece units.</summary>
        void Sample(float s, out Vector3 position, out Vector3 forward);
        /// <summary>Length of a line offset by <paramref name="across"/> (to the right) per unit of centreline length.</summary>
        float LengthScale(float across);
    }

    /// <summary>A straight line along +Z.</summary>
    public sealed class StraightPath : ITrackPath
    {
        public StraightPath(float length) { Length = length; }
        public float Length { get; }

        public void Sample(float s, out Vector3 position, out Vector3 forward)
        {
            position = new Vector3(0f, 0f, -0.5f + s);
            forward = Vector3.forward;
        }

        public float LengthScale(float across) => 1f;
    }

    /// <summary>Quarter circle turning right: from heading +Z at (0, -0.5) to heading +X at (R, R - 0.5).</summary>
    public sealed class CurvePath : ITrackPath
    {
        private readonly float radius;
        public CurvePath(float radius) { this.radius = radius; }
        public float Length => radius * Mathf.PI * 0.5f;

        public void Sample(float s, out Vector3 position, out Vector3 forward)
        {
            float t = s / radius;
            position = new Vector3(radius - radius * Mathf.Cos(t), 0f, -0.5f + radius * Mathf.Sin(t));
            forward = new Vector3(Mathf.Sin(t), 0f, Mathf.Cos(t));
        }

        public float LengthScale(float across) => (radius - across) / radius; // the right side is the inside
    }

    /// <summary>Quarter circle turning left: the mirror of <see cref="CurvePath"/>, ending heading -X at (-R, R - 0.5).</summary>
    public sealed class CurveLeftPath : ITrackPath
    {
        private readonly float radius;
        public CurveLeftPath(float radius) { this.radius = radius; }
        public float Length => radius * Mathf.PI * 0.5f;

        public void Sample(float s, out Vector3 position, out Vector3 forward)
        {
            float t = s / radius;
            position = new Vector3(-(radius - radius * Mathf.Cos(t)), 0f, -0.5f + radius * Mathf.Sin(t));
            forward = new Vector3(-Mathf.Sin(t), 0f, Mathf.Cos(t));
        }

        public float LengthScale(float across) => (radius + across) / radius; // the left side is the inside
    }

    /// <summary>
    /// An S-bend: two arcs of the same radius turning opposite ways, from (0, -0.5) heading +Z to
    /// (lateral, length - 0.5) heading +Z (docs/RailNetwork.md section 3.2). Positive lateral shifts to the right.
    /// </summary>
    public sealed class SCurvePath : ITrackPath
    {
        private readonly float forwardRun, lateral, radius, turn, sign;

        public SCurvePath(float length, float lateral)
        {
            forwardRun = length;
            this.lateral = lateral;
            sign = lateral < 0f ? -1f : 1f;
            float h = length * 0.5f, a = Mathf.Abs(lateral) * 0.5f;
            turn = 2f * Mathf.Atan2(a, h);
            radius = turn > 1e-6f ? h / Mathf.Sin(turn) : float.PositiveInfinity;
            Length = turn > 1e-6f ? 2f * radius * turn : length;
        }

        public float Length { get; }

        public void Sample(float s, out Vector3 position, out Vector3 forward)
        {
            s = Mathf.Clamp(s, 0f, Length);
            if (turn <= 1e-6f)
            {
                position = new Vector3(0f, 0f, -0.5f + s);
                forward = Vector3.forward;
                return;
            }
            if (s <= Length * 0.5f)
            {
                First(s, out position, out forward);
                return;
            }
            // The second arc is the first turned half round the midpoint.
            First(Length - s, out Vector3 p, out Vector3 f);
            var middle = new Vector3(lateral * 0.5f, 0f, -0.5f + forwardRun * 0.5f);
            position = 2f * middle - p;
            forward = f;
        }

        private void First(float s, out Vector3 position, out Vector3 forward)
        {
            float t = s / radius;
            position = new Vector3(sign * (radius - radius * Mathf.Cos(t)), 0f, -0.5f + radius * Mathf.Sin(t));
            forward = new Vector3(sign * Mathf.Sin(t), 0f, Mathf.Cos(t));
        }

        public float LengthScale(float across) => 1f; // the two arcs' changes cancel over the piece
    }

    /// <summary>
    /// Another path turned by quarter turns (with <see cref="TrackPaths.Rotate"/>) and then shifted, in piece
    /// units: the crossing's second route and the crossover's second straight.
    /// </summary>
    public sealed class TransformedPath : ITrackPath
    {
        private readonly ITrackPath inner;
        private readonly int turn;
        private readonly Vector2 shift;

        public TransformedPath(ITrackPath inner, int turn, Vector2 shift)
        {
            this.inner = inner;
            this.turn = turn;
            this.shift = shift;
        }

        public float Length => inner.Length;

        public void Sample(float s, out Vector3 position, out Vector3 forward)
        {
            inner.Sample(s, out Vector3 p, out Vector3 f);
            Vector2 q = TrackPaths.Rotate(new Vector2(p.x, p.z), turn) + shift;
            Vector2 g = TrackPaths.Rotate(new Vector2(f.x, f.z), turn);
            position = new Vector3(q.x, p.y, q.y);
            forward = new Vector3(g.x, f.y, g.y);
        }

        public float LengthScale(float across) => inner.LengthScale(across);
    }

    /// <summary>A straight line along +Z that climbs <c>rise</c> voxels evenly over its length.</summary>
    public sealed class RampPath : ITrackPath
    {
        private readonly float rise;
        public RampPath(float length, float rise)
        {
            Length = length;
            this.rise = rise;
        }

        /// <summary>The horizontal length: distances along a ramp are measured on the ground.</summary>
        public float Length { get; }

        public void Sample(float s, out Vector3 position, out Vector3 forward)
        {
            position = new Vector3(0f, rise * s / Length, -0.5f + s);
            forward = new Vector3(0f, rise / Length, 1f).normalized;
        }

        public float LengthScale(float across) => 1f;
    }

    /// <summary>The kinds of path a track route can follow. Saved as numbers: add new ones at the end.</summary>
    public enum TrackPathKind { Straight, CurveRight, Ramp, CurveLeft, SCurve }

    /// <summary>Making paths and turning piece-unit points.</summary>
    public static class TrackPaths
    {
        /// <summary>
        /// A path of a kind; <paramref name="size"/> is the length of a straight or ramp, or the radius of a curve.
        /// <paramref name="rise"/> (voxels) is how far a ramp climbs; <paramref name="lateral"/> (tiles, + right) is
        /// how far an S-curve shifts sideways.
        /// </summary>
        public static ITrackPath Create(TrackPathKind kind, float size, float rise = 0f, float lateral = 0f)
        {
            switch (kind)
            {
                case TrackPathKind.CurveRight: return new CurvePath(size);
                case TrackPathKind.CurveLeft: return new CurveLeftPath(size);
                case TrackPathKind.SCurve: return new SCurvePath(size, lateral);
                case TrackPathKind.Ramp: return new RampPath(size, rise);
                default: return new StraightPath(size);
            }
        }

        /// <summary>Whether a kind bends (curves either way and the S-curve).</summary>
        public static bool IsCurve(TrackPathKind kind) =>
            kind == TrackPathKind.CurveRight || kind == TrackPathKind.CurveLeft || kind == TrackPathKind.SCurve;

        /// <summary>
        /// Turns a piece-unit offset by quarter turns, like <see cref="VoxelPlaceable.RotateCell"/>:
        /// (x, y) becomes (y, -x) per turn.
        /// </summary>
        public static Vector2 Rotate(Vector2 v, int quarterTurns)
        {
            switch (((quarterTurns % 4) + 4) % 4)
            {
                case 1: return new Vector2(v.y, -v.x);
                case 2: return new Vector2(-v.x, -v.y);
                case 3: return new Vector2(-v.y, v.x);
                default: return v;
            }
        }
    }
}
