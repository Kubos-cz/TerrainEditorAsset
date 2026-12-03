using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>The derailment checks of docs/TrainCollisions.md section 6.2: the decision, the poses, the fouling.</summary>
    public static partial class RailSelfTest
    {
        private static void RunDerailChecks()
        {
            Check("Derail: the light car between heavy ones goes first", TestDerailLightCar);
            Check("Derail: straight track and low force, nothing leaves", TestDerailNothing);
            Check("Derail: override picks the lighter", TestDerailOverride);
            Check("Derail: towards the inside of a curve", TestDerailSide);
            Check("Derail: same seed, same poses", () => WithWorld(TestDerailSameSeed));
            Check("Head-on at full speed derails and fouls", () => WithWorld(TestDerailFullSpeed));
            Check("Wreck: posed on the ground, not in it", () => WithWorld(TestWreckOnGround));
            Check("Wreck: in a tunnel it stays at track height", () => WithWorld(t => TestWreckOnDeck(t, 6)));
            Check("Wreck: on a bridge it stays on the deck", () => WithWorld(t => TestWreckOnDeck(t, 0)));
            Check("A wreck fouls the next track", () => WithWorld(TestWreckFoulsNextTrack));
            RunWreckChecks();
        }

        /// <summary>One train of the given masses, in the chain in order, each facing its yaw.</summary>
        private static DerailInput[] Inputs(float[] masses, float[] yaws)
        {
            var inputs = new DerailInput[masses.Length];
            for (int i = 0; i < inputs.Length; i++)
                inputs[i] = new DerailInput
                {
                    Mass = masses[i], Forward = Quaternion.Euler(0f, yaws[i], 0f) * Vector3.forward,
                    Condition = 100f, ChainIndex = i,
                };
            return inputs;
        }

        private static ChainResult Forces(int bodies, float peak, float deltaV = 5f)
        {
            var r = new ChainResult
            {
                PeakForce = new float[bodies], DeltaV = new float[bodies],
                WentSolid = new bool[bodies - 1], SolidSpeed = new float[bodies - 1],
            };
            for (int i = 0; i < bodies; i++)
            {
                r.PeakForce[i] = peak;
                r.DeltaV[i] = deltaV;
            }
            return r;
        }

        private static string Modes(DerailOutcome[] outcomes) =>
            string.Join(", ", System.Array.ConvertAll(outcomes, o => $"{o.Mode} {o.Side}"));

        private static string TestDerailLightCar()
        {
            DerailInput[] inputs = Inputs(new[] { 120f, 20f, 120f }, new[] { 20f, 10f, 0f });
            for (int seed = 1; seed <= 20; seed++)
            {
                DerailOutcome[] o = Derailment.Decide(inputs, Forces(3, 2.0e6f), seed);
                if (o[0].Derails || o[2].Derails || o[1].Mode != DerailMode.Buckle) return $"seed {seed}: {Modes(o)}";
            }
            return null;
        }

        private static string TestDerailNothing()
        {
            DerailInput[] inputs = Inputs(new[] { 120f, 20f, 120f }, new[] { 0f, 0f, 0f });
            for (int seed = 1; seed <= 20; seed++)
            {
                DerailOutcome[] o = Derailment.Decide(inputs, Forces(3, CrashConstants.EndYield), seed);
                foreach (DerailOutcome one in o)
                    if (one.Derails) return $"seed {seed}: {Modes(o)}";
                if (o[0].Side == o[1].Side || o[1].Side == o[2].Side) return $"no zigzag: {Modes(o)}";
            }
            return null;
        }

        private static string TestDerailOverride()
        {
            DerailInput[] inputs = Inputs(new[] { 120f, 30f }, new[] { 0f, 180f });
            inputs[1].Train = 1;
            ChainResult chain = Forces(2, 1.0e5f);
            chain.WentSolid[0] = true;
            chain.SolidSpeed[0] = 3f;
            DerailOutcome[] o = Derailment.Decide(inputs, chain, 1);
            if (o[0].Derails || o[1].Mode != DerailMode.Override) return Modes(o);
            inputs[1].Mass = 120f; // equal: train B's goes
            o = Derailment.Decide(inputs, chain, 1);
            if (o[0].Derails || o[1].Mode != DerailMode.Override) return "equal masses: " + Modes(o);
            inputs[1].Fixed = true;
            o = Derailment.Decide(inputs, chain, 1);
            return o[0].Derails || o[1].Derails ? "an already crashed one moved: " + Modes(o) : null;
        }

        private static string TestDerailSide()
        {
            // The engine is listed first and faces the way the train goes: its forwards turn right towards the engine.
            DerailInput[] right = Inputs(new[] { 100f, 100f, 100f }, new[] { 30f, 15f, 0f });
            DerailInput[] left = Inputs(new[] { 100f, 100f, 100f }, new[] { -30f, -15f, 0f });
            for (int seed = 1; seed <= 6; seed++)
            {
                DerailOutcome[] r = Derailment.Decide(right, Forces(3, 1f), seed);
                DerailOutcome[] l = Derailment.Decide(left, Forces(3, 1f), seed);
                for (int i = 0; i < 3; i++)
                    if (r[i].Side != 1 || l[i].Side != -1) return $"right curve {Modes(r)}; left curve {Modes(l)}";
            }
            return null;
        }

        private static string TestDerailSameSeed(TestWorld t)
        {
            BuildLine(t);
            TrainController train = PlaceTrain(t, OnLine(t, 14f, 1), start: false);
            AddCars(train, 2);
            var inputs = new DerailInput[3];
            for (int i = 0; i < 3; i++)
                inputs[i] = new DerailInput
                {
                    Mass = train.Vehicles[i].emptyMass, Forward = train.Vehicles[i].transform.forward, Condition = 100f,
                    ChainIndex = i,
                };
            var poses = new List<Pose>[2];
            var outcomes = new DerailOutcome[2][];
            TrackPosition under = OnLine(t, 13.5f, 1);
            for (int run = 0; run < 2; run++)
            {
                outcomes[run] = Derailment.Decide(inputs, Forces(3, 2.0e7f, 6f), 7);
                poses[run] = new List<Pose>();
                for (int i = 0; i < 3; i++)
                {
                    RollingStock v = train.Vehicles[i];
                    poses[run].Add(WreckPose.TargetFor(t.Network, v, new Pose(v.transform.position, v.transform.rotation),
                                                       under, outcomes[run][i]));
                }
            }
            for (int i = 0; i < 3; i++)
            {
                if (!outcomes[0][i].Equals(outcomes[1][i])) return $"outcome {i} differs";
                if (poses[0][i] != poses[1][i]) return $"pose {i} differs";
            }
            return outcomes[0][1].Derails ? null : "nothing derailed, so nothing was compared";
        }

        /// <summary>Two diesels far enough apart to meet at full speed.</summary>
        private static string FullSpeed(TestWorld t, out TrainController a, out TrainController b, bool physics = false)
        {
            t.Network.Accidents = true;
            t.Network.WreckPhysics = physics; // the stage 2 checks look at the posed wrecks
            a = PlaceTrain(t, OnLine(t, 6.7f, 1));
            b = PlaceTrain(t, OnLine(t, 21f, -1));
            TrainController first = a, second = b;
            float fastest = 0f;
            string problem = Simulate(t, new[] { a, b }, 15f, until: () => AllCrashed(first, second),
                                      each: () => fastest = Mathf.Max(fastest, first.Speed));
            if (problem != null) return problem;
            if (fastest < 2.8f) return $"only {fastest:0.00} tiles/s at the crash";
            return AllCrashed(a, b) ? null : "no crash: " + Crashes(new[] { a, b });
        }

        private static int Finish(IEnumerable<TrainController> trains)
        {
            int off = 0;
            foreach (TrainController train in trains)
                foreach (RollingStock vehicle in train.Vehicles)
                {
                    if (!vehicle.OffTrack) continue;
                    off++;
                    vehicle.GetComponent<WreckPose>().Finish();
                }
            return off;
        }

        private static bool Covers(IReadOnlyList<BodySpan> body, BodySpan span)
        {
            foreach (BodySpan b in body)
                if (b.Vehicle == span.Vehicle && b.Span.Segment == span.Span.Segment &&
                    b.Span.Lo <= span.Span.Lo + 1e-3f && b.Span.Hi >= span.Span.Hi - 1e-3f) return true;
            return false;
        }

        private static string TestDerailFullSpeed(TestWorld t)
        {
            BuildLine(t);
            string problem = FullSpeed(t, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            int off = Finish(new[] { a, b });
            if (off == 0) return "nothing derailed";
            foreach (TrainController train in new[] { a, b })
                for (int i = 0; i < train.Vehicles.Count; i++)
                {
                    if (!train.Vehicles[i].OffTrack) continue;
                    var fouled = new List<BodySpan>();
                    Fouling.SpansFor(t.Network, train.Vehicles[i], i, fouled);
                    if (fouled.Count == 0) return $"{train.TrainName} fouls nothing";
                    foreach (BodySpan span in fouled)
                        if (!Covers(t.Network.BodyOf(train), span)) return $"{train.TrainName}'s body misses fouled track";
                    if (t.Network.OccupancyOf(train).Count == 0) return "no occupancy";
                }
            Debug.Log($"[RailSelfTest] full-speed head-on: {off} derailed, {a.Engine.GetComponent<WreckPose>()?.Target.position}");
            return null;
        }

        /// <summary>Every derailed vehicle's lowest corner on <paramref name="surface"/> under it (an override's less
        /// its lift).</summary>
        private static string Resting(IEnumerable<TrainController> trains, System.Func<RollingStock, float> surface)
        {
            foreach (TrainController train in trains)
                foreach (RollingStock vehicle in train.Vehicles)
                {
                    if (!vehicle.OffTrack) continue;
                    Transform at = vehicle.transform;
                    float lowest = float.PositiveInfinity;
                    for (int i = 0; i < 8; i++)
                        lowest = Mathf.Min(lowest, at.TransformPoint(WreckPose.Corner(vehicle.LocalBounds, i)).y);
                    float over = lowest - surface(vehicle);
                    bool lifted = Mathf.Abs(over - WreckPose.OverrideLift) < 0.05f; // on top of its neighbour
                    if (Mathf.Abs(over) > 0.05f && !lifted)
                        return $"{train.TrainName} {vehicle.displayName}: lowest corner {over:0.000} above the surface";
                }
            return null;
        }

        private static string TestWreckOnGround(TestWorld t)
        {
            BuildLine(t);
            // Higher ground beside the track: a vehicle thrown onto it has to sit on the highest ground under it.
            for (int z = 8; z < 20; z++) t.Block.SetHeight(25, z, 3);
            t.Block.Rebuild();
            string problem = FullSpeed(t, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            if (Finish(new[] { a, b }) == 0) return "nothing derailed";
            return Resting(new[] { a, b }, vehicle =>
            {
                Vector3 flat = vehicle.transform.forward;
                flat.y = 0f;
                WreckPose.TryHighestGround(t.World, vehicle.LocalBounds, vehicle.transform.position,
                                           Quaternion.LookRotation(flat), out float ground);
                return ground;
            });
        }

        private static TrackPosition Eastward(TestWorld t, float x, float dir)
        {
            if (!t.Network.TryGetNearest(new Vector3(x, 2f, 25.5f), 0.5f, out TrackPosition at, new Vector3(dir, 0f, 0f)))
                throw new System.Exception($"no track at x {x}");
            return at;
        }

        /// <summary>
        /// A long run along +X at <paramref name="level"/>, over ground at <paramref name="ground"/>, and two engines
        /// at full speed head-on on it.
        /// </summary>
        private static string CrashOnRun(TestWorld t, int ground, int level, bool physics, out TrainController a,
                                         out TrainController b)
        {
            a = b = null;
            for (int x = 2; x < 30; x++)
                for (int z = 23; z < 28; z++)
                    t.Block.SetHeight(x, z, ground);
            t.Block.Rebuild();
            for (int x = 2; x < 30; x++) t.PlaceAt("Track_Straight", x, 25, 1, level);
            var structures = t.Root.AddComponent<TrackStructures>();
            structures.Refresh();
            t.Network.Accidents = true;
            t.Network.WreckPhysics = physics;
            Vector3 high = new Vector3(0f, level, 0f);
            TrackPosition At(float x, float dir) =>
                t.Network.TryGetNearest(new Vector3(x, level, 25.5f), 0.5f, out TrackPosition p, new Vector3(dir, 0f, 0f))
                    ? p : throw new System.Exception($"no track at x {x}");
            a = PlaceTrain(t, At(8f, 1f));
            b = PlaceTrain(t, At(23f, -1f));
            TrainController first = a, second = b;
            string problem = Simulate(t, new[] { a, b }, 15f, until: () => AllCrashed(first, second));
            if (problem != null) return problem;
            return AllCrashed(a, b) ? null : "no crash: " + Crashes(new[] { a, b });
        }

        /// <summary>A full-speed head-on on a deck: 6 makes a tunnel, 0 a bridge. Posed, not thrown.</summary>
        private static string TestWreckOnDeck(TestWorld t, int ground)
        {
            string problem = CrashOnRun(t, ground, 2, false, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            if (!WreckPose.OnDeck(t.Network, a.Front)) return "the test track isn't on a deck";
            var trains = new[] { a, b };
            if (Finish(trains) == 0) return "nothing derailed";
            foreach (TrainController train in trains)
                foreach (RollingStock vehicle in train.Vehicles)
                    if (vehicle.OffTrack && Vector3.Angle(vehicle.transform.up, Vector3.up) > 29f)
                        return $"tipped {Vector3.Angle(vehicle.transform.up, Vector3.up):0}° on a deck";
            return Resting(trains, _ => 2f);
        }

        private static string TestWreckFoulsNextTrack(TestWorld t)
        {
            BuildLine(t);
            for (int i = 0; i < 5; i++) t.Place("Track_Long", 25, 4 + i * 4, 0);
            // A seed whose first engine is thrown to its right: towards +X for the one facing +Z.
            int seed = 1;
            while (new System.Random(seed).NextDouble() >= 0.5) seed++;
            t.Network.CrashSeed = seed;
            string problem = FullSpeed(t, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            Finish(new[] { a, b });
            var nextTrack = new HashSet<Segment>();
            for (int i = 0; i < 5; i++) nextTrack.Add(t.SegmentAt(25, 4 + i * 4));
            bool fouled = false;
            foreach (BodySpan span in t.Network.BodyOf(a)) fouled |= nextTrack.Contains(span.Span.Segment);
            if (!fouled) return "the next track isn't fouled";
            TrainController third = PlaceTrain(t, At(t, 25, 4, 2.7f, 1));
            if (third.State == TrainState.Crashed) return "crashed on placing";
            problem = Simulate(t, new[] { a, b, third }, 15f, until: () => third.State == TrainState.Crashed);
            if (problem != null) return problem;
            return third.State == TrainState.Crashed ? null : "the train on the next track passed: " + Crashes(new[] { third });
        }
    }
}
