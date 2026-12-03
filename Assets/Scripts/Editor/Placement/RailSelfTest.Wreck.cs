using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerrainEditor
{
    /// <summary>The wreck physics checks of docs/TrainCollisions.md section 6.3.</summary>
    public static partial class RailSelfTest
    {
        private static void RunWreckChecks()
        {
            Check("Wreck physics ends within 8 s", () => WithPhysics(TestPhysicsEnds));
            Check("Wreck physics: falls off a bridge", () => WithPhysics(TestFallsOffBridge));
            Check("Wreck physics: rolls down an embankment", () => WithPhysics(TestRollsDownEmbankment));
            Check("Wreck physics: nothing simulated in a tunnel", () => WithPhysics(TestNothingInTunnel));
            Check("Wreck physics: trees are knocked down", () => WithPhysics(TestTreesKnockedDown));
            Check("Wreck physics: a thrown car strikes a train on the next track", () => WithPhysics(TestSideStrike));
        }

        /// <summary>Runs a check with physics in script mode and the wreck gravity, as the simulator has it in Play.</summary>
        private static string WithPhysics(Func<TestWorld, string> test)
        {
            SimulationMode mode = Physics.simulationMode;
            Vector3 gravity = Physics.gravity;
            Physics.simulationMode = SimulationMode.Script;
            Physics.gravity = new Vector3(0f, -CrashConstants.WreckGravity, 0f);
            try { return WithWorld(test); }
            finally
            {
                Physics.simulationMode = mode;
                Physics.gravity = gravity;
            }
        }

        /// <summary>Steps the trains and the wreck physics together for <paramref name="seconds"/>.</summary>
        private static string Settle(TestWorld t, IList<TrainController> trains, float seconds, Func<bool> until = null)
        {
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            return Simulate(t, trains, seconds, dt: WreckSimulator.StepSeconds, each: () => simulator.Step(WreckSimulator.StepSeconds),
                            until: until);
        }

        private static int Count<T>(TestWorld t) where T : Component => t.Root.GetComponentsInChildren<T>(true).Length;

        private static string TestPhysicsEnds(TestWorld t)
        {
            BuildLine(t);
            string problem = FullSpeed(t, out TrainController a, out TrainController b, physics: true);
            if (problem != null) return problem;
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            if (simulator.ActiveCrashes != 1 || Count<Rigidbody>(t) == 0) return "no physics started";
            var trains = new[] { a, b };
            problem = Settle(t, trains, 9f);
            if (problem != null) return problem;
            if (simulator.ActiveCrashes != 0) return "the crash is still on after 9 s";
            if (Count<Rigidbody>(t) + Count<UnityEngine.Joint>(t) + Count<BoxCollider>(t) > 0)
                return $"{Count<Rigidbody>(t)} bodies, {Count<UnityEngine.Joint>(t)} joints, {Count<BoxCollider>(t)} boxes left";
            if (!AllCrashed(a, b)) return "not crashed";
            // The poses stay, and the wreck's track is registered again from them (a vehicle thrown clear fouls none).
            foreach (TrainController train in trains)
                if (t.Network.BodyOf(train).Count == 0 || t.Network.OccupancyOf(train).Count == 0)
                    return $"{train.TrainName} holds no track after the crash";
            foreach (TrainController train in trains)
                for (int i = 0; i < train.Vehicles.Count; i++)
                {
                    if (!train.Vehicles[i].OffTrack) continue;
                    var fouled = new List<BodySpan>();
                    Fouling.SpansFor(t.Network, train.Vehicles[i], i, fouled);
                    foreach (BodySpan span in fouled)
                        if (!Covers(t.Network.BodyOf(train), span)) return $"{train.TrainName}'s body misses fouled track";
                }
            return null;
        }

        private static string Where(IEnumerable<TrainController> trains)
        {
            string log = "";
            foreach (TrainController train in trains)
                foreach (RollingStock v in train.Vehicles)
                    log += $"[{(v.OffTrack ? "off" : "on")} {v.transform.position:0.00} {v.transform.eulerAngles:0}] ";
            return log;
        }

        private static float CentreHeight(RollingStock v) => v.transform.TransformPoint(v.LocalBounds.center).y;

        private static float LowestCorner(RollingStock v)
        {
            float lowest = float.PositiveInfinity;
            for (int i = 0; i < 8; i++)
                lowest = Mathf.Min(lowest, v.transform.TransformPoint(WreckPose.Corner(v.LocalBounds, i)).y);
            return lowest;
        }

        private static string TestFallsOffBridge(TestWorld t)
        {
            string problem = CrashOnRun(t, 1, 4, true, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            if (!WreckPose.OnDeck(t.Network, a.Front)) return "the test track isn't a bridge";
            problem = Settle(t, new[] { a, b }, 9f);
            if (problem != null) return problem;
            float fell = float.PositiveInfinity, ground = float.NegativeInfinity;
            string log = "";
            foreach (TrainController train in new[] { a, b })
                foreach (RollingStock v in train.Vehicles)
                {
                    log += $"{CentreHeight(v):0.00} ";
                    if (v.OffTrack && CentreHeight(v) < 4f - 0.3f) fell = Mathf.Min(fell, LowestCorner(v));
                }
            if (float.IsPositiveInfinity(fell)) return $"nothing fell off the deck (centres {log})";
            return fell <= 1.3f ? null : $"the lowest fell only to {fell:0.00} (ground 1)";
        }

        private static string TestRollsDownEmbankment(TestWorld t)
        {
            string problem = CrashOnRun(t, 1, 2, true, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            problem = Settle(t, new[] { a, b }, 9f);
            if (problem != null) return problem;
            float lowest = float.PositiveInfinity;
            foreach (TrainController train in new[] { a, b })
                foreach (RollingStock v in train.Vehicles)
                    if (v.OffTrack) lowest = Mathf.Min(lowest, LowestCorner(v));
            if (float.IsPositiveInfinity(lowest)) return "nothing derailed";
            return lowest < 2f - 0.5f ? null : $"the lowest car is at {lowest:0.00}, the deck at 2";
        }

        private static string TestNothingInTunnel(TestWorld t)
        {
            string problem = CrashOnRun(t, 6, 2, true, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            problem = Settle(t, new[] { a, b }, 3f);
            if (problem != null) return problem;
            if (simulator.BodiesCreated != 0 || Count<Rigidbody>(t) != 0) return "a rigid body was made in the tunnel";
            foreach (TrainController train in new[] { a, b })
                foreach (RollingStock v in train.Vehicles)
                    if (v.OffTrack && v.GetComponent<WreckPose>() == null) return "a derailed vehicle isn't posed";
            return null;
        }

        private static string TestTreesKnockedDown(TestWorld t)
        {
            BuildLine(t);
            var tree = AssetDatabase.LoadAssetAtPath<VoxelPlaceable>($"{VoxelSamplePlaceables.Folder}/Tree.prefab");
            // Beside the track where the engines meet, and a control tree well away.
            GameObject near = t.Block.PlaceObject(tree, 25, 13, VoxelSlot.Center), far = t.Block.PlaceObject(tree, 29, 13, VoxelSlot.Center);
            if (near == null || far == null) return "couldn't plant the trees";
            int seed = 1;
            while (new System.Random(seed).NextDouble() >= 0.5) seed++;
            t.Network.CrashSeed = seed; // the engine facing +Z is thrown to +X
            string problem = FullSpeed(t, out TrainController a, out TrainController b, physics: true);
            if (problem != null) return problem;
            problem = Settle(t, new[] { a, b }, 9f);
            if (problem != null) return problem;
            if (t.Block.GetObject(25, 13, VoxelSlot.Center) != null) return "the tree beside the wreck still stands";
            return t.Block.GetObject(29, 13, VoxelSlot.Center) != null ? null : "the far tree was knocked down too";
        }

        private static string TestSideStrike(TestWorld t)
        {
            BuildLine(t);
            for (int i = 0; i < 5; i++) t.Place("Track_Long", 25, 4 + i * 4, 0);
            int seed = 1;
            while (new System.Random(seed).NextDouble() >= 0.5) seed++;
            t.Network.CrashSeed = seed;
            t.Network.Accidents = true;
            t.Network.WreckPhysics = true;
            // A train standing beside the place the engines meet, on the next track.
            TrainController standing = PlaceTrain(t, At(t, 25, 12, 1.5f, 1), start: false);
            string problem = FullSpeed(t, out TrainController a, out TrainController b, physics: true);
            if (problem != null) return problem;
            problem = Settle(t, new[] { a, b, standing }, 9f);
            if (problem != null) return problem;
            if (standing.State != TrainState.Crashed) return $"the train on the next track is {standing.State}";
            return Count<Rigidbody>(t) == 0 ? null : "physics left on";
        }
    }
}
