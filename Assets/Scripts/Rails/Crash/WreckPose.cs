using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// A derailed vehicle posed near the track (docs/TrainCollisions.md section 6.2): slewed, turned and tipped to a
    /// pose worked out once, eased into so it reads as motion. No physics.
    /// </summary>
    [AddComponentMenu("")]
    public class WreckPose : MonoBehaviour
    {
        public const float EaseSeconds = 0.4f;
        /// <summary>Tiles an overriding vehicle is lifted, as it ends up on its neighbour.</summary>
        public const float OverrideLift = 0.25f;
        /// <summary>The most a vehicle rolls where it stays on a deck (tunnel, bridge, embankment), in degrees.</summary>
        public const float DeckRoll = 20f;

        /// <summary>Where it was on the track, and where it ends up.</summary>
        public Pose From { get; private set; }
        public Pose Target { get; private set; }

        private float time;

        /// <summary>
        /// The pose a derailed vehicle ends up in, from its pose on the track and the point of the track under its
        /// middle.
        /// </summary>
        public static Pose TargetFor(RailNetwork network, RollingStock vehicle, Pose onTrack, TrackPosition under,
                                     DerailOutcome outcome)
        {
            float unit = network.World.VoxelSize;
            float side = outcome.Side, severity = outcome.Severity;
            bool over = outcome.Mode == DerailMode.Override;

            Vector3 position = onTrack.position +
                               onTrack.rotation * Vector3.right * (side * Mathf.Min(0.45f, 0.05f * severity) * unit);
            Quaternion yawed = Quaternion.AngleAxis(side * Mathf.Min(35f, 4f * severity), Vector3.up) * onTrack.rotation;
            float roll = outcome.Mode == DerailMode.Buckle
                ? Mathf.Min(25f, 3f * severity)
                : Mathf.Min(80f, 10f * severity);
            float pitch = over ? -Mathf.Min(20f, 3f * severity) : 0f; // nose up

            bool onDeck = OnDeck(network, under);
            if (onDeck) roll = Mathf.Min(roll, DeckRoll);
            // A positive turn about +Z tips the top to the left, so towards the side is its negative.
            Quaternion rotation = yawed * Quaternion.Euler(pitch, 0f, 0f) * Quaternion.AngleAxis(-side * roll, Vector3.forward);

            float ground = onTrack.position.y;
            if (!onDeck && TryHighestGround(network.World, vehicle.LocalBounds, position, yawed, out float highest))
                ground = highest;
            // The lowest corner of the tipped body rests on it.
            float lowest = float.PositiveInfinity;
            Bounds bounds = vehicle.LocalBounds;
            for (int i = 0; i < 8; i++) lowest = Mathf.Min(lowest, (rotation * Corner(bounds, i)).y);
            position.y = ground - lowest + (over ? OverrideLift * unit : 0f);
            return new Pose(position, rotation);
        }

        /// <summary>Whether the track there is in a tunnel, or on a bridge or an embankment.</summary>
        public static bool OnDeck(RailNetwork network, TrackPosition at)
        {
            Segment segment = at.Segment;
            if (segment == null || !segment.IsValid) return false;
            if (network.IsTunnel(segment)) return true;
            if (!network.TryGetComponent(out TrackStructures structures)) return false;
            TrackStructures.Built built = structures.Get(segment.Instance);
            if (built == null || built.Steps == null || built.Steps.Length == 0) return false;
            int step = Mathf.Clamp(Mathf.FloorToInt(at.S / segment.Length * built.Steps.Length), 0, built.Steps.Length - 1);
            return built.Steps[step] != TrackStructures.Support.None;
        }

        /// <summary>The highest of the ground under the four corners of a footprint; false off the map.</summary>
        public static bool TryHighestGround(VoxelWorld world, Bounds bounds, Vector3 position, Quaternion rotation,
                                            out float highest)
        {
            highest = float.NegativeInfinity;
            for (int i = 0; i < 4; i++)
            {
                var local = new Vector3((i & 1) == 0 ? bounds.min.x : bounds.max.x, 0f,
                                        (i & 2) == 0 ? bounds.min.z : bounds.max.z);
                if (TryGround(world, position + rotation * local, out float y)) highest = Mathf.Max(highest, y);
            }
            return !float.IsNegativeInfinity(highest);
        }

        /// <summary>The height of the terrain's surface under a world point; false off the map.</summary>
        public static bool TryGround(VoxelWorld world, Vector3 point, out float height)
        {
            height = 0f;
            Vector3 grid = world.transform.InverseTransformPoint(point) / world.VoxelSize;
            var column = new Vector2Int(Mathf.FloorToInt(grid.x), Mathf.FloorToInt(grid.z));
            VoxelTerrain block = world.BlockAtColumn(column, out int x, out int z);
            if (block == null) return false;
            float fx = grid.x - column.x, fz = grid.z - column.y;
            block.SampleTop(x, z, fx, fz, out float y, out _);
            height = block.transform.TransformPoint(new Vector3(x + fx, y, z + fz) * world.VoxelSize).y;
            return true;
        }

        /// <summary>Corner <paramref name="index"/> (0-7) of a box.</summary>
        public static Vector3 Corner(Bounds bounds, int index) => new Vector3(
            (index & 1) == 0 ? bounds.min.x : bounds.max.x,
            (index & 2) == 0 ? bounds.min.y : bounds.max.y,
            (index & 4) == 0 ? bounds.min.z : bounds.max.z);

        /// <summary>Starts easing from the pose on the track to the wrecked one.</summary>
        public void Begin(Pose from, Pose target)
        {
            From = from;
            Target = target;
            time = 0f;
            enabled = true;
        }

        /// <summary>Jumps to the end (the self-test, which has no frames).</summary>
        public void Finish()
        {
            time = EaseSeconds;
            Apply(1f);
        }

        private void Update()
        {
            time += Time.deltaTime;
            Apply(Mathf.Clamp01(time / EaseSeconds));
        }

        private void Apply(float t)
        {
            float k = t * t * (3f - 2f * t); // smoothstep
            transform.SetPositionAndRotation(Vector3.Lerp(From.position, Target.position, k),
                                             Quaternion.Slerp(From.rotation, Target.rotation, k));
            if (t >= 1f) enabled = false;
        }
    }
}
