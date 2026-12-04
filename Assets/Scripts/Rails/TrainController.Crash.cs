using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>Where one of a train's vehicles sits in a <see cref="CrashChain"/>.</summary>
    public struct CrashVehicle
    {
        public int ChainIndex;
        public int Vehicle;
        /// <summary>Whether the vehicle's A end (+Z) is its +x end in the chain.</summary>
        public bool AIsFront;
    }

    /// <summary>
    /// A train in a collision (docs/TrainCollisions.md section 6.1): where its body is, bumping, taking the damage
    /// and becoming a crashed train, which stays where it is until it is deleted.
    /// </summary>
    public partial class TrainController
    {
        /// <summary>Tiles between the points tested when checking that track is free of other trains.</summary>
        private const float OccupiedSample = 0.25f;

        private readonly List<BodySpan> bodyBuffer = new List<BodySpan>();
        private bool contactHold; // touching a train ahead: no room to move while it lasts

        /// <summary>True while the engine end is the leading end.</summary>
        internal bool EngineLeads => engineLeads;

        /// <summary>In a crash: running through it (<see cref="TrainState.Crashing"/>) or over (<see cref="TrainState.Crashed"/>).</summary>
        public bool IsCrashed => State == TrainState.Crashed || State == TrainState.Crashing;

        // While a crash plays, the path is extended ahead by this much and every offset along it grows by it; a vehicle
        // shoved along the rails by the crash timeline is that much ahead of where its place in the consist is.
        private float crashShift;

        /// <summary>A bogie's offset behind the front, with the crash's shifts.</summary>
        private float Offset(float behindFront, RollingStock vehicle) => behindFront + crashShift - vehicle.RailShift;

        private readonly List<GameObject> crashObjects = new List<GameObject>();
        private readonly Dictionary<RollingStock, CrashDebris> debrisOf = new Dictionary<RollingStock, CrashDebris>();

        /// <summary>A vehicle's damage model, made from its grid the first time (null if it has none).</summary>
        private VehicleDamage DamageOf(RollingStock vehicle, int seed)
        {
            if (vehicle == null || vehicle.voxelGrid == null) return null;
            if (vehicle.TryGetComponent(out VehicleDamage damage)) return damage;
            damage = vehicle.gameObject.AddComponent<VehicleDamage>();
            if (damage.Setup(vehicle, seed))
            {
                // What comes off flies when the model is drawn without it.
                damage.Drawn = d => EmitDebris(vehicle, d, seed, 0f, d.Along);
                return damage;
            }
            Destroy(damage);
            return null;
        }

        private static int HashOf(int a, int b, int c)
        {
            unchecked
            {
                uint h = (uint)a * 374761393u + (uint)b * 668265263u + (uint)c * 2147483647u;
                h = (h ^ (h >> 13)) * 1274126177u;
                return (int)(h ^ (h >> 16));
            }
        }

        private static float UnitOf(int hash) => (hash & 0xFFFFFF) / (float)0x1000000;

        private static readonly Vector3Int[] CellNeighbours =
            { Vector3Int.right, Vector3Int.left, Vector3Int.up, Vector3Int.down, Vector3Int.forward, Vector3Int.back };

        /// <summary>
        /// Sends what came off a vehicle flying (docs/CrashCrumple.md section 4): the cells are grouped into pieces of one to
        /// four cubes that spray out of where they broke, fast on a hard hit, a few as fliers, tumbling. Every random is
        /// hashed from the seed and the cell, so a crash always sprays the same. At most 400 cubes a vehicle.
        /// </summary>
        internal void EmitDebris(RollingStock vehicle, VehicleDamage damage, int seed, float outward, Vector3 along)
        {
            List<VehicleDamage.Piece> loose = damage.TakeLoose();
            if (loose.Count == 0) return;
            VoxelWorld world = Network.World;
            if (!debrisOf.TryGetValue(vehicle, out CrashDebris debris) || debris == null)
            {
                var holder = new GameObject($"{TrainName} debris");
                holder.transform.SetParent(world.transform, false);
                debris = holder.AddComponent<CrashDebris>();
                debris.Setup(world, vehicle.GetComponentInChildren<MeshRenderer>().sharedMaterial, damage.PaletteCount);
                crashObjects.Add(holder);
                debrisOf[vehicle] = debris;
            }
            Transform t = vehicle.transform;
            float texel = VoxelMesher.Texel;
            var byCell = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < loose.Count; i++) byCell[loose[i].Cell] = i;
            var taken = new bool[loose.Count];
            float unit = world.VoxelSize;
            for (int i = 0; i < loose.Count; i++)
            {
                if (taken[i]) continue;
                VehicleDamage.Piece first = loose[i];
                int salt = HashOf(seed, first.Cell.x * 131 + first.Cell.y, first.Cell.z);
                float R(int k) => UnitOf(HashOf(salt, k, 7));
                // 60 % single cubes, 30 % pairs, 10 % three or four.
                float pick = R(1);
                int size = pick < 0.6f ? 1 : pick < 0.9f ? 2 : 3 + (R(2) < 0.5f ? 0 : 1);
                var group = new List<int> { i };
                taken[i] = true;
                for (int g = 0; g < group.Count && group.Count < size; g++)
                    foreach (Vector3Int n in CellNeighbours)
                        if (group.Count < size && byCell.TryGetValue(loose[group[g]].Cell + n, out int j) && !taken[j])
                        {
                            taken[j] = true;
                            group.Add(j);
                        }

                // Its centre, and each cube from it.
                Vector3 centreCell = Vector3.zero;
                foreach (int k in group) centreCell += (Vector3)loose[k].Cell + new Vector3(0.5f, 0.5f, 0.5f);
                centreCell /= group.Count;
                var offsets = new Vector3[group.Count];
                var colours = new int[group.Count];
                for (int k = 0; k < group.Count; k++)
                {
                    offsets[k] = ((Vector3)loose[group[k]].Cell + new Vector3(0.5f, 0.5f, 0.5f) - centreCell) * texel;
                    colours[k] = loose[group[k]].Colour;
                }
                Vector3 at = t.TransformPoint(centreCell * texel);

                // Speed follows the hit; a few pieces are fliers. Out of its end, sideways towards its side, and up.
                float tilesPerSecond = first.End != 0 ? first.Speed / CrashConstants.MetresPerTile : first.Speed / Mathf.Max(0.01f, unit);
                float speed = Mathf.Clamp(CrashConstants.SprayScale * tilesPerSecond, 0.6f, 2.5f) * (0.5f + 0.8f * R(3));
                if (R(4) < CrashConstants.FlierShare) speed *= 2f + 0.8f * R(5);
                float side = centreCell.x < 0f ? -1f : 1f;
                Vector3 direction;
                if (first.Out != Vector3.zero)
                    direction = t.TransformDirection(first.Out) * (0.5f + 0.5f * R(6)) + Vector3.up * (0.4f + 0.8f * R(7)) +
                                t.right * ((R(8) - 0.5f) * 0.6f);
                else
                {
                    // Out to its side, but at any angle round: a bit along the car either way, never in neat lines.
                    Vector3 flat = t.right * (side * (0.4f + 0.6f * R(6))) +
                                   t.forward * ((first.End != 0 ? first.End : outward) * (-0.4f + 1.0f * R(8)));
                    direction = Quaternion.AngleAxis((R(15) - 0.5f) * 70f, Vector3.up) * flat + Vector3.up * (0.6f + 1.0f * R(7));
                }
                Vector3 axis = new Vector3(R(9) - 0.5f, R(10) - 0.5f, R(11) - 0.5f);
                bool chunk = group.Count > 1;
                var motion = new CrashDebris.Motion
                {
                    Velocity = along + direction * (speed * unit),
                    Spin = chunk && axis != Vector3.zero ? axis.normalized * (3f + 7f * R(12)) : Vector3.zero,
                    Drag = chunk ? 0.6f : 1.5f,
                    Bounce = -(0.2f + 0.25f * R(13)),
                    Friction = 0.5f + 0.25f * R(14),
                };
                if (!debris.AddPiece(at, t.rotation, offsets, colours, motion)) break;
            }
            debris.Step(0f); // drawn once
        }

        /// <summary>The crush of one end of a vehicle has grown: it crumples now, and the pieces fly off that end.</summary>
        internal void CrushEvent(int index, int endA, float depth, float shortening, float speed, float within, int seed, Vector3 along)
        {
            RollingStock vehicle = vehicles[index];
            VehicleDamage damage = DamageOf(vehicle, seed * 31 + index);
            if (damage == null) return;
            damage.Along = along;
            damage.SetTarget(endA, depth, shortening, speed, within);
        }

        /// <summary>The run has an end of vehicle <paramref name="index"/> shortened by <paramref name="texels"/> now.</summary>
        internal void ShortenEvent(int index, int endA, float texels, int seed)
        {
            if (texels < 1f) return;
            VehicleDamage damage = DamageOf(vehicles[index], seed * 31 + index);
            if (damage != null) damage.SetShortening(endA, texels);
        }

        /// <summary>An override: the vehicle <paramref name="index"/> is climbed over at its end A (+1) or B, or climbs.</summary>
        internal void SetRole(int index, int endA, int role)
        {
            VehicleDamage damage = DamageOf(vehicles[index], 0);
            if (damage != null) damage.SetRole(endA, role);
        }

        /// <summary>A car folds in the middle (the force through it passed the kink threshold).</summary>
        internal void KinkEvent(int index, int seed, Vector3 along)
        {
            VehicleDamage damage = DamageOf(vehicles[index], seed * 31 + index);
            if (damage == null) return;
            damage.Along = along;
            damage.Kink(Hash01(seed, index) < 0.5f ? -1 : 1);
        }

        private static float Hash01(int a, int b) => ((a * 73856093 ^ b * 19349663) & 0xFFFF) / 65536f;

        /// <summary>Lets the crumple of every model go on by <paramref name="dt"/> seconds.</summary>
        internal void AdvanceDamage(float dt)
        {
            foreach (RollingStock vehicle in vehicles)
                if (vehicle != null && vehicle.TryGetComponent(out VehicleDamage damage)) damage.Advance(dt);
        }

        /// <summary>A vehicle is destroyed: it breaks up now.</summary>
        internal void BreakVehicle(int index, int seed, Vector3 along)
        {
            RollingStock vehicle = vehicles[index];
            VehicleDamage damage = DamageOf(vehicle, seed * 31 + index);
            if (damage == null) return;
            damage.Along = along;
            damage.BreakUp();
        }

        /// <summary>A thrown vehicle hit the ground hard: a dent there and a few cubes off.</summary>
        internal void GroundHit(RollingStock vehicle, Vector3 worldPoint, Vector3 worldNormal, float speed)
        {
            VehicleDamage damage = DamageOf(vehicle, vehicle.GetHashCode());
            if (damage == null) return;
            Vector3 local = vehicle.transform.InverseTransformPoint(worldPoint);
            damage.Along = vehicle.TryGetComponent(out Rigidbody body) ? body.linearVelocity * 0.5f : Vector3.zero;
            damage.CrumpleAt(local, vehicle.transform.InverseTransformDirection(worldNormal),
                             Mathf.Clamp(Mathf.RoundToInt(speed), 1, 3), 3, speed);
        }

        /// <summary>The crash is over: every model is drawn as it ends up (nothing is left to show later).</summary>
        internal void FlushDamage()
        {
            foreach (RollingStock vehicle in vehicles)
                if (vehicle != null && vehicle.TryGetComponent(out VehicleDamage damage)) damage.FlushNow();
        }

        /// <summary>Removes the debris of this train's crashes.</summary>
        internal void ClearCrashObjects()
        {
            foreach (GameObject debris in crashObjects)
                if (debris != null) DestroySafe(debris);
            crashObjects.Clear();
            debrisOf.Clear();
        }

        /// <summary>The debris a vehicle has shed, or null.</summary>
        public CrashDebris DebrisOf(RollingStock vehicle) => debrisOf.TryGetValue(vehicle, out CrashDebris d) ? d : null;

        /// <summary>The debris objects of this train (for the self-test).</summary>
        public IReadOnlyList<GameObject> CrashObjects => crashObjects;

        /// <summary>The room to the train ahead: the follow gap, or none while touching it.</summary>
        private float CloseRoom => contactHold ? 0f : followRoom;

        /// <summary>The track under the vehicles' bodies, coupler face to coupler face.</summary>
        public void BodySpans(List<BodySpan> result)
        {
            result.Clear();
            EnsureConsist();
            if (Network == null || !Front.IsValid) return;
            for (int i = 0; i < vehicles.Count; i++)
            {
                RollingStock vehicle = vehicles[i];
                if (vehicle == null || vehicle.OffTrack) continue;
                float a = Offset(FromFront(aBogie[i]), vehicle), b = Offset(FromFront(bBogie[i]), vehicle);
                AddSpansBetween(Mathf.Min(a, b) - vehicle.Overhang, Mathf.Max(a, b) + vehicle.Overhang, i, result);
            }
        }

        /// <summary>
        /// The track between two offsets behind the front: back along the occupied path and, for a negative offset
        /// (the leading overhang), ahead of the front.
        /// </summary>
        private void AddSpansBetween(float from, float to, int vehicle, List<BodySpan> result)
        {
            if (from < 0f)
            {
                float near = Mathf.Max(0f, -to), far = -from; // distances ahead of the front
                WalkAhead(far, aheadBuffer);
                foreach (AheadStep a in aheadBuffer)
                {
                    float lo = Mathf.Max(near, a.Start), hi = Mathf.Min(far, a.Start + a.Length);
                    if (hi <= lo) continue;
                    var span = new ReserveSpan(a.Step.Segment, a.From + a.Step.Dir * (lo - a.Start),
                                               a.From + a.Step.Dir * (hi - a.Start));
                    result.Add(new BodySpan { Span = span, Vehicle = vehicle });
                }
            }

            float start = Mathf.Max(0f, from);
            float walked = 0f, s = Front.S;
            for (int i = occupied.Count - 1; i >= 0 && walked < to; i--)
            {
                TrackStep step = occupied[i];
                if (!step.Segment.IsValid) break;
                if (i < occupied.Count - 1) s = step.Dir > 0 ? step.Segment.Length : 0f;
                float entry = step.Dir > 0 ? 0f : step.Segment.Length;
                float length = Mathf.Abs(s - entry);
                float lo = Mathf.Max(start, walked), hi = Mathf.Min(to, walked + length);
                if (hi > lo)
                {
                    var span = new ReserveSpan(step.Segment, s - step.Dir * (lo - walked), s - step.Dir * (hi - walked));
                    result.Add(new BodySpan { Span = span, Vehicle = vehicle });
                }
                walked += length;
            }
        }

        /// <summary>
        /// How fast this train is coming at a point it touches, in tiles per second: its speed if the point is at its
        /// front, minus it if at its rear. <paramref name="reach"/> is how far the nearer end bogie is from it.
        /// </summary>
        internal float Approach(Vector3 contact, out bool frontTouches, out float reach)
        {
            frontTouches = false;
            reach = float.PositiveInfinity;
            if (!Front.IsValid) return 0f;
            float front = FlatDistance(Front.Position, contact);
            TrackPosition rearBogie = BehindFront(Span, out _);
            float rear = rearBogie.IsValid ? FlatDistance(rearBogie.Position, contact) : float.PositiveInfinity;
            frontTouches = front <= rear;
            reach = Mathf.Min(front, rear);
            if (IsCrashed) return 0f;
            return frontTouches ? Speed : -Speed;
        }

        private static float FlatDistance(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));

        /// <summary>A gentle touch: it stops dead, couplers touching, and stays while they touch.</summary>
        internal void Bump()
        {
            if (IsCrashed) return;
            Speed = 0f;
            contactHold = true;
        }

        internal void ClearContactHold() => contactHold = false;

        /// <summary>
        /// A crash starts running through the train (docs/CrashTimeline.md section 4.1): it stops driving and lets go of
        /// what it hasn't entered, its path is extended ahead by the furthest any vehicle is shoved forward (<paramref
        /// name="maxAhead"/>) and behind by <paramref name="maxBack"/>, and its occupancy and body are registered once, for
        /// the whole crash, so the signals round it are at Stop while it plays.
        /// </summary>
        internal void BeginCrashing(float maxAhead, float maxBack)
        {
            if (IsCrashed) return;
            Speed = 0f;
            State = TrainState.Crashing;
            EngineRunning = false;
            ReleaseBehind();
            ReleaseAhead(true);
            hasTarget = false;
            targetStop = null;
            reversePending = false;
            contactHold = false;
            followTrain = null;
            followRoom = float.PositiveInfinity;
            BlockedBy = null;
            InDeadlock = false;
            ReleaseInRing = false;

            float moved = maxAhead > 0.001f ? AdvanceFront(maxAhead, false, trim: false) : 0f;
            crashShift = moved;
            ExtendBehind(span + moved + Mathf.Max(0f, maxBack) + OccupiedMargin);
            UpdateOccupancy(moved, force: true); // and the body, with the shifts
        }

        /// <summary>How far a vehicle's centre can be moved ahead and back along the track before its end passes the end
        /// of the track, in tiles (infinite where the track goes on).</summary>
        internal void Rooms(int index, out float ahead, out float behind)
        {
            RollingStock vehicle = vehicles[index];
            float centre = (FromFront(aBogie[index]) + FromFront(bBogie[index])) * 0.5f;
            ahead = Network.TryDistanceToEnd(Front, RailNetwork.MaxSearchDistance, out float toEnd, NeedsWires)
                ? toEnd + centre - vehicle.length * 0.5f
                : 1e4f;
            TrackPosition rear = BehindFront(Span, out _);
            behind = rear.IsValid && Network.TryDistanceToEnd(rear, RailNetwork.MaxSearchDistance, out float toRearEnd, false)
                ? toRearEnd + Span - centre - vehicle.length * 0.5f
                : 1e4f;
        }

        /// <summary>
        /// Writes what a crash run did to this train's vehicles: damage from the energy their ends took (or none left if
        /// destroyed) and how far each end is crushed.
        /// </summary>
        internal void ApplyRun(RunResult result, ChainBody[] chainBodies, List<CrashVehicle> mine)
        {
            foreach (CrashVehicle entry in mine)
            {
                int i = entry.ChainIndex;
                RollingStock vehicle = vehicles[entry.Vehicle];
                // What it went through, not the energy of its crush zones: how deep its ends are mangled, or the force it carried.
                // Only a derailment as Destroyed takes it to 0; any other keeps at least a tenth of what it had.
                vehicle.Condition *= 1f - 0.9f * Mathf.Min(1f, result.Damage[i]);
                if (result.Destroyed[i]) vehicle.Condition = 0f;
                vehicle.Condition = Mathf.Clamp(vehicle.Condition, 0f, 100f);
                vehicle.CrumpleA = entry.AIsFront ? result.DepthFront[i] : result.DepthBack[i];
                vehicle.CrumpleB = entry.AIsFront ? result.DepthBack[i] : result.DepthFront[i];
                vehicle.CrushA = entry.AIsFront ? result.CrushFront[i] : result.CrushBack[i];
                vehicle.CrushB = entry.AIsFront ? result.CrushBack[i] : result.CrushFront[i];
                vehicle.CrashDeltaV = Mathf.Abs(result.FinalSpeed[i] - chainBodies[i].Velocity);
            }
        }

        /// <summary>The crash has run its course: it stays where it is for good, until it is deleted.</summary>
        internal void FinishCrash()
        {
            if (State == TrainState.Crashed) return;
            State = TrainState.Crashed;
            Speed = 0f;
        }

        /// <summary>
        /// It stops where it is for good. It keeps its occupancy and body, and the track it has reserved and entered,
        /// so the signals into its block stay at Stop; what it hasn't entered is freed.
        /// </summary>
        internal void EnterCrashed()
        {
            if (State == TrainState.Crashed) return;
            Speed = 0f;
            State = TrainState.Crashed;
            EngineRunning = false;
            ReleaseBehind(); // signals it has passed go back to Stop: it won't tick again to do it
            ReleaseAhead(true);
            hasTarget = false;
            targetStop = null;
            reversePending = false;
            contactHold = false;
            followTrain = null;
            followRoom = float.PositiveInfinity;
            BlockedBy = null;
            InDeadlock = false;
            ReleaseInRing = false;
        }

        /// <summary>True once any vehicle has left the rails.</summary>
        internal bool HasOffTrack
        {
            get
            {
                foreach (RollingStock vehicle in vehicles)
                    if (vehicle != null && vehicle.OffTrack) return true;
                return false;
            }
        }

        /// <summary>
        /// Takes a vehicle off the rails. It is posed beside the track, or, when physics is on and it isn't in a
        /// tunnel, handed back in <paramref name="body"/> to be thrown. False if its track is gone.
        /// </summary>
        internal bool LeaveRails(int index, DerailOutcome outcome, Vector3 velocity, Vector3 spin,
                                 out WreckSimulator.Body body)
        {
            body = null;
            if (!Front.IsValid) return false;
            RollingStock vehicle = vehicles[index];
            TrackPosition under = BehindFront(Offset((FromFront(aBogie[index]) + FromFront(bBogie[index])) * 0.5f, vehicle), out _);
            if (!under.IsValid) return false;
            var onTrack = new Pose(vehicle.transform.position, vehicle.transform.rotation);
            vehicle.OffTrack = true;
            if (Network.WreckPhysics && !Network.IsTunnel(under.Segment)) // the crash brings its own ground (docs/CrashV2.md 4.1)
            {
                body = new WreckSimulator.Body
                {
                    Vehicle = vehicle, Train = this, Index = index, Outcome = outcome, OnTrack = onTrack, Under = under,
                    Velocity = velocity, Spin = spin,
                };
                return true;
            }
            Pose target = WreckPose.Place(Network, vehicle, onTrack, under, outcome);
            if (!vehicle.TryGetComponent(out WreckPose pose)) pose = vehicle.gameObject.AddComponent<WreckPose>();
            pose.Begin(onTrack, target, velocity);
            pose.Remember(Network, onTrack, under, outcome);
            WreckPose.Reseat(Network, vehicle);
            return true;
        }

        /// <summary>A thrown vehicle hit this train: it is crashed (no damage yet).</summary>
        internal void EnterCrashedBy() => EnterCrashed();

        /// <summary>Throws one vehicle off the rails with physics (a side strike).</summary>
        internal WreckSimulator.Body Throw(int index, DerailOutcome outcome, Vector3 velocity, Vector3 spin)
        {
            LeaveRails(index, outcome, velocity, spin, out WreckSimulator.Body body);
            return body;
        }

        /// <summary>
        /// Registers a wreck with derailed vehicles: its body is the bodies still on the rails plus the track the
        /// others foul, and its occupancy the same widened by the clearance. To everything else it is just a train.
        /// </summary>
        internal void RegisterWreck()
        {
            BodySpans(bodyBuffer);
            for (int i = 0; i < vehicles.Count; i++)
                if (vehicles[i] != null && vehicles[i].OffTrack) Fouling.SpansFor(Network, vehicles[i], i, bodyBuffer);
            // Everything thrown clear of the track and nothing left on it: keep the track it held, so the line stays blocked.
            if (bodyBuffer.Count == 0) return;
            Network.SetBody(this, bodyBuffer);

            occupancyBuffer.Clear();
            foreach (BodySpan body in bodyBuffer)
            {
                Segment segment = body.Span.Segment;
                var wide = new ReserveSpan(segment, Mathf.Max(0f, body.Span.Lo - RailNetwork.Clearance),
                                           Mathf.Min(segment.Length, body.Span.Hi + RailNetwork.Clearance));
                // Merged with every span of the segment it meets (which may then meet more).
                for (int i = occupancyBuffer.Count - 1; i >= 0; i--)
                {
                    ReserveSpan other = occupancyBuffer[i];
                    if (other.Segment != segment || other.Lo > wide.Hi || other.Hi < wide.Lo) continue;
                    wide = new ReserveSpan(segment, Mathf.Min(wide.Lo, other.Lo), Mathf.Max(wide.Hi, other.Hi));
                    occupancyBuffer.RemoveAt(i);
                    i = occupancyBuffer.Count;
                }
                occupancyBuffer.Add(wide);
            }
            Network.SetOccupancy(this, occupancyBuffer);
        }

        /// <summary>Whether another train holds the track at a point.</summary>
        private static bool Taken(RailNetwork network, TrainController train, TrackPosition at)
        {
            var span = new ReserveSpan(at.Segment, at.S - 0.01f, at.S + 0.01f);
            return network.Conflicts(train, span, out _);
        }

        /// <summary>
        /// Whether the body of a lone engine with its front bogie at <paramref name="front"/> would be on track another
        /// train holds (placing a train, with accidents on).
        /// </summary>
        internal static bool WouldOverlap(RailNetwork network, TrackPosition front, RollingStock engine)
        {
            network.EnsureBuilt();
            if (AnyTaken(network, null, front, 0f, engine.Overhang)) return true;
            return AnyTaken(network, null, front.Reversed, 0f, engine.bogieSpacing + engine.Overhang);
        }

        /// <summary>Samples the track from <paramref name="from"/> to <paramref name="to"/> tiles on from a position.</summary>
        private static bool AnyTaken(RailNetwork network, TrainController train, TrackPosition start, float from, float to)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt((to - from) / OccupiedSample));
            for (int i = 0; i <= steps; i++)
            {
                TrackPosition pos = start;
                float distance = Mathf.Lerp(from, to, i / (float)steps);
                if (network.Advance(ref pos, distance) < distance - RoomTolerance) break;
                if (Taken(network, train, pos)) return true;
            }
            return false;
        }

        /// <summary>
        /// Whether the length the train would grow by with one more car is on track another train holds. Behind the
        /// rear while the engine leads, ahead of the front while it pushes.
        /// </summary>
        private bool GrowthTaken(RollingStock added, float newSpan)
        {
            if (engineLeads)
            {
                float from = span + vehicles[vehicles.Count - 1].Overhang, to = newSpan + added.Overhang;
                ExtendBehind(to);
                int steps = Mathf.Max(1, Mathf.CeilToInt((to - from) / OccupiedSample));
                for (int i = 0; i <= steps; i++)
                {
                    float offset = Mathf.Lerp(from, to, i / (float)steps);
                    TrackPosition at = BehindFront(offset, out float reach);
                    if (reach < offset - RoomTolerance) break;
                    if (Taken(Network, this, at)) return true;
                }
                return false;
            }
            return AnyTaken(Network, this, Front, vehicles[vehicles.Count - 1].Overhang, newSpan - span + added.Overhang);
        }
    }
}
