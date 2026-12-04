using System.Collections.Generic;
using System.Linq;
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
        /// <summary>Seconds a crash's physics runs after the last vehicle came, before it settles (a test switch can shorten it).</summary>
        public static float MaxSeconds = 8f;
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
            /// <summary>The throw (tiles/s, world) and spin (rad/s) it is given over <see cref="CrashConstants.KickSeconds"/>, as forces.</summary>
            public Vector3 Kick, KickSpin;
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
            internal Vector3 Centre;
            internal float GroundRadius;
            internal MeshCollider Ground;
            /// <summary>Every bridge step of the network, and whether its deck and parapets are made yet.</summary>
            internal List<(Vector3 at, Quaternion rotation, float length)> Decks;
            internal bool[] DeckMade;
            internal float Age, SceneryTimer, ShapeTimer, LastAdd;
            /// <summary>Its own time limit (a re-settle after a delete has 3 s), and the settling after it.</summary>
            internal float MaxAge = MaxSeconds, SettleUntil = -1f, ExtraUntil = -1f;
            internal bool Settling;
            /// <summary>Told when a guided vehicle is knocked off the rails by contact (the playback takes it off the line).</summary>
            internal System.Action<RollingStock> ContactDerail;
            /// <summary>The model version each vehicle's collision shape was cut from.</summary>
            internal readonly Dictionary<RollingStock, int> ShapeVersion = new Dictionary<RollingStock, int>();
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
        /// <summary>A vehicle on the rails in a crash: a real body held to the track by a joint to a guide the playback moves.</summary>
        private sealed class Guide
        {
            internal RollingStock Vehicle;
            internal Crash Crash;
            internal Rigidbody Body, Anchor;
            internal ConfigurableJoint Joint;
            internal Pose From, To;
            internal Vector3 LastTarget, LastVelocity, Accel;
            internal bool Started;
            internal int Over;
            internal float ForceSign;
            internal bool EverObstructed;
            /// <summary>World units along its forward that it is held back from the run's place, because a neighbour on the
            /// rails ahead of it was stopped short (docs/CrashV2.md V3 follow-up: a queue, not a pass-through).</summary>
            internal float Hold;
            internal Vector3 Target;
        }

        private readonly Dictionary<RollingStock, Guide> guides = new Dictionary<RollingStock, Guide>();

        // Throws being given as forces (docs/CrashV2.md 4.3): acceleration at a point, spin, an override's push, time left.
        private sealed class Kicking
        {
            internal Rigidbody Body;
            internal Vector3 Accel, AtLocal, Spin, Push, PushAtLocal;
            internal float Left;
        }
        private readonly List<Kicking> kicks = new List<Kicking>();
        private readonly Dictionary<Rigidbody, Guide> guidedBodies = new Dictionary<Rigidbody, Guide>();
        // Pairs that overlapped when one became a real body: they ignore each other until apart, at most 1 s.
        private readonly List<(Collider a, Collider b, float left)> grace = new List<(Collider, Collider, float)>();

        /// <summary>A switch for the self-test and the lab: vehicles on the rails as real bodies on guides (docs/CrashV2.md 4.2), or kinematic.</summary>
        public static bool Guides { get; set; } = true;
        /// <summary>A switch for the self-test: a crash's physics opens at its start (with physics on), not at the first vehicle
        /// off the rails, so that the vehicles on the rails are on guides from the first step.</summary>
        public static bool OpenAtCrashStart { get; set; }
        /// <summary>Guided vehicles knocked off the rails by contact.</summary>
        public int ContactDerails { get; private set; }
        /// <summary>Steps a guided vehicle was held back by something in its way (the guide's push was limited).</summary>
        public int ObstructedSteps { get; private set; }
        /// <summary>World units: the furthest a guided vehicle that nothing got in the way of was from its guide at the end of the run.</summary>
        public float MaxFreeOffset { get; private set; }
        public int FreeParked { get; private set; }
        /// <summary>Pairs given an overlap's grace at a hand-over.</summary>
        public int GracePairs { get; private set; }

        public bool IsGuided(RollingStock vehicle) => vehicle != null && guides.ContainsKey(vehicle);

        /// <summary>Whether something the run doesn't know of ever got in the way of a guided vehicle.</summary>
        public bool WasObstructed(RollingStock vehicle) => vehicle != null && guides.TryGetValue(vehicle, out Guide g) && g.EverObstructed;
        internal bool IsGuided(Rigidbody body) => body != null && guidedBodies.ContainsKey(body);

        /// <summary>Seconds of physics stepped so far (what <see cref="WreckContact"/> stamps its touches with).</summary>
        internal float Clock { get; private set; }

        // What each frozen wreck rests on (docs/CrashV2.md 4.6, M6): deleting one of those lets it fall again.
        private readonly Dictionary<RollingStock, HashSet<RollingStock>> restsOn = new Dictionary<RollingStock, HashSet<RollingStock>>();

        /// <summary>Crashes that ran out of time while something still moved and were settled; bodies lowered at the freeze.</summary>
        public int Settled { get; private set; }
        public int Lowered { get; private set; }
        public int ExtraSeconds { get; private set; }

        /// <summary>The vehicles a frozen wreck vehicle rests on, as recorded at its freeze.</summary>
        public IReadOnlyCollection<RollingStock> RestsOn(RollingStock vehicle) =>
            restsOn.TryGetValue(vehicle, out HashSet<RollingStock> set) ? set : (IReadOnlyCollection<RollingStock>)System.Array.Empty<RollingStock>();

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
            crashes.Add(crash); // listed first: the guides ask whether their crash is open
            foreach (TrainController train in crash.Trains)
            {
                if (!Guides) { MakeObstacles(crash, train, none, 0f, centre); continue; }
                foreach (RollingStock vehicle in train.Vehicles)
                {
                    if (vehicle == null || vehicle.TryGetComponent(out Rigidbody _)) continue;
                    if (vehicle.OffTrack) MakeObstacle(crash, vehicle);
                    else MakeGuided(crash, vehicle);
                }
            }
            foreach (TrainController train in TrainController.All.ToArray())
                if (train != null && train.Network == network && !crash.Trains.Contains(train) &&
                    !train.IsCrashed)
                    MakeObstacles(crash, train, none, Radius * unit, centre);
            // The wrecks of earlier crashes near are solid: a new crash piles onto them.
            foreach (TrainController train in TrainController.All.ToArray())
                if (train != null && train.Network == network && !crash.Trains.Contains(train) && train.IsCrashed)
                    MakeStatic(crash, train, Radius * unit, centre);
            MakeBridges(crash, centre, unit);
            crash.Centre = centre;
            crash.GroundRadius = Radius;
            MakeGround(crash);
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
            bool wasGuided = Unguide(vehicle);
            if (!vehicle.TryGetComponent(out Rigidbody rigid)) rigid = AddBody(crash, vehicle, false);
            rigid.isKinematic = false;
            Limit(rigid);
            rigid.interpolation = RigidbodyInterpolation.Interpolate;
            rigid.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rigid.position = vehicle.transform.position;
            rigid.rotation = vehicle.transform.rotation;
            rigid.linearVelocity = body.Velocity;
            rigid.angularVelocity = Vector3.ClampMagnitude(body.Spin, CrashConstants.WreckMaxSpin);
            body.Rigid = rigid;
            movers.Remove(vehicle); // it is no longer carried along the rails
            if (vehicle.TryGetComponent(out WreckContact contact)) contact.Simulated = true;
            else AddContact(crash, vehicle, true);
            if (!KickAsForce)
            {
                // As before V4: the throw and the spin at once, the override's push as an impulse.
                rigid.linearVelocity += body.Kick;
                rigid.angularVelocity = Vector3.ClampMagnitude(rigid.angularVelocity + body.KickSpin, CrashConstants.WreckMaxSpin);
                if (body.Impulse != Vector3.zero) rigid.AddForceAtPosition(body.Impulse, body.ImpulseAt, ForceMode.Impulse);
            }
            else if (body.Kick != Vector3.zero || body.KickSpin != Vector3.zero || body.Impulse != Vector3.zero)
            {
                // Given over KickSeconds, at the centre of mass and 0.3 of its height up, so that it tips as well as slides.
                float seconds = Mathf.Max(StepSeconds, CrashConstants.KickSeconds);
                Bounds bounds = vehicle.LocalBounds;
                Vector3 at = rigid.centerOfMass + new Vector3(0f, 0.3f * bounds.size.y, 0f);
                kicks.Add(new Kicking
                {
                    Body = rigid, Accel = body.Kick / seconds, AtLocal = at, Spin = body.KickSpin / seconds,
                    Push = body.Impulse / seconds, PushAtLocal = vehicle.transform.InverseTransformPoint(body.ImpulseAt),
                    Left = seconds,
                });
            }
            // Whatever it overlaps as it is let go (a guide's slack, the run's crush at the ends) it leaves at its own speed,
            // not pushed out at once: a push-out in the first frame is a jump (docs/CrashV2.md V4, no jump at the hand-over).
            Grace(crash, vehicle);

            TrainController train = body.Train;
            foreach (int first in new[] { body.Index - 1, body.Index })
            {
                if (first < 0 || first + 1 >= train.Vehicles.Count) continue;
                RollingStock a = train.Vehicles[first], b = train.Vehicles[first + 1];
                if (a == null || b == null || (broken != null && broken.Contains((train, first)))) continue;
                // Not to a car still on the rails: its guide holds it rigidly on the line, and the coupler would pin the
                // thrown car upright (none of 50 rolled over with it).
                if (guides.ContainsKey(a) || guides.ContainsKey(b)) continue;
                if (a.TryGetComponent(out Rigidbody one) && b.TryGetComponent(out Rigidbody two) && crash.Jointed.Add((a, b)))
                    AddJoint(crash, a, one, two, new System.Random(unchecked(crash.Seed * 7919 + body.Index * 31 + first)));
            }
        }

        /// <summary>
        /// A train is deleted (docs/CrashV2.md 4.6, M6): the wreck vehicles of other trains that rest on its vehicles fall
        /// again, in a small crash of their own (its ground, the other wrecks solid), until they sleep, at most 3 s.
        /// </summary>
        public void Resettle(TrainController deleted)
        {
            var falling = new List<RollingStock>();
            foreach (var pair in restsOn)
                if (pair.Key != null && pair.Key.Train != deleted && pair.Value.Any(v => v != null && v.Train == deleted))
                    falling.Add(pair.Key);
            foreach (RollingStock v in falling) restsOn[v].RemoveWhere(x => x == null || x.Train == deleted);
            if (falling.Count > 0) Settle(falling, deleted);
        }

        /// <summary>Lets wreck vehicles fall and settle with physics (a delete, or the self-test dropping one).</summary>
        public void Settle(IList<RollingStock> vehicles, TrainController leaveOut = null)
        {
            UseScriptPhysics();
            var crash = new Crash { Root = new GameObject("Wreck colliders (settle)"), Playing = false, MaxAge = 3f, Settling = true, SettleUntil = 0f };
            crash.Root.transform.SetParent(transform, false);
            Vector3 centre = Vector3.zero;
            foreach (RollingStock v in vehicles) centre += v.transform.position / vehicles.Count;
            crashes.Add(crash);
            foreach (RollingStock v in vehicles)
            {
                if (v == null || v.TryGetComponent(out Rigidbody _)) continue;
                if (v.Train != null && !crash.Trains.Contains(v.Train)) crash.Trains.Add(v.Train);
                Rigidbody rigid = AddBody(crash, v, false);
                Limit(rigid);
                rigid.position = v.transform.position;
                rigid.rotation = v.transform.rotation;
                AddContact(crash, v, true);
                int index = v.Train != null ? v.Train.Vehicles.ToList().IndexOf(v) : -1;
                crash.Bodies.Add(new Body
                {
                    Vehicle = v, Train = v.Train, Index = index, Rigid = rigid,
                    OnTrack = new Pose(v.transform.position, v.transform.rotation),
                });
            }
            float unit = network.World.VoxelSize;
            foreach (TrainController train in TrainController.All.ToArray())
                if (train != null && train != leaveOut && train.Network == network && train.IsCrashed)
                    MakeStatic(crash, train, Radius * unit, centre);
            MakeBridges(crash, centre, unit);
            crash.Centre = centre;
            crash.GroundRadius = Radius;
            MakeGround(crash);
        }

        /// <summary>Whether a vehicle has a kinematic body the simulator carries (so the playback must not set its transform).</summary>
        public bool Carries(RollingStock vehicle) =>
            guides.ContainsKey(vehicle) || (vehicle.TryGetComponent(out Rigidbody body) && body.isKinematic);

        /// <summary>Where the crash timeline wants a vehicle on the rails by the end of the next step (called once a frame).</summary>
        public void SetTarget(RollingStock vehicle, Pose target)
        {
            if (guides.TryGetValue(vehicle, out Guide guide))
            {
                guide.From = guide.Started ? guide.To : target;
                guide.To = target;
                guide.Started = true;
                return;
            }
            if (!vehicle.TryGetComponent(out Rigidbody body) || !body.isKinematic) return;
            Pose from = movers.TryGetValue(vehicle, out var m) ? m.to : target;
            movers[vehicle] = (body, from, target);
        }

        /// <summary>
        /// A guided vehicle starts where the playback shows it (with its build-up, docs/CrashV2.md 4.3), not where its train
        /// last put it: body and guide both, so that nothing jumps when the physics opens.
        /// </summary>
        public void StartGuideAt(RollingStock vehicle, Pose pose)
        {
            if (!guides.TryGetValue(vehicle, out Guide guide) || guide.Body == null || guide.Anchor == null) return;
            vehicle.transform.SetPositionAndRotation(pose.position, pose.rotation);
            guide.Body.position = pose.position;
            guide.Body.rotation = pose.rotation;
            guide.Anchor.transform.SetPositionAndRotation(pose.position, pose.rotation);
            guide.Anchor.position = pose.position;
            guide.Anchor.rotation = pose.rotation;
            guide.From = guide.To = pose;
            guide.LastTarget = pose.position;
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
                MakeObstacle(crash, vehicle);
            }
        }

        private void MakeObstacle(Crash crash, RollingStock vehicle)
        {
            Rigidbody body = AddBody(crash, vehicle, true);
            body.isKinematic = true;
            AddContact(crash, vehicle, false);
        }

        #region Rail guides (docs/CrashV2.md 4.2)

        /// <summary>
        /// A vehicle of the crash still on the rails becomes a real body, held to the track by a joint to a kinematic guide
        /// that the playback moves where the run has it: sideways and up locked, along the track free and driven by a force
        /// limited to <see cref="CrashConstants.GuidePush"/> once something the run doesn't know of is in the way; yaw and roll
        /// locked, pitch free within ±4° on a spring.
        /// </summary>
        private void MakeGuided(Crash crash, RollingStock vehicle)
        {
            Rigidbody body = AddBody(crash, vehicle, false);
            body.isKinematic = false;
            Limit(body);
            body.solverIterations = 12;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.position = vehicle.transform.position;
            body.rotation = vehicle.transform.rotation;
            AddContact(crash, vehicle, false);

            var anchorObject = new GameObject("Guide " + vehicle.name);
            anchorObject.transform.SetParent(crash.Root.transform, false);
            anchorObject.transform.SetPositionAndRotation(vehicle.transform.position, vehicle.transform.rotation);
            Rigidbody anchor = anchorObject.AddComponent<Rigidbody>();
            anchor.isKinematic = true;
            anchor.interpolation = RigidbodyInterpolation.Interpolate;

            var joint = vehicle.gameObject.AddComponent<ConfigurableJoint>();
            joint.connectedBody = anchor;
            joint.autoConfigureConnectedAnchor = false;
            joint.anchor = Vector3.zero; // at rail height, under its middle
            joint.connectedAnchor = Vector3.zero;
            joint.axis = Vector3.right;
            joint.secondaryAxis = Vector3.up; // joint z is then along the track
            joint.enableCollision = false;
            joint.xMotion = ConfigurableJointMotion.Locked;
            joint.yMotion = ConfigurableJointMotion.Locked;
            joint.zMotion = ConfigurableJointMotion.Free;
            joint.angularXMotion = ConfigurableJointMotion.Limited; // pitch
            joint.angularYMotion = ConfigurableJointMotion.Locked;
            joint.angularZMotion = ConfigurableJointMotion.Locked;
            joint.lowAngularXLimit = new SoftJointLimit { limit = -4f };
            joint.highAngularXLimit = new SoftJointLimit { limit = 4f };
            joint.rotationDriveMode = RotationDriveMode.XYAndZ;
            joint.angularXDrive = new JointDrive { positionSpring = 30f * body.mass, positionDamper = 3f * body.mass, maximumForce = float.MaxValue };
            crash.Added.Add(joint);

            Pose now = new Pose(vehicle.transform.position, vehicle.transform.rotation);
            var guide = new Guide
            {
                Vehicle = vehicle, Crash = crash, Body = body, Anchor = anchor, Joint = joint, From = now, To = now,
                LastTarget = now.position,
            };
            // The run moves the vehicles on the rails against each other: between them, the run decides, not the physics.
            foreach (Guide other in guides.Values)
                if (other.Crash == crash) IgnorePair(vehicle, other.Vehicle, true);
            guides[vehicle] = guide;
            guidedBodies[body] = guide;
        }

        private static void IgnorePair(RollingStock a, RollingStock b, bool ignore)
        {
            if (a == null || b == null) return;
            foreach (BoxCollider x in a.GetComponents<BoxCollider>())
                foreach (BoxCollider y in b.GetComponents<BoxCollider>())
                    if (x != null && y != null) Physics.IgnoreCollision(x, y, ignore);
        }

        /// <summary>Takes a vehicle off its guide (it leaves the rails, or the run is over). False if it had none.</summary>
        private bool Unguide(RollingStock vehicle)
        {
            if (vehicle == null || !guides.TryGetValue(vehicle, out Guide guide)) return false;
            guides.Remove(vehicle);
            guidedBodies.Remove(guide.Body);
            if (guide.Joint != null) { guide.Crash.Added.Remove(guide.Joint); DestroyImmediate(guide.Joint); }
            if (guide.Anchor != null) Remove(guide.Anchor.gameObject);
            foreach (Guide other in guides.Values)
                if (other.Crash == guide.Crash) IgnorePair(vehicle, other.Vehicle, false);
            if (vehicle.TryGetComponent(out WreckContact contact)) contact.Obstructed = false;
            return true;
        }

        /// <summary>
        /// Where a guided vehicle's body is now against where the run put it (its guide), in world units; false if it has no
        /// guide. The playback reads it at the end of the run.
        /// </summary>
        public bool TryGuideOffset(RollingStock vehicle, out Vector3 offset)
        {
            offset = Vector3.zero;
            if (!guides.TryGetValue(vehicle, out Guide guide) || guide.Body == null || guide.Anchor == null) return false;
            offset = guide.Body.position - guide.Anchor.position;
            return true;
        }

        /// <summary>The run is over for a guided vehicle: it stays on the rails where it was put, as a kinematic body that the
        /// thrown ones still settle against.</summary>
        public void Park(RollingStock vehicle)
        {
            if (guides.TryGetValue(vehicle, out Guide guide) && !guide.EverObstructed && guide.Body != null && guide.Anchor != null)
            {
                MaxFreeOffset = Mathf.Max(MaxFreeOffset, Vector3.Distance(guide.Body.position, guide.Anchor.position));
                FreeParked++;
            }
            if (!Unguide(vehicle) || !vehicle.TryGetComponent(out Rigidbody body)) return;
            body.isKinematic = true;
            body.position = vehicle.transform.position;
            body.rotation = vehicle.transform.rotation;
        }

        /// <summary>Moves the guides a share of the way to their targets, and pushes each vehicle after its guide.</summary>
        /// <summary>Whether a vehicle leaving the rails is thrown by forces over <see cref="CrashConstants.KickSeconds"/>
        /// (docs/CrashV2.md 4.3) rather than at once. A switch for comparing in the lab and the self-test.</summary>
        public static bool KickAsForce = true;

        /// <summary>The pitching push of the jolt, per unit of mass: the guide's pitch spring (30) times about 3 degrees.</summary>
        private const float JoltMax = 1.5f;

        /// <summary>Texels two neighbours on the rails may close up beyond what the run has before the one behind is held.</summary>
        private const float QueueSlackTexels = 1f;
        /// <summary>Tiles a second a hold lets go again once nothing ahead needs it.</summary>
        private const float HoldRelease = 1f;

        /// <summary>
        /// Vehicles on the rails of the same train go through each other's colliders (the run decides between them), so when
        /// the physics stops one short (a wreck across the line), the run would drive the next one into it. Instead, the one
        /// that didn't move off its place is held back by as much as the pair closed up beyond the run's gap, along the
        /// chain: a queue that stops where the stopped car is.
        /// </summary>
        /// <summary>Whether cars on the rails queue behind one stopped short (<see cref="HoldQueues"/>). A switch for the self-test.</summary>
        public static bool Queues = true;

        private void HoldQueues(float dt)
        {
            float unit = network != null && network.World != null ? network.World.VoxelSize : 1f;
            float slack = QueueSlackTexels * VoxelMesher.Texel * unit;
            foreach (Guide g in guides.Values)
                if (g.Body != null) g.Hold = Mathf.MoveTowards(g.Hold, 0f, HoldRelease * unit * dt);
            var pairs = new List<(Guide a, Guide b)>();
            foreach (Guide g in guides.Values)
            {
                if (g.Body == null || g.Vehicle == null || g.Vehicle.Train == null) continue;
                IReadOnlyList<RollingStock> list = g.Vehicle.Train.Vehicles;
                int i = -1;
                for (int k = 0; k < list.Count; k++) if (list[k] == g.Vehicle) i = k;
                if (i < 0 || i + 1 >= list.Count || list[i + 1] == null) continue;
                if (guides.TryGetValue(list[i + 1], out Guide next) && next.Body != null && next.Crash == g.Crash) pairs.Add((g, next));
            }
            for (int pass = 0; pass < 4; pass++)
                foreach (var (a, b) in pairs)
                {
                    Vector3 apart = b.Target - a.Target;
                    float runGap = apart.magnitude;
                    if (runGap < 1e-4f) continue;
                    Vector3 dir = apart / runGap;
                    Vector3 fa = a.Body.rotation * Vector3.forward, fb = b.Body.rotation * Vector3.forward;
                    float keep = runGap - slack;
                    if (Vector3.Dot(b.Body.position - a.Body.position, dir) >= keep) continue;
                    // The one stopped short is the one its body is pushed off the run's place towards the other; the other
                    // yields: its aim is put the run's gap from where the stopped one's body is (set, not added up).
                    float intoB = Vector3.Dot(a.Body.position - a.Target, dir);
                    float intoA = -Vector3.Dot(b.Body.position - b.Target, dir);
                    if (intoB >= intoA)
                    {
                        float need = keep - Vector3.Dot(b.Target + fb * b.Hold - a.Body.position, dir);
                        if (need > 0f) b.Hold += need * Mathf.Sign(Vector3.Dot(dir, fb));
                    }
                    else
                    {
                        float need = keep - Vector3.Dot(b.Body.position - (a.Target + fa * a.Hold), dir);
                        if (need > 0f) a.Hold -= need * Mathf.Sign(Vector3.Dot(dir, fa));
                    }
                }
            foreach (var (a, b) in pairs)
            {
                if (Mathf.Abs(a.Hold) > slack) a.EverObstructed = true;
                if (Mathf.Abs(b.Hold) > slack) b.EverObstructed = true;
            }
        }

        private void DriveGuides(float dt, float fraction)
        {
            foreach (Guide g in guides.Values)
            {
                if (g.Body == null || g.Anchor == null) continue;
                // The self-test's switch holds the vehicles on the rails where they are, as it does the kinematic ones.
                if (StaticNeighbours) g.From = g.To = new Pose(g.LastTarget, g.Anchor.rotation);
                g.Target = Vector3.Lerp(g.From.position, g.To.position, fraction);
            }
            if (Queues) HoldQueues(dt);
            foreach (Guide g in guides.Values)
            {
                if (g.Body == null || g.Anchor == null) continue;
                Vector3 target = g.Target;
                g.Anchor.MovePosition(target);
                g.Anchor.MoveRotation(Quaternion.Slerp(g.From.rotation, g.To.rotation, fraction));
                Vector3 velocity = (target - g.LastTarget) / dt;
                g.Accel = Vector3.ClampMagnitude((velocity - g.LastVelocity) / dt, 200f);
                g.LastTarget = target;
                g.LastVelocity = velocity;
                Vector3 forward = g.Body.rotation * Vector3.forward;
                float mass = g.Body.mass;
                float dz = Vector3.Dot(target + forward * g.Hold - g.Body.position, forward);
                float dv = Vector3.Dot(velocity - g.Body.linearVelocity, forward);
                float force = mass * (200f * dz + 20f * dv + Vector3.Dot(g.Accel, forward));
                bool obstructed = g.Vehicle.TryGetComponent(out WreckContact contact) && contact.Obstructed;
                if (obstructed) { ObstructedSteps++; g.EverObstructed = true; }
                float cap = (obstructed ? CrashConstants.GuidePush : CrashConstants.GuideHold) * mass;
                g.Body.AddForce(forward * Mathf.Clamp(force, -cap, cap), ForceMode.Force);
                // The jolt (docs/CrashV2.md 4.4): the run's change of speed, felt at rail height under a body whose weight is
                // higher up, pitches it on the guide's spring: the nose dips as it is stopped. At most about 3 degrees.
                Vector3 right = g.Body.rotation * Vector3.right;
                float height = Vector3.Dot(g.Body.worldCenterOfMass - g.Anchor.position, g.Body.rotation * Vector3.up);
                float pitch = Mathf.Clamp(-Vector3.Dot(g.Accel, forward) * height, -JoltMax, JoltMax);
                g.Body.AddTorque(right * (pitch * mass), ForceMode.Force);
                if (contact != null) contact.Obstructed = false;
            }
        }

        /// <summary>
        /// After a step: a guided vehicle that its joint had to hold sideways or up by more than its share of its weight
        /// (beyond what following the guide takes) for 3 steps in a row is knocked off the rails.
        /// </summary>
        private void CheckGuides()
        {
            List<Guide> knocked = null;
            float g0 = CrashConstants.WreckGravity;
            foreach (Guide g in guides.Values)
            {
                if (g.Joint == null || g.Body == null) continue;
                Vector3 expected = g.Body.mass * (g.Accel + new Vector3(0f, g0, 0f)); // what holding it to the guide takes
                Vector3 force = g.Joint.currentForce;
                if (g.ForceSign == 0f) g.ForceSign = Vector3.Dot(force, expected) >= 0f ? 1f : -1f;
                Vector3 excess = g.ForceSign * force - expected;
                Vector3 right = g.Body.rotation * Vector3.right, up = g.Body.rotation * Vector3.up;
                float limit = CrashConstants.GuideBreakShare * g.Body.mass * g0;
                bool over = Mathf.Abs(Vector3.Dot(excess, right)) > limit || -Vector3.Dot(excess, up) > limit;
                g.Over = over ? g.Over + 1 : 0;
                if (g.Over >= 3) (knocked ??= new List<Guide>()).Add(g);
            }
            if (knocked == null) return;
            foreach (Guide g in knocked)
            {
                if (!guides.ContainsKey(g.Vehicle)) continue;
                ContactDerails++;
                if (g.Crash.ContactDerail != null) g.Crash.ContactDerail(g.Vehicle);
                else Park(g.Vehicle);
            }
        }

        /// <summary>
        /// A vehicle has just become a free body: each pair of its shapes and another vehicle's that overlap ignore each
        /// other until apart, at most 1 s, so it isn't shot out of the overlap (docs/CrashV2.md 4.2, P4).
        /// </summary>
        private void Grace(Crash crash, RollingStock vehicle)
        {
            Physics.SyncTransforms();
            BoxCollider[] mine = vehicle.GetComponents<BoxCollider>();
            foreach (Component c in crash.Added.ToArray())
            {
                if (!(c is BoxCollider other) || other == null || other.gameObject == vehicle.gameObject) continue;
                foreach (BoxCollider box in mine)
                {
                    if (!Physics.ComputePenetration(box, box.transform.position, box.transform.rotation, other,
                                                    other.transform.position, other.transform.rotation, out _, out _)) continue;
                    Physics.IgnoreCollision(box, other, true);
                    grace.Add((box, other, 1f));
                    GracePairs++;
                }
            }
        }

        private void UpdateGrace(float dt)
        {
            for (int i = grace.Count - 1; i >= 0; i--)
            {
                var (a, b, left) = grace[i];
                left -= dt;
                bool gone = a == null || b == null;
                bool apart = gone || !Physics.ComputePenetration(a, a.transform.position, a.transform.rotation, b,
                                                                   b.transform.position, b.transform.rotation, out _, out _);
                if (left <= 0f || apart)
                {
                    if (!gone) Physics.IgnoreCollision(a, b, false);
                    grace.RemoveAt(i);
                }
                else grace[i] = (a, b, left);
            }
        }

        #endregion

        /// <summary>The vehicles of a crashed train near, as static shapes (no body): a wreck that doesn't move.</summary>
        private void MakeStatic(Crash crash, TrainController train, float reach, Vector3 centre)
        {
            foreach (RollingStock vehicle in train.Vehicles)
            {
                if (vehicle == null || vehicle.TryGetComponent(out Rigidbody _) || vehicle.TryGetComponent(out BoxCollider _)) continue;
                if ((vehicle.transform.position - centre).sqrMagnitude > reach * reach) continue;
                foreach (BoxCollider box in AddShape(vehicle)) crash.Added.Add(box);
            }
        }

        #region Crash ground

        /// <summary>Milliseconds the last crash ground took to build.</summary>
        public float GroundMilliseconds { get; private set; }

        /// <summary>The crash's ground, if it made one (the world has no colliders of its own).</summary>
        public MeshCollider GroundOf(Crash crash) => crash.Ground;

        /// <summary>
        /// The crash's own ground (docs/CrashV2.md 4.1), so that it needs no terrain colliders: a mesh from the heightmap round
        /// the crash, a quad per tile following its top, and the walls of the steps between tiles. Tiles a tunnel runs through
        /// are left out. Nothing when the world has its own colliders.
        /// </summary>
        private void MakeGround(Crash crash)
        {
            VoxelWorld world = network.World;
            if (world.GenerateColliders) return;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            float unit = world.VoxelSize;
            Vector3 grid = world.transform.InverseTransformPoint(crash.Centre) / unit;
            int r = Mathf.CeilToInt(crash.GroundRadius);
            int cx = Mathf.FloorToInt(grid.x), cz = Mathf.FloorToInt(grid.z);
            var tunnels = TunnelTiles();
            int size = 2 * r + 1;
            // The height at each tile's four corners (just inside the tile), NaN where there is no ground.
            var corner = new float[size, size, 4];
            for (int i = 0; i < size; i++)
            for (int j = 0; j < size; j++)
            {
                int x = cx - r + i, z = cz - r + j;
                for (int k = 0; k < 4; k++)
                {
                    corner[i, j, k] = float.NaN;
                    if (tunnels.Contains(new Vector2Int(x, z))) continue;
                    float fx = (k & 1) == 0 ? 0.01f : 0.99f, fz = (k & 2) == 0 ? 0.01f : 0.99f;
                    Vector3 at = world.transform.TransformPoint(new Vector3(x + fx, 0f, z + fz) * unit);
                    if (WreckPose.TryGround(world, at, out float y)) corner[i, j, k] = world.transform.InverseTransformPoint(new Vector3(at.x, y, at.z)).y;
                }
            }
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            Vector3 V(int i, int j, int k)
            {
                int x = cx - r + i + (k & 1), z = cz - r + j + ((k & 2) >> 1);
                return new Vector3(x * unit, corner[i, j, k], z * unit);
            }
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) // a b c d round, facing up or out
            {
                int n = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                triangles.Add(n); triangles.Add(n + 1); triangles.Add(n + 2);
                triangles.Add(n); triangles.Add(n + 2); triangles.Add(n + 3);
                // Both sides, so a body can't fall through a wall from behind.
                triangles.Add(n); triangles.Add(n + 2); triangles.Add(n + 1);
                triangles.Add(n); triangles.Add(n + 3); triangles.Add(n + 2);
            }
            for (int i = 0; i < size; i++)
            for (int j = 0; j < size; j++)
            {
                if (float.IsNaN(corner[i, j, 0]) || float.IsNaN(corner[i, j, 1]) || float.IsNaN(corner[i, j, 2]) || float.IsNaN(corner[i, j, 3])) continue;
                Quad(V(i, j, 0), V(i, j, 2), V(i, j, 3), V(i, j, 1));
                // The walls to the +x and +z neighbours where the edges differ (a step in the terrain).
                if (i + 1 < size && !float.IsNaN(corner[i + 1, j, 0]))
                {
                    Vector3 a = V(i, j, 1), b = V(i, j, 3), c = V(i + 1, j, 2), d = V(i + 1, j, 0);
                    c.x = a.x; d.x = a.x;
                    if (Mathf.Abs(a.y - d.y) > 0.01f * unit || Mathf.Abs(b.y - c.y) > 0.01f * unit) Quad(a, b, c, d);
                }
                if (j + 1 < size && !float.IsNaN(corner[i, j + 1, 0]))
                {
                    Vector3 a = V(i, j, 2), b = V(i, j, 3), c = V(i, j + 1, 1), d = V(i, j + 1, 0);
                    c.z = a.z; d.z = a.z;
                    if (Mathf.Abs(a.y - d.y) > 0.01f * unit || Mathf.Abs(b.y - c.y) > 0.01f * unit) Quad(a, b, c, d);
                }
            }
            if (crash.Ground == null)
            {
                var go = new GameObject("Crash ground");
                go.transform.SetParent(crash.Root.transform, false);
                crash.Ground = go.AddComponent<MeshCollider>();
                crash.Ground.sharedMaterial = Material();
            }
            // In the world's frame: the root sits at the simulator, so put the ground's object where the world is.
            crash.Ground.transform.SetPositionAndRotation(world.transform.position, world.transform.rotation);
            crash.Ground.transform.localScale = Vector3.one;
            Mesh old = crash.Ground.sharedMesh;
            var mesh = new Mesh { name = "Crash ground", hideFlags = HideFlags.HideAndDontSave };
            mesh.indexFormat = vertices.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            crash.Ground.sharedMesh = mesh;
            if (old != null) Remove(old);
            GroundMilliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000f / System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>The world columns a tunnel runs through.</summary>
        private HashSet<Vector2Int> TunnelTiles()
        {
            var tiles = new HashSet<Vector2Int>();
            VoxelWorld world = network.World;
            foreach (Segment segment in network.Segments)
            {
                if (!network.IsTunnel(segment)) continue;
                for (float d = 0f; d <= segment.Length; d += 0.2f)
                {
                    segment.Sample(Mathf.Min(d, segment.Length), out Vector3 at, out _);
                    Vector3 g = world.transform.InverseTransformPoint(at) / world.VoxelSize;
                    tiles.Add(new Vector2Int(Mathf.FloorToInt(g.x), Mathf.FloorToInt(g.z)));
                }
            }
            return tiles;
        }

        /// <summary>Grows the crash ground by 4 tiles when a thrown body comes within 2 tiles of its edge.</summary>
        private void GrowGround(Crash crash)
        {
            if (crash.Ground == null) return;
            float unit = network.World.VoxelSize, reach = (crash.GroundRadius - 2f) * unit;
            foreach (Body b in crash.Bodies)
            {
                if (b.Vehicle == null) continue;
                Vector3 d = b.Vehicle.transform.position - crash.Centre;
                if (Mathf.Abs(d.x) < reach && Mathf.Abs(d.z) < reach) continue;
                crash.GroundRadius += 4f;
                MakeGround(crash);
                return;
            }
        }

        #endregion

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
            crash.Added.Add(body);
            foreach (BoxCollider box in AddShape(vehicle)) crash.Added.Add(box);
            crash.ShapeVersion[vehicle] = vehicle.TryGetComponent(out VehicleDamage damage) ? damage.Version : 0;
            BodiesCreated++;
            return body;
        }

        /// <summary>Texels long, the slices a vehicle's collision shape is cut into.</summary>
        private const int SliceTexels = 4;

        /// <summary>
        /// The vehicle's collision shape: a box for every slice of its voxel model along its length, as high and wide as the
        /// model is there (as crumpled so far), so that what rests on it or hits it meets what is drawn, not the box round
        /// the whole vehicle. The two end slices stop short of the coupler face, so that cars coupled to each other don't
        /// touch until they swing. A single box when it has no voxel model.
        /// </summary>
        public static List<BoxCollider> AddShape(RollingStock vehicle)
        {
            var boxes = new List<BoxCollider>();
            foreach (var (centre, size) in ShapeBoxes(vehicle))
            {
                var box = vehicle.gameObject.AddComponent<BoxCollider>();
                box.center = centre;
                box.size = size;
                box.sharedMaterial = Material();
                boxes.Add(box);
            }
            return boxes;
        }

        /// <summary>The boxes of <see cref="AddShape"/> in the vehicle's own frame, without making colliders.</summary>
        public static List<(Vector3 centre, Vector3 size)> ShapeBoxes(RollingStock vehicle)
        {
            var boxes = new List<(Vector3, Vector3)>();
            IEnumerable<Vector3Int> cells = null;
            if (vehicle.TryGetComponent(out VehicleDamage damage) && damage.CellCount > 0) cells = damage.Cells.Keys;
            else if (vehicle.voxelGrid != null && vehicle.voxelGrid.cells != null && vehicle.voxelGrid.cells.Length > 0) cells = vehicle.voxelGrid.cells;
            Transform model = vehicle.transform.Find("Body");
            if (cells == null || model == null)
            {
                Bounds bounds = vehicle.LocalBounds;
                boxes.Add((bounds.center, Vector3.Scale(bounds.size, new Vector3(0.9f, 0.9f, 0.95f))));
                return boxes;
            }
            var slices = new SortedDictionary<int, (Vector3Int min, Vector3Int max)>();
            int zMin = int.MaxValue, zMax = int.MinValue;
            foreach (Vector3Int c in cells)
            {
                zMin = Mathf.Min(zMin, c.z);
                zMax = Mathf.Max(zMax, c.z);
            }
            // Cells per slice and height: thin parts on top (a pantograph, a horn, a brake wheel) don't make the box taller.
            var rows = new Dictionary<(int, int), int>();
            foreach (Vector3Int c in cells)
            {
                var row = ((c.z - zMin) / SliceTexels, c.y);
                rows[row] = rows.TryGetValue(row, out int n) ? n + 1 : 1;
            }
            var widest = new Dictionary<int, int>();
            foreach (var row in rows) widest[row.Key.Item1] = Mathf.Max(widest.TryGetValue(row.Key.Item1, out int w) ? w : 0, row.Value);
            // The top of each slice: its highest row that is at least a quarter as full as its fullest row.
            var top = new Dictionary<int, int>();
            foreach (var row in rows)
                if (row.Value * 4 >= widest[row.Key.Item1])
                    top[row.Key.Item1] = Mathf.Max(top.TryGetValue(row.Key.Item1, out int t) ? t : int.MinValue, row.Key.Item2);
            foreach (Vector3Int c in cells)
            {
                int key = (c.z - zMin) / SliceTexels;
                if (c.y > top[key]) continue;
                slices[key] = slices.TryGetValue(key, out var s) ? (Vector3Int.Min(s.min, c), Vector3Int.Max(s.max, c)) : (c, c);
            }
            Matrix4x4 toVehicle = vehicle.transform.worldToLocalMatrix * model.localToWorldMatrix;
            const float T = VoxelMesher.Texel;
            foreach (var slice in slices.Values)
            {
                // Cells span key to key + 1; the slices at the two ends give up 1.5 texels at the coupler face.
                Vector3 low = (Vector3)slice.min * T, high = ((Vector3)slice.max + Vector3.one) * T;
                if (slice.min.z == zMin) low.z += 1.5f * T;
                if (slice.max.z == zMax) high.z -= 1.5f * T;
                if (high.z - low.z < 0.5f * T) continue;
                Vector3 a = toVehicle.MultiplyPoint3x4(low), b = toVehicle.MultiplyPoint3x4(high);
                boxes.Add(((a + b) * 0.5f, new Vector3(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y), Mathf.Abs(b.z - a.z))));
            }
            return boxes;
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
            body.angularVelocity = Vector3.ClampMagnitude(b.Spin, CrashConstants.WreckMaxSpin);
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
            // Coupled cars still collide: a jackknife stops where their ends meet instead of one passing through the other.
            joint.enableCollision = true;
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

        /// <summary>
        /// Boxes for the deck and parapets of every bridge step near the crash. The rest are listed and made when a vehicle
        /// of the crash comes near (<see cref="CoverDecks"/>): a long train's cars can be thrown well away from the impact,
        /// and with no deck under them they fell through the bridge to the ground.
        /// </summary>
        private void MakeBridges(Crash crash, Vector3 centre, float unit)
        {
            crash.Decks = new List<(Vector3, Quaternion, float)>();
            if (network.TryGetComponent(out TrackStructures structures))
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
                        crash.Decks.Add((at, Quaternion.LookRotation(forward, Vector3.up), step));
                    }
                }
            crash.DeckMade = new bool[crash.Decks.Count];
            for (int i = 0; i < crash.Decks.Count; i++)
                if ((crash.Decks[i].at - centre).sqrMagnitude <= Radius * Radius * unit * unit) MakeDeck(crash, i);
            CoverDecks(crash);
        }

        /// <summary>Makes the deck under every vehicle of the crash that is within <see cref="DeckReach"/> tiles of one.</summary>
        private void CoverDecks(Crash crash)
        {
            if (crash.Decks == null) return;
            float unit = network.World.VoxelSize, reach = DeckReach * unit;
            for (int i = 0; i < crash.Decks.Count; i++)
            {
                if (crash.DeckMade[i]) continue;
                Vector3 at = crash.Decks[i].at;
                foreach (TrainController train in crash.Trains)
                {
                    if (train == null) continue;
                    foreach (RollingStock v in train.Vehicles)
                    {
                        if (v == null) continue;
                        Vector3 d = v.transform.position - at;
                        d.y = 0f;
                        if (d.sqrMagnitude > reach * reach) continue;
                        MakeDeck(crash, i);
                        break;
                    }
                    if (crash.DeckMade[i]) break;
                }
            }
        }

        /// <summary>How near (tiles) a vehicle of a crash must be to a bridge step for its deck to be made.</summary>
        public const float DeckReach = 4f;

        private void MakeDeck(Crash crash, int index)
        {
            const float T = 1f / 16f;
            float unit = network.World.VoxelSize;
            crash.DeckMade[index] = true;
            var (at, rotation, step) = crash.Decks[index];
            Vector3 across = rotation * Vector3.right;
            AddBox(crash, at - Vector3.up * T * unit, rotation, new Vector3(15f * T, 2f * T, step * 1.05f) * unit);
            // The parapets as drawn (x 6.75 to 7.5 texels, 1.5 high): a vehicle can still go over them.
            foreach (float side in new[] { -1f, 1f })
                AddBox(crash, at + across * (side * 7.125f * T * unit) + Vector3.up * 0.75f * T * unit, rotation,
                       new Vector3(0.75f * T, 1.5f * T, step * 1.05f) * unit);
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
            DriveGuides(dt, fraction);
            for (int i = kicks.Count - 1; i >= 0; i--)
            {
                Kicking k = kicks[i];
                if (k.Body == null || k.Body.isKinematic || k.Left <= 0f) { kicks.RemoveAt(i); continue; }
                Transform t = k.Body.transform;
                k.Body.AddForceAtPosition(k.Accel * k.Body.mass, t.TransformPoint(k.AtLocal), ForceMode.Force);
                if (k.Spin != Vector3.zero) k.Body.AddTorque(k.Spin, ForceMode.Acceleration);
                if (k.Push != Vector3.zero) k.Body.AddForceAtPosition(k.Push, t.TransformPoint(k.PushAtLocal), ForceMode.Force);
                k.Left -= dt;
            }
            Physics.SyncTransforms();
            RecordVelocities();
            Physics.Simulate(dt);
            Clock += dt;
            Guard();
            CheckGuides();
            UpdateGrace(dt);

            foreach ((RollingStock hit, RollingStock by, Vector3 relative) strike in strikes.ToArray())
                Strike(strike.hit, strike.by, strike.relative);
            strikes.Clear();

            foreach (Crash crash in crashes.ToArray())
            {
                crash.Age += dt;
                crash.SceneryTimer += dt;
                crash.ShapeTimer += dt;
                if (crash.ShapeTimer >= ShapeInterval)
                {
                    crash.ShapeTimer = 0f;
                    RefreshShapes(crash);
                }
                // Every step: a thrown car falls about a tile in a quarter of a second.
                CoverDecks(crash);
                if (crash.SceneryTimer >= SceneryInterval)
                {
                    crash.SceneryTimer = 0f;
                    Knock(crash);
                    GrowGround(crash);
                }
                if (Over(crash)) Freeze(crash);
            }
            float ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000f / System.Diagnostics.Stopwatch.Frequency;
            MaxStepMilliseconds = Mathf.Max(MaxStepMilliseconds, ms);
            totalMilliseconds += ms;
            steps++;
        }

        /// <summary>Seconds between checks for vehicles whose crumple moved on since their shape was cut.</summary>
        private const float ShapeInterval = 0.1f;

        /// <summary>Shapes have been cut again this many times (crumple steps drawn while in a crash).</summary>
        public int ShapesRecut { get; private set; }

        /// <summary>
        /// Shapes follow the crumple (docs/CrashV2.md 4.6, M5): a vehicle of the crash whose model was drawn anew since its
        /// shape was cut gets its slices again, so that nothing rests on a nose that has since been crushed away.
        /// </summary>
        private void RefreshShapes(Crash crash)
        {
            foreach (var pair in crash.ShapeVersion.ToArray())
            {
                RollingStock vehicle = pair.Key;
                if (vehicle == null || !vehicle.TryGetComponent(out VehicleDamage damage) || damage.Version == pair.Value) continue;
                if (!vehicle.TryGetComponent(out Rigidbody _)) continue;
                crash.ShapeVersion[vehicle] = damage.Version;
                foreach (BoxCollider old in vehicle.GetComponents<BoxCollider>())
                {
                    crash.Added.Remove(old);
                    old.enabled = false;
                    Remove(old);
                }
                foreach (BoxCollider box in AddShape(vehicle)) crash.Added.Add(box);
                if (guides.ContainsKey(vehicle))
                    foreach (Guide other in guides.Values)
                        if (other.Crash == crash && other.Vehicle != vehicle) IgnorePair(vehicle, other.Vehicle, true);
                ShapesRecut++;
            }
        }

        #region Fling guard (docs/CrashV2.md 4.5)

        private readonly Dictionary<Rigidbody, Vector3> before = new Dictionary<Rigidbody, Vector3>();

        /// <summary>Steps of a thrown body, and how many of them the guard had to clamp.</summary>
        public int GuardedSteps { get; private set; }
        public int GuardClamps { get; private set; }
        /// <summary>The highest upward speed a thrown body had after the guard (tiles/s).</summary>
        public float TopRise { get; private set; }

        private void RecordVelocities()
        {
            before.Clear();
            foreach (Crash crash in crashes)
                foreach (Body b in crash.Bodies)
                    if (b.Rigid != null && !b.Rigid.isKinematic)
                    {
                        before[b.Rigid] = b.Rigid.linearVelocity;
                        if (b.Rigid.TryGetComponent(out WreckContact c)) c.TouchedKinematic = false;
                    }
        }

        /// <summary>
        /// After each physics step: no thrown body rises faster than <see cref="CrashConstants.WreckMaxRise"/>, and a push from
        /// a body that can't give (kinematic) adds at most <see cref="CrashConstants.WreckMaxShove"/> to its speed in one step.
        /// </summary>
        private void Guard()
        {
            foreach (var pair in before)
            {
                Rigidbody body = pair.Key;
                if (body == null || body.isKinematic) continue;
                GuardedSteps++;
                Vector3 v = body.linearVelocity;
                bool clamped = false;
                if (body.TryGetComponent(out WreckContact contact) && contact.TouchedKinematic)
                {
                    Vector3 change = v - pair.Value;
                    if (change.magnitude > CrashConstants.WreckMaxShove)
                    {
                        v = pair.Value + change.normalized * CrashConstants.WreckMaxShove;
                        clamped = true;
                    }
                }
                if (body.angularVelocity.magnitude > CrashConstants.WreckMaxSpin)
                    body.angularVelocity = Vector3.ClampMagnitude(body.angularVelocity, CrashConstants.WreckMaxSpin);
                if (v.y > CrashConstants.WreckMaxRise)
                {
                    v.y = CrashConstants.WreckMaxRise;
                    clamped = true;
                }
                if (clamped)
                {
                    body.linearVelocity = v;
                    GuardClamps++;
                }
                TopRise = Mathf.Max(TopRise, v.y);
            }
        }

        #endregion

        private static bool Asleep(Crash crash)
        {
            foreach (Body b in crash.Bodies)
                if (b.Vehicle != null && b.Rigid != null && !b.Rigid.isKinematic && !b.Rigid.IsSleeping()) return false;
            return true;
        }

        /// <summary>A thrown body that has touched nothing for the last half second (it is in the air).</summary>
        private bool Unsupported(Body b) =>
            b.Vehicle != null && b.Rigid != null && !b.Rigid.isKinematic && b.Vehicle.TryGetComponent(out WreckContact c) &&
            Clock - c.LastTouch > 0.5f;

        /// <summary>
        /// Whether the crash's physics can come off (docs/CrashV2.md 4.6): everything asleep, or its time up. With time up
        /// and something still moving, it settles first: damping goes up for at most <see cref="CrashConstants.SettleSeconds"/>.
        /// And before the freeze, a body that has touched nothing for half a second gets a second more (once).
        /// </summary>
        private bool Over(Crash crash)
        {
            if (crash.Playing) return false;
            bool asleep = Asleep(crash);
            if (!asleep)
            {
                if (crash.Age - crash.LastAdd < crash.MaxAge) return false;
                if (!crash.Settling)
                {
                    crash.Settling = true;
                    crash.SettleUntil = crash.Age + CrashConstants.SettleSeconds;
                    Settled++;
                    foreach (Body b in crash.Bodies)
                        if (b.Rigid != null && !b.Rigid.isKinematic)
                        {
                            b.Rigid.linearDamping = 3f;
                            b.Rigid.angularDamping = 3f;
                        }
                    return false;
                }
                if (crash.Age < crash.SettleUntil) return false;
            }
            bool unsupported = crash.Bodies.Exists(Unsupported);
            if (unsupported && crash.ExtraUntil < 0f)
            {
                crash.ExtraUntil = crash.Age + 1f;
                ExtraSeconds++;
                foreach (Body b in crash.Bodies) if (Unsupported(b)) b.Rigid.WakeUp();
                return false;
            }
            return !(unsupported && crash.Age < crash.ExtraUntil);
        }

        /// <summary>Ends a crash: the physics comes off and the poses stay.</summary>
        private void Freeze(Crash crash)
        {
            crashes.Remove(crash);
            foreach (Guide g in guides.Values.Where(g => g.Crash == crash).ToList()) Park(g.Vehicle);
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
            foreach (Body b in crash.Bodies)
            {
                if (b.Vehicle == null || !b.Vehicle.TryGetComponent(out WreckContact contact)) continue;
                var on = new HashSet<RollingStock>();
                foreach (var pair in contact.Touching)
                    if (pair.Key != null && Clock - pair.Value <= 0.5f && pair.Key.Train != b.Vehicle.Train) on.Add(pair.Key);
                if (on.Count > 0) restsOn[b.Vehicle] = on;
                else restsOn.Remove(b.Vehicle);
                // Still more than half a tile above anything it could rest on: down onto the ground, as a posed wreck is.
                // On a bridge or an embankment, what is under it is the deck while it is over it (the terrain lies below).
                bool onDeck = b.Under.IsValid && WreckPose.OnDeck(network, b.Under);
                bool tunnel = b.Under.IsValid && network.IsTunnel(b.Under.Segment);
                Body body = b;
                System.Func<Vector3, float?> support = onDeck
                    ? p => WreckPose.SupportUnder(network, body.OnTrack, true, tunnel, p)
                    : (System.Func<Vector3, float?>)null;
                if (on.Count == 0 && WreckPose.Lower(network, b.Vehicle, 0.5f * network.World.VoxelSize, support)) Lowered++;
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
            foreach (BoxCollider box in hit.GetComponents<BoxCollider>()) { Remove(box); crash.Added.Remove(box); }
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
                // Not to a car still on the rails: its guide holds it rigidly on the line, and the coupler would pin the
                // thrown car upright (none of 50 rolled over with it).
                if (guides.ContainsKey(a) || guides.ContainsKey(b)) continue;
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
                if (b.Vehicle == null) continue;
                BoxCollider[] boxes = b.Vehicle.GetComponents<BoxCollider>();
                if (boxes.Length == 0) continue;
                Bounds bounds = boxes[0].bounds;
                foreach (BoxCollider box in boxes) bounds.Encapsulate(box.bounds);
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
