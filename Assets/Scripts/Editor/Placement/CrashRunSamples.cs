using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Ready-made inputs for <see cref="CrashRun"/> (the self-tests and the log menu) and a menu item that logs a run
    /// (docs/CrashTimeline.md, phase R1).
    /// </summary>
    public static class CrashRunSamples
    {
        /// <summary>The input of two trains, an engine and coaches each, head-on at <paramref name="tiles"/> tiles/s each.</summary>
        public static RunInput HeadOn(int seed, float tiles = 3f, int coaches = 5) =>
            Build(seed, coaches, coaches, tiles * CrashConstants.MetresPerTile, -tiles * CrashConstants.MetresPerTile, 1e5f);

        /// <summary>A train running into the rear of a standing one. <paramref name="room"/> is the track ahead of the standing
        /// train's engine, in metres.</summary>
        public static RunInput RearEnd(int seed, float tiles = 3f, int coaches = 5, float room = 1e5f) =>
            Build(seed, coaches, coaches, tiles * CrashConstants.MetresPerTile, 0f, room, rearEnd: true);

        private static ChainBody Vehicle(float tonnes, float v, bool cabBack, bool cabFront, int train, int vehicle) => new ChainBody
        {
            Mass = tonnes * 1000f, Length = 20.25f, Velocity = v,
            YieldBack = cabBack ? CrashConstants.CabYield : CrashConstants.EndYield,
            CrushBack = cabBack ? CrashConstants.CabCrush : CrashConstants.EndCrush,
            YieldFront = cabFront ? CrashConstants.CabYield : CrashConstants.EndYield,
            CrushFront = cabFront ? CrashConstants.CabCrush : CrashConstants.EndCrush,
            Train = train, Vehicle = vehicle,
        };

        private static RunInput Build(int seed, int coachesA, int coachesB, float vA, float vB, float room, bool rearEnd = false)
        {
            var bodies = new List<ChainBody>();
            var coupled = new List<bool>();
            var facing = new List<int>();
            var roomPlus = new List<float>();
            // Train A: its coaches from the far end, then its engine at the touching end.
            for (int k = coachesA; k >= 1; k--) { bodies.Add(Vehicle(40f, vA, false, false, 0, k)); facing.Add(1); coupled.Add(true); roomPlus.Add(1e5f); }
            bodies.Add(Vehicle(195f, vA, false, true, 0, 0)); facing.Add(1); coupled.Add(false); roomPlus.Add(1e5f);
            if (!rearEnd)
            {
                // Train B head-on: its engine at the touching end, then its coaches.
                bodies.Add(Vehicle(195f, vB, true, false, 1, 0)); facing.Add(-1); coupled.Add(true); roomPlus.Add(1e5f);
                for (int k = 1; k <= coachesB; k++) { bodies.Add(Vehicle(40f, vB, false, false, 1, k)); facing.Add(-1); coupled.Add(k < coachesB); roomPlus.Add(1e5f); }
            }
            else
            {
                // Train B standing, struck from behind: its last coach at the touching end, its engine furthest.
                for (int k = coachesB; k >= 1; k--) { bodies.Add(Vehicle(40f, vB, false, false, 1, k)); facing.Add(1); coupled.Add(true); roomPlus.Add(1e5f); }
                bodies.Add(Vehicle(195f, vB, false, true, 1, 0)); facing.Add(1); coupled.Add(true); roomPlus.Add(room);
            }
            int n = bodies.Count;
            // Standing vehicles are held by their brakes already.
            return new RunInput
            {
                Bodies = bodies.ToArray(), Coupled = coupled.Take(n - 1).ToArray(),
                Braking = Enumerable.Repeat(CrashConstants.BrakeShare * 1.5f * CrashConstants.MetresPerTile, n).ToArray(),
                RoomPlus = roomPlus.ToArray(), RoomMinus = Enumerable.Repeat(1e5f, n).ToArray(),
                StartAngle = new float[n - 1], Facing = facing.ToArray(), Seed = seed,
            };
        }

        /// <summary>One line per event, and the totals.</summary>
        public static string Describe(RunResult run)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Crash run: {run.Duration:0.00} s, {run.SampleCount} samples; MJ: initial {run.InitialKinetic / 1e6:0.0} = crush " +
                          $"{run.CrushWork / 1e6:0.0} + damping {run.DampingWork / 1e6:0.0} + brakes {run.BrakeWork / 1e6:0.0} + plough " +
                          $"{run.PloughWork / 1e6:0.0} + final {run.FinalKinetic / 1e6:0.0}");
            foreach (RunEvent e in run.Events)
            {
                switch (e.Kind)
                {
                    case RunEventKind.Derail:
                        sb.AppendLine($"  {e.Time:0.000} s  body {e.Body} derails ({e.Mode}, to its {(e.Side > 0 ? "right" : "left")}, " +
                                      $"x{e.Value:0.0} over its limit, {e.Speed:0.0} m/s)");
                        break;
                    case RunEventKind.Crush: sb.AppendLine($"  {e.Time:0.000} s  body {e.Body} end {(e.End > 0 ? "+x" : "-x")} crushed {e.Value:0.00} m"); break;
                    case RunEventKind.Break: sb.AppendLine($"  {e.Time:0.000} s  coupler after body {e.Body} breaks"); break;
                    default: sb.AppendLine($"  {e.Time:0.000} s  rest"); break;
                }
            }
            return sb.ToString();
        }

        [MenuItem("Tools/Voxel Terrain/Log Crash Timeline")]
        public static void Log() =>
            Debug.Log("Head-on, two trains of an engine and 5 coaches at 3 tiles/s, seed 5:\n" + Describe(CrashRun.Run(HeadOn(5))));
    }
}
