using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Physics for the vehicles a crash throws off the rails (docs/TrainCollisions.md section 6.3). Only while a crash
    /// is on: the vehicles get rigid bodies, joints for the couplers that held, and temporary colliders for the bridges
    /// and trains round them; after a few seconds, or once everything sleeps, all of it is removed and the poses stay.
    /// Physics runs in script mode and is stepped only here, so it costs nothing while no crash is on.
    /// </summary>
    [AddComponentMenu("")]
    public class WreckSimulator : MonoBehaviour
    {
        /// <summary>Tiles round a crash that get colliders for what is there.</summary>
        public const float Radius = 8f;
        public const float StepSeconds = 1f / 60f;
        public const float MaxSeconds = 8f;
        private const int MaxStepsPerFrame = 4;
        private const float SceneryInterval = 0.25f;
        private const float FallBelow = 5f;

        /// <summary>One vehicle thrown off the rails.</summary>
        public sealed class Body
        {
            public RollingStock Vehicle;
            public TrainController Train;
            public int Index;
            public DerailOutcome Outcome;
            public Pose OnTrack;
            /// <summary>The track under its middle when it left the rails.</summary>
            public TrackPosition Under;
            /// <summary>Tiles per second, and radians per second, as it leaves the rails.</summary>
            public Vector3 Velocity, Spin;
            /// <summary>An impulse (mass x tiles/s) given at a world point as it leaves, if any (an override's nose rising).</summary>
            public Vector3 Impulse, ImpulseAt;
            internal Rigidbody Rigid;
        }

        /// <summary>The physics of one crash, open from its first thrown vehicle until it freezes.</summary>
        public sealed class Crash
        {
            internal readonly List<Body> Bodies = new List<Body>();
            internal readonly List<TrainController> Trains = new List<TrainController>();
            internal readonly List<Component> Added = new List<Component>();
            internal readonly HashSet<(RollingStock, RollingStock)> Jointed = new HashSet<(RollingStock, RollingStock)>();
            internal GameObject Root;
            internal float Age, SceneryTimer, LastAdd;
            internal int Seed;
            /// <summary>The crash timeline is still playing: more vehicles may come.</summary>
            internal bool Playing;
        }

        private static PhysicsMaterial material;

        private readonly List<Crash> crashes = new List<Crash>();
        private readonly List<(RollingStock hit, RollingStock by, Vector3 relative)> strikes =
            new List<(RollingStock, RollingStock, Vector3)>();
        // Vehicles still on the rails that the crash timeline moves: their kinematic bodies are carried to a new target
        // each step (MovePosition), so what they touch feels their speed.
        private readonly Dictionary<RollingStock, (Rigidbody body, Pose from, Pose to)> movers =
            new Dictionary<RollingStock, (Rigidbody, Pose, Pose)>();
        private RailNetwork network;
        private float pending;
        private bool savedSettings, hadMode;
        private SimulationMode savedMode;
        private Vector3 savedGravity;

        /// <summary>A switch for the self-test: the vehicles on the rails stay where they are instead of being carried along.</summary>
        public static bool StaticNeighbours { get; set; }

        /// <summary>Crashes being simulated.</summary>
        public int ActiveCrashes => crashes.Count;
        /// <summary>Milliseconds the slowest <see cref="Step"/> took (the physics and the checks), for profiling.</summary>
        public float MaxStepMilliseconds { get; set; }
        /// <summary>The mean over the steps so far.</summary>
        public float MeanStepMilliseconds => steps > 0 ? totalMilliseconds / steps : 0f;
        private float totalMilliseconds;
        private int steps;
        /// <summary>Rigid bodies ever made (a check that a tunnel never gets any).</summary>
        public int BodiesCreated { get; private set; }

        public static WreckSimulator For(RailNetwork network)
        {
            if (!network.TryGetComponent(out WreckSimulator simulator)) simulator = network.gameObject.AddComponent<WreckSimulator>();
            simulator.network = network;
            return simulator;
        }

        private void OnDisable()
        {
            if (!savedSettings) return;
            Physics.simulationMode = savedMode;
            Physics.gravity = savedGravity;
            savedSettings = false;
        }

        private static PhysicsMaterial Material()
        {
            if (material != null) return material;
            material = new PhysicsMaterial("Wreck")
            {
                dynamicFriction = 0.6f, staticFriction = 0.7f, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Maximum, bounceCombine = PhysicsMaterialCombine.Maximum,
                hideFlags = HideFlags.HideAndDontSave,
            };
            return material;
        }

        private void Update()
        {
            if (crashes.Count == 0) { pending = 0f; return; }
            pending += Time.deltaTime;
            int steps = Mathf.Min(MaxStepsPerFrame, Mathf.FloorToInt(pending / StepSeconds));
            for (int i = 1; i <= steps; i++)
            {
                pending -= StepSeconds;
                Step(StepSeconds, i / (float)steps);
            }
            pending = Mathf.Min(pending, StepSeconds);
        }

        private void UseScriptPhysics()
        {
            if (savedSettings || !Application.isPlaying) return; // a self-test sets the settings itself
            savedSettings = true;
            savedMode = Physics.simulationMode;
            savedGravity = Physics.gravity;
            Physics.simulationMode = SimulationMode.Script;
            Physics.gravity = new Vector3(0f, -CrashConstants.WreckGravity, 0f);
        }

        /// <summary>
        /// Opens the physics of a crash: every vehicle of its trains, and of any running train near, becomes a kinematic
        /// body that stands in the way (the crash timeline moves those of its trains), and the bridges near get boxes.
        /// Vehicles are thrown off the rails one by one with <see cref="Add"/>, as the timeline derails them.
        /// </summary>
        public Crash Open(IReadOnlyList<TrainController> trains, int seed = 1)
        {
            UseScriptPhysics();
            var crash = new Crash { Root = new GameObject("Wreck colliders"), Playing = true, Seed = seed };
            crash.Root.transform.SetParent(transform, false);
            crash.Trains.AddRange(trains);

            Vector3 centre = Vector3.zero;
            int count = 0;
            foreach (TrainController train in trains)
                foreach (RollingStock vehicle in train.Vehicles)
                    if (vehicle != null)
                    {
                        centre += vehicle.transform.position;
                        count++;
                    }
            if (count > 0) centre /= count;
            float unit = network.World.VoxelSize;

            var none = new HashSet<RollingStock>();
            foreach (TrainController train in crash.Trains) MakeObstacles(crash, train, none, 0f, centre);
            foreach (TrainController train in TrainController.All.ToArray())
                if (train != null && train.Network == network && !crash.Trains.Contains(train) &&
                    !train.IsCrashed)
                    MakeObstacles(crash, train, none, Radius * unit, centre);
            MakeBridges(crash, centre, unit);
            crashes.Add(crash);
            return crash;
        }

        /// <summary>A vehicle leaves the rails: its kinematic body becomes a real one, with the speed and spin it left with,
        /// and joints to the neighbours whose coupler held.</summary>
        public void Add(Crash crash, Body body, ICollection<(TrainController train, int vehicle)> broken)
        {
            if (body.Vehicle == null || !crashes.Contains(crash)) return;
            crash.Bodies.Add(body);
            crash.LastAdd = crash.Age;
            RollingStock vehicle = body.Vehicle;
            if (!vehicle.TryGetComponent(out Rigidbody rigid)) rigid = AddBody(crash, vehicle, false);
            rigid.isKinematic = false;
            Limit(rigid);
            rigid.interpolation = RigidbodyInterpolation.Interpolate;
            rigid.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rigid.position = vehicle.transform.position;
            rigid.rotation = vehicle.transform.rotation;
            rigid.linearVelocity = body.Velocity;
            rigid.angularVelocity = body.Spin;
            body.Rigid = rigid;
            movers.Remove(vehicle); // it is no longer carried along the rails
            if (vehicle.TryGetComponent(out WreckContact contact)) contact.Simulated = true;
            else AddContact(crash, vehicle, true);
            if (body.Impulse != Vector3.zero) rigid.AddForceAtPosition(body.Impulse, body.ImpulseAt, ForceMode.Impulse);

            TrainController train = body.Train;
            foreach (int first in new[] { body.Index - 1, body.Index })
            {
                if (first < 0 || first + 1 >= train.Vehicles.Count) continue;
                RollingStock a = train.Vehicles[first], b = train.Vehicles[first + 1];
                if (a == null || b == null || (broken != null && broken.Contains((train, first)))) continue;
                if (a.TryGetComponent(out Rigidbody one) && b.TryGetComponent(out Rigidbody two) && crash.Jointed.Add((a, b)))
                    AddJoint(crash, a, one, two, new System.Random(unchecked(crash.Seed * 7919 + body.Index * 31 + first)));
            }
        }

        /// <summary>Whether a vehicle has a kinematic body the simulator carries (so the playback must not set its transform).</summary>
        public bool Carries(RollingStock vehicle) => vehicle.TryGetComponent(out Rigidbody body) && body.isKinematic;

        /// <summary>Where the crash timeline wants a vehicle on the rails by the end of the next step (called once a frame).</summary>
        public void SetTarget(RollingStock vehicle, Pose target)
        {
            if (!vehicle.TryGetComponent(out Rigidbody body) || !body.isKinematic) return;
            Pose from = movers.TryGetValue(vehicle, out var m) ? m.to : target;
            movers[vehicle] = (body, from, target);
        }

        /// <summary>The crash timeline has played out: no more vehicles come, and the crash ends once they have settled.</summary>
        public void Release(Crash crash) => crash.Playing = false;

        /// <summary>Gives the vehicles of a train that aren't simulated a kinematic body and box (all of them when
        /// <paramref name="reach"/> is 0, else those within it of the crash).</summary>
        private void MakeObstacles(Crash crash, TrainController train, HashSet<RollingStock> simulated, float reach,
                                   Vector3 centre)
        {
            foreach (RollingStock vehicle in train.Vehicles)
            {
                if (vehicle == null || simulated.Contains(vehicle) || vehicle.TryGetComponent(out Rigidbody _)) continue;
                if (reach > 0f && (vehicle.transform.position - centre).sqrMagnitude > reach * reach) continue;
                Rigidbody body = AddBody(crash, vehicle, true);
                body.isKinematic = true;
                AddContact(crash, vehicle, false);
            }
        }

        private Rigidbody AddBody(Crash crash, RollingStock vehicle, bool kinematic)
        {
            var body = vehicle.gameObject.AddComponent<Rigidbody>();
            body.mass = Mathf.Max(0.1f, vehicle.emptyMass);
            body.useGravity = true;
            body.linearDamping = 0.05f;
            body.angularDamping = 0.5f;
            if (!kinematic)
            {
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            }
            var box = vehicle.gameObject.AddComponent<BoxCollider>();
            Bounds bounds = vehicle.LocalBounds;
            box.center = bounds.center;
            box.size = Vector3.Scale(bounds.size, new Vector3(0.9f, 0.9f, 0.95f));
            box.sharedMaterial = Material();
            crash.Added.Add(body);
            crash.Added.Add(box);
            BodiesCreated++;
            return body;
        }

        /// <summary>The speed limits of a thrown vehicle: it may only be pushed out of an overlap slowly.</summary>
        private static void Limit(Rigidbody rigid)
        {
            rigid.maxDepenetrationVelocity = CrashConstants.WreckPushOut;
            rigid.maxLinearVelocity = CrashConstants.WreckMaxSpeed;
            rigid.maxAngularVelocity = CrashConstants.WreckMaxSpin;
        }

        private void AddContact(Crash crash, RollingStock vehicle, bool simulated)
        {
            WreckContact contact = vehicle.gameObject.AddComponent<WreckContact>();
            contact.Simulator = this;
            contact.Vehicle = vehicle;
            contact.Simulated = simulated;
            crash.Added.Add(contact);
        }

        private void MakeDynamic(Crash crash, Body b)
        {
            Rigidbody body = AddBody(crash, b.Vehicle, false);
            Limit(body);
            b.Rigid = body;
            body.position = b.Vehicle.transform.position;
            body.rotation = b.Vehicle.transform.rotation;
            body.linearVelocity = b.Velocity;
            body.angularVelocity = b.Spin;
            AddContact(crash, b.Vehicle, true);
        }

        /// <summary>
        /// A coupler: locked in place, free to swing within limits that differ from coupler to coupler (a bit of yaw, less
        /// pitch, little roll), with soft limits so the stop gives a little, and a break force that varies.
        /// </summary>
        private static void AddJoint(Crash crash, RollingStock a, Rigidbody first, Rigidbody second, System.Random random)
        {
            float Pick(float low, float high) => low + (high - low) * (float)random.NextDouble();
            var joint = a.gameObject.AddComponent<ConfigurableJoint>();
            joint.connectedBody = second;
            joint.autoConfigureConnectedAnchor = true;
            joint.anchor = new Vector3(0f, 0.25f, -a.length * 0.5f); // its B face, at coupler height
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
            joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Limited;
            float pitch = Pick(8f, 20f), yaw = Pick(30f, 60f), roll = Pick(5f, 15f);
            joint.lowAngularXLimit = new SoftJointLimit { limit = -pitch };
            joint.highAngularXLimit = new SoftJointLimit { limit = pitch };
            joint.angularYLimit = new SoftJointLimit { limit = yaw };
            joint.angularZLimit = new SoftJointLimit { limit = roll };
            float mass = first.mass + second.mass;
            joint.angularXLimitSpring = new SoftJointLimitSpring { spring = 40f * mass, damper = 4f * mass };
            joint.angularYZLimitSpring = new SoftJointLimitSpring { spring = 40f * mass, damper = 4f * mass };
            joint.breakForce = 40f * mass * Pick(0.7f, 1.3f);
            crash.Added.Add(joint);
        }

        /// <summary>Boxes for the deck and parapets of every bridge step near the crash.</summary>
        private void MakeBridges(Crash crash, Vector3 centre, float unit)
        {
            if (!network.TryGetComponent(out TrackStructures structures)) return;
            const float T = 1f / 16f;
            foreach (Segment segment in network.Segments)
            {
                if (!segment.IsValid) continue;
                TrackStructures.Built built = structures.Get(segment.Instance);
                if (built == null || built.Steps == null || built.Steps.Length == 0) continue;
                float step = segment.Length / built.Steps.Length;
                for (int i = 0; i < built.Steps.Length; i++)
                {
                    if (built.Steps[i] != TrackStructures.Support.Bridge) continue;
                    segment.Sample(segment.Length * (i + 0.5f) / built.Steps.Length, out Vector3 at, out Vector3 forward);
                    if ((at - centre).sqrMagnitude > Radius * Radius * unit * unit) continue;
                    Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
                    Vector3 across = rotation * Vector3.right;
                    AddBox(crash, at - Vector3.up * T * unit, rotation, new Vector3(15f * T, 2f * T, step * 1.05f) * unit);
                    // The parapets as drawn (x 6.75 to 7.5 texels, 1.5 high): a vehicle can still go over them.
                    foreach (float side in new[] { -1f, 1f })
                        AddBox(crash, at + across * (side * 7.125f * T * unit) + Vector3.up * 0.75f * T * unit, rotation,
                               new Vector3(0.75f * T, 1.5f * T, step * 1.05f) * unit);
                }
            }
        }

        private void AddBox(Crash crash, Vector3 position, Quaternion rotation, Vector3 size)
        {
            var go = new GameObject("Bridge box");
            go.transform.SetParent(crash.Root.transform, false);
            go.transform.SetPositionAndRotation(position, rotation);
            var box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.sharedMaterial = Material();
        }

        #region Stepping

        /// <summary>Advances the physics by <paramref name="dt"/> and ends the crashes that are over.</summary>
        public void Step(float dt, float fraction = 1f)
        {
            if (crashes.Count == 0) return;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            // The kinematic neighbours move on, a share of the way to their target for each step of the frame.
            foreach (var m in movers.Values)
            {
                if (m.body == null || StaticNeighbours) continue;
                m.body.MovePosition(Vector3.Lerp(m.from.position, m.to.position, fraction));
                m.body.MoveRotation(Quaternion.Slerp(m.from.rotation, m.to.rotation, fraction));
            }
            Physics.SyncTransforms();
            Physics.Simulate(dt);

            foreach ((RollingStock hit, RollingStock by, Vector3 relative) strike in strikes.ToArray())
                Strike(strike.hit, strike.by, strike.relative);
            strikes.Clear();

            foreach (Crash crash in crashes.ToArray())
            {
                crash.Age += dt;
                crash.SceneryTimer += dt;
                if (crash.SceneryTimer >= SceneryInterval)
                {
                    crash.SceneryTimer = 0f;
                    Knock(crash);
                }
                if (Over(crash)) Freeze(crash);
            }
            float ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000f / System.Diagnostics.Stopwatch.Frequency;
            MaxStepMilliseconds = Mathf.Max(MaxStepMilliseconds, ms);
            totalMilliseconds += ms;
            steps++;
        }

        private bool Over(Crash crash)
        {
            if (crash.Playing) return false;
            if (crash.Age - crash.LastAdd >= MaxSeconds) return true;
            foreach (Body b in crash.Bodies)
                if (b.Vehicle != null && b.Rigid != null && !b.Rigid.IsSleeping()) return false;
            return true;
        }

        /// <summary>Ends a crash: the physics comes off and the poses stay.</summary>
        private void Freeze(Crash crash)
        {
            crashes.Remove(crash);
            Knock(crash);
            foreach (TrainController train in crash.Trains)
                foreach (RollingStock vehicle in train.Vehicles)
                    if (vehicle != null) movers.Remove(vehicle);
            float lowest = network.World.transform.position.y - FallBelow * network.World.VoxelSize;
            foreach (Body b in crash.Bodies)
            {
                if (b.Vehicle == null) continue;
                // One that fell out of the world goes back to its posed place.
                if (b.Vehicle.transform.position.y < lowest)
                {
                    Pose target = WreckPose.TargetFor(network, b.Vehicle, b.OnTrack, b.Under, b.Outcome);
                    b.Vehicle.transform.SetPositionAndRotation(target.position, target.rotation);
                }
            }
            // Joints first, then the bodies they hang on.
            // At once, or the bodies they hang on are still there (and refuse to go) when those are destroyed.
            foreach (Component c in crash.Added) if (c is UnityEngine.Joint && c != null) DestroyImmediate(c);
            foreach (Component c in crash.Added) if (!(c is UnityEngine.Joint)) Remove(c);
            Remove(crash.Root);
            foreach (TrainController train in crash.Trains)
                if (train != null && train.HasOffTrack) train.RegisterWreck();
        }

        private static void Remove(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        #endregion

        #region Side strikes and scenery

        internal void ReportStrike(RollingStock by, RollingStock hit, Vector3 relative)
        {
            if (hit.Train == null || hit.OffTrack || hit.Train.IsCrashed) return;
            strikes.Add((hit, by, relative));
        }

        /// <summary>A thrown vehicle hit one of a running train: that one is thrown off too, and its train crashes.</summary>
        private void Strike(RollingStock hit, RollingStock by, Vector3 relative)
        {
            TrainController train = hit.Train;
            if (train == null || train.IsCrashed || hit.OffTrack || hit == null || by == null) return;
            Crash crash = crashes.Find(c => c.Bodies.Exists(b => b.Vehicle == by));
            if (crash == null) return;
            int index = -1;
            for (int i = 0; i < train.Vehicles.Count; i++) if (train.Vehicles[i] == hit) index = i;
            if (index < 0) return;

            Vector3 away = hit.transform.position - by.transform.position;
            away.y = 0f;
            int side = Vector3.Dot(hit.transform.right, away) >= 0f ? 1 : -1;
            var outcome = new DerailOutcome
            {
                Derails = true, Mode = DerailMode.Buckle, Side = side,
                Severity = relative.magnitude * CrashConstants.MetresPerTile,
            };
            train.EnterCrashedBy();
            Body body = train.Throw(index, outcome, away.normalized * Mathf.Min(1.5f, relative.magnitude * 0.5f), Vector3.zero);
            if (body == null) return;
            // Its kinematic body becomes a real one, and the vehicles it is coupled to hold on to it.
            if (hit.TryGetComponent(out Rigidbody kinematic)) { Remove(kinematic); crash.Added.Remove(kinematic); }
            if (hit.TryGetComponent(out BoxCollider box)) { Remove(box); crash.Added.Remove(box); }
            if (hit.TryGetComponent(out WreckContact contact)) { Remove(contact); crash.Added.Remove(contact); }
            Physics.SyncTransforms();
            crash.Bodies.Add(body);
            if (!crash.Trains.Contains(train)) crash.Trains.Add(train);
            var simulated = new HashSet<RollingStock>();
            foreach (Body b in crash.Bodies) simulated.Add(b.Vehicle);
            MakeObstacles(crash, train, simulated, 0f, hit.transform.position);
            MakeDynamic(crash, body);
            foreach (int first in new[] { index - 1, index })
            {
                if (first < 0 || first + 1 >= train.Vehicles.Count) continue;
                RollingStock a = train.Vehicles[first], b = train.Vehicles[first + 1];
                if (a.TryGetComponent(out Rigidbody one) && b.TryGetComponent(out Rigidbody two) && crash.Jointed.Add((a, b)))
                    AddJoint(crash, a, one, two, new System.Random(unchecked(crash.Seed * 104729 + first)));
            }
        }

        /// <summary>Knocks over the decorations under the thrown vehicles.</summary>
        private void Knock(Crash crash)
        {
            var hits = new List<(VoxelTerrain terrain, VoxelTerrain.PlacedObject placed)>();
            VoxelWorld world = network.World;
            foreach (Body b in crash.Bodies)
            {
                if (b.Vehicle == null || !b.Vehicle.TryGetComponent(out BoxCollider box)) continue;
                Bounds bounds = box.bounds;
                Vector3 low = world.transform.InverseTransformPoint(bounds.min) / world.VoxelSize;
                Vector3 high = world.transform.InverseTransformPoint(bounds.max) / world.VoxelSize;
                for (int x = Mathf.FloorToInt(Mathf.Min(low.x, high.x)); x <= Mathf.FloorToInt(Mathf.Max(low.x, high.x)); x++)
                for (int z = Mathf.FloorToInt(Mathf.Min(low.z, high.z)); z <= Mathf.FloorToInt(Mathf.Max(low.z, high.z)); z++)
                    foreach (VoxelOccupancy.Entry entry in world.Occupancy.At(new Vector2Int(x, z)))
                    {
                        if (entry.placed == null || entry.placed.instance == null || entry.placed.prefab == null) continue;
                        if (entry.placed.prefab.Category != VoxelPlaceableCategory.Decoration) continue;
                        if (!hits.Exists(h => h.placed == entry.placed)) hits.Add((entry.terrain, entry.placed));
                    }
            }
            foreach (var hit in hits) hit.terrain.RemoveObject(hit.placed.x, hit.placed.z, hit.placed.slot);
        }

        #endregion
    }
}
