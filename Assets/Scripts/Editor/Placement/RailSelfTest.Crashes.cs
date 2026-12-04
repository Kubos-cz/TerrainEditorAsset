using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// The train collision checks of docs/TrainCollisions.md section 6. Every check turns accidents on itself; all
    /// the other checks run with them off.
    /// </summary>
    public static partial class RailSelfTest
    {
        private static void RunCrashChecks()
        {
            Check("Chain: momentum is kept", TestChainMomentum);
            Check("Chain: energy grows with the square of speed", TestChainEnergy);
            Check("Chain: the weaker end crushes first", TestChainWeakerEnd);
            Check("Chain: a coupler breaks under tension", TestChainCoupler);
            Check("Accidents off: trains still pass through", () => WithWorld(TestAccidentsOffPassThrough));
            Check("Head-on crash", () => WithWorld(TestHeadOnCrash));
            Check("Rear-end crash", () => WithWorld(TestRearEndCrash));
            Check("Bump, no damage", () => WithWorld(TestBump));
            Check("Crash: on a crossing", () => WithWorld(TestCrossingCrash));
            Check("Crash: no false contacts (crossover, overpass)", () => WithWorld(TestNoFalseContacts));
            Check("A crash blocks the signal", () => WithWorld(TestCrashBlocksSignal));
            Check("Crashed trains are frozen and deletable", () => WithWorld(TestCrashedFrozen));
            Check("Placing on a train is refused", () => WithWorld(TestPlacingOnTrain));
            RunDerailChecks();
            RunDamageChecks();
            RunTimelineChecks();
            RunPlaybackChecks();
            RunCrumpleChecks();
            RunWreckRestChecks();
            RunContinuousChecks();
        }

        private static ChainBody Wagon(float tonnes, float velocity, float yield = CrashConstants.EndYield,
                                       float crush = CrashConstants.EndCrush) => new ChainBody
        {
            Mass = tonnes * 1000f, Length = 20f, Velocity = velocity,
            YieldBack = yield, CrushBack = crush, YieldFront = yield, CrushFront = crush,
        };

        private static string TestChainMomentum()
        {
            var bodies = new[] { Wagon(120f, 9f), Wagon(120f, 0f) };
            ChainResult r = CrashChain.Run(bodies, new[] { false });
            float before = 120000f * 9f, after = 120000f * (r.FinalVelocity[0] + r.FinalVelocity[1]);
            if (Mathf.Abs(after - before) > 0.01f * before) return $"momentum {before} -> {after}";
            if (r.Energy[0] + r.Energy[1] <= 0f) return "no energy absorbed";
            for (int i = 0; i < 2; i++)
                if (Mathf.Abs(r.FinalVelocity[i] - 4.5f) > 0.5f) return $"final speed {i}: {r.FinalVelocity[i]}";
            return null;
        }

        private static float Absorbed(float speed)
        {
            ChainResult r = CrashChain.Run(new[] { Wagon(120f, speed), Wagon(120f, 0f) }, new[] { false });
            return r.Energy[0] + r.Energy[1];
        }

        private static string TestChainEnergy()
        {
            float slow = Absorbed(3f), fast = Absorbed(6f), ratio = slow > 0f ? fast / slow : 0f;
            return ratio >= 3.5f && ratio <= 4.5f ? null : $"{slow:0} J at 3 m/s, {fast:0} J at 6 m/s: ratio {ratio:0.00}";
        }

        private static string TestChainWeakerEnd()
        {
            var bodies = new[] { Wagon(30f, 4f), Wagon(120f, 0f, CrashConstants.CabYield, CrashConstants.CabCrush) };
            ChainResult r = CrashChain.Run(bodies, new[] { false });
            if (r.CrushFront[0] <= 0f) return "the wagon end didn't crush";
            if (r.CrushFront[0] >= CrashConstants.EndCrush - 1e-4f) return "the wagon end ran out of crush: no test";
            return r.CrushBack[1] == 0f ? null : $"the cab crushed {r.CrushBack[1]} m too";
        }

        private static string TestChainCoupler()
        {
            ChainResult r = CrashChain.Run(new[] { Wagon(30f, -20f), Wagon(30f, 20f) }, new[] { true });
            if (!r.Broken[0]) return "the coupler held";
            // Broken for good: pulled apart freely from then on.
            return r.FinalVelocity[0] < -19f && r.FinalVelocity[1] > 19f
                ? null
                : $"still joined: {r.FinalVelocity[0]} and {r.FinalVelocity[1]} m/s";
        }

        /// <summary>A position on the line of <see cref="BuildLine"/> by its distance along it (z 4 .. 24).</summary>
        private static TrackPosition OnLine(TestWorld t, float z, int dir)
        {
            int piece = Mathf.Clamp((int)((z - 4f) / 4f), 0, 4);
            return At(t, 24, 4 + piece * 4, z - 4f - piece * 4f, dir);
        }

        private static string Crashes(IEnumerable<TrainController> trains)
        {
            var states = new List<string>();
            foreach (TrainController train in trains)
                states.Add($"{train.TrainName} {train.State} speed {train.Speed:0.00} at {train.Front.Position}");
            return string.Join("; ", states);
        }

        private static bool AllCrashed(params TrainController[] trains)
        {
            foreach (TrainController train in trains)
                if (train.State != TrainState.Crashed) return false;
            return true;
        }

        private static string TestAccidentsOffPassThrough(TestWorld t)
        {
            BuildLine(t);
            var trains = new List<TrainController>
            {
                PlaceTrain(t, At(t, 24, 8, 1f, 1)), PlaceTrain(t, At(t, 24, 16, 3f, -1)),
            };
            var distance = new float[2];
            string problem = Simulate(t, trains, 30f, invariant: () =>
                trains[0].State == TrainState.Crashed || trains[1].State == TrainState.Crashed ? "a train crashed" : null,
                each: () => { for (int i = 0; i < 2; i++) distance[i] += trains[i].Speed * 0.02f; });
            if (problem != null) return problem;
            if (t.Network.BodyOf(trains[0]).Count != 0) return "a body was registered with accidents off";
            return distance[0] > 20f && distance[1] > 20f ? null : $"covered {distance[0]:0.0} and {distance[1]:0.0} tiles";
        }

        /// <summary>Two diesels facing each other, front bogies 10 tiles apart, run into each other.</summary>
        private static string HeadOn(TestWorld t, out TrainController a, out TrainController b)
        {
            t.Network.Accidents = true;
            BuildLine(t);
            a = PlaceTrain(t, OnLine(t, 8f, 1));
            b = PlaceTrain(t, OnLine(t, 18f, -1));
            TrainController first = a, second = b;
            var trains = new[] { a, b };
            string problem = Simulate(t, trains, 10f, until: () => AllCrashed(first, second));
            if (problem != null) return problem;
            return AllCrashed(a, b) ? null : "no crash within 10 s: " + Crashes(trains);
        }

        private static string TestHeadOnCrash(TestWorld t)
        {
            string problem = HeadOn(t, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            if (a.Engine.Condition >= 100f || b.Engine.Condition >= 100f)
                return $"condition {a.Engine.Condition} and {b.Engine.Condition}";
            float apart = Mathf.Abs(a.Front.Position.z - b.Front.Position.z);
            float overlap = a.Engine.Overhang + b.Engine.Overhang - apart;
            Debug.Log($"[RailSelfTest] head-on: condition {a.Engine.Condition:0} and {b.Engine.Condition:0}, " +
                      $"overlap {overlap:0.000} tiles, crush {a.Engine.CrushA:0.00} m");
            if (overlap > 0.3f) return $"the bodies overlap by {overlap:0.00}";
            return a.HasWarning && b.HasWarning && RailScreens.StateText(a) == "Crashed" ? null : "no warning or state text";
        }

        private static string TestRearEndCrash(TestWorld t)
        {
            t.Network.Accidents = true;
            BuildLine(t);
            TrainController standing = PlaceTrain(t, OnLine(t, 20f, 1), start: false);
            AddCars(standing, 2);
            // Its rear face is 6.75 back from its front face; the mover's front face half a tile behind that.
            float rearFace = 20f + standing.Engine.Overhang - standing.Length;
            TrainController mover = PlaceTrain(t, OnLine(t, rearFace - 0.5f - standing.Engine.Overhang, 1));
            if (standing.State == TrainState.Crashed) return "crashed on placing";
            var trains = new[] { standing, mover };
            string problem = Simulate(t, trains, 10f, until: () => AllCrashed(standing, mover));
            if (problem != null) return problem;
            if (!AllCrashed(standing, mover)) return "no crash: " + Crashes(trains);
            RollingStock last = standing.Vehicles[2];
            Debug.Log($"[RailSelfTest] rear-end: standing {standing.Vehicles[0].Condition:0}/" +
                      $"{standing.Vehicles[1].Condition:0}/{last.Condition:0}, mover {mover.Engine.Condition:0}");
            if (last.Condition >= 100f) return "the last car isn't damaged";
            // The blow lands on the end that was hit; the engine at the far end of the standing train is hurt least.
            for (int i = 1; i < 3; i++)
                if (standing.Vehicles[i].Condition > standing.Vehicles[0].Condition)
                    return $"vehicle {i} is at {standing.Vehicles[i].Condition}, the far engine at {standing.Vehicles[0].Condition}";
            return null;
        }

        private static string TestBump(TestWorld t)
        {
            BuildLine(t);
            TrainController standing = PlaceTrain(t, OnLine(t, 18f, 1), start: false);
            // Rear face 1.625 behind the front bogie; the mover's front face 0.03 behind that.
            float rearFace = 18f - standing.Engine.bogieSpacing - standing.Engine.Overhang;
            TrainController mover = PlaceTrain(t, OnLine(t, rearFace - 0.03f - standing.Engine.Overhang, 1), start: false);
            t.Network.Accidents = true;
            mover.StartEngine();
            var trains = new[] { standing, mover };
            string problem = Simulate(t, trains, 5f, invariant: () =>
                standing.State == TrainState.Crashed || mover.State == TrainState.Crashed ? "a train crashed" : null);
            if (problem != null) return problem;
            if (standing.Engine.Condition != 100f || mover.Engine.Condition != 100f) return "damaged";
            Vector3 at = mover.Front.Position;
            Simulate(t, trains, 1f);
            if (mover.Speed != 0f || Vector3.Distance(at, mover.Front.Position) > 0.001f)
                return $"still moving: speed {mover.Speed}";
            float between = standing.Front.Position.z - mover.Front.Position.z;
            float touching = standing.Engine.bogieSpacing + standing.Engine.Overhang + mover.Engine.Overhang;
            return Mathf.Abs(between - touching) < 0.02f ? null : $"front bogies {between:0.000} apart, touching is {touching}";
        }

        private static string TestCrossingCrash(TestWorld t)
        {
            t.Network.Accidents = true;
            t.Place("Track_Crossing", 12, 12, 0);
            foreach (int z in new[] { 4, 8, 13, 17 }) t.Place("Track_Long", 12, z, 0);
            foreach (int x in new[] { 4, 8, 13, 17 }) t.Place("Track_Long", x, 12, 1);
            t.Network.EnsureBuilt();
            TrainController north = PlaceTrain(t, At(t, 12, 4, 1.5f, 1)), east = PlaceTrain(t, At(t, 4, 12, 1.5f, 1));
            var trains = new[] { north, east };
            string problem = Simulate(t, trains, 20f, until: () => AllCrashed(north, east));
            if (problem != null) return problem;
            return AllCrashed(north, east) ? null : "no crash: " + Crashes(trains);
        }

        private static string TestNoFalseContacts(TestWorld t)
        {
            t.Network.Accidents = true;
            // The crossover's two straights, a tile apart.
            foreach (int x in new[] { 10, 11 })
                foreach (int z in new[] { 0, 4, 12, 16 })
                    t.Place("Track_Long", x, z, 0);
            t.Place("Track_Crossover_R", 10, 8, 0);
            // An overpass two levels over the line.
            BuildLine(t);
            foreach (int x in new[] { 18, 22, 26 }) t.PlaceAt("Track_Long", x, 12, 1, 4);
            t.Network.EnsureBuilt();
            var trains = new List<TrainController>
            {
                PlaceTrain(t, At(t, 10, 0, 2f, 1)), PlaceTrain(t, At(t, 11, 16, 2f, -1)),
                PlaceTrain(t, OnLine(t, 7f, 1)), PlaceTrain(t, At(t, 18, 12, 3f, 1)),
            };
            bool passedBeside = false, passedUnder = false;
            string problem = Simulate(t, trains, 60f, invariant: () =>
            {
                foreach (TrainController train in trains)
                    if (train.State == TrainState.Crashed) return $"{train.TrainName} crashed";
                return null;
            }, each: () =>
            {
                passedBeside |= Mathf.Abs(trains[0].Front.Position.z - trains[1].Front.Position.z) < 1f;
                Vector3 low = trains[2].Front.Position, high = trains[3].Front.Position;
                passedUnder |= Mathf.Abs(low.x - high.x) < 1.5f && Mathf.Abs(low.z - high.z) < 1.5f;
            });
            if (problem != null) return problem;
            if (!passedBeside) return "the crossover trains never passed each other";
            return passedUnder ? null : "the overpass trains never passed each other";
        }

        private static string TestCrashBlocksSignal(TestWorld t)
        {
            List<TrackSignal> signals = BuildSignalledOval(t);
            t.Network.Accidents = true;
            TrackSignal guard = signals[1];
            TrainController third = PlaceTrain(t, At(t, 10, 11, 0.5f, 1));
            // Standing in the top straight's block; the other comes the wrong way round, past no signal for it.
            TrainController standing = PlaceTrain(t, At(t, 14, 14, 3f, 1), start: false);
            TrainController rammer = PlaceTrain(t, At(t, 16, 11, 0.5f, -1));
            var trains = new[] { third, standing, rammer };
            string problem = Simulate(t, trains, 60f, invariant: () =>
                third.State == TrainState.Crashed ? "the third train crashed" : null);
            if (problem != null) return problem;
            if (!AllCrashed(standing, rammer)) return "no crash: " + Crashes(trains);
            if (guard.Aspect != SignalAspect.Stop) return "the signal into the wreck shows Clear";
            return third.State == TrainState.WaitingAtSignal && third.SignalAhead == guard
                ? null
                : $"the third train is {third.State} ahead of {third.SignalAhead?.Name}, blocked by {third.BlockedBy?.TrainName}";
        }

        private static string TestCrashedFrozen(TestWorld t)
        {
            string problem = HeadOn(t, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            Vector3 atA = a.Engine.transform.position, atB = b.Engine.transform.position;
            a.StartEngine();
            a.SetLine(null);
            if (a.CanAddCar(Flatbed, out string reason) || reason != "Train has crashed") return $"add car: '{reason}'";
            if (a.CanRemoveCar(1, out reason) || reason != "Train has crashed") return $"remove car: '{reason}'";
            problem = Simulate(t, new[] { a, b }, 10f);
            if (problem != null) return problem;
            if (a.State != TrainState.Crashed || a.EngineRunning) return $"state {a.State}, engine {a.EngineRunning}";
            if (a.Engine.transform.position != atA || b.Engine.transform.position != atB) return "a crashed train moved";
            if (t.Network.OccupancyOf(a).Count == 0 || t.Network.BodyOf(a).Count == 0) return "it holds no track";
            t.Lines.DeleteTrain(a);
            t.Lines.DeleteTrain(b);
            foreach (TrainController train in new[] { a, b })
                if (t.Network.OccupancyOf(train).Count > 0 || t.Network.BodyOf(train).Count > 0)
                    return "a deleted train still holds track";
            return null;
        }

        private static string TestPlacingOnTrain(TestWorld t)
        {
            t.Network.Accidents = true;
            BuildLine(t);
            PlaceTrain(t, OnLine(t, 14f, 1), start: false);
            var tool = t.Root.AddComponent<TrainTool>();
            tool.EnginePrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<TrainController>(VoxelSampleEngines.DieselPath);
            FieldInfo field = typeof(TrainTool).GetField("network", BindingFlags.Instance | BindingFlags.NonPublic);
            field.SetValue(tool, t.Network);
            if (tool.CanPlace(OnLine(t, 14f, 1))) return "allowed on top of a train";
            if (!tool.CanPlace(OnLine(t, 7f, 1))) return "refused on free track";
            // Cars can't grow into the train standing behind.
            TrainController front = PlaceTrain(t, OnLine(t, 22f, 1), start: false);
            while (front.AddCar(Flatbed) != null) { }
            front.CanAddCar(Flatbed, out string reason);
            if (reason != "Track occupied") return $"adding cars into the train behind: '{reason}' with {front.CarCount} cars";
            t.Network.Accidents = false;
            return tool.CanPlace(OnLine(t, 14f, 1)) ? null : "refused with accidents off";
        }
    }
}
