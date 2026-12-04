using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>One vehicle of a crash being played: which train and vehicle it is, and how its chain axis lies on the track.</summary>
    internal struct PlayVehicle
    {
        public TrainController Train;
        public int Index;
        public bool AIsFront;
        /// <summary>+1 when chain +x points the way the vehicle's train faces, -1 against it, 0 for a vehicle the timeline
        /// doesn't move along the rails (one struck from the side, one of a train that had crashed).</summary>
        public int Sigma;
    }

    /// <summary>
    /// A crash timeline being played back in real time (docs/CrashTimeline.md section 4): the vehicles still on the rails
    /// move along the track as the run recorded; each one that derails is handed to physics (or to its pose) at the moment
    /// of its event, with its speed then; at the end the trains are crashed and the wreck is registered.
    /// </summary>
    internal sealed class CrashPlayback
    {
        private const float UnitsPerTile = CrashConstants.MetresPerTile;

        private readonly RailNetwork network;
        private readonly RunResult run;
        private readonly RunInput input;
        private readonly List<PlayVehicle> vehicles;
        private readonly List<TrainController> trains;
        private readonly int seed;
        private readonly bool[] alive;
        private readonly HashSet<(TrainController, int)> broken = new HashSet<(TrainController, int)>();
        private readonly ChainBody[] chainBodies;
        private WreckSimulator.Crash crash;
        private readonly Pose[] latest;
        // What the build-up shows now (texels, texels, degrees): it follows the run at a limited pace, so that a load that
        // leaps at an impact doesn't jump the body (docs/CrashV2.md 4.3, no jump at the hand-over).
        private readonly float[] shownSlew, shownRise, shownTurn;
        // How fast each vehicle on the rails is seen to move (world units/s): what it leaves the rails with.
        private readonly Vector3[] shownVelocity;
        private float lastDt = 1f / 60f;
        /// <summary>The build-up's pace: texels a second sideways and up, degrees a second of turn.</summary>
        private const float SlewPace = 3f, RisePace = 3f, TurnPace = 30f;
        private readonly bool[] hasLatest;
        private float time;
        private int next;

        public bool Done { get; private set; }

        public float Time => time;

        public CrashPlayback(RailNetwork owner, RunInput runInput, RunResult result, List<PlayVehicle> playVehicles,
                             List<TrainController> involved, int crashSeed)
        {
            network = owner;
            input = runInput;
            run = result;
            vehicles = playVehicles;
            trains = involved;
            seed = crashSeed;
            chainBodies = runInput.Bodies;
            alive = new bool[vehicles.Count];
            latest = new Pose[vehicles.Count];
            hasLatest = new bool[vehicles.Count];
            shownSlew = new float[vehicles.Count];
            shownRise = new float[vehicles.Count];
            shownTurn = new float[vehicles.Count];
            shownVelocity = new Vector3[vehicles.Count];
            for (int i = 0; i < alive.Length; i++) alive[i] = true;
        }

        /// <summary>Stops the trains, extends their paths for the furthest the run shoves a vehicle, registers them.</summary>
        public void Start()
        {
            foreach (TrainController train in trains)
            {
                float ahead = 0f, back = 0f;
                for (int c = 0; c < vehicles.Count; c++)
                {
                    PlayVehicle v = vehicles[c];
                    if (v.Train != train || v.Sigma == 0) continue;
                    for (int s = 0; s < run.SampleCount; s++)
                    {
                        if (!run.OnLine[s][c]) break;
                        float travel = v.Sigma * run.X[s][c] / UnitsPerTile; // tiles ahead of where it started
                        ahead = Mathf.Max(ahead, travel);
                        back = Mathf.Max(back, -travel);
                    }
                }
                train.BeginCrashing(ahead, back);
            }
            if (WreckSimulator.OpenAtCrashStart && network.WreckPhysics) OpenCrash(WreckSimulator.For(network));
        }

        /// <summary>Plays <paramref name="dt"/> more seconds of the crash.</summary>
        public void Tick(float dt)
        {
            if (Done) return;
            time += dt;
            lastDt = dt;
            VehicleDamage.Now = time;
            Pose();
            Shorten();
            while (next < run.Events.Count && run.Events[next].Time <= time)
            {
                Fire(run.Events[next]);
                next++;
            }
            foreach (TrainController train in trains)
                if (train != null && train.isActiveAndEnabled) train.AdvanceDamage(dt);
            if (time >= run.Duration && next >= run.Events.Count) Finish();
        }

        private bool Gone(int c) => vehicles[c].Train == null || !vehicles[c].Train.isActiveAndEnabled ||
                                    vehicles[c].Index >= vehicles[c].Train.Vehicles.Count ||
                                    vehicles[c].Train.Vehicles[vehicles[c].Index] == null;

        /// <summary>Puts every vehicle still on the rails where the run has it now.</summary>
        private void Pose()
        {
            float at = time / RunResult.SampleStep;
            int s0 = Mathf.Clamp(Mathf.FloorToInt(at), 0, run.SampleCount - 1), s1 = Mathf.Min(s0 + 1, run.SampleCount - 1);
            float k = s1 == s0 ? 0f : Mathf.Clamp01(at - s0);
            for (int c = 0; c < vehicles.Count; c++)
            {
                if (!alive[c] || vehicles[c].Sigma == 0 || Gone(c)) continue;
                float dx = Mathf.Lerp(run.X[s0][c], run.X[s1][c], k);
                RollingStock vehicle = vehicles[c].Train.Vehicles[vehicles[c].Index];
                vehicle.RailShift = vehicles[c].Sigma * dx / UnitsPerTile;
                if (!vehicles[c].Train.TryGetPose(vehicles[c].Index, out Pose pose)) continue;
                pose = BuildUp(c, vehicle, pose, s0, s1, k);
                if (hasLatest[c]) shownVelocity[c] = (pose.position - latest[c].position) / Mathf.Max(1e-4f, lastDt);
                latest[c] = pose;
                hasLatest[c] = true;
                // With physics open, the body is carried to the pose by the next steps, so that it takes its speed with it.
                if (crash != null && WreckSimulator.For(network).Carries(vehicle)) WreckSimulator.For(network).SetTarget(vehicle, pose);
                else vehicle.transform.SetPositionAndRotation(pose.position, pose.rotation);
            }
        }

        /// <summary>
        /// What a vehicle on the rails shows before its event (docs/CrashV2.md 4.3): it turns at its couplers, slews as its
        /// wheels ride up the rail when its sideways load is past 0.6 of what derails it, and its end rises as it starts
        /// to climb. All from the run's samples, eased with them.
        /// </summary>
        private Pose BuildUp(int c, RollingStock vehicle, Pose pose, int s0, int s1, float k)
        {
            if (!CrashConstants.ShowBuildUp || run.Turn.Count != run.SampleCount) return pose; // switched off, or a run without them
            float Lerp(List<float[]> a) => Mathf.Lerp(a[s0][c], a[s1][c], k);
            float facing = input.Facing != null && input.Facing[c] < 0 ? -1f : 1f; // chain +y is the vehicle's right times this
            float unit = network.World.VoxelSize, texel = VoxelMesher.Texel * unit;
            Vector3 right = pose.rotation * Vector3.right;
            float load = Lerp(run.Load);
            float slewTo = Mathf.Sign(load) * CrashConstants.SlewMax * Mathf.Clamp01((Mathf.Abs(load) - 0.6f) / 0.4f);
            float climb = Lerp(run.Climb);
            int climbEnd = climb > 0f == vehicles[c].AIsFront ? 1 : -1; // chain +x end of a vehicle facing +x is its A end (+z)
            shownSlew[c] = Mathf.MoveTowards(shownSlew[c], slewTo, SlewPace * lastDt);
            shownRise[c] = Mathf.MoveTowards(shownRise[c], Mathf.Abs(climb), RisePace * lastDt); // that end, at most a texel
            shownTurn[c] = Mathf.MoveTowards(shownTurn[c], Lerp(run.Turn), TurnPace * lastDt);
            float slew = shownSlew[c] * texel, rise = shownRise[c] * texel;
            float half = Mathf.Max(0.1f * unit, vehicle.length * 0.5f * unit);
            float pitch = Mathf.Atan2(rise, 2f * half) * Mathf.Rad2Deg;
            Quaternion rotation = Quaternion.AngleAxis(shownTurn[c] * facing, Vector3.up) * pose.rotation *
                                  Quaternion.Euler(-climbEnd * pitch, 0f, 0f);
            return new Pose(pose.position + right * (slew * facing) + Vector3.up * (rise * 0.5f), rotation);
        }

        /// <summary>Each end's shortening as the run has it now, drawn as it happens (docs/CrashV2.md 4.4).</summary>
        private void Shorten()
        {
            if (!VehicleDamage.ShorteningFromRun || run.UsedBack.Count != run.SampleCount) return;
            float at = time / RunResult.SampleStep;
            int s0 = Mathf.Clamp(Mathf.FloorToInt(at), 0, run.SampleCount - 1), s1 = Mathf.Min(s0 + 1, run.SampleCount - 1);
            float k = s1 == s0 ? 0f : Mathf.Clamp01(at - s0);
            for (int c = 0; c < vehicles.Count; c++)
            {
                if (Gone(c) || vehicles[c].Sigma == 0) continue;
                PlayVehicle v = vehicles[c];
                for (int end = 0; end < 2; end++)
                {
                    List<float[]> used = end == 0 ? run.UsedBack : run.UsedFront;
                    float texels = VehicleDamage.Texels(Mathf.Lerp(used[s0][c], used[s1][c], k));
                    if (texels < 1f) continue;
                    int endA = (end == 1) == v.AIsFront ? 1 : -1; // chain +x end of a vehicle facing +x is its A end
                    v.Train.ShortenEvent(v.Index, endA, texels, seed);
                }
            }
        }

        private void Fire(RunEvent e)
        {
            // Sound only listens (docs/SoundSystem.md section 6). Rest events have no body.
            RollingStock rs = null;
            if (e.Kind != RunEventKind.Rest && e.Body >= 0 && e.Body < vehicles.Count)
            {
                PlayVehicle pv = vehicles[e.Body];
                rs = pv.Train != null && pv.Index < pv.Train.Vehicles.Count ? pv.Train.Vehicles[pv.Index] : null;
            }
            CrashAudio.OnRunEvent(this, e, rs);

            switch (e.Kind)
            {
                case RunEventKind.Break:
                    if (e.Body + 1 < vehicles.Count && vehicles[e.Body].Train == vehicles[e.Body + 1].Train)
                        broken.Add((vehicles[e.Body].Train, Mathf.Min(vehicles[e.Body].Index, vehicles[e.Body + 1].Index)));
                    break;
                case RunEventKind.Derail:
                    Derail(e);
                    break;
                case RunEventKind.Crush:
                    Crush(e);
                    break;
                case RunEventKind.Kink:
                    if (!Gone(e.Body)) vehicles[e.Body].Train.KinkEvent(vehicles[e.Body].Index, seed, Along(e.Body));
                    break;
            }
        }

        /// <summary>The speed of a vehicle along its forward now, in world units per second (for what flies off it).</summary>
        private Vector3 Along(int c)
        {
            PlayVehicle v = vehicles[c];
            RollingStock vehicle = v.Train.Vehicles[v.Index];
            // Thrown: its own speed. On the rails (kinematic or on a guide): the run's.
            if (vehicle.TryGetComponent(out Rigidbody body) && !body.isKinematic &&
                !(crash != null && WreckSimulator.For(network).IsGuided(vehicle))) return body.linearVelocity;
            int s = Mathf.Clamp(Mathf.FloorToInt(time / RunResult.SampleStep), 0, run.SampleCount - 1);
            return vehicle.transform.forward * ((v.AIsFront ? 1f : -1f) * run.V[s][c] / UnitsPerTile) * network.World.VoxelSize;
        }

        /// <summary>One end of a vehicle has crushed another visible texel: it crumples and sheds pieces now.</summary>
        private void Crush(RunEvent e)
        {
            int c = e.Body;
            if (Gone(c)) return;
            PlayVehicle v = vehicles[c];
            int endA = (e.End > 0) == v.AIsFront ? 1 : -1; // chain +x end of a vehicle facing +x is its A end
            // It gets there well before the end of the run, at a pace that follows how hard it was hit.
            float within = Mathf.Max(0.05f, (run.Duration - time) * 0.8f);
            v.Train.CrushEvent(v.Index, endA, e.Value, e.Shorten, e.Speed, within, seed, Along(c));
        }

        /// <summary>A vehicle leaves the rails: with its speed then and the kicks of docs/CrashTimeline.md section 4.3.</summary>
        private void Derail(RunEvent e)
        {
            int c = e.Body;
            if (!alive[c] || Gone(c)) return;
            alive[c] = false;
            PlayVehicle v = vehicles[c];
            RollingStock vehicle = v.Train.Vehicles[v.Index];
            // On a guide its body is where the physics let it get (maybe short of the run's place): it leaves from there.
            bool guided = crash != null && WreckSimulator.For(network).IsGuided(vehicle);
            if (hasLatest[c] && !guided) vehicle.transform.SetPositionAndRotation(latest[c].position, latest[c].rotation);
            float unit = network.World.VoxelSize;
            var random = new System.Random(unchecked(seed * 7919 + c * 31 + 7));
            float factor = 0.6f + 0.8f * (float)random.NextDouble();
            float roll = VehicleBuild.For(seed, c).Roll;

            // Along the track at its speed then; sideways by how far over its limit it was; a little yaw; over on its side
            // if it was thrown hard sideways or destroyed; an override rises at the end that went over.
            Vector3 forward = vehicle.transform.forward, right = vehicle.transform.right;
            Vector3 velocity = forward * ((v.AIsFront ? 1f : -1f) * e.Speed / UnitsPerTile) * unit;
            float lateral = e.Side * Mathf.Min(1.2f, CrashConstants.LateralKick * e.Value) * factor;
            velocity += right * lateral * unit;
            Vector3 spin = Vector3.up * ((float)random.NextDouble() - 0.5f) * 0.6f;
            if (Mathf.Abs(lateral) > CrashConstants.OverturnSpeed * roll || e.Mode == DerailMode.Destroyed)
                spin += forward * (-e.Side * (1f + (float)random.NextDouble()));

            if (e.Mode == DerailMode.Destroyed) v.Train.BreakVehicle(v.Index, seed, velocity);
            if (e.Mode == DerailMode.Override)
            {
                // It climbs at the end that went over; the vehicle it climbed on is crumpled deeper in its upper half.
                int climbEnd = (e.End > 0) == v.AIsFront ? 1 : -1;
                v.Train.SetRole(v.Index, climbEnd, 2);
                int other = c + (e.End > 0 ? 1 : -1);
                if (other >= 0 && other < vehicles.Count && !Gone(other))
                    vehicles[other].Train.SetRole(vehicles[other].Index, (e.End > 0) == vehicles[other].AIsFront ? -1 : 1, 1);
            }
            var outcome = new DerailOutcome { Derails = true, Mode = e.Mode, Side = e.Side, Severity = Mathf.Abs(e.Speed) };
            if (e.Mode == DerailMode.Override)
            {
                int other = c + (e.End > 0 ? 1 : -1);
                outcome.ClimbEnd = (e.End > 0) == v.AIsFront ? 1 : -1;
                if (other >= 0 && other < vehicles.Count && !Gone(other)) outcome.Climbed = vehicles[other].Train.Vehicles[vehicles[other].Index];
            }
            if (!v.Train.LeaveRails(v.Index, outcome, velocity, spin, out WreckSimulator.Body body)) return;
            if (body == null) return; // posed instead (a tunnel, or physics off)

            // It leaves with the speed it is seen to move at (the run's, eased between its samples), or, where something the
            // run doesn't know of held its guided body back, its body's. The throw sideways and the spin come as forces.
            guided = guided && WreckSimulator.For(network).WasObstructed(vehicle);
            body.Kick = right * lateral * unit;
            body.KickSpin = spin;
            body.Spin = Vector3.zero;
            if (guided && vehicle.TryGetComponent(out Rigidbody own))
            {
                Vector3 kept = own.linearVelocity;
                kept.y = Mathf.Min(kept.y, CrashConstants.WreckMaxRise); // a guided body bucking on its joint isn't thrown up
                body.Velocity = kept;
            }
            else if (hasLatest[c]) body.Velocity = shownVelocity[c]; // as it was seen to move: no jump at the hand-over
            else body.Velocity = forward * ((v.AIsFront ? 1f : -1f) * e.Speed / UnitsPerTile) * unit;
            if (e.Mode == DerailMode.Override)
            {
                // The nose rises: an upward impulse at the end that went over the other vehicle.
                float end = e.End * (v.AIsFront ? 1f : -1f) * vehicle.length * 0.5f;
                body.ImpulseAt = vehicle.transform.TransformPoint(new Vector3(0f, 0.4f, end));
                body.Impulse = Vector3.up * (vehicle.emptyMass * 0.8f);
            }
            WreckSimulator simulator = WreckSimulator.For(network);
            OpenCrash(simulator);
            simulator.Add(crash, body, broken);
        }

        private void OpenCrash(WreckSimulator simulator)
        {
            if (crash != null) return;
            crash = simulator.Open(trains, seed);
            crash.ContactDerail = ContactDerail;
            for (int c = 0; c < vehicles.Count; c++)
                if (alive[c] && hasLatest[c] && !Gone(c)) simulator.StartGuideAt(vehicles[c].Train.Vehicles[vehicles[c].Index], latest[c]);
        }

        /// <summary>
        /// The physics knocked a vehicle on the rails off them (something the run doesn't know of pushed it sideways or up,
        /// docs/CrashV2.md 4.2): it is off the line from now on, with the speed it has, and no more events but its crush.
        /// </summary>
        internal void ContactDerail(RollingStock vehicle)
        {
            WreckSimulator simulator = WreckSimulator.For(network);
            int c = -1;
            for (int i = 0; i < vehicles.Count; i++)
                if (alive[i] && !Gone(i) && vehicles[i].Train.Vehicles[vehicles[i].Index] == vehicle) c = i;
            if (c < 0 || crash == null) { simulator.Park(vehicle); return; }
            alive[c] = false;
            PlayVehicle v = vehicles[c];
            Vector3 velocity = vehicle.TryGetComponent(out Rigidbody rigid) ? rigid.linearVelocity : Vector3.zero;
            velocity.y = Mathf.Min(velocity.y, CrashConstants.WreckMaxRise);
            int side = Vector3.Dot(velocity, vehicle.transform.right) >= 0f ? 1 : -1;
            var outcome = new DerailOutcome { Derails = true, Mode = DerailMode.Buckle, Side = side, Severity = velocity.magnitude };
            if (!v.Train.LeaveRails(v.Index, outcome, velocity, Vector3.zero, out WreckSimulator.Body body) || body == null)
            {
                simulator.Park(vehicle);
                return;
            }
            simulator.Add(crash, body, broken);
        }

        /// <summary>The run is over: damage is written, the trains are crashed, the wreck registered.</summary>
        private void Finish()
        {
            Done = true;
            // Whatever is still on the rails ends where the run left it, or, held to the rails by a guide, where its body got to
            // along them (a car stopped short by a wreck stays short).
            WreckSimulator simulator = crash != null ? WreckSimulator.For(network) : null;
            for (int c = 0; c < vehicles.Count; c++)
            {
                if (!alive[c] || !hasLatest[c] || Gone(c)) continue;
                RollingStock vehicle = vehicles[c].Train.Vehicles[vehicles[c].Index];
                vehicle.transform.SetPositionAndRotation(latest[c].position, latest[c].rotation);
                if (simulator == null || !simulator.TryGuideOffset(vehicle, out Vector3 offset)) continue;
                const float probe = 0.05f;
                TrainController train = vehicles[c].Train;
                vehicle.RailShift += probe;
                bool moved = train.TryGetPose(vehicles[c].Index, out Pose ahead);
                vehicle.RailShift -= probe;
                Vector3 perTile = (ahead.position - latest[c].position) / probe;
                if (moved && perTile.sqrMagnitude > 1e-6f)
                {
                    float shift = Mathf.Clamp(Vector3.Dot(offset, perTile) / perTile.sqrMagnitude, -3f, 3f);
                    vehicle.RailShift += shift;
                    if (train.TryGetPose(vehicles[c].Index, out Pose there))
                        vehicle.transform.SetPositionAndRotation(there.position, there.rotation);
                    else vehicle.RailShift -= shift;
                }
                simulator.Park(vehicle);
            }
            var byTrain = new Dictionary<TrainController, List<CrashVehicle>>();
            for (int c = 0; c < vehicles.Count; c++)
            {
                PlayVehicle v = vehicles[c];
                if (v.Train == null || Gone(c)) continue;
                if (!byTrain.TryGetValue(v.Train, out List<CrashVehicle> list)) byTrain[v.Train] = list = new List<CrashVehicle>();
                list.Add(new CrashVehicle { ChainIndex = c, Vehicle = v.Index, AIsFront = v.AIsFront });
            }
            foreach (TrainController train in trains)
            {
                if (train == null || !train.isActiveAndEnabled) continue;
                if (byTrain.TryGetValue(train, out List<CrashVehicle> mine)) train.ApplyRun(run, chainBodies, mine);
                train.FinishCrash();
            }
            if (crash != null) WreckSimulator.For(network).Release(crash); // it registers the wrecks when it freezes
            foreach (TrainController train in trains)
                if (train != null && train.isActiveAndEnabled)
                {
                    if (crash == null && train.HasOffTrack) train.RegisterWreck();
                    train.FlushDamage();
                }
        }
    }
}
