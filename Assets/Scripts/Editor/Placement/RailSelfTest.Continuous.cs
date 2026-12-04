using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// docs/CrashV2.md V4, one continuous crash: what the run knows before an event shows, a vehicle leaves the rails
    /// without a jump, the jolt runs back along a train, and the ends fold as the cars close up.
    /// </summary>
    public static partial class RailSelfTest
    {
        private static void RunContinuousChecks()
        {
            Check("V4: the run's old results are unchanged", TestRunUnchanged);
            Check("V4: the build-up shows", TestBuildUpShows);
            Check("V4: no jump at the hand-over", () => WithoutColliders(TestNoJumpAtHandOver));
            Check("V4: the jolt runs back", () => WithoutColliders(() => WithPhysics(TestJoltRunsBack)));
            Check("V4: the ends fold as the cars close", TestEndsFold);
            Check("Long trains don't pass through each other", () => WithoutColliders(TestLongTrains));
            Check("Physics: wrecks on a bridge stay on the deck", () => WithoutColliders(TestBridgeWrecks));
            Check("Physics: long trains on a long bridge stay on the deck", () => WithoutColliders(TestLongBridge));
        }

        /// <summary>
        /// Kubos, 2026-12-04: "after collision is over on a bridge, cars get teleported to the ground through the bridge".
        /// A head-on on a bridge two tiles over the ground, an engine and two flatbeds each, physics on, played until the
        /// crash freezes: no vehicle drops more than half a tile in one frame (the freeze used to lower a wreck resting on
        /// the deck onto the terrain below it), seeds 1-6, and some thrown vehicles come to rest on the deck.
        /// </summary>
        private static string TestBridgeWrecks()
        {
            int over = 0;
            for (int seed = 1; seed <= 6; seed++)
            {
                int s = seed;
                string problem = WithPhysics(t => TestBridgeWrecksStay(t, s, ref over));
                if (problem != null) return $"seed {s}: {problem}";
            }
            return over > 0 ? null : "nothing thrown came to rest on the deck in any seed";
        }

        /// <summary>
        /// Kubos, 2026-12-04: "trains on bridges still get pushed through to the ground especially on longer trains". Two
        /// trains of an engine and 6 flatbeds head-on on a 56-tile bridge two tiles over the ground (two blocks along z),
        /// physics on, seeds 1-4, played until the crash freezes: no thrown vehicle whose middle is over the deck (not
        /// hanging over its edge) ends below it.
        /// </summary>
        private static string TestLongBridge()
        {
            int over = 0;
            for (int seed = 1; seed <= 4; seed++)
            {
                int s = seed;
                SimulationMode mode = Physics.simulationMode;
                Vector3 gravity = Physics.gravity;
                Physics.simulationMode = SimulationMode.Script;
                Physics.gravity = new Vector3(0f, -CrashConstants.WreckGravity, 0f);
                string problem;
                try
                {
                    problem = WithWorld(t =>
                    {
                        t.Network.CrashSeed = s;
                        t.Network.Accidents = true;
                        t.Network.WreckPhysics = true;
                        var prefab = Load("Track_Straight").GetComponent<VoxelPlaceable>();
                        foreach (VoxelTerrain block in t.World.Blocks)
                        {
                            for (int x = 22; x <= 26; x++)
                                for (int z = 0; z < block.SizeZ; z++)
                                    block.SetHeight(x - block.ColumnOrigin.x, z, 0);
                            block.Rebuild();
                        }
                        for (int z = 2; z < 62; z++)
                        {
                            VoxelTerrain block = t.World.Blocks.First(b => z >= b.ColumnOrigin.y && z < b.ColumnOrigin.y + b.SizeZ);
                            int lx = 24 - block.ColumnOrigin.x, lz = z - block.ColumnOrigin.y;
                            if (!block.CanPlaceTrack(prefab, lx, lz, 0, 2, out string why)) return $"couldn't place the bridge at z {z}: {why}";
                            block.PlaceTrack(prefab, lx, lz, 0, 2);
                        }
                        t.Root.AddComponent<TrackStructures>().Refresh();
                        TrackPosition At(float z, float dir) =>
                            t.Network.TryGetNearest(new Vector3(24.5f, 2f, z), 0.5f, out TrackPosition p, new Vector3(0f, 0f, dir))
                                ? p : throw new System.Exception($"no track at z {z}");
                        TrainController a = PlaceTrain(t, At(22f, 1f));
                        TrainController b = PlaceTrain(t, At(42f, -1f));
                        AddCars(a, 6);
                        AddCars(b, 6);
                        if (!WreckPose.OnDeck(t.Network, a.Front)) return "the test track isn't on a deck";
                        WreckSimulator simulator = WreckSimulator.For(t.Network);
                        var all = a.Vehicles.Concat(b.Vehicles).ToList();
                        string p = Simulate(t, new[] { a, b }, 40f, dt: 1f / 60f, each: () => simulator.Step(1f / 60f),
                                            until: () => AllCrashed(a, b) && !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
                        if (p != null) return p;
                        if (!AllCrashed(a, b)) return "no crash";
                        foreach (RollingStock v in all)
                        {
                            if (v == null || !v.OffTrack) continue;
                            Vector3 at = v.transform.position;
                            if (Mathf.Abs(at.x - 24.5f) >= 0.4f || at.z <= 2f || at.z >= 62f) continue;
                            over++;
                            if (at.y < 2f - 0.25f) return $"{v.Train.TrainName} {v.displayName} {all.IndexOf(v) % 7} went through the deck: at {at}";
                        }
                        return null;
                    }, 1, 2);
                }
                finally
                {
                    Physics.simulationMode = mode;
                    Physics.gravity = gravity;
                }
                if (problem != null) return $"seed {s}: {problem}";
            }
            Debug.Log($"[RailSelfTest] long bridge: {over} thrown vehicles over the deck, all on it");
            return over > 0 ? null : "nothing thrown stayed over the deck";
        }

        private static string TestBridgeWrecksStay(TestWorld t, int seed, ref int total)
        {
            t.Network.CrashSeed = seed;
            string problem = CrashOnRun(t, 0, 2, true, out TrainController a, out TrainController b, cars: 2);
            if (problem != null) return problem;
            if (!WreckPose.OnDeck(t.Network, a.Front)) return "the test track isn't on a deck";
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            var all = a.Vehicles.Concat(b.Vehicles).Where(v => v != null).ToList();
            var last = all.ToDictionary(v => v, v => v.transform.position.y);
            string drop = null;
            void Watch()
            {
                simulator.Step(1f / 60f);
                foreach (RollingStock v in all)
                {
                    if (v == null) continue;
                    float y = v.transform.position.y;
                    if (drop == null && last[v] - y > 0.5f)
                        drop = $"{v.Train.TrainName} {v.displayName} dropped {last[v] - y:0.00} tile in one frame at {v.transform.position} (crashes {simulator.ActiveCrashes})";
                    last[v] = y;
                }
            }
            problem = Simulate(t, new[] { a, b }, 40f, dt: 1f / 60f, each: Watch,
                               until: () => !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
            if (problem != null) return problem;
            if (simulator.ActiveCrashes > 0) return "the crash didn't freeze in 40 s";
            if (drop != null) return drop;
            // One whose middle is over the deck (not hanging over its edge) and lower than it went through it.
            foreach (RollingStock v in all)
            {
                if (v == null || !v.OffTrack) continue;
                Vector3 p = v.transform.position;
                if (Mathf.Abs(p.z - 25.5f) < 0.4f && p.x > 2f && p.x < 30f && p.y < 2f - 0.25f)
                    return $"{v.Train.TrainName} {v.displayName} went through the deck: at {p}";
            }
            // Those resting on the deck: wholly over it (a car hanging over the edge can tip and fall, as it should), and
            // with their lowest cell at its height.
            int over = 0;
            foreach (RollingStock v in all)
            {
                if (v == null || !v.OffTrack) continue;
                bool onIt = true;
                foreach (var (offset, low) in WreckPose.Underside(v, v.transform.rotation, 1f))
                {
                    Vector3 c = v.transform.position + offset;
                    if (Mathf.Abs(c.z - 25.5f) > WreckPose.DeckHalfWidth || c.x < 2f || c.x > 30f || c.y + low < 2f - 2f * VoxelMesher.Texel) onIt = false;
                }
                if (onIt) over++;
            }
            Debug.Log($"[RailSelfTest] bridge seed {seed}: {over} thrown vehicles rest on the deck, none dropped through it ({simulator.Lowered} lowered at the freeze)");
            total += over;
            return null;
        }

        /// <summary>
        /// Kubos, 2026-12-04: "longer trains drive through each other and then glitch". Two trains of an engine and 8 flatbeds
        /// head-on on a 56-tile line (two blocks), physics on, seeds 1-4: every 6 frames, and at the end, no vehicle has more
        /// than 8 % of its cells inside another's. Before the queue (cars on the rails held behind one stopped short), a
        /// car on the rails was driven into the one ahead of it.
        /// </summary>
        private static string TestLongTrains()
        {
            float worst = 0f;
            string what = "";
            for (int seed = 1; seed <= 4; seed++)
            {
                int s = seed;
                SimulationMode mode = Physics.simulationMode;
                Vector3 gravity = Physics.gravity;
                Physics.simulationMode = SimulationMode.Script;
                Physics.gravity = new Vector3(0f, -CrashConstants.WreckGravity, 0f);
                string problem;
                try
                {
                    problem = WithWorld(t =>
                    {
                        t.Network.CrashSeed = s;
                        t.Network.Accidents = true;
                        t.Network.WreckPhysics = true;
                        var pieces = new List<GameObject>();
                        for (int i = 0; i < 14; i++) pieces.Add(t.PlaceWorld("Track_Long", 24, 4 + i * 4, 0));
                        TrackPosition OnLong(float z, int dir)
                        {
                            int piece = Mathf.Clamp((int)((z - 4f) / 4f), 0, pieces.Count - 1);
                            Segment segment = t.Network.Segments.First(x => x.Instance == pieces[piece]);
                            return new TrackPosition { Segment = segment, S = z - 4f - piece * 4f, Dir = dir };
                        }
                        TrainController a = PlaceTrain(t, OnLong(29f, 1));
                        TrainController b = PlaceTrain(t, OnLong(35f, -1));
                        AddCars(a, 8);
                        AddCars(b, 8);
                        WreckSimulator simulator = WreckSimulator.For(t.Network);
                        var all = a.Vehicles.Concat(b.Vehicles).ToList();
                        int frame = 0;
                        string Measure(string when)
                        {
                            var sets = CellSets(all.Where(v => v != null));
                            foreach (RollingStock v in sets.Keys)
                                foreach (RollingStock o in sets.Keys)
                                {
                                    if (o == v || (v.transform.position - o.transform.position).sqrMagnitude > 9f) continue;
                                    Transform model = ModelOf(v), other = ModelOf(o);
                                    int inside = 0;
                                    foreach (Vector3Int c in sets[v])
                                    {
                                        Vector3 l = other.InverseTransformPoint(model.TransformPoint((c + new Vector3(0.5f, 0.5f, 0.5f)) * VoxelMesher.Texel)) / VoxelMesher.Texel;
                                        if (sets[o].Contains(new Vector3Int(Mathf.FloorToInt(l.x), Mathf.FloorToInt(l.y), Mathf.FloorToInt(l.z)))) inside++;
                                    }
                                    float share = inside / (float)Mathf.Max(1, sets[v].Count);
                                    if (share > worst)
                                    {
                                        worst = share;
                                        what = $"seed {s} {when}: {v.Train.TrainName} {v.displayName} {all.IndexOf(v) % 9} ({(v.OffTrack ? "thrown" : "on the rails")}) " +
                                               $"in {o.Train.TrainName} {o.displayName} {all.IndexOf(o) % 9} ({(o.OffTrack ? "thrown" : "on the rails")})";
                                    }
                                }
                            return null;
                        }
                        string p = Simulate(t, new[] { a, b }, 40f, dt: 1f / 60f, each: () =>
                        {
                            simulator.Step(1f / 60f);
                            if (a.State == TrainState.Crashing && ++frame % 6 == 0) Measure($"at {frame / 60f:0.0} s");
                        }, until: () => AllCrashed(a, b) && !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
                        if (p != null) return p;
                        if (!AllCrashed(a, b)) return "no crash";
                        Measure("at the end");
                        return null;
                    }, 1, 2);
                }
                finally
                {
                    Physics.simulationMode = mode;
                    Physics.gravity = gravity;
                }
                if (problem != null) return $"seed {seed}: {problem}";
            }
            Debug.Log($"[RailSelfTest] long trains: at most {worst * 100:0.0} % of a vehicle inside another ({what})");
            return worst <= 0.08f ? null : $"{worst * 100:0} % of a vehicle inside another ({what})";
        }

        /// <summary>A hash of a run's events and samples (the samples V4 added are left out: they are new).</summary>
        private static long RunHash(RunResult r)
        {
            unchecked
            {
                long h = 17;
                foreach (RunEvent e in r.Events)
                    h = h * 31 + ((int)(e.Time * 1e5f)) * 7 + (int)e.Kind * 13 + e.Body * 17 + e.End * 19 + (int)(e.Value * 1000f) + (int)(e.Shorten * 1000f) * 3;
                for (int s = 0; s < r.SampleCount; s++)
                    for (int i = 0; i < r.X[s].Length; i++)
                        h = h * 31 + (int)(r.X[s][i] * 1e5f) * 3 + (int)(r.V[s][i] * 1e5f) * 5 + (r.OnLine[s][i] ? 1 : 0);
                return h;
            }
        }

        /// <summary>The run itself is not changed by V4 (it only records more): hashes taken before V4 was written.</summary>
        private static string TestRunUnchanged()
        {
            var expected = new Dictionary<int, long>
            {
                { 1, -8024818770885286135 }, { 5, -3295921731552813473 }, { 55, 114456162207206427 },
            };
            foreach (var pair in expected)
            {
                RunResult r = CrashRun.Run(CrashRunSamples.HeadOn(pair.Key));
                long h = RunHash(r);
                if (h != pair.Value) return $"seed {pair.Key}: the run changed ({h})";
                if (r.Turn.Count != r.SampleCount || r.UsedBack.Count != r.SampleCount) return $"seed {pair.Key}: the new samples are missing";
            }
            return null;
        }

        /// <summary>
        /// A posed head-on, each vehicle's pose on every frame it is still on the rails. <paramref name="buildUp"/>: whether
        /// the playback shows what the run knows before an event.
        /// </summary>
        private static string PosesOnRails(int seed, bool buildUp, Dictionary<(int, int, int), Pose> poses)
        {
            bool was = CrashConstants.ShowBuildUp;
            CrashConstants.ShowBuildUp = buildUp;
            try
            {
                return WithWorld(t =>
                {
                    t.Network.CrashSeed = seed;
                    string p = UntilContact(t, out TrainController a, out TrainController b, false);
                    if (p != null) return p;
                    TrainController[] trains = { a, b };
                    int frame = 0;
                    return Simulate(t, trains, 20f, dt: 1f / 60f, each: () =>
                    {
                        frame++;
                        for (int k = 0; k < 2; k++)
                            for (int i = 0; i < trains[k].Vehicles.Count; i++)
                            {
                                RollingStock v = trains[k].Vehicles[i];
                                if (v != null && !v.OffTrack) poses[(frame, k, i)] = new Pose(v.transform.position, v.transform.rotation);
                            }
                    }, until: () => AllCrashed(a, b) && !t.Network.CrashPlaying);
                });
            }
            finally { CrashConstants.ShowBuildUp = was; }
        }

        /// <summary>
        /// The same posed crashes with and without the build-up: on the rails, the vehicles turn, slew or lift before their
        /// event (at least half a degree or half a texel somewhere), within what the guides allow (a slew of at most
        /// <see cref="CrashConstants.SlewMax"/> texels and a lift of at most a texel, each with half a texel to spare).
        /// </summary>
        private static string TestBuildUpShows()
        {
            float turn = 0f, slew = 0f, lift = 0f;
            for (int seed = 1; seed <= 5; seed++)
            {
                var with = new Dictionary<(int, int, int), Pose>();
                var without = new Dictionary<(int, int, int), Pose>();
                string problem = PosesOnRails(seed, true, with) ?? PosesOnRails(seed, false, without);
                if (problem != null) return $"seed {seed}: {problem}";
                foreach (var pair in with)
                {
                    if (!without.TryGetValue(pair.Key, out Pose plain)) continue;
                    Vector3 d = pair.Value.position - plain.position;
                    Vector3 right = plain.rotation * Vector3.right;
                    turn = Mathf.Max(turn, Quaternion.Angle(pair.Value.rotation, plain.rotation));
                    slew = Mathf.Max(slew, Mathf.Abs(Vector3.Dot(d, right)) / VoxelMesher.Texel);
                    lift = Mathf.Max(lift, d.y / VoxelMesher.Texel);
                }
            }
            Debug.Log($"[RailSelfTest] build-up: turns up to {turn:0.0} deg, slews up to {slew:0.00} texels, lifts up to {lift:0.00} texels");
            if (turn < 0.5f && slew < 0.5f && lift < 0.5f) return "nothing shows before the events";
            if (slew > CrashConstants.SlewMax + 0.5f) return $"a vehicle slewed {slew:0.0} texels";
            if (lift > 1.5f) return $"a vehicle lifted {lift:0.0} texels";
            return null;
        }

        /// <summary>
        /// Head-ons with physics, seeds 1-5: the change of speed of a vehicle across the frame it leaves the rails (the
        /// throw is a force over <see cref="CrashConstants.KickSeconds"/>, not a kick at once). The same with the old kick
        /// for comparison: given as a force, the change is at most 1.25 tile/s and less than with the kick at once. What is
        /// left (1.2 tile/s on seed 5) is the overriding diesel pushed up and back by the contacts in its first physics step;
        /// before the build-up was paced and the body left at the speed it was seen to move, it was 5.4.
        /// </summary>
        private static string TestNoJumpAtHandOver()
        {
            float worstForce = HandOverJump(out string problem, true);
            if (problem != null) return problem;
            float worstKick = HandOverJump(out problem, false);
            if (problem != null) return problem;
            Debug.Log($"[RailSelfTest] hand-over: speed changes by at most {worstForce:0.00} tile/s in the frame a vehicle leaves the rails ({worstKick:0.00} with the kick at once); {HandOverDetail}");
            if (worstForce > 1.25f) return $"a vehicle's speed changed by {worstForce:0.00} tile/s as it left the rails";
            return worstForce < worstKick ? null : $"no better than the kick at once ({worstForce:0.00} against {worstKick:0.00})";
        }

        private static string HandOverDetail;

        private static float HandOverJump(out string problem, bool asForce)
        {
            bool was = WreckSimulator.KickAsForce;
            WreckSimulator.KickAsForce = asForce;
            float worst = 0f;
            problem = null;
            try
            {
                for (int seed = 1; seed <= 5 && problem == null; seed++)
                {
                    int s = seed;
                    problem = WithPhysics(t =>
                    {
                        t.Network.CrashSeed = s;
                        string p = UntilContact(t, out TrainController a, out TrainController b, true);
                        if (p != null) return p;
                        WreckSimulator simulator = WreckSimulator.For(t.Network);
                        var all = a.Vehicles.Concat(b.Vehicles).Where(v => v != null).ToList();
                        var track = all.ToDictionary(v => v, v => new List<Vector3>());
                        var left = new Dictionary<RollingStock, int>();
                        float dt = 1f / 60f;
                        TrainController first = a, second = b;
                        p = Simulate(t, new[] { a, b }, 20f, dt: dt, each: () =>
                        {
                            simulator.Step(dt);
                            foreach (RollingStock v in all)
                            {
                                track[v].Add(v.transform.position);
                                if (v.OffTrack && !left.ContainsKey(v)) left[v] = track[v].Count - 1;
                            }
                        }, until: () => AllCrashed(first, second) && !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
                        foreach (var pair in left)
                        {
                            List<Vector3> at = track[pair.Key];
                            int f = pair.Value;
                            if (f < 2 || f + 1 >= at.Count) continue;
                            Vector3 before = (at[f - 1] - at[f - 2]) / dt, after = (at[f + 1] - at[f]) / dt;
                            float jump = (after - before).magnitude / t.World.VoxelSize;
                            if (jump > worst)
                            {
                                worst = jump;
                                string speeds = "";
                                for (int q = Mathf.Max(1, f - 4); q < Mathf.Min(at.Count, f + 5); q++) speeds += $"{(at[q] - at[q - 1]) / dt} ";
                                HandOverDetail = $"seed {s} {pair.Key.displayName} at frame {f}: {speeds}";
                            }
                        }
                        return p;
                    });
                }
            }
            finally { WreckSimulator.KickAsForce = was; }
            return worst;
        }

        /// <summary>
        /// A standing train of an engine and 4 cars, rear-ended with the physics open from the start: each car on its guide
        /// pitches as the shove reaches it (at least half a degree), and the moments they pitch most run back along the
        /// train from the end that was hit, give or take a frame.
        /// </summary>
        private static string TestJoltRunsBack(TestWorld t)
        {
            t.Network.CrashSeed = 1;
            t.Network.Accidents = true;
            t.Network.WreckPhysics = true;
            BuildLine(t);
            TrainController standing = PlaceTrain(t, OnLine(t, 21f, 1), start: false);
            AddCars(standing, 4);
            float rearFace = 21f + standing.Engine.Overhang - standing.Length;
            TrainController mover = PlaceTrain(t, OnLine(t, rearFace - 2.5f - standing.Engine.Overhang, 1));
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            int n = standing.Vehicles.Count;
            var peak = new float[n];
            var peakFrame = new int[n];
            int frame = 0;
            WreckSimulator.OpenAtCrashStart = true;
            string problem;
            try
            {
                problem = Simulate(t, new[] { standing, mover }, 20f, dt: 1f / 60f, each: () =>
                {
                    simulator.Step(1f / 60f);
                    frame++;
                    for (int i = 0; i < n; i++)
                    {
                        RollingStock v = standing.Vehicles[i];
                        if (v == null || v.OffTrack || !simulator.IsGuided(v)) continue;
                        float pitch = Mathf.Abs(Mathf.Asin(Mathf.Clamp(v.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg);
                        if (pitch > peak[i]) { peak[i] = pitch; peakFrame[i] = frame; }
                    }
                }, until: () => AllCrashed(standing, mover) && !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
            }
            finally { WreckSimulator.OpenAtCrashStart = false; }
            if (problem != null) return problem;
            // From the end that was hit (the back of the standing train) forwards.
            var order = Enumerable.Range(0, n).Reverse().Where(i => peak[i] >= 0.5f).ToList();
            string log = string.Join(", ", Enumerable.Range(0, n).Reverse().Select(i => $"{peak[i]:0.0} deg at frame {peakFrame[i]}"));
            Debug.Log($"[RailSelfTest] jolt, from the back of the standing train: {log}");
            if (order.Count < 3) return $"only {order.Count} vehicles pitched half a degree ({log})";
            for (int k = 1; k < order.Count; k++)
                if (peakFrame[order[k]] + 1 < peakFrame[order[k - 1]]) return $"the jolt doesn't run back along the train ({log})";
            return null;
        }

        /// <summary>
        /// Posed head-ons, seeds 1-5: on every frame, two neighbours still on the rails don't reach into each other by more
        /// than a texel at their faces (the ends fold as the run closes them up), and every shortening is drawn within 2
        /// frames of when the run has it.
        /// </summary>
        private static string TestEndsFold()
        {
            float worst = 0f, late = 0f;
            string what = "";
            for (int seed = 1; seed <= 5; seed++)
            {
                int s = seed;
                string problem = WithWorld(t =>
                {
                    t.Network.CrashSeed = s;
                    string p = UntilContact(t, out TrainController a, out TrainController b, false);
                    if (p != null) return p;
                    // The train ahead is b, facing the other way: one chain from a's back to b's back.
                    var chain = a.Vehicles.Reverse().Concat(b.Vehicles).ToList();
                    p = Simulate(t, new[] { a, b }, 20f, dt: 1f / 60f, each: () =>
                    {
                        for (int i = 0; i + 1 < chain.Count; i++)
                        {
                            RollingStock x = chain[i], y = chain[i + 1];
                            if (x == null || y == null || x.OffTrack || y.OffTrack) continue;
                            float into = Reach(x, y);
                            if (into > worst) { worst = into; what = $"seed {s}: {x.displayName} and {y.displayName}"; }
                        }
                    }, until: () => AllCrashed(a, b) && !t.Network.CrashPlaying);
                    foreach (RollingStock v in chain)
                        if (v != null && v.TryGetComponent(out VehicleDamage d)) late = Mathf.Max(late, d.LateFrames);
                    return p;
                });
                if (problem != null) return $"seed {seed}: {problem}";
            }
            Debug.Log($"[RailSelfTest] ends fold: neighbours on the rails reach at most {worst:0.0} texels into each other ({what}); shortening drawn at most {late:0.0} frames late");
            if (worst > 1f) return $"{what} reach {worst:0.0} texels into each other";
            return late <= 2f ? null : $"a shortening was drawn {late:0.0} frames late";
        }

        /// <summary>How far (texels) the facing ends of two neighbours on the rails reach past each other, along the line.</summary>
        private static float Reach(RollingStock x, RollingStock y)
        {
            Vector3 along = (y.transform.position - x.transform.position).normalized;
            float Face(RollingStock v, float sign)
            {
                Transform model = ModelOf(v);
                float best = float.NegativeInfinity;
                foreach (Vector3Int c in ModelCells(v))
                {
                    Vector3 w = model.TransformPoint((c + new Vector3(0.5f, 0.5f, 0.5f)) * VoxelMesher.Texel);
                    best = Mathf.Max(best, sign * Vector3.Dot(w - x.transform.position, along));
                }
                return sign * best;
            }
            float xFront = Face(x, 1f), yBack = Face(y, -1f);
            return (xFront - yBack) / VoxelMesher.Texel - 1f; // cell centres a texel apart just touch
        }
    }
}
