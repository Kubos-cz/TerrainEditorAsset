using System.Collections.Generic;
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

        private float time, duration = EaseSeconds;

        /// <summary>
        /// The pose a derailed vehicle ends up in, from its pose on the track and the point of the track under its
        /// middle.
        /// </summary>
        public static Pose TargetFor(RailNetwork network, RollingStock vehicle, Pose onTrack, TrackPosition under,
                                     DerailOutcome outcome) => TargetFor(network, vehicle, onTrack, under, outcome, 1f, 0f);

        /// <summary>
        /// The pose, with its yaw scaled by <paramref name="yawScale"/> and its slew grown by <paramref name="extraShift"/>
        /// tiles (the tries of <see cref="Place"/>). docs/CrashV2.md 4.6: an override is lifted only onto a vehicle still on
        /// the rails, by that vehicle's height; it rests on the ground under its corners (the deck only where a corner is
        /// over it), fitted to the slope there.
        /// </summary>
        public static Pose TargetFor(RailNetwork network, RollingStock vehicle, Pose onTrack, TrackPosition under,
                                     DerailOutcome outcome, float yawScale, float extraShift)
        {
            float unit = network.World.VoxelSize;
            float side = outcome.Side, severity = outcome.Severity;
            Vector3 right = onTrack.rotation * Vector3.right;
            Vector3 position = onTrack.position + right * (side * (Mathf.Min(0.45f, 0.05f * severity) + extraShift) * unit);
            Quaternion yawed = Quaternion.AngleAxis(side * Mathf.Min(35f, 4f * severity) * yawScale, Vector3.up) * onTrack.rotation;
            float roll = outcome.Mode == DerailMode.Buckle
                ? Mathf.Min(25f, 3f * severity)
                : Mathf.Min(80f, 10f * severity);

            // Climbing: its end goes up onto the one it climbed, if that is still on the rails there; the body pitches to it.
            float pitch = 0f;
            Bounds bounds = vehicle.LocalBounds;
            if (outcome.Mode == DerailMode.Override && outcome.Climbed != null && !outcome.Climbed.OffTrack)
            {
                Bounds climbed = outcome.Climbed.LocalBounds;
                float top = outcome.Climbed.transform.TransformPoint(new Vector3(0f, climbed.max.y, 0f)).y - onTrack.position.y;
                float length = Mathf.Max(0.1f, bounds.size.z);
                pitch = -outcome.ClimbEnd * Mathf.Asin(Mathf.Clamp(top / length, 0f, 0.6f)) * Mathf.Rad2Deg;
            }

            bool onDeck = OnDeck(network, under);
            if (onDeck) roll = Mathf.Min(roll, DeckRoll);
            // A positive turn about +Z tips the top to the left, so towards the side is its negative.
            Quaternion rotation = yawed * Quaternion.Euler(pitch, 0f, 0f) * Quaternion.AngleAxis(-side * roll, Vector3.forward);
            // On open ground it lies with the slope under it (the plane through the three highest corners of its footprint).
            if (!onDeck && TryGroundTilt(network.World, bounds, position, yawed, out Quaternion tilt)) rotation = tilt * rotation;

            position.y = RestHeight(network, vehicle, position, rotation, onTrack, onDeck, network.IsTunnel(under.Segment));
            return new Pose(position, rotation);
        }

        /// <summary>Tiles either side of the track's middle a deck (bridge, embankment) carries a corner.</summary>
        public const float DeckHalfWidth = 0.6f;

        /// <summary>
        /// What is under a point beside a derailed vehicle's track: the deck's top while it is over the deck (in a tunnel,
        /// always), else the terrain's surface.
        /// </summary>
        public static float SupportUnder(RailNetwork network, Pose onTrack, bool onDeck, bool tunnel, Vector3 point)
        {
            float unit = network.World.VoxelSize;
            if (onDeck)
            {
                float across = Mathf.Abs(Vector3.Dot(point - onTrack.position, onTrack.rotation * Vector3.right));
                if (tunnel || across <= DeckHalfWidth * unit) return onTrack.position.y;
            }
            return TryGround(network.World, point, out float g) ? g : onTrack.position.y;
        }

        /// <summary>
        /// The height to put a body at so that its lowest point, over what is under each, just touches: the corners of its
        /// shape's slices, not of its bounds (tipped over, the corner of the bounds is often empty air beside the bogies).
        /// </summary>
        private static float RestHeight(RailNetwork network, RollingStock vehicle, Vector3 position, Quaternion rotation, Pose onTrack,
                                        bool onDeck, bool tunnel)
        {
            float y = float.NegativeInfinity;
            foreach (var (offset, low) in Underside(vehicle, rotation, network.World.VoxelSize))
            {
                float support = SupportUnder(network, onTrack, onDeck, tunnel, position + offset);
                y = Mathf.Max(y, support - low);
            }
            return float.IsNegativeInfinity(y) ? position.y : y;
        }

        /// <summary>
        /// Its underside when turned by <paramref name="rotation"/>: the lowest point of its model's cells (their bottom
        /// faces' middles) in each texel-wide column, as an offset across the ground and a height, from its origin.
        /// </summary>
        public static List<(Vector3 offset, float low)> Underside(RollingStock vehicle, Quaternion rotation, float unit)
        {
            var result = new List<(Vector3, float)>();
            IEnumerable<Vector3Int> cells = null;
            if (vehicle.TryGetComponent(out VehicleDamage damage) && damage.CellCount > 0) cells = damage.Cells.Keys;
            else if (vehicle.voxelGrid != null && vehicle.voxelGrid.cells != null && vehicle.voxelGrid.cells.Length > 0) cells = vehicle.voxelGrid.cells;
            Transform model = vehicle.transform.Find("Body");
            if (cells == null || model == null)
            {
                Bounds bounds = vehicle.LocalBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = rotation * Corner(bounds, i);
                    result.Add((new Vector3(c.x, 0f, c.z), c.y));
                }
                return result;
            }
            Matrix4x4 toVehicle = vehicle.transform.worldToLocalMatrix * model.localToWorldMatrix;
            float cell = VoxelMesher.Texel * unit; // a texel: a coarser column can straddle a step in the ground
            var columns = new Dictionary<(int, int), Vector3>();
            foreach (Vector3Int c in cells)
            {
                Vector3 p = rotation * toVehicle.MultiplyPoint3x4((c + new Vector3(0.5f, 0f, 0.5f)) * VoxelMesher.Texel);
                var key = (Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.z / cell));
                if (!columns.TryGetValue(key, out Vector3 was) || p.y < was.y) columns[key] = p;
            }
            foreach (Vector3 p in columns.Values) result.Add((new Vector3(p.x, 0f, p.z), p.y));
            return result;
        }

        /// <summary>The turn that lays a footprint on the plane through the three highest of the ground under its corners
        /// (at most 30 degrees); false off the map.</summary>
        public static bool TryGroundTilt(VoxelWorld world, Bounds bounds, Vector3 position, Quaternion yaw, out Quaternion tilt)
        {
            tilt = Quaternion.identity;
            var corners = new Vector3[4];
            for (int i = 0; i < 4; i++)
            {
                var local = new Vector3((i & 1) == 0 ? bounds.min.x : bounds.max.x, 0f, (i & 2) == 0 ? bounds.min.z : bounds.max.z);
                Vector3 p = position + yaw * local;
                if (!TryGround(world, p, out float g)) return false;
                corners[i] = new Vector3(p.x, g, p.z);
            }
            // Leave out the lowest: the body rests on the other three.
            int low = 0;
            for (int i = 1; i < 4; i++) if (corners[i].y < corners[low].y) low = i;
            var three = new Vector3[3];
            for (int i = 0, k = 0; i < 4; i++) if (i != low) three[k++] = corners[i];
            Vector3 normal = Vector3.Cross(three[1] - three[0], three[2] - three[0]);
            if (normal.sqrMagnitude < 1e-8f) return false;
            normal.Normalize();
            if (normal.y < 0f) normal = -normal;
            if (Vector3.Angle(normal, Vector3.up) > 30f) normal = Vector3.RotateTowards(Vector3.up, normal, 30f * Mathf.Deg2Rad, 0f);
            tilt = Quaternion.FromToRotation(Vector3.up, normal);
            return true;
        }

        /// <summary>
        /// The pose a derailed vehicle is posed into (docs/CrashV2.md 4.6, not inside another): its <see cref="TargetFor"/>
        /// pose, checked against the vehicles near (posed ones where they are going, the rest where they are); on an overlap,
        /// less yaw and more slew away from it, up to 4 tries; then lifted onto what it overlaps.
        /// </summary>
        public static Pose Place(RailNetwork network, RollingStock vehicle, Pose onTrack, TrackPosition under, DerailOutcome outcome)
        {
            var others = new List<(RollingStock v, Pose pose)>();
            float reach = 4f * network.World.VoxelSize;
            foreach (TrainController train in TrainController.All)
            {
                if (train == null || train.Network != network) continue;
                foreach (RollingStock o in train.Vehicles)
                {
                    if (o == null || o == vehicle || (o.transform.position - onTrack.position).sqrMagnitude > reach * reach) continue;
                    Pose at = o.TryGetComponent(out WreckPose posed) && posed.enabled ? posed.Target : new Pose(o.transform.position, o.transform.rotation);
                    others.Add((o, at));
                }
            }
            List<(Vector3 centre, Vector3 size)> mine = WreckSimulator.ShapeBoxes(vehicle);
            Pose target = TargetFor(network, vehicle, onTrack, under, outcome);
            float yawScale = 1f, shift = 0f;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                (RollingStock v, Pose pose) hit = default;
                foreach (var o in others)
                    if (Overlaps(mine, target, WreckSimulator.ShapeBoxes(o.v), o.pose)) { hit = o; break; }
                if (hit.v == null) return target;
                if (attempt == 4)
                {
                    // Out of tries: it rests on top of the one it overlaps.
                    Bounds b = hit.v.LocalBounds;
                    float top = hit.pose.position.y + (hit.pose.rotation * new Vector3(0f, b.max.y, 0f)).y;
                    float lowest = float.PositiveInfinity;
                    for (int i = 0; i < 8; i++) lowest = Mathf.Min(lowest, (target.rotation * Corner(vehicle.LocalBounds, i)).y);
                    target.position.y = Mathf.Max(target.position.y, top - lowest);
                    PlacedOnTop++;
                    return target;
                }
                // Away from it: more slew to its far side, less yaw.
                Vector3 away = target.position - hit.pose.position;
                float sideOf = Vector3.Dot(away, onTrack.rotation * Vector3.right);
                DerailOutcome tried = outcome;
                if (Mathf.Abs(sideOf) > 1e-3f) tried.Side = sideOf > 0f ? 1 : -1;
                yawScale *= 0.5f;
                shift += 0.15f;
                target = TargetFor(network, vehicle, onTrack, under, tried, yawScale, shift);
                Retries++;
            }
            return target;
        }

        /// <summary>Tries <see cref="Place"/> made, and how many vehicles it put on top of another (for the self-test).</summary>
        public static int Retries, PlacedOnTop;

        /// <summary>Whether two sets of boxes (in their vehicles' frames) overlap at the given poses, by a sample of points.</summary>
        public static bool Overlaps(List<(Vector3 centre, Vector3 size)> a, Pose poseA, List<(Vector3 centre, Vector3 size)> b, Pose poseB)
        {
            Quaternion toB = Quaternion.Inverse(poseB.rotation);
            int inside = 0, total = 0;
            foreach (var box in a)
                for (int x = 0; x < 3; x++)
                for (int y = 0; y < 3; y++)
                for (int z = 0; z < 3; z++)
                {
                    var local = box.centre + Vector3.Scale(box.size, new Vector3(x - 1, y - 1, z - 1) * (1f / 3f));
                    Vector3 inB = toB * (poseA.position + poseA.rotation * local - poseB.position);
                    total++;
                    foreach (var other in b)
                    {
                        Vector3 d = inB - other.centre;
                        if (Mathf.Abs(d.x) < other.size.x * 0.5f && Mathf.Abs(d.y) < other.size.y * 0.5f && Mathf.Abs(d.z) < other.size.z * 0.5f)
                        {
                            inside++;
                            break;
                        }
                    }
                }
            return total > 0 && inside > 0.03f * total;
        }

        /// <summary>
        /// A frozen wreck still more than <paramref name="gap"/> above what is under it is lowered onto it, keeping its turn
        /// (docs/CrashV2.md 4.6). True if it moved.
        /// </summary>
        public static bool Lower(RailNetwork network, RollingStock vehicle, float gap) => Lower(network, vehicle, gap, null);

        /// <summary>
        /// As <see cref="Lower(RailNetwork, RollingStock, float)"/>, over what <paramref name="support"/> has under a point
        /// (a bridge's or an embankment's deck where the vehicle is over it), the terrain where it is null.
        /// </summary>
        public static bool Lower(RailNetwork network, RollingStock vehicle, float gap, System.Func<Vector3, float?> support)
        {
            Transform t = vehicle.transform;
            float need = float.NegativeInfinity;
            foreach (var (offset, low) in Underside(vehicle, t.rotation, network.World.VoxelSize))
            {
                Vector3 c = t.position + offset + new Vector3(0f, low, 0f);
                float? under = support?.Invoke(c);
                float g;
                if (under.HasValue) g = under.Value;
                else if (!TryGround(network.World, c, out g)) return false;
                need = Mathf.Max(need, g - c.y); // negative: how far its lowest point is above the ground
            }
            if (float.IsNegativeInfinity(need)) return false;
            if (-need <= gap) return false;
            t.position += new Vector3(0f, need, 0f);
            return true;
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

        // What it was placed from, so that it can be placed again when what it climbed leaves the rails.
        private RailNetwork placedOn;
        private Pose placedFrom;
        private TrackPosition placedUnder;
        private DerailOutcome placedOutcome;

        /// <summary>Notes what <see cref="Place"/> was given for it.</summary>
        public void Remember(RailNetwork network, Pose onTrack, TrackPosition under, DerailOutcome outcome)
        {
            placedOn = network;
            placedFrom = onTrack;
            placedUnder = under;
            placedOutcome = outcome;
        }

        /// <summary>
        /// <paramref name="leaving"/> has left the rails: a posed vehicle that climbed onto it would be left resting on air,
        /// so it is placed again (now on the ground) and moves there from where it is.
        /// </summary>
        public static void Reseat(RailNetwork network, RollingStock leaving)
        {
            foreach (TrainController train in TrainController.All)
            {
                if (train == null || train.Network != network) continue;
                foreach (RollingStock v in train.Vehicles)
                {
                    if (v == null || v == leaving || !v.TryGetComponent(out WreckPose pose) || pose.placedOn != network) continue;
                    if (pose.placedOutcome.Mode != DerailMode.Override || pose.placedOutcome.Climbed != leaving) continue;
                    pose.placedOutcome.Climbed = null;
                    Pose target = Place(network, v, pose.placedFrom, pose.placedUnder, pose.placedOutcome);
                    pose.Begin(new Pose(v.transform.position, v.transform.rotation), target);
                    Reseated++;
                }
            }
        }

        /// <summary>
        /// Its model was drawn again (the crumple goes on after it left the rails, and can bulge its underside): lifted out
        /// of what is under it, if it now reaches into it. Never lowered, so that one resting on another stays there.
        /// </summary>
        public void Reground()
        {
            if (placedOn == null) return;
            bool onDeck = OnDeck(placedOn, placedUnder), tunnel = placedOn.IsTunnel(placedUnder.Segment);
            Pose target = Target;
            float rest = RestHeight(placedOn, GetComponent<RollingStock>(), target.position, target.rotation, placedFrom, onDeck, tunnel);
            float rise = rest - target.position.y;
            if (rise <= 1e-4f) return;
            target.position.y = rest;
            Target = target;
            if (!enabled) transform.position += new Vector3(0f, rise, 0f);
            Regrounded++;
        }

        /// <summary>Posed vehicles lifted when their model was drawn again (for the self-test).</summary>
        public static int Regrounded;

        /// <summary>Posed vehicles placed again because what they climbed left the rails (for the self-test).</summary>
        public static int Reseated;

        /// <summary>Starts easing from the pose on the track to the wrecked one.</summary>
        public void Begin(Pose from, Pose target) => Begin(from, target, Vector3.zero);

        /// <summary>
        /// Starts its motion from the pose on the track to the wrecked one (docs/CrashV2.md 4.6): leaving at the speed it
        /// had, slowing evenly to a stop there, so a fast car slides and a slow one tips over in place; at most 1 s.
        /// </summary>
        public void Begin(Pose from, Pose target, Vector3 velocity)
        {
            From = from;
            Target = target;
            time = 0f;
            float distance = Vector3.Distance(from.position, target.position);
            float speed = new Vector2(velocity.x, velocity.z).magnitude;
            // Even slowing from speed v over the distance d takes 2d / v.
            duration = speed > 1e-3f ? Mathf.Clamp(2f * distance / speed, 0.25f, 1f) : EaseSeconds;
            enabled = true;
        }

        /// <summary>Jumps to the end (the self-test, which has no frames).</summary>
        public void Finish()
        {
            time = duration;
            Apply(1f);
        }

        private void Update()
        {
            time += Time.deltaTime;
            Apply(Mathf.Clamp01(time / duration));
        }

        private void Apply(float t)
        {
            float k = 1f - (1f - t) * (1f - t); // slowing evenly from its speed to a stop
            transform.SetPositionAndRotation(Vector3.Lerp(From.position, Target.position, k),
                                             Quaternion.Slerp(From.rotation, Target.rotation, k));
            if (t >= 1f) enabled = false;
        }
    }
}
