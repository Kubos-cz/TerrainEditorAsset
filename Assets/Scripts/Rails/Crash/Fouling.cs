using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// The track a derailed vehicle fouls (docs/TrainCollisions.md section 6.2): every stretch of any track that
    /// passes under or right beside it where it came to rest.
    /// </summary>
    public static class Fouling
    {
        private const float Grow = 0.1f;      // tiles added round the vehicle's box
        private const float Reach = 4f;       // tiles from the vehicle's middle that track is looked at
        private const float Step = 0.125f;    // tiles between the points sampled
        private const float HeightBand = 1f;  // tiles above or below the vehicle's pivot

        public static void SpansFor(RailNetwork network, RollingStock vehicle, int index, List<BodySpan> result)
        {
            float unit = network.World.VoxelSize;
            Pose pose = vehicle.TryGetComponent(out WreckPose wreck)
                ? wreck.Target
                : new Pose(vehicle.transform.position, vehicle.transform.rotation);

            Bounds bounds = vehicle.LocalBounds;
            bounds.Expand(Grow * 2f * unit);
            var points = new List<Vector2>(8);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = pose.position + pose.rotation * WreckPose.Corner(bounds, i);
                points.Add(new Vector2(corner.x, corner.z));
            }
            List<Vector2> hull = Hull(points);
            Vector3 middle = pose.position + pose.rotation * bounds.center;

            foreach (Segment segment in network.Segments)
            {
                if (!segment.IsValid) continue;
                segment.Sample(segment.Length * 0.5f, out Vector3 half, out _);
                float far = (Reach + segment.Length * 0.5f) * unit;
                if ((half - middle).sqrMagnitude > far * far) continue;

                int steps = Mathf.Max(1, Mathf.CeilToInt(segment.Length / Step));
                float lo = 0f, hi = -1f; // the span being built
                for (int i = 0; i <= steps; i++)
                {
                    float s = segment.Length * i / steps;
                    segment.Sample(s, out Vector3 at, out _);
                    if (Mathf.Abs(at.y - pose.position.y) > HeightBand * unit || !Inside(hull, new Vector2(at.x, at.z)))
                        continue;
                    float from = Mathf.Max(0f, s - Step * 0.5f), to = Mathf.Min(segment.Length, s + Step * 0.5f);
                    if (hi >= 0f && from <= hi + 1e-3f) hi = to;
                    else
                    {
                        if (hi >= 0f) Add(result, segment, lo, hi, index);
                        lo = from;
                        hi = to;
                    }
                }
                if (hi >= 0f) Add(result, segment, lo, hi, index);
            }
        }

        private static void Add(List<BodySpan> result, Segment segment, float lo, float hi, int vehicle) =>
            result.Add(new BodySpan { Span = new ReserveSpan(segment, lo, hi), Vehicle = vehicle });

        private static float Turn(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

        /// <summary>The convex hull, anticlockwise (monotone chain).</summary>
        private static List<Vector2> Hull(List<Vector2> points)
        {
            points.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var hull = new List<Vector2>();
            for (int pass = 0; pass < 2; pass++)
            {
                int floor = hull.Count;
                for (int i = 0; i < points.Count; i++)
                {
                    Vector2 p = points[pass == 0 ? i : points.Count - 1 - i];
                    while (hull.Count >= floor + 2 && Turn(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 1e-7f)
                        hull.RemoveAt(hull.Count - 1);
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1); // the next chain starts with it
            }
            return hull;
        }

        private static bool Inside(List<Vector2> hull, Vector2 point)
        {
            for (int i = 0; i < hull.Count; i++)
                if (Turn(hull[i], hull[(i + 1) % hull.Count], point) < 0f) return false;
            return hull.Count > 2;
        }
    }
}
