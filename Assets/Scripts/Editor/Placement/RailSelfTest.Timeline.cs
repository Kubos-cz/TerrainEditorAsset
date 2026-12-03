using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>The crash timeline model checks of docs/CrashTimeline.md phase R1: pure calls of <see cref="CrashRun"/>.</summary>
    public static partial class RailSelfTest
    {
        private static void RunTimelineChecks()
        {
            Check("Timeline: same seed, same crash", TestRunSameSeed);
            Check("Timeline: energy is accounted for", TestRunEnergy);
            Check("Timeline: derailments are spread in time", TestRunSpread);
            Check("Timeline: the wave runs back through the train", TestRunWave);
            Check("Timeline: the rear stays on the rails", TestRunRear);
            Check("Timeline: the rear keeps rolling", TestRunKeepsRolling);
            Check("Timeline: not a perfect zigzag", TestRunNotZigzag);
            Check("Timeline: a shunt stays a shunt", TestRunShunt);
            Check("Timeline: ran off the end", TestRunRanOff);
            Check("Timeline: costs under 15 ms in the Editor", TestRunCost);
        }

        private static List<RunEvent> Derails(RunResult run) => run.Events.Where(e => e.Kind == RunEventKind.Derail).ToList();

        private static string TestRunSameSeed()
        {
            RunResult a = CrashRun.Run(CrashRunSamples.HeadOn(5)), b = CrashRun.Run(CrashRunSamples.HeadOn(5));
            if (a.Events.Count != b.Events.Count || a.SampleCount != b.SampleCount) return "different lengths";
            for (int i = 0; i < a.Events.Count; i++)
                if (!a.Events[i].Equals(b.Events[i])) return $"event {i} differs";
            for (int s = 0; s < a.SampleCount; s++)
                for (int k = 0; k < a.X[s].Length; k++)
                    if (a.X[s][k] != b.X[s][k] || a.V[s][k] != b.V[s][k]) return $"sample {s} body {k} differs";
            RunResult c = CrashRun.Run(CrashRunSamples.HeadOn(6));
            return Derails(a).Select(e => e.Time).SequenceEqual(Derails(c).Select(e => e.Time)) ? "another seed gave the same crash" : null;
        }

        private static string TestRunEnergy()
        {
            RunResult run = CrashRun.Run(CrashRunSamples.HeadOn(5));
            double spent = run.CrushWork + run.DampingWork + run.BrakeWork + run.PloughWork + run.FinalKinetic;
            double off = Math.Abs(spent - run.InitialKinetic) / run.InitialKinetic;
            return off <= 0.02 ? null : $"{run.InitialKinetic / 1e6:0.0} MJ in, {spent / 1e6:0.0} MJ accounted for ({off * 100:0.0} % off)";
        }

        private static string TestRunSpread()
        {
            List<RunEvent> d = Derails(CrashRun.Run(CrashRunSamples.HeadOn(5)));
            if (d.Count < 4) return $"only {d.Count} derailments";
            float first = d.Min(e => e.Time), last = d.Max(e => e.Time);
            if (first > 0.3f) return $"the first comes at {first:0.00} s";
            return last - first >= 0.6f ? null : $"they span {last - first:0.00} s";
        }

        /// <summary>Spearman rank correlation of two series (ties share the mean rank).</summary>
        private static double Spearman(IList<double> x, IList<double> y)
        {
            double[] Ranks(IList<double> v)
            {
                var order = Enumerable.Range(0, v.Count).OrderBy(i => v[i]).ToArray();
                var rank = new double[v.Count];
                for (int i = 0; i < order.Length;)
                {
                    int j = i;
                    while (j + 1 < order.Length && v[order[j + 1]] == v[order[i]]) j++;
                    for (int k = i; k <= j; k++) rank[order[k]] = (i + j) * 0.5;
                    i = j + 1;
                }
                return rank;
            }
            double[] rx = Ranks(x), ry = Ranks(y);
            double mx = rx.Average(), my = ry.Average(), sxy = 0, sxx = 0, syy = 0;
            for (int i = 0; i < rx.Length; i++)
            {
                sxy += (rx[i] - mx) * (ry[i] - my);
                sxx += (rx[i] - mx) * (rx[i] - mx);
                syy += (ry[i] - my) * (ry[i] - my);
            }
            return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : 0;
        }

        private static string TestRunWave()
        {
            RunInput input = CrashRunSamples.HeadOn(5);
            RunResult run = CrashRun.Run(input);
            foreach (int train in new[] { 0, 1 })
            {
                // Distance from the contact: bodies in a train, counted from its touching end.
                var distance = new List<double>();
                var time = new List<double>();
                int touching = train == 0 ? input.Bodies.Length / 2 - 1 : input.Bodies.Length / 2;
                foreach (RunEvent e in Derails(run))
                {
                    if (input.Bodies[e.Body].Train != train) continue;
                    distance.Add(Math.Abs(e.Body - touching));
                    time.Add(e.Time);
                }
                if (time.Count < 3) return $"train {train}: only {time.Count} derailments";
                double rho = Spearman(distance, time);
                if (rho <= 0.5) return $"train {train}: rank correlation {rho:0.00}";
            }
            return null;
        }

        private static string TestRunRear()
        {
            foreach (var (name, input) in new[]
            {
                ("head-on", CrashRunSamples.HeadOn(5)), ("rear-end", CrashRunSamples.RearEnd(5)),
            })
            {
                RunResult run = CrashRun.Run(input);
                int n = input.Bodies.Length;
                // The far ends of both trains: the first and the last body.
                foreach (int rear in new[] { 0, n - 1 })
                    if (run.Mode[rear] != DerailMode.None) return $"{name}: body {rear} (the end of a train) derailed ({run.Mode[rear]})";
            }
            return null;
        }

        private static string TestRunKeepsRolling()
        {
            RunInput input = CrashRunSamples.HeadOn(5);
            RunResult run = CrashRun.Run(input);
            int sample = Mathf.RoundToInt(0.15f / RunResult.SampleStep), n = input.Bodies.Length;
            foreach (int rear in new[] { 0, n - 1 })
            {
                float start = Mathf.Abs(input.Bodies[rear].Velocity), now = Mathf.Abs(run.V[sample][rear]);
                if (now < start * 0.5f) return $"body {rear} is at {now:0.0} of {start:0.0} m/s after 0.15 s";
            }
            return null;
        }

        private static string TestRunNotZigzag()
        {
            int same = 0;
            for (int seed = 1; seed <= 10; seed++)
            {
                RunInput input = CrashRunSamples.HeadOn(seed);
                RunResult run = CrashRun.Run(input);
                bool found = false;
                foreach (int train in new[] { 0, 1 })
                {
                    // Derailments of one train in time order, their sides in world terms (along +y).
                    List<RunEvent> d = Derails(run).Where(e => input.Bodies[e.Body].Train == train).OrderBy(e => e.Time).ToList();
                    for (int i = 0; i + 1 < d.Count; i++)
                        found |= d[i].Side * input.Facing[d[i].Body] == d[i + 1].Side * input.Facing[d[i + 1].Body];
                }
                if (found) same++;
            }
            return same >= 3 ? null : $"only {same} of 10 crashes had two cars in a row thrown to the same side";
        }

        private static string TestRunShunt()
        {
            // 0.5 tiles/s into a standing train: the crush of the chain law takes up to 20 % of an end; below the bump speed
            // (0.3 tiles/s) nothing is damaged at all. So: no derailment, and every vehicle above 75.
            RunInput input = CrashRunSamples.RearEnd(5, tiles: 0.5f);
            RunResult run = CrashRun.Run(input);
            if (Derails(run).Count > 0) return $"{Derails(run).Count} derailments in a shunt";
            for (int i = 0; i < input.Bodies.Length; i++)
            {
                float condition = 100f - 100f * run.Energy[i] / Mathf.Max(1f, run.Capacity[i]);
                if (condition < 75f) return $"body {i} is down to {condition:0}";
            }
            return null;
        }

        private static string TestRunRanOff()
        {
            // A train (an engine) coupled to nothing, shoving a standing coach along 1 tile (9 m) of track at 1.5 tiles/s:
            // the coach is pushed 16 m, so it runs off the end. (In a longer standing train the cars derail first.)
            ChainBody Vehicle(float tonnes, float v, bool cab) => new ChainBody
            {
                Mass = tonnes * 1000f, Length = 20.25f, Velocity = v,
                YieldBack = CrashConstants.EndYield, CrushBack = CrashConstants.EndCrush,
                YieldFront = cab ? CrashConstants.CabYield : CrashConstants.EndYield, CrushFront = cab ? CrashConstants.CabCrush : CrashConstants.EndCrush,
            };
            var input = new RunInput
            {
                Bodies = new[] { Vehicle(195f, 13.5f, true), Vehicle(40f, 0f, false) }, Coupled = new[] { false },
                Braking = new[] { 5.4f, 5.4f }, RoomPlus = new[] { 1e5f, 9f }, RoomMinus = new[] { 1e5f, 1e5f },
                StartAngle = new float[1], Facing = new[] { 1, 1 }, Seed = 5,
            };
            RunResult run = CrashRun.Run(input);
            RunEvent? ran = Derails(run).Where(e => e.Body == 1).Select(e => (RunEvent?)e).FirstOrDefault();
            if (ran == null) return "the pushed vehicle didn't derail";
            return ran.Value.Mode == DerailMode.RanOff ? null : $"it derailed as {ran.Value.Mode}";
        }

        private static string TestRunCost()
        {
            RunInput input = CrashRunSamples.HeadOn(5, coaches: 12); // two trains of 13 vehicles
            CrashRun.Run(input);                                      // warm up
            var watch = System.Diagnostics.Stopwatch.StartNew();
            RunResult run = CrashRun.Run(input);
            double ms = watch.Elapsed.TotalMilliseconds;
            Debug.Log($"[RailSelfTest] crash run of 26 vehicles: {ms:0.0} ms for {run.Duration:0.0} s ({CrashRun.LastSteps} steps)");
            // The plan's 5 ms is for a built player; the Editor runs this code in Mono in debug mode, several times slower.
            return ms < 15.0 ? null : $"{ms:0.0} ms";
        }
    }
}
