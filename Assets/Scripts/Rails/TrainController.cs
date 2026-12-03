using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>What a train is doing.</summary>
    public enum TrainState
    {
        Driving,
        /// <summary>Waiting at a stop.</summary>
        Dwelling,
        /// <summary>A train without a line, waiting at a dead end before it reverses.</summary>
        WaitingAtEnd,
        /// <summary>Its next stop can't be reached either way: it brakes and waits for the track to change.</summary>
        NoRoute,
        /// <summary>The track under it is gone: it stays where it is until track is back under it.</summary>
        Derailed,
        /// <summary>An electric engine without wires over it: it coasts to a stop and waits for them.</summary>
        NoPower,
        /// <summary>Halted before a signal at Stop, waiting for the stretch beyond to be free (docs/RailNetwork.md 6.5).</summary>
        WaitingAtSignal,
        /// <summary>It has been in a collision: it stays where it is until it is deleted (docs/TrainCollisions.md).</summary>
        Crashed,
        /// <summary>A collision is running through it: its vehicles are being moved by the crash timeline (docs/CrashTimeline.md).</summary>
        Crashing,
    }

    /// <summary>A train's figures, for the UI. Mass, capacity and power don't affect driving yet.</summary>
    public struct TrainStats
    {
        public int Cars;
        /// <summary>The cars grouped by display name, in first-seen order.</summary>
        public List<(string name, int count)> CarTypes;
        /// <summary>Tiles, coupler to coupler.</summary>
        public float Length;
        /// <summary>Tonnes, all vehicles.</summary>
        public float EmptyMass;
        /// <summary>Tonnes. No cargo loading yet, so always 0.</summary>
        public float CargoMass;
        public float TotalMass;
        /// <summary>Tonnes, all cars.</summary>
        public float Capacity;
        /// <summary>E.g. "160 t General", or "none".</summary>
        public string CapacityText;
        /// <summary>kW, from the engine.</summary>
        public float Power;
        public float PowerPerTonne;
        /// <summary>The engine's driving settings, in tiles and seconds.</summary>
        public float MaxSpeed, Acceleration, Braking;
    }

    /// <summary>
    /// A train that drives itself on a <see cref="RailNetwork"/> once its engine is started (a new train stands
    /// still). With a <see cref="TrainLine"/> it drives from stop
    /// to stop, halting with its front bogie on each; without one it runs round loops and shuttles on dead ends.
    ///
    /// The train is its engine (this GameObject) plus cars, in consist order. The "front" is always the leading bogie
    /// in the direction of travel: reversing makes the rear-most bogie the front. The vehicles don't turn round: the
    /// engine pushes the cars back (push-pull). Distances are in tiles. Add it to the root of an engine prefab whose
    /// pivot is on the track centreline at face height; dropped into the scene by hand in Play mode, it snaps to the
    /// nearest track when it starts.
    ///
    /// A train with an electric engine plans and drives as if track without wires weren't there
    /// (docs/TrackBuilding.md section 11). Its cars may stand on plain track.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RollingStock))]
    public partial class TrainController : MonoBehaviour
    {
        [Tooltip("Top speed, tiles per second.")]
        [SerializeField, Min(0.1f)] private float maxSpeed = 3f;
        [Tooltip("Tiles per second squared.")]
        [SerializeField, Min(0.1f)] private float acceleration = 1f;
        [Tooltip("Tiles per second squared.")]
        [SerializeField, Min(0.1f)] private float braking = 1.5f;
        [Tooltip("The front bogie stops this far before an open end, in tiles.")]
        [SerializeField, Min(0f)] private float endMargin = 0.25f;
        [Tooltip("Seconds a train without a line waits at a dead end before reversing.")]
        [SerializeField, Min(0f)] private float shuttleWait = 2f;
        [Tooltip("Most cars the engine takes.")]
        [SerializeField, Min(0)] private int maxCars = 10;

        private const float ArriveDistance = 0.01f;
        private const float ReattachDistance = 0.3f;
        private const float ReattachHeight = 0.6f; // not onto the track above or below
        private const float DropSnapDistance = 0.5f;
        private const float ReachTolerance = 0.05f;
        private const float RoomTolerance = 0.001f;
        private const float CoastShare = 0.5f; // of the braking rate, without power
        // A train halts up to ArriveDistance short of a stop. After reversing, a stop a span away (the next
        // tile over, for the sample engine) can then be that far behind the new front: still counts as at it.
        private const float BehindTolerance = 2f * ArriveDistance;

        /// <summary>Every enabled train.</summary>
        public static readonly List<TrainController> All = new List<TrainController>();

        public RailNetwork Network { get; private set; }
        /// <summary>The front bogie: the leading bogie in the direction of travel.</summary>
        [System.NonSerialized] public TrackPosition Front;
        /// <summary>The line served; null = shuttle. Change it with <see cref="SetLine"/>.</summary>
        [System.NonSerialized] public TrainLine Line;
        /// <summary>Index into Line.Stops of the next line stop to reach (a pass stop too), or the one it waits at.</summary>
        [System.NonSerialized] public int NextStop;
        public TrainState State { get; private set; }
        /// <summary>False until <see cref="StartEngine"/>: a stopped train brakes to a halt and stays, keeping its
        /// <see cref="State"/> (waits don't run down).</summary>
        public bool EngineRunning { get; private set; }
        /// <summary>Tiles per second.</summary>
        public float Speed { get; private set; }

        /// <summary>"Train N", unique within the session.</summary>
        public string TrainName { get { EnsureConsist(); return trainName; } }
        /// <summary>[0] is the engine, then the cars in consist order.</summary>
        public IReadOnlyList<RollingStock> Vehicles { get { EnsureConsist(); return vehicles; } }
        public RollingStock Engine => Vehicles[0];
        public int CarCount => Vehicles.Count - 1;
        public int MaxCars => maxCars;
        /// <summary>Tiles from the first bogie of the train to the last.</summary>
        public float Span { get { EnsureConsist(); return span; } }
        /// <summary>Tiles, coupler to coupler.</summary>
        public float Length
        {
            get
            {
                float length = 0f;
                foreach (RollingStock vehicle in Vehicles) length += vehicle.length;
                return length;
            }
        }
        public float MaxSpeed => maxSpeed;
        public float Acceleration => acceleration;
        public float Braking => braking;
        /// <summary>True while the train has a line none of whose stops has track (it shuttles meanwhile).</summary>
        public bool LineUnusable => lineUnusable;

        /// <summary>All bogies as distances behind the current front, front to back.</summary>
        public IReadOnlyList<float> BogieOffsets
        {
            get
            {
                EnsureConsist();
                var offsets = new List<float>(vehicles.Count * 2);
                for (int i = 0; i < vehicles.Count; i++)
                {
                    offsets.Add(FromFront(aBogie[i]));
                    offsets.Add(FromFront(bBogie[i]));
                }
                offsets.Sort();
                return offsets;
            }
        }

        /// <summary>True while the train needs the player's attention (shown as a red "!").</summary>
        public bool HasWarning => State == TrainState.Derailed || State == TrainState.NoRoute ||
                                  State == TrainState.NoPower || IsCrashed || lineUnusable ||
                                  SignalWarning;

        /// <summary>True if the engine only runs on electrified track.</summary>
        public bool NeedsWires => Engine.traction == TractionKind.Electric;

        // The plan, recomputed when the network changes, on reversing and when leaving a stop.
        private TrackStop targetStop;
        private bool hasTarget;
        private float distanceToTarget = float.PositiveInfinity;
        private float distanceToEnd = float.PositiveInfinity;
        private bool reversePending; // the target is behind: stop, then reverse
        private bool lineUnusable;   // the line has no stop with track: shuttling meanwhile
        private float waitLeft;
        private int networkVersion = -1;
        // The route being followed (docs/RailNetwork.md section 5), and the step of it the front is on (-1: off it).
        private TrainRoute route;
        private int routeIndex = -1;

        // Where the train was last frame, for re-attaching after its track changed.
        private Vector3 lastFrontPosition;
        private Vector3 lastTravelForward;
        private float lastReach; // how much of the span had track under it

        // The consist: vehicle 0 is the engine. Bogie offsets are measured from the engine's A-end bogie.
        private readonly List<RollingStock> vehicles = new List<RollingStock>();
        private readonly List<float> aBogie = new List<float>(); // each vehicle's bogie towards the engine end
        private readonly List<float> bBogie = new List<float>(); // and the one away from it
        private float span;
        private bool engineLeads = true; // false while the engine pushes the cars
        private string trainName;

        private static int trainsMade;
        private static GUIStyle warningStyle;

        private void Awake() => EnsureConsist();

        private void OnDestroy()
        {
            ClearCrashObjects();
            for (int i = 1; i < vehicles.Count; i++)
                if (vehicles[i] != null) DestroySafe(vehicles[i].gameObject);
        }

        private void OnEnable()
        {
            if (!All.Contains(this)) All.Add(this);
        }

        private void OnDisable()
        {
            All.Remove(this);
            ForgetAuthority(); // a deleted train frees its track (release before destroying)
        }

        private void Start()
        {
            if (Network != null) return; // placed with Init

            // Dropped into the scene by hand: snap to the track under it.
            RailNetwork network = FindAnyObjectByType<RailNetwork>();
            if (network == null)
            {
                Debug.LogWarning($"TrainController: '{name}' found no RailNetwork (run Tools > Voxel Terrain > " +
                                 "Create Sample Trains).", this);
                State = TrainState.Derailed;
                return;
            }
            if (network.TryGetNearest(transform.position, DropSnapDistance, out TrackPosition pos, transform.forward))
            {
                Init(network, pos);
                return;
            }
            Network = network;
            networkVersion = network.Version;
            lastFrontPosition = transform.position;
            lastTravelForward = transform.forward;
            lastReach = 0f;
            Derail();
        }

        /// <summary>Puts the train on a network with its front bogie at <paramref name="front"/>.</summary>
        public void Init(RailNetwork network, TrackPosition front)
        {
            EnsureConsist();
            Network = network;
            Network.EnsureBuilt();
            networkVersion = Network.Version;
            Front = front;
            ResetOccupied();
            Speed = 0f;
            State = TrainState.Driving;
            Plan();
            UpdateOccupancy(); // at once, so a train asking at a signal before this one's first tick sees it
            Remember();
            PlaceModel();
        }

        public void StartEngine()
        {
            if (!IsCrashed) EngineRunning = true;
        }

        /// <summary>The train brakes to a halt and stays until the engine is started again.</summary>
        public void StopEngine() => EngineRunning = false;

        /// <summary>Serves a line from its first stop, or shuttles with null.</summary>
        public void SetLine(TrainLine line)
        {
            if (IsCrashed && line != null) return; // only a removed line is dropped
            Line = line;
            NextStop = 0;
            StopStep = 1;
            targetIndex = -1;
            lineUnusable = false;
            if (Network == null || State == TrainState.Derailed || IsCrashed || !Front.IsValid) return;
            State = TrainState.Driving;
            Plan();
        }

        /// <summary>Where the train is heading, for gizmos.</summary>
        public bool TryGetTargetPoint(out Vector3 point)
        {
            point = default;
            if (State == TrainState.Derailed || !Front.IsValid) return false;
            if (!hasTarget || targetStop == null || !targetStop.Attached || !targetStop.Position.IsValid) return false;
            point = targetStop.Position.Position;
            return true;
        }

        private void Update() => Tick(Time.deltaTime);

        /// <summary>Advances the train by <paramref name="dt"/> seconds.</summary>
        public void Tick(float dt)
        {
            if (Network == null) return;
            ForgetDestroyedCars();
            SyncNetwork();
            if (State == TrainState.Derailed || IsCrashed) return; // frozen (or posed by the crash timeline)

            if (!HasPower())
            {
                State = TrainState.NoPower;
                Coast(dt);
                if (Network.Accidents) UpdateOccupancy(); // it can still run into a train
                Remember();
                PlaceModel();
                return;
            }
            if (State == TrainState.NoPower) Plan(); // the wires are back

            bool moving = State == TrainState.Driving || State == TrainState.NoRoute || State == TrainState.WaitingAtSignal;
            if (moving || !EngineRunning) UpdateAuthority(dt);
            else ReleaseBehind();

            if (!EngineRunning)
            {
                BrakeToHalt(dt);
                UpdateOccupancy();
                Remember();
                PlaceModel();
                return;
            }

            switch (State)
            {
                case TrainState.Dwelling:
                    waitLeft -= dt;
                    if (waitLeft > 0f) break;
                    SelectFollowingStop();
                    Plan();
                    break;

                case TrainState.WaitingAtEnd:
                    waitLeft -= dt;
                    if (waitLeft > 0f) break;
                    Reverse();
                    Plan();
                    break;

                default:
                    Drive(dt);
                    break;
            }

            UpdateOccupancy();
            Remember();
            PlaceModel();
        }

        #region Driving and planning

        private void Drive(float dt)
        {
            float endRoom = distanceToEnd - endMargin;
            float signalRoom = SignalRoom;

            if (reversePending || State == TrainState.NoRoute)
            {
                // Brake to a standstill, not running past the end margin or a signal at Stop.
                Speed = Mathf.MoveTowards(Speed, 0f, braking * dt);
                float room = Mathf.Max(0f, Mathf.Min(Mathf.Min(endRoom, signalRoom), CloseRoom));
                float rolled = Move(Mathf.Min(Speed * dt, room));
                if (room - rolled <= ArriveDistance) Speed = 0f;
                if (Speed > 0f || !reversePending) return;
                Reverse();
                Plan();
                return;
            }

            float targetLimit = hasTarget ? Mathf.Min(distanceToTarget, endRoom) : endRoom;
            // A train released in a ring keeps its distance behind the one ahead.
            float closeRoom = CloseRoom;
            float limit = Mathf.Min(Mathf.Min(targetLimit, signalRoom), closeRoom);
            float ahead = Mathf.Max(0f, limit);
            float wanted = Mathf.Min(maxSpeed, Mathf.Sqrt(2f * braking * ahead), SpeedCap(dt));
            Speed = Mathf.MoveTowards(Speed, wanted, (wanted > Speed ? acceleration : braking) * dt);
            float moved = Move(Mathf.Min(Speed * dt, ahead));
            PassWaypoints();
            if (route != null && routeIndex < 0 && !reversePending)
            {
                Plan(); // off the route (the track changed under it): find the way again
                return;
            }
            if (limit - moved > ArriveDistance) return;
            if (closeRoom < Mathf.Min(targetLimit, signalRoom) - 1e-4f)
            {
                Speed = 0f; // close behind the train it follows: wait for it to move on
                return;
            }
            if (signalRoom < targetLimit - 1e-4f)
            {
                // Halted before a signal at Stop.
                Speed = 0f;
                State = TrainState.WaitingAtSignal;
                WhileBlocked(dt);
                return;
            }
            Arrive();
        }

        /// <summary>Braking with the engine stopped: never past the stop it is heading for, nor the end margin.</summary>
        private void BrakeToHalt(float dt)
        {
            if (Speed <= 0f) return;
            float limit = Mathf.Min(Mathf.Min(distanceToEnd - endMargin, CloseRoom), SignalRoom);
            if (hasTarget && !reversePending) limit = Mathf.Min(limit, distanceToTarget);
            float room = Mathf.Max(0f, limit);
            Speed = Mathf.MoveTowards(Speed, 0f, braking * dt);
            float moved = Move(Mathf.Min(Speed * dt, room));
            if (room - moved <= ArriveDistance) Speed = 0f;
        }

        /// <summary>False when an electric engine has no wires over one of its bogies.</summary>
        private bool HasPower()
        {
            if (!NeedsWires || !Front.IsValid) return true;
            return BehindFront(FromFront(aBogie[0]), out _).Segment.Electrified &&
                   BehindFront(FromFront(bBogie[0]), out _).Segment.Electrified;
        }

        /// <summary>Rolls to a stop without power, wires or not, never past the end margin.</summary>
        private void Coast(float dt)
        {
            if (Speed <= 0f) return;
            float room = Network.TryDistanceToEnd(Front, RailNetwork.MaxSearchDistance, out float toEnd)
                ? Mathf.Max(0f, toEnd - endMargin)
                : float.PositiveInfinity;
            Speed = Mathf.MoveTowards(Speed, 0f, braking * CoastShare * dt);
            float moved = AdvanceFront(Mathf.Min(Speed * dt, room), false);
            if (room - moved <= ArriveDistance) Speed = 0f;
        }

        private float Move(float distance)
        {
            float moved = AdvanceFront(distance, NeedsWires);
            distanceToTarget -= moved;
            distanceToEnd -= moved;
            return moved;
        }

        private void Arrive()
        {
            Speed = 0f;
            // A stop closer to an open end than the margin counts as reached when the train halts at the margin.
            if (hasTarget && targetStop != null && distanceToTarget <= endMargin + ArriveDistance)
            {
                State = TrainState.Dwelling;
                waitLeft = DwellFor(targetStop);
            }
            else if (!hasTarget)
            {
                State = TrainState.WaitingAtEnd;
                waitLeft = shuttleWait;
            }
            else
            {
                Plan(); // the plan was out of date
            }
        }

        /// <summary>The rear-most bogie becomes the front, heading the other way. The vehicles keep their places.</summary>
        private void Reverse()
        {
            ReleaseAhead(true);
            ReversePath();
            engineLeads = !engineLeads;
            Speed = 0f;
        }

        /// <summary>Tiles a route that starts by reversing is charged on top of its length.</summary>
        public const float ReversePenalty = 5f;

        /// <summary>The route being followed, or null (no line, or no route).</summary>
        public TrainRoute Route => route;

        /// <summary>
        /// Works out where to drive (docs/RailNetwork.md section 5.3): a route from the front to the next stop of the
        /// line, or, while standing, one from where the front would be after reversing, whichever is cheaper (with
        /// <see cref="ReversePenalty"/>). Without a usable stop it drives on along the points as set, until the open
        /// end if there is one. Leaves the state Driving or NoRoute.
        /// </summary>
        private void Plan()
        {
            ReleaseAhead(false); // asked for again at the next signal
            targetStop = null;
            hasTarget = false;
            reversePending = false;
            lineUnusable = false;
            route = null;
            routeIndex = -1;
            distanceToTarget = float.PositiveInfinity;
            distanceToEnd = Network.TryDistanceToEnd(Front, RailNetwork.MaxSearchDistance, out float toEnd, NeedsWires)
                ? toEnd
                : float.PositiveInfinity;
            State = TrainState.Driving;
            if (Line == null) return;

            PlanLine();
        }

        /// <summary>Starts following a route from the front: the distances to its goal and to the open end past it.</summary>
        private void FollowRoute(TrainRoute next)
        {
            route = next;
            routeIndex = 0;
            waypointsPassed = 0;
            distanceToTarget = next.Length;
            TrackStep last = next.Steps[next.Steps.Count - 1];
            var goal = new TrackPosition { Segment = last.Segment, S = next.TargetS, Dir = last.Dir };
            distanceToEnd = Network.TryDistanceToEnd(goal, RailNetwork.MaxSearchDistance, out float beyond, NeedsWires)
                ? next.Length + beyond
                : float.PositiveInfinity;
        }

        #endregion

        #region Network changes

        /// <summary>Takes in any track change since the last look.</summary>
        private void SyncNetwork()
        {
            if (Network == null || IsCrashed) return; // a crashed train never re-attaches
            Network.EnsureBuilt();
            if (Network.Version == networkVersion && (State == TrainState.Derailed || Front.IsValid)) return;
            networkVersion = Network.Version;
            OnNetworkChanged();
        }

        private void OnNetworkChanged()
        {
            bool lostTrack = !Front.IsValid;
            if (!lostTrack && State != TrainState.Derailed)
            {
                BehindFront(Span, out float reach);
                lostTrack = reach < lastReach - ReachTolerance; // gone from under a bogie further back
            }

            if (lostTrack || State == TrainState.Derailed)
            {
                if (!TryReattach()) Derail();
                return;
            }

            switch (State)
            {
                case TrainState.Dwelling:
                    break; // planned again when it leaves
                case TrainState.WaitingAtEnd:
                    float left = waitLeft;
                    Plan();
                    // Still nowhere to go but back: go on waiting. Otherwise (track added ahead) drive on.
                    if (State == TrainState.Driving && !hasTarget && distanceToEnd - endMargin <= ReachTolerance)
                    {
                        State = TrainState.WaitingAtEnd;
                        waitLeft = left;
                    }
                    break;
                default:
                    Plan();
                    break;
            }
        }

        private bool TryReattach()
        {
            // The way it was travelling, not the way the engine faces: a pushing engine faces backwards.
            if (!Network.TryGetNearest(lastFrontPosition, ReattachDistance, out TrackPosition pos, lastTravelForward) ||
                Mathf.Abs(pos.Position.y - lastFrontPosition.y) > ReattachHeight * Network.World.VoxelSize)
                return false;
            TrackPosition oldFront = Front;
            var oldPath = new List<TrackStep>(occupied);
            Front = pos;
            ResetOccupied();
            BehindFront(Span, out float reach);
            if (reach < lastReach - ReachTolerance) // not all of it has track yet
            {
                Front = oldFront;
                occupied.Clear();
                occupied.AddRange(oldPath);
                return false;
            }
            Plan();
            return true;
        }

        private void Derail()
        {
            State = TrainState.Derailed;
            Speed = 0f;
            hasTarget = false;
            targetStop = null;
            reversePending = false;
        }

        private void Remember()
        {
            if (State == TrainState.Derailed || !Front.IsValid) return;
            lastFrontPosition = Front.Position;
            lastTravelForward = Front.Forward;
            BehindFront(Span, out lastReach);
        }

        #endregion

        #region Consist

        /// <summary>Names the train and makes the engine its first vehicle (once; in Edit mode Awake doesn't run).</summary>
        private void EnsureConsist()
        {
            if (vehicles.Count > 0) return;
            trainName = $"Train {++trainsMade}";
            if (!TryGetComponent(out RollingStock engine)) engine = gameObject.AddComponent<RollingStock>();
            engine.Train = this;
            vehicles.Add(engine);
            UpdateOffsets();
        }

        private void UpdateOffsets() => span = ComputeOffsets(vehicles, aBogie, bBogie);

        /// <summary>Fills in each vehicle's bogie offsets from the engine's A-end bogie; returns the span.</summary>
        private static float ComputeOffsets(List<RollingStock> consist, List<float> a, List<float> b)
        {
            a.Clear();
            b.Clear();
            float centre = 0f;
            for (int i = 0; i < consist.Count; i++)
            {
                centre += i == 0 ? consist[0].bogieSpacing * 0.5f : (consist[i - 1].length + consist[i].length) * 0.5f;
                a.Add(centre - consist[i].bogieSpacing * 0.5f);
                b.Add(centre + consist[i].bogieSpacing * 0.5f);
            }
            return b.Count > 0 ? b[b.Count - 1] - a[0] : 0f;
        }

        /// <summary>The span a train of these vehicles would have.</summary>
        private static float SpanOf(List<RollingStock> consist) =>
            ComputeOffsets(consist, new List<float>(), new List<float>());

        /// <summary>A consist offset as a distance behind the current front.</summary>
        private float FromFront(float offset) => engineLeads ? offset : span - offset;

        /// <summary>Whether a car of this kind can be coupled on now; if not, <paramref name="reason"/> says why.</summary>
        public bool CanAddCar(RollingStock prefab, out string reason)
        {
            EnsureConsist();
            SyncNetwork();
            if (IsCrashed) reason = "Train has crashed";
            else if (prefab == null || prefab.kind != RollingStockKind.Wagon) reason = "Not a wagon";
            else if (CarCount >= maxCars) reason = $"Train is full ({maxCars} cars)";
            else if (Network == null || State == TrainState.Derailed || !Front.IsValid) reason = "Train is off the track";
            else
            {
                float newSpan = SpanOf(new List<RollingStock>(vehicles) { prefab });
                if (engineLeads)
                {
                    float reach = ExtendBehind(newSpan);
                    reason = reach >= newSpan - RoomTolerance ? null : "No track behind the train";
                    if (reason == null && Network.Accidents && GrowthTaken(prefab, newSpan)) reason = "Track occupied";
                    TrimOccupied();
                }
                else
                {
                    // The car end leads, so the new car goes ahead of the front.
                    float delta = newSpan - span;
                    TrackPosition ahead = Front;
                    int index = routeIndex;
                    float moved = Network.Advance(ref ahead, delta, false, route, ref index);
                    reason = moved >= delta - RoomTolerance ? null : "No track ahead of the train";
                    if (reason == null && Network.Accidents && GrowthTaken(prefab, newSpan)) reason = "Track occupied";
                }
            }
            return reason == null;
        }

        /// <summary>Couples a new car to the end of the train away from the engine; null if it can't.</summary>
        public RollingStock AddCar(RollingStock prefab)
        {
            if (!CanAddCar(prefab, out _)) return null;
            RollingStock car = Instantiate(prefab, transform.parent);
            car.Train = this;
            car.name = $"{TrainName} car {vehicles.Count}";
            float oldSpan = span;
            vehicles.Add(car);
            UpdateOffsets();
            if (!engineLeads) AdvanceFront(span - oldSpan, false);
            else ExtendBehind(span + OccupiedMargin);
            AfterConsistChanged();
            return car;
        }

        public bool CanRemoveCar(int vehicleIndex, out string reason)
        {
            EnsureConsist();
            SyncNetwork();
            if (IsCrashed) reason = "Train has crashed";
            else if (Network == null || State == TrainState.Derailed || !Front.IsValid) reason = "Train is off the track";
            else if (vehicleIndex < 1 || vehicleIndex >= vehicles.Count) reason = "No car selected";
            else reason = null;
            return reason == null;
        }

        /// <summary>Uncouples and destroys a car (vehicle index 1 or more); the cars behind it close up.</summary>
        public bool RemoveCar(int vehicleIndex)
        {
            if (!CanRemoveCar(vehicleIndex, out _)) return false;
            float oldSpan = span;
            GameObject car = vehicles[vehicleIndex].gameObject;
            vehicles.RemoveAt(vehicleIndex);
            car.SetActive(false);
            DestroySafe(car);
            UpdateOffsets();
            if (!engineLeads)
            {
                // The leading end is the one that closes up.
                PullFrontBack(oldSpan - span);
            }
            for (int i = 1; i < vehicles.Count; i++) vehicles[i].name = $"{TrainName} car {i}";
            AfterConsistChanged();
            return true;
        }

        private void AfterConsistChanged()
        {
            UpdateOccupancy();
            Remember(); // or a shorter reach would read as track gone from under the train
            if (State != TrainState.Dwelling && State != TrainState.WaitingAtEnd) Plan();
            PlaceModel();
        }

        /// <summary>Copes with a car deleted by hand in the Hierarchy.</summary>
        private void ForgetDestroyedCars()
        {
            bool any = false;
            for (int i = vehicles.Count - 1; i > 0; i--)
            {
                if (vehicles[i] != null) continue;
                vehicles.RemoveAt(i);
                any = true;
            }
            if (!any) return;
            UpdateOffsets();
            Remember();
        }

        public TrainStats GetStats()
        {
            EnsureConsist();
            var stats = new TrainStats
            {
                Cars = CarCount,
                CarTypes = new List<(string name, int count)>(),
                Length = Length,
                Power = Engine.power,
                MaxSpeed = maxSpeed,
                Acceleration = acceleration,
                Braking = braking,
            };
            var cargo = new List<(string type, float tonnes)>();
            for (int i = 0; i < vehicles.Count; i++)
            {
                RollingStock v = vehicles[i];
                stats.EmptyMass += v.emptyMass;
                if (i == 0) continue;

                int type = stats.CarTypes.FindIndex(t => t.name == v.displayName);
                if (type < 0) stats.CarTypes.Add((v.displayName, 1));
                else stats.CarTypes[type] = (v.displayName, stats.CarTypes[type].count + 1);

                if (string.IsNullOrEmpty(v.cargoType) || v.capacity <= 0f) continue;
                stats.Capacity += v.capacity;
                int at = cargo.FindIndex(c => c.type == v.cargoType);
                if (at < 0) cargo.Add((v.cargoType, v.capacity));
                else cargo[at] = (v.cargoType, cargo[at].tonnes + v.capacity);
            }
            stats.TotalMass = stats.EmptyMass + stats.CargoMass;
            stats.PowerPerTonne = stats.TotalMass > 0f ? stats.Power / stats.TotalMass : 0f;
            stats.CapacityText = cargo.Count == 0
                ? "none"
                : string.Join(", ", cargo.ConvertAll(c =>
                    c.tonnes.ToString("0", CultureInfo.InvariantCulture) + " t " + c.type));
            return stats;
        }

        private const float PickPadding = 0.15f;  // tiles round a vehicle's model
        private const float PickPixels = 20f;     // on a 720 pixel high screen
        private const float PickHeight = 0.4f;    // tiles above the pivot: about the middle of a vehicle

        /// <summary>
        /// The train under a screen point, or null. First the vehicle whose model (with a little room round it) the
        /// mouse ray hits; failing that, the vehicle drawn nearest to the pointer within a few pixels, so a train
        /// stays clickable when zoomed far out. Terrain in front of a vehicle hides it.
        /// </summary>
        public static TrainController Pick(Camera cam, Vector2 screenPoint, VoxelWorld world)
        {
            if (cam == null) return null;
            Ray ray = cam.ScreenPointToRay(screenPoint);
            float ground = world != null && world.Raycast(ray, out VoxelHit hit, out _)
                ? hit.distance
                : float.PositiveInfinity;

            TrainController best = null;
            float bestDistance = float.PositiveInfinity;
            foreach (TrainController train in All)
            {
                if (train == null) continue;
                foreach (RollingStock vehicle in train.Vehicles)
                {
                    if (vehicle == null) continue;
                    Transform t = vehicle.transform;
                    Bounds bounds = vehicle.LocalBounds;
                    bounds.Expand(PickPadding * 2f);
                    var local = new Ray(t.InverseTransformPoint(ray.origin), t.InverseTransformDirection(ray.direction));
                    if (!bounds.IntersectRay(local, out float distance) || distance >= bestDistance) continue;
                    if (ground < distance - 0.5f) continue; // behind a hill
                    bestDistance = distance;
                    best = train;
                }
            }
            if (best != null) return best;

            float bestPixels = PickPixels * cam.pixelHeight / 720f;
            foreach (TrainController train in All)
            {
                if (train == null) continue;
                foreach (RollingStock vehicle in train.Vehicles)
                {
                    if (vehicle == null) continue;
                    Transform t = vehicle.transform;
                    Vector3 middle = t.position + t.up * PickHeight;
                    Vector3 half = t.forward * (vehicle.length * 0.5f);
                    Vector3 a = cam.WorldToScreenPoint(middle + half);
                    Vector3 b = cam.WorldToScreenPoint(middle - half);
                    if (a.z <= 0f || b.z <= 0f) continue;
                    Vector2 along = (Vector2)b - (Vector2)a;
                    float at = along.sqrMagnitude > 1e-4f
                        ? Mathf.Clamp01(Vector2.Dot(screenPoint - (Vector2)a, along) / along.sqrMagnitude)
                        : 0f;
                    float pixels = Vector2.Distance(screenPoint, (Vector2)a + along * at);
                    if (pixels > bestPixels) continue;
                    if (ground < Vector3.Distance(ray.origin, middle) - 2f) continue;
                    bestPixels = pixels;
                    best = train;
                }
            }
            return best;
        }

        private static void DestroySafe(Object obj)
        {
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        #endregion

        #region Model

        /// <summary>
        /// The point <paramref name="offset"/> tiles behind <paramref name="front"/>, heading backwards (so it is also
        /// the front of the reversed train), walking the graph along the points as set. Stops at an open end;
        /// <paramref name="reach"/> is how far it got. For previews only: a placed train's vehicles come from its
        /// occupied path (<see cref="BehindFront(float, out float)"/>).
        /// </summary>
        public static TrackPosition BogiePosition(RailNetwork network, TrackPosition front, float offset, out float reach)
        {
            TrackPosition pos = front.Reversed;
            reach = network.Advance(ref pos, offset);
            return pos;
        }

        /// <summary>A vehicle's pose for a front bogie position: centred between the first and last bogie.</summary>
        public static Pose ModelPose(RailNetwork network, TrackPosition front, IReadOnlyList<float> offsets)
        {
            float wheelbase = offsets != null && offsets.Count > 0 ? offsets[offsets.Count - 1] : 0f;
            Vector3 first = front.Position;
            Vector3 last = BogiePosition(network, front, wheelbase, out _).Position;
            Vector3 direction = first - last;
            if (direction.sqrMagnitude < 1e-4f) direction = front.Forward;
            return new Pose((first + last) * 0.5f, Quaternion.LookRotation(direction, front.Segment.Instance.transform.up));
        }

        /// <summary>The pose of a lone vehicle with its leading bogie at <paramref name="front"/>.</summary>
        public static Pose ModelPose(RailNetwork network, TrackPosition front, RollingStock vehicle) =>
            ModelPose(network, front, new[] { 0f, vehicle.bogieSpacing });

        /// <summary>Puts every vehicle midway between its two bogies, its A end towards its A bogie.</summary>
        private void PlaceModel()
        {
            if (State == TrainState.Derailed || !Front.IsValid) return;
            for (int i = 0; i < vehicles.Count; i++) PoseVehicle(i);
        }

        /// <summary>Puts one vehicle midway between its two bogies, its A end towards its A bogie (a derailed one stays).</summary>
        internal void PoseVehicle(int i)
        {
            if (TryGetPose(i, out Pose pose)) vehicles[i].transform.SetPositionAndRotation(pose.position, pose.rotation);
        }

        /// <summary>Where <see cref="PoseVehicle"/> would put a vehicle; false for a derailed one.</summary>
        internal bool TryGetPose(int i, out Pose pose)
        {
            pose = default;
            if (vehicles[i] == null || vehicles[i].OffTrack) return false; // a derailed one stays where it is
            TrackPosition a = BehindFront(Offset(FromFront(aBogie[i]), vehicles[i]), out _);
            Vector3 first = a.Position;
            Vector3 last = BehindFront(Offset(FromFront(bBogie[i]), vehicles[i]), out _).Position;
            Vector3 direction = first - last;
            // BogiePosition heads backwards along the train: towards the A end only while the engine pushes.
            if (direction.sqrMagnitude < 1e-4f) direction = engineLeads ? -a.Forward : a.Forward;
            pose = new Pose((first + last) * 0.5f, Quaternion.LookRotation(direction, a.Segment.Instance.transform.up));
            return true;
        }

        private void OnGUI()
        {
            if (!HasWarning) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 p = cam.WorldToScreenPoint(transform.position + Vector3.up);
            if (p.z <= 0f || RTSWindow.CoversScreenPoint(p)) return;

            if (warningStyle == null)
                warningStyle = new GUIStyle(GUI.skin.label) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            var rect = new Rect(p.x - 20f, Screen.height - p.y - 20f, 40f, 40f);
            warningStyle.normal.textColor = Color.black;
            GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), "!", warningStyle);
            warningStyle.normal.textColor = new Color(1f, 0.2f, 0.15f);
            GUI.Label(rect, "!", warningStyle);
        }

        #endregion
    }
}
