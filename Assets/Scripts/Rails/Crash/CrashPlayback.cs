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
        }

        /// <summary>Plays <paramref name="dt"/> more seconds of the crash.</summary>
        public void Tick(float dt)
        {
            if (Done) return;
            time += dt;
            Pose();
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
                latest[c] = pose;
                hasLatest[c] = true;
                // With physics open, the body is carried to the pose by the next steps, so that it takes its speed with it.
                if (crash != null && WreckSimulator.For(network).Carries(vehicle)) WreckSimulator.For(network).SetTarget(vehicle, pose);
                else vehicle.transform.SetPositionAndRotation(pose.position, pose.rotation);
            }
        }

        private void Fire(RunEvent e)
        {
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
            if (vehicle.TryGetComponent(out Rigidbody body) && !body.isKinematic) return body.linearVelocity;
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
            if (hasLatest[c]) vehicle.transform.SetPositionAndRotation(latest[c].position, latest[c].rotation);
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
            if (!v.Train.LeaveRails(v.Index, outcome, velocity, spin, out WreckSimulator.Body body)) return;
            if (body == null) return; // posed instead (a tunnel, or physics off)

            if (e.Mode == DerailMode.Override)
            {
                // The nose rises: an upward impulse at the end that went over the other vehicle.
                float end = e.End * (v.AIsFront ? 1f : -1f) * vehicle.length * 0.5f;
                body.ImpulseAt = vehicle.transform.TransformPoint(new Vector3(0f, 0.4f, end));
                body.Impulse = Vector3.up * (vehicle.emptyMass * 0.8f);
            }
            WreckSimulator simulator = WreckSimulator.For(network);
            if (crash == null) crash = simulator.Open(trains, seed);
            simulator.Add(crash, body, broken);
        }

        /// <summary>The run is over: damage is written, the trains are crashed, the wreck registered.</summary>
        private void Finish()
        {
            Done = true;
            // Whatever is still on the rails ends where the run left it.
            for (int c = 0; c < vehicles.Count; c++)
                if (alive[c] && hasLatest[c] && !Gone(c))
                    vehicles[c].Train.Vehicles[vehicles[c].Index].transform.SetPositionAndRotation(latest[c].position, latest[c].rotation);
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
