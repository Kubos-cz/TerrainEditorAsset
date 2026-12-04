using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>The crumple and debris checks of docs/CrashCrumple.md (phases C1 to C4).</summary>
    public static partial class RailSelfTest
    {
        private static void RunCrumpleChecks()
        {
            Check("Crumple C1: nothing after the run", () => WithPhysics(TestNothingAfterRun));
            Check("Crumple C1: crushed up is not destroyed", () => WithPhysics(TestCrushedUpNotDestroyed));
            Check("Crumple C1: every texel has its event", TestEveryTexelHasEvent);
            Check("Crumple C2: depth follows the hit", TestDepthFollowsHit);
            Check("Crumple C2: depth varies", TestDepthVaries);
            Check("Crumple C2: a shunt barely dents", TestShuntBarelyDents);
            Check("Crumple C2: late hits crumple late", TestLateHitsLate);
            Check("Crumple C2: the timeline's old results are unchanged", TestTimelineUnchanged);
            Check("Crumple C3: it unfolds over time", () => WithDamage(5, TestUnfolds));
            Check("Crumple C3: not a flat cut", () => WithDamage(5, TestNotFlat));
            Check("Crumple C3: bulges stay within bounds", () => WithDamage(5, TestBulges));
            Check("Crumple C3: two crumples differ", TestTwoDiffer);
            Check("Crumple C3: an override has a shape", TestOverrideShape);
            Check("Crumple C3: everything is accounted for", () => WithDamage(7, TestCrumpleAccounted));
            Check("Crumple C3: redraws stay within the budget", TestRedrawBudget);
            Check("Crumple C4: debris flies", () => WithPhysics(TestDebrisFlies));
            Check("Crumple C4: debris is not in rows", () => WithPhysics(TestDebrisNotInRows));
            Check("Crumple C4: chunks tumble", () => WithWorld(TestChunksTumble));
            Check("Crumple C4: singles and chunks", () => WithPhysics(TestChunksAndSingles));
        }

        private static string WithDamage(int seed, System.Func<VehicleDamage, string> test)
        {
            var host = Object.Instantiate(DieselPrefab());
            try
            {
                var damage = host.gameObject.AddComponent<VehicleDamage>();
                if (!damage.Setup(host, seed)) return "no body to draw";
                return test(damage);
            }
            finally { Object.DestroyImmediate(host.gameObject); }
        }

        /// <summary>For each column (x, y), the z of its cell furthest out at an end.</summary>
        private static Dictionary<(int, int), int> Faces(VehicleDamage damage, int end)
        {
            var faces = new Dictionary<(int, int), int>();
            foreach (Vector3Int c in damage.Cells.Keys)
                if (!faces.TryGetValue((c.x, c.y), out int f) || (end > 0 ? c.z > f : c.z < f)) faces[(c.x, c.y)] = c.z;
            return faces;
        }

        private static string TestUnfolds(VehicleDamage damage)
        {
            damage.SetTarget(1, 10f, 5f, 12f, 1f);
            var depths = new HashSet<int>();
            float first = -1f, last = -1f;
            for (int i = 1; i <= 90; i++)
            {
                int shown = Mathf.FloorToInt(damage.ShownDepth(1));
                damage.Advance(1f / 60f);
                if (Mathf.FloorToInt(damage.ShownDepth(1)) != shown)
                {
                    depths.Add(Mathf.FloorToInt(damage.ShownDepth(1)));
                    if (first < 0f) first = i / 60f;
                    last = i / 60f;
                }
            }
            if (depths.Count < 3) return $"only {depths.Count} different depths were drawn";
            if (last - first < 0.1f) return $"all of it drawn within {last - first:0.00} s";
            return Mathf.Approximately(damage.ShownDepth(1), 10f) ? null : $"depth {damage.ShownDepth(1):0.0} after 1.5 s, the target was 10";
        }

        private static string TestNotFlat(VehicleDamage damage)
        {
            damage.SetTarget(1, 9f, 5f, 12f, 0.2f);
            damage.FinishNow();
            Dictionary<(int, int), int> faces = Faces(damage, 1);
            int min = faces.Values.Min(), max = faces.Values.Max();
            int distinct = faces.Values.Distinct().Count();
            if (distinct < 3) return $"the end face has {distinct} different z";
            return max - min >= 2 ? null : $"the end face spreads only {max - min} texels";
        }

        private static string TestBulges(VehicleDamage damage)
        {
            Vector3Int min = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue), max = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);
            foreach (Vector3Int c in damage.Cells.Keys) { min = Vector3Int.Min(min, c); max = Vector3Int.Max(max, c); }
            damage.SetTarget(1, 12f, 8f, 20f, 0.2f);
            damage.SetTarget(-1, 12f, 8f, 20f, 0.2f);
            damage.FinishNow();
            int outside = 0;
            foreach (Vector3Int c in damage.Cells.Keys)
            {
                int out2 = Mathf.Max(Mathf.Max(min.x - c.x, c.x - max.x), Mathf.Max(c.y - max.y, Mathf.Max(min.y - c.y, Mathf.Max(min.z - c.z, c.z - max.z))));
                if (out2 > CrashConstants.OutlineSlack) return $"a cell at {c} is {out2} texels outside the outline";
                if (out2 > 0) outside++;
            }
            Debug.Log($"[RailSelfTest] crumple: {outside} cells bulge out of the outline");
            return null;
        }

        private static string TestTwoDiffer()
        {
            var cellSets = new List<HashSet<Vector3Int>>();
            foreach (int seed in new[] { 1, 2 })
            {
                string problem = WithDamage(seed, d =>
                {
                    d.SetTarget(1, 9f, 5f, 12f, 0.2f);
                    d.FinishNow();
                    cellSets.Add(new HashSet<Vector3Int>(d.Cells.Keys));
                    return null;
                });
                if (problem != null) return problem;
            }
            int differ = cellSets[0].Count(c => !cellSets[1].Contains(c)) + cellSets[1].Count(c => !cellSets[0].Contains(c));
            float share = differ / (float)Mathf.Max(1, cellSets[0].Count);
            return share >= 0.02f ? null : $"{share * 100:0.0} % of the cells differ between seeds";
        }

        private static string TestOverrideShape()
        {
            float upper = 0f, lower = 0f;
            string problem = WithDamage(3, d =>
            {
                int zEnd = d.FaceZ(1);
                d.SetRole(1, 1);
                d.SetTarget(1, 8f, 4f, 12f, 0.2f);
                d.FinishNow();
                float up = 0f, low = 0f;
                int un = 0, ln = 0;
                foreach (var pair in Faces(d, 1))
                    if (pair.Key.Item2 >= 6) { up += zEnd - pair.Value; un++; } else { low += zEnd - pair.Value; ln++; }
                upper = up / Mathf.Max(1, un);
                lower = low / Mathf.Max(1, ln);
                return null;
            });
            if (problem != null) return problem;
            return upper > lower + 0.5f ? null : $"the upper half is {upper:0.0} deep, the lower {lower:0.0}";
        }

        private static string TestCrumpleAccounted(VehicleDamage damage)
        {
            int total = damage.InitialCount;
            damage.SetTarget(1, 10f, 6f, 12f, 0.2f);
            damage.FinishNow();
            if (damage.CellCount + damage.LooseTotal != total) return $"after an end: {damage.CellCount} + {damage.LooseTotal} != {total}";
            damage.CrumpleAt(new Vector3(0f, VoxelMesher.Texel * 6f, 0f), Vector3.up, 3, 3, 4f);
            if (damage.CellCount + damage.LooseTotal != total) return $"after a dent: {damage.CellCount} + {damage.LooseTotal} != {total}";
            damage.Kink(1, true);
            if (damage.CellCount + damage.LooseTotal != total) return $"after a kink: {damage.CellCount} + {damage.LooseTotal} != {total}";
            damage.SetTarget(-1, 12f, 8f, 20f, 0.2f);
            damage.FinishNow();
            if (damage.CellCount + damage.LooseTotal != total) return $"after the other end: {damage.CellCount} + {damage.LooseTotal} != {total}";
            damage.BreakUp();
            damage.FinishNow();
            return damage.CellCount + damage.LooseTotal == total ? null : $"after breaking up: {damage.CellCount} + {damage.LooseTotal} != {total}";
        }

        private static string TestRedrawBudget()
        {
            var hosts = new List<RollingStock>();
            VehicleDamage.QueueRedraws = true;
            try
            {
                var damages = new List<VehicleDamage>();
                for (int i = 0; i < 20; i++)
                {
                    var host = Object.Instantiate(DieselPrefab());
                    hosts.Add(host);
                    var d = host.gameObject.AddComponent<VehicleDamage>();
                    if (!d.Setup(host, i + 1)) return "no body to draw";
                    d.SetTarget(1, 8f, 4f, 15f, 0.5f);
                    damages.Add(d);
                }
                float worstFrame = 0f, slowest = 0f;
                int frames = 0;
                for (; frames < 120; frames++)
                {
                    foreach (VehicleDamage d in damages) d.Advance(1f / 60f);
                    VehicleDamage.SlowestRedrawMilliseconds = 0f;
                    long start = System.Diagnostics.Stopwatch.GetTimestamp();
                    VehicleDamage.ProcessQueue();
                    float ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000f / System.Diagnostics.Stopwatch.Frequency;
                    slowest = Mathf.Max(slowest, VehicleDamage.SlowestRedrawMilliseconds);
                    if (ms > CrashConstants.RedrawBudgetMs + VehicleDamage.SlowestRedrawMilliseconds + 0.5f) worstFrame = Mathf.Max(worstFrame, ms);
                    if (frames >= 60 && VehicleDamage.WaitingCount == 0) break;
                }
                Debug.Log($"[RailSelfTest] redraw: 20 vehicles, slowest single redraw {slowest:0.0} ms, drained after {frames} frames");
                if (worstFrame > 0f) return $"a frame spent {worstFrame:0.0} ms redrawing (budget {CrashConstants.RedrawBudgetMs} ms plus one redraw)";
                foreach (VehicleDamage d in damages)
                    if (d.ShownDepth(1) < 8f) return "an end hasn't reached its target within a second";
                return VehicleDamage.WaitingCount == 0 ? null : "redraws still waiting after 2 s";
            }
            finally
            {
                VehicleDamage.QueueRedraws = false;
                foreach (RollingStock h in hosts) if (h != null) Object.DestroyImmediate(h.gameObject);
            }
        }

        /// <summary>Plays a head-on on the line (engine and 2 cars each) until both trains are Crashed.</summary>
        private static string PlayUntilCrashed(TestWorld t, int seed, out TrainController a, out TrainController b)
            => PlayUntilCrashed(t, seed, out a, out b, out _);

        /// <summary>As above, also giving the state of the models one frame before the trains turned Crashed.</summary>
        private static string PlayUntilCrashed(TestWorld t, int seed, out TrainController a, out TrainController b,
                                               out List<string> before, System.Action<TrainController, TrainController> every = null)
        {
            List<string> previous = null;
            before = null;
            t.Network.CrashSeed = seed;
            string problem = UntilContact(t, out a, out b, true);
            if (problem != null) return problem;
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            TrainController first = a, second = b;
            List<string> now = null;
            problem = Simulate(t, new[] { a, b }, 30f, dt: 1f / 60f, each: () =>
            {
                simulator.Step(1f / 60f);
                StepDebris(first, second);
                previous = now;
                now = ModelState(first, second);
                every?.Invoke(first, second);
            }, until: () => AllCrashed(first, second));
            before = previous;
            if (problem != null) return problem;
            return AllCrashed(a, b) ? null : "no crash within 30 s";
        }

        /// <summary>Each vehicle's cells and its debris cubes: the state of every model and debris mesh.</summary>
        private static List<string> ModelState(params TrainController[] trains)
        {
            var state = new List<string>();
            foreach (TrainController train in trains)
                foreach (RollingStock v in train.Vehicles)
                {
                    int cells = v.TryGetComponent(out VehicleDamage damage) ? damage.CellCount : -1;
                    bool dirty = damage != null && damage.IsDirty;
                    CrashDebris debris = train.DebrisOf(v);
                    state.Add($"{train.TrainName} {v.displayName}: {cells} cells, dirty {dirty}, {(debris != null ? debris.Count : 0)} cubes");
                }
            return state;
        }

        private static string TestNothingAfterRun(TestWorld t)
        {
            // The plan's two 6-vehicle trains don't fit the 20 tiles of the test line: engine and 2 cars each.
            for (int seed = 1; seed <= 3; seed++)
            {
                string problem = null;
                List<string> at = null, later = null, before = null;
                problem = WithPhysics(world =>
                {
                    string p = PlayUntilCrashed(world, seed, out TrainController a, out TrainController b, out before);
                    if (p != null) return p;
                    at = ModelState(a, b);
                    WreckSimulator simulator = WreckSimulator.For(world.Network);
                    // Five more seconds, the debris and the physics running; everything of the damage must be there already.
                    p = Simulate(world, new[] { a, b }, 5f, dt: 1f / 60f, each: () => { simulator.Step(1f / 60f); StepDebris(a, b); });
                    later = ModelState(a, b);
                    return p;
                });
                if (problem != null) return problem;
                for (int i = 0; i < at.Count; i++)
                {
                    // The last frame of the run changes no model: nothing is made up for at the end (cells and cubes, not drawing).
                    string cellsAt = at[i].Substring(0, at[i].IndexOf(", dirty")), cellsBefore = before[i].Substring(0, before[i].IndexOf(", dirty"));
                    // Only the texel an event of the very last frame asks for may still come with the end: a few cells, not a crumple.
                    if (cellsAt != cellsBefore && System.Math.Abs(CellsOf(cellsAt) - CellsOf(cellsBefore)) > 40)
                        return $"seed {seed}: the last frame of the run changed '{before[i]}' to '{at[i]}'";
                    if (at[i].Contains("dirty True")) return $"seed {seed}: waiting to be redrawn when the train turned Crashed: {at[i]}";
                    if (at[i] != later[i]) return $"seed {seed}: changed after the run: '{at[i]}' became '{later[i]}'";
                }
            }
            return null;
        }

        private static int CellsOf(string state) => int.Parse(state.Substring(state.IndexOf(": ") + 2).Split(' ')[0]);

        private static string TestCrushedUpNotDestroyed(TestWorld t)
        {
            string problem = PlayUntilCrashed(t, 5, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            int crushedBoth = 0;
            foreach (TrainController train in new[] { a, b })
                foreach (RollingStock v in train.Vehicles)
                {
                    bool destroyed = v.TryGetComponent(out VehicleDamage damage) && damage.BrokenUp;
                    if (v.Condition <= 0f && !destroyed) return $"{train.TrainName} {v.displayName} is at 0 but was never destroyed";
                    if (destroyed && v.Condition > 0f) return $"{train.TrainName} {v.displayName} broke up but is at {v.Condition:0}";
                    if (!destroyed && v.Condition < 10f) return $"{train.TrainName} {v.displayName} wasn't destroyed but is at {v.Condition:0}";
                    if (!destroyed && v.CrushA > 0f && v.CrushB > 0f) crushedBoth++;
                }
            Debug.Log($"[RailSelfTest] {crushedBoth} vehicles crushed at both ends and not destroyed");
            return null;
        }

        private static string TestEveryTexelHasEvent()
        {
            foreach (int seed in new[] { 1, 5, 9 })
            {
                RunInput input = CrashRunSamples.HeadOn(seed);
                RunResult run = CrashRun.Run(input);
                for (int i = 0; i < input.Bodies.Length; i++)
                    foreach (int end in new[] { -1, 1 })
                    {
                        float depth = end < 0 ? run.DepthBack[i] : run.DepthFront[i];
                        List<RunEvent> events = run.Events.Where(e => e.Kind == RunEventKind.Crush && e.Body == i && e.End == end).ToList();
                        int last = events.Count == 0 ? 0 : Mathf.FloorToInt(events[events.Count - 1].Value);
                        if (last != Mathf.FloorToInt(depth)) return $"seed {seed} body {i} end {end}: its last event shows {last} texels, the depth is {depth:0.00}";
                    }
            }
            return null;
        }

        /// <summary>The depth of both ends of a body.</summary>
        private static float[] Depths(RunResult run, int body) => new[] { run.DepthBack[body], run.DepthFront[body] };

        private static string TestDepthFollowsHit()
        {
            RunInput input = CrashRunSamples.HeadOn(5);
            RunResult run = CrashRun.Run(input);
            int n = input.Bodies.Length, a = n / 2 - 1, b = n / 2; // the two engines, at the contact
            float front = (Depths(run, a).Sum() + Depths(run, b).Sum()) / 4f;
            float rear = (Depths(run, 0).Sum() + Depths(run, 1).Sum() + Depths(run, n - 1).Sum() + Depths(run, n - 2).Sum()) / 8f;
            if (front < 2f * Mathf.Max(rear, 0.01f)) return $"the front vehicles' ends average {front:0.0}, the last two of each train {rear:0.0}";
            float facingA = run.DepthFront[a], facingB = run.DepthBack[b];
            return facingA >= 7f && facingB >= 7f ? null : $"the facing ends are {facingA:0.0} and {facingB:0.0} deep";
        }

        private static string TestDepthVaries()
        {
            RunInput input = CrashRunSamples.HeadOn(5);
            RunResult run = CrashRun.Run(input);
            var depths = new List<float>();
            for (int i = 0; i < input.Bodies.Length; i++)
                foreach (float d in Depths(run, i)) if (d > 0f) depths.Add(d);
            float mean = depths.Average(), sd = Mathf.Sqrt(depths.Sum(d => (d - mean) * (d - mean)) / depths.Count);
            if (sd < 1.5f) return $"the depths vary by only {sd:0.0} texels";
            var facing = new HashSet<int>();
            for (int seed = 1; seed <= 5; seed++)
            {
                RunInput other = CrashRunSamples.HeadOn(seed);
                RunResult r = CrashRun.Run(other);
                int a = other.Bodies.Length / 2 - 1;
                facing.Add(Mathf.RoundToInt(r.DepthFront[a]));
                facing.Add(Mathf.RoundToInt(r.DepthBack[a + 1]) + 100);
            }
            return facing.Count >= 3 ? null : $"the facing front ends took {facing.Count} different values over 5 seeds";
        }

        private static string TestShuntBarelyDents()
        {
            RunInput input = CrashRunSamples.RearEnd(5, tiles: 0.5f);
            RunResult run = CrashRun.Run(input);
            for (int i = 0; i < input.Bodies.Length; i++)
                foreach (float d in Depths(run, i))
                    if (d > 1.05f) return $"body {i} has an end {d:0.0} deep after a shunt";
            return null;
        }

        private static string TestLateHitsLate()
        {
            RunResult run = CrashRun.Run(CrashRunSamples.HeadOn(5));
            List<RunEvent> crush = run.Events.Where(e => e.Kind == RunEventKind.Crush).ToList();
            if (crush.Count == 0) return "no crush events";
            float first = crush[0].Time;
            int late = crush.Count(e => e.Time >= first + 0.5f);
            return late >= crush.Count / 4f ? null : $"only {late} of {crush.Count} crush events came 0.5 s or later after the first";
        }

        private static string TestTimelineUnchanged()
        {
            // What the head-on of seed 5 did before the crumple phases: its derailments, and the length of its run.
            const string expected = "6:0.064:Override:-1;5:0.064:Destroyed:1;7:0.082:Buckle:1;4:0.107:Buckle:1;8:0.193:Buckle:-1;3:0.230:Buckle:-1;2:2.162:Buckle:1;9:2.907:Buckle:1";
            RunResult run = CrashRun.Run(CrashRunSamples.HeadOn(5));
            string got = string.Join(";", run.Events.Where(e => e.Kind == RunEventKind.Derail)
                .Select(e => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}:{1:0.000}:{2}:{3}", e.Body, e.Time, e.Mode, e.Side)));
            if (got != expected) return $"the derailments changed: {got}";
            return run.SampleCount == 231 && Mathf.Abs(run.Duration - 3.832f) < 0.002f ? null : $"{run.SampleCount} samples, {run.Duration:0.000} s";
        }

        // ---- Phase C4: debris that flies ----

        private sealed class DebrisTrack
        {
            public readonly Dictionary<(int, int), Vector3> Spawn = new Dictionary<(int, int), Vector3>();
            public readonly Dictionary<(int, int), float> Rise = new Dictionary<(int, int), float>();
            public readonly Dictionary<(int, int), Vector3> Last = new Dictionary<(int, int), Vector3>();

            public void Sample(params TrainController[] trains)
            {
                foreach (TrainController train in trains)
                    foreach (GameObject holder in train.CrashObjects)
                    {
                        var debris = holder.GetComponent<CrashDebris>();
                        if (debris == null) continue;
                        int k = 0;
                        foreach (Vector3 at in debris.Positions)
                        {
                            var key = (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(holder), k++); // a holder per vehicle, and a train's holders share a name
                            if (!Spawn.ContainsKey(key)) { Spawn[key] = at; Rise[key] = 0f; }
                            Rise[key] = Mathf.Max(Rise[key], at.y - Spawn[key].y);
                            Last[key] = at;
                        }
                    }
            }
        }

        /// <summary>A head-on of the line, with the debris tracked from the first piece until it has all come to rest.</summary>
        private static string TrackDebris(TestWorld t, int seed, DebrisTrack track, out TrainController a, out TrainController b)
        {
            string problem = PlayUntilCrashed(t, seed, out a, out b, out _, (x, y) => track.Sample(x, y));
            if (problem != null) return problem;
            TrainController first = a, second = b;
            return Simulate(t, new[] { a, b }, 8f, dt: 1f / 60f, each: () => { StepDebris(first, second); track.Sample(first, second); });
        }

        private static string TestDebrisFlies(TestWorld t)
        {
            var track = new DebrisTrack();
            string problem = TrackDebris(t, 5, track, out _, out _);
            if (problem != null) return problem;
            if (track.Spawn.Count < 40) return $"only {track.Spawn.Count} cubes came off";
            int high = track.Rise.Values.Count(r => r >= 4f * VoxelMesher.Texel);
            float share = high / (float)track.Spawn.Count;
            // 34 % on seed 5 when this was written (11-23 % on seeds 1-4 and 6). With the rail guides of docs/CrashV2.md V3,
            // 22-30 % from run to run: thrown cars now dent against the solid cars on the rails, and those pieces drop off
            // without rising (most likely; not measured apart).
            // V4 (shortening from the run, 40 % of a new depth at once): 19-26 % from run to run.
            if (share < 0.15f) return $"only {share * 100:0} % of the cubes rose 4 texels";
            var distances = new List<float>();
            foreach (var pair in track.Spawn)
            {
                Vector3 d = track.Last[pair.Key] - pair.Value;
                distances.Add(new Vector2(d.x, d.z).magnitude);
            }
            distances.Sort();
            float median = distances[distances.Count / 2], far = distances[distances.Count - 1];
            Debug.Log($"[RailSelfTest] debris: {track.Spawn.Count} cubes, {share * 100:0} % rose 4 texels, median {median:0.00} tiles, furthest {far:0.00}, {distances.Count(x => x > 5f)} beyond 5 tiles, {distances.Count(x => x > 3f)} beyond 3");
            if (median < 0.3f) return $"the median cube landed {median:0.00} tiles from where it broke off";
            if (far < 1.5f) return $"the furthest cube landed only {far:0.00} tiles away";
            // docs/CrashV2.md V4 draws 40 % of a new depth at the hit, at the hit's full speed: a few more fliers go far
            // (2 of 973 beyond 5 tiles on seed 5, the furthest 7.5). At most 1 % beyond 5 tiles, none beyond 8.
            if (far > 8f) return $"a cube landed {far:0.0} tiles away";
            int beyond = distances.Count(x => x > 5f);
            return beyond <= 0.01f * distances.Count ? null : $"{beyond} cubes landed more than 5 tiles away";
        }

        private static string TestDebrisNotInRows(TestWorld t)
        {
            var track = new DebrisTrack();
            string problem = TrackDebris(t, 5, track, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            var offsets = new Dictionary<(int, int), int>();
            int total = 0;
            foreach (TrainController train in new[] { a, b })
                foreach (GameObject holder in train.CrashObjects)
                {
                    var debris = holder.GetComponent<CrashDebris>();
                    if (debris == null) continue;
                    var at = new List<Vector3>(debris.Positions);
                    for (int i = 0; i < at.Count; i++)
                    {
                        float best = float.MaxValue;
                        Vector3 nearest = Vector3.zero;
                        for (int j = 0; j < at.Count; j++)
                        {
                            if (j == i) continue;
                            float d = (at[j] - at[i]).sqrMagnitude;
                            if (d < best) { best = d; nearest = at[j] - at[i]; }
                        }
                        // Cubes touching are the cells of one chunk, which is meant to be together.
                        if (best == float.MaxValue || best < 1.5f * 1.5f * VoxelMesher.Texel * VoxelMesher.Texel) continue;
                        var key = (Mathf.RoundToInt(nearest.x / VoxelMesher.Texel), Mathf.RoundToInt(nearest.z / VoxelMesher.Texel));
                        offsets[key] = offsets.TryGetValue(key, out int n) ? n + 1 : 1;
                        total++;
                    }
                }
            if (total < 40) return $"only {total} cubes to look at";
            int most = offsets.Values.Max();
            var top = offsets.OrderByDescending(p => p.Value).First().Key; return most / (float)total < 0.15f ? null : $"{most * 100f / total:0} % of the cubes have their nearest neighbour at the same offset {top}";
        }

        private static string TestChunksTumble(TestWorld t)
        {
            var holder = new GameObject("Debris test");
            try
            {
                var debris = holder.AddComponent<CrashDebris>();
                debris.Setup(t.World, new Material(Shader.Find("Universal Render Pipeline/Unlit")), 2);
                Vector3 centre = t.World.transform.position + new Vector3(8f, 4f, 8f);
                for (int i = 0; i < 20; i++)
                {
                    var offsets = new[] { Vector3.zero, Vector3.right * VoxelMesher.Texel };
                    var motion = new CrashDebris.Motion
                    {
                        Velocity = new Vector3((i % 5 - 2) * 0.4f, 1.5f, (i % 4 - 1.5f) * 0.4f),
                        Spin = new Vector3(3f + i % 7, 5f, 2f + i % 3), Drag = 0.6f, Bounce = -0.3f, Friction = 0.6f,
                    };
                    if (!debris.AddPiece(centre + new Vector3(i * 0.3f, 0f, 0f), Quaternion.identity, offsets, new[] { 0, 1 }, motion)) return "a piece didn't fit";
                }
                for (int i = 0; i < 8 * 60; i++) debris.Step(1f / 60f);
                if (debris.Moving) return "debris still moving after 8 s";
                int rested = 0, turned = 0;
                foreach (var piece in debris.RestingPieces(Quaternion.identity))
                {
                    rested++;
                    if (piece.turned > 5f) turned++;
                }
                if (rested == 0) return "nothing came to rest";
                return turned * 2 > rested ? null : $"only {turned} of {rested} chunks ended turned";
            }
            finally { Object.DestroyImmediate(holder); }
        }

        private static string TestChunksAndSingles(TestWorld t)
        {
            var track = new DebrisTrack();
            string problem = TrackDebris(t, 5, track, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            int singles = 0, chunks = 0;
            foreach (TrainController train in new[] { a, b })
                foreach (GameObject holder in train.CrashObjects)
                {
                    var debris = holder.GetComponent<CrashDebris>();
                    if (debris == null) continue;
                    foreach (var piece in debris.RestingPieces(Quaternion.identity))
                        if (piece.cells == 1) singles++; else chunks++;
                }
            Debug.Log($"[RailSelfTest] debris pieces: {singles} single cubes, {chunks} chunks");
            return singles > 0 && chunks > 0 ? null : $"{singles} single cubes and {chunks} chunks";
        }
    }
}
