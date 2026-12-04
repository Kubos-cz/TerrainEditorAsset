using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerrainEditor
{
    /// <summary>
    /// How the wrecks end up: no vehicle left in the air with nothing under it, and none inside another. Measured on the
    /// voxel models, not the colliders, so that what is checked is what is drawn.
    /// </summary>
    public static partial class RailSelfTest
    {
        private static void RunWreckRestChecks()
        {
            Check("Wrecks: nothing is left in the air", TestNothingInTheAir);
            Check("Wrecks: no vehicle inside another", TestNoneInside);
            // docs/CrashV2.md V1: the game's scene has no terrain colliders, and the crash brings its own ground.
            Check("Wrecks: nothing is left in the air (no world colliders)", () => WithoutColliders(TestNothingInTheAir));
            Check("Wrecks: no vehicle inside another (no world colliders)", () => WithoutColliders(TestNoneInside));
            Check("Physics without world colliders", () => WithoutColliders(TestPhysicsWithoutColliders));
            Check("No ground in tunnels", () => WithoutColliders(() => WithPhysics(TestNoGroundInTunnels)));
            Check("A second crash meets the first", () => WithoutColliders(TestSecondCrash));
            Check("Nothing is launched", TestNothingLaunched);
            // docs/CrashV2.md V3: the vehicles on the rails are real bodies on guides.
            Check("A wreck stops a car on the rails", () => WithoutColliders(() => TestWreckStops(false)));
            Check("Knocked off by contact", () => WithoutColliders(() => TestWreckStops(true)));
            Check("Unobstructed, the run's place", () => WithoutColliders(TestRunsPlace));
            // docs/CrashV2.md V2: never in mid-air.
            Check("No freeze in the air", () => WithoutColliders(TestNoFreezeInAir));
            Check("Shapes follow the crumple", () => WithoutColliders(() => WithPhysics(TestDropOnCrushed)));
            Check("Delete the support", () => WithoutColliders(() => WithPhysics(TestDeleteSupport)));
            Check("Posed: no hover", TestPosedNoHover);
            Check("Posed: not inside another", TestPosedNotInside);
        }

        /// <summary>
        /// Whether a vehicle rests: its lowest cell within <paramref name="texels"/> of the ground under it (as <paramref
        /// name="support"/> has it), or touching another vehicle's model. Null if it does, else what is wrong.
        /// </summary>
        private static string Rests(RollingStock v, IEnumerable<RollingStock> others, System.Func<Vector3, float> support, float texels,
                                    Dictionary<RollingStock, HashSet<Vector3Int>> sets)
        {
            float texel = VoxelMesher.Texel;
            float gap = float.MaxValue;
            Transform model = ModelOf(v);
            foreach (Vector3Int c in sets[v])
            {
                Vector3 w = model.TransformPoint((c + new Vector3(0.5f, 0f, 0.5f)) * texel);
                gap = Mathf.Min(gap, w.y - support(w));
            }
            if (gap <= texels * texel) return null;
            foreach (Vector3Int c in sets[v])
            {
                Vector3 w = model.TransformPoint((c + new Vector3(0.5f, 0.5f, 0.5f)) * texel);
                foreach (RollingStock o in others)
                    if (o != v && sets.ContainsKey(o) && Near(o, sets[o], w, Touch)) return null;
            }
            return $"{(v.Train != null ? v.Train.TrainName + " " : "")}{v.displayName} is {gap / texel:0.0} texels above what is under it, touching nothing";
        }

        private static string TestNoFreezeInAir()
        {
            float was = WreckSimulator.MaxSeconds;
            WreckSimulator.MaxSeconds = 1f; // the time is up while cars still fall
            int settled = 0, lowered = 0, extra = 0, count = 0;
            try
            {
                for (int seed = 1; seed <= 4; seed++)
                {
                    int s = seed;
                    string problem = WithPhysics(t =>
                    {
                        WreckSimulator simulator = WreckSimulator.For(t.Network);
                        string p = PlayedOut(t, s, out TrainController a, out TrainController b);
                        if (p != null) return p;
                        settled += simulator.Settled;
                        lowered += simulator.Lowered;
                        extra += simulator.ExtraSeconds;
                        var all = a.Vehicles.Concat(b.Vehicles).Where(v => v != null).ToList();
                        var sets = CellSets(all);
                        foreach (RollingStock v in all)
                        {
                            if (!v.OffTrack) continue;
                            count++;
                            string r = Rests(v, all, w => WreckPose.TryGround(t.World, w, out float g) ? g : 0f, 2f, sets);
                            if (r != null) return r;
                        }
                        return null;
                    });
                    if (problem != null) return $"seed {seed}: {problem}";
                }
            }
            finally { WreckSimulator.MaxSeconds = was; }
            Debug.Log($"[RailSelfTest] time up after 1 s: {count} thrown vehicles all rest; settled {settled} crashes, " +
                      $"{extra} given a second more, {lowered} lowered at the freeze");
            return settled > 0 ? null : "no crash was still moving when its time was up";
        }

        /// <summary>A loose flatbed (no train) dropped across the crushed front of a wreck's engine.</summary>
        private static string TestDropOnCrushed(TestWorld t)
        {
            string problem = PlayedOut(t, 1, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            RollingStock engine = a.Engine;
            if (!engine.TryGetComponent(out VehicleDamage damage) || damage.CellCount == 0) return "the engine isn't crumpled";
            // Its end towards the other engine is the crushed one.
            Vector3 forward = engine.transform.forward;
            float towards = Vector3.Dot(b.Engine.transform.position - engine.transform.position, forward) >= 0f ? 1f : -1f;
            Bounds bounds = engine.LocalBounds;
            Vector3 end = engine.transform.TransformPoint(new Vector3(0f, bounds.max.y, towards * (bounds.extents.z - 0.25f)));
            RollingStock flat = Object.Instantiate(Flatbed, t.Root.transform);
            flat.name = "Dropped flatbed";
            flat.transform.SetPositionAndRotation(end + Vector3.up * 0.6f, Quaternion.Euler(0f, 90f, 0f) * engine.transform.rotation);
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            simulator.Settle(new[] { flat });
            for (int i = 0; i < 900 && simulator.ActiveCrashes > 0; i++) simulator.Step(1f / 60f);
            if (simulator.ActiveCrashes > 0) return "the drop didn't settle in 15 s";
            var all = a.Vehicles.Concat(b.Vehicles).Where(v => v != null).Append(flat).ToList();
            string r = Rests(flat, all, w => WreckPose.TryGround(t.World, w, out float g) ? g : 0f, 1f, CellSets(all));
            Debug.Log($"[RailSelfTest] flatbed dropped on the crushed engine: rests on {string.Join(", ", simulator.RestsOn(flat).Select(v => v.displayName))}");
            return r;
        }

        /// <summary>A car of a third train lies on a car of train A; deleting A lets it fall to the ground.</summary>
        private static string TestDeleteSupport(TestWorld t)
        {
            string problem = PlayedOut(t, 1, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            for (int i = 0; i < 5; i++) t.Place("Track_Long", 27, 4 + i * 4, 0);
            TrainController c = PlaceTrain(t, At(t, 27, 8, 2f, 1), start: false);
            AddCars(c, 1);
            RollingStock car = c.Vehicles[1], under = a.Vehicles[2];
            Bounds ub = under.LocalBounds;
            car.OffTrack = true;
            car.transform.SetPositionAndRotation(under.transform.TransformPoint(new Vector3(0f, ub.max.y + 0.3f, 0f)), under.transform.rotation);
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            simulator.Settle(new[] { car });
            for (int i = 0; i < 900 && simulator.ActiveCrashes > 0; i++) simulator.Step(1f / 60f);
            if (!simulator.RestsOn(car).Contains(under))
                return $"the car didn't come to rest on {under.displayName} (on: {string.Join(", ", simulator.RestsOn(car).Select(v => v.displayName))})";
            float before = car.transform.position.y;
            t.Lines.DeleteTrain(a);
            for (int i = 0; i < 900 && simulator.ActiveCrashes > 0; i++) simulator.Step(1f / 60f);
            var all = b.Vehicles.Where(v => v != null).Append(car).ToList();
            string r = Rests(car, all, w => WreckPose.TryGround(t.World, w, out float g) ? g : 0f, 2f, CellSets(all));
            Debug.Log($"[RailSelfTest] delete the support: the car fell from {before:0.00} to {car.transform.position.y:0.00}");
            return r;
        }

        /// <summary>A head-on with physics off, to the end, every posed vehicle at its target.</summary>
        private static string PosedOut(TestWorld t, int seed, out TrainController a, out TrainController b)
        {
            t.Network.CrashSeed = seed;
            string p = UntilContact(t, out a, out b, false);
            if (p != null) return p;
            TrainController first = a, second = b;
            p = Simulate(t, new[] { a, b }, 30f, dt: 1f / 60f, until: () => AllCrashed(first, second) && !t.Network.CrashPlaying);
            foreach (WreckPose pose in t.Root.GetComponentsInChildren<WreckPose>()) pose.Finish();
            return p;
        }

        private static string TestPosedNoHover()
        {
            int count = 0;
            foreach (string ground in new[] { "flat", "slope", "embankment" })
                for (int seed = 1; seed <= 8; seed++)
                {
                    int s = seed;
                    string problem = WithWorld(t =>
                    {
                        TrainController a, b;
                        string p;
                        float rail = 2f;
                        System.Func<Vector3, float> support = w => WreckPose.TryGround(t.World, w, out float g) ? g : 0f;
                        if (ground == "embankment")
                        {
                            t.Network.CrashSeed = s;
                            p = CrashOnRun(t, 1, 2, false, out a, out b);
                            if (p != null) return p;
                            TrainController x = a, y = b;
                            p = Simulate(t, new[] { a, b }, 30f, dt: 1f / 60f, until: () => !t.Network.CrashPlaying);
                            foreach (WreckPose pose in t.Root.GetComponentsInChildren<WreckPose>()) pose.Finish();
                            // The deck: the track's level within its half width of the line (z 25.5), the terrain beyond.
                            support = w => Mathf.Abs(w.z - 25.5f) <= WreckPose.DeckHalfWidth ? rail : (WreckPose.TryGround(t.World, w, out float g) ? g : 0f);
                        }
                        else
                        {
                            if (ground == "slope")
                            {
                                // The ground climbs away from the line on one side and falls on the other, a step every 2 tiles.
                                for (int x = 0; x < 32; x++)
                                    for (int z = 0; z < 32; z++)
                                        t.Block.SetHeight(x, z, Mathf.Clamp(2 + (x - 24) / 2, 0, 7));
                                t.Block.Rebuild();
                            }
                            p = PosedOut(t, s, out a, out b);
                        }
                        if (p != null) return p;
                        var all = a.Vehicles.Concat(b.Vehicles).Where(v => v != null).ToList();
                        var sets = CellSets(all);
                        foreach (RollingStock v in all)
                        {
                            if (!v.OffTrack) continue;
                            count++;
                            string r = Rests(v, all, support, 1f, sets);
                            if (r != null) return r;
                        }
                        return null;
                    });
                    if (problem != null) return $"{ground}, seed {seed}: {problem}";
                }
            Debug.Log($"[RailSelfTest] posed: {count} vehicles over 24 crashes all rest; {WreckPose.Retries} placement retries, {WreckPose.PlacedOnTop} put on top of another, {WreckPose.Reseated} placed again when what they climbed left the rails, {WreckPose.Regrounded} lifted out of the ground after a redraw");
            return count > 0 ? null : "nothing derailed";
        }

        private static string TestPosedNotInside()
        {
            float worst = 0f;
            string what = "";
            for (int seed = 1; seed <= 8; seed++)
            {
                int s = seed;
                string problem = WithWorld(t =>
                {
                    string p = PosedOut(t, s, out TrainController a, out TrainController b);
                    if (p != null) return p;
                    var all = a.Vehicles.Concat(b.Vehicles).Where(v => v != null).ToList();
                    var sets = CellSets(all);
                    foreach (RollingStock v in all)
                    {
                        if (!v.OffTrack) continue;
                        Transform model = ModelOf(v);
                        foreach (RollingStock o in all)
                        {
                            if (o == v) continue;
                            int inside = sets[v].Count(c => Near(o, sets[o], model.TransformPoint((c + new Vector3(0.5f, 0.5f, 0.5f)) * VoxelMesher.Texel), 0));
                            float share = inside / (float)Mathf.Max(1, sets[v].Count);
                            if (share > worst) { worst = share; what = $"seed {s}: {v.Train.TrainName} {v.displayName} in {o.Train.TrainName} {o.displayName}"; }
                        }
                    }
                    return null;
                });
                if (problem != null) return $"seed {seed}: {problem}";
            }
            Debug.Log($"[RailSelfTest] posed: at most {worst * 100:0.0} % of a vehicle inside another ({what})");
            return worst <= 0.08f ? null : $"{worst * 100:0} % of a vehicle inside another ({what})";
        }

        /// <summary>
        /// A vehicle no train has (so the run doesn't know of it), laid across the line at <paramref name="z"/> as a wreck's
        /// static shape, turned <paramref name="yaw"/> from square.
        /// </summary>
        private static RollingStock LayAcross(TestWorld t, float z, float yaw)
        {
            RollingStock wreck = Object.Instantiate(Flatbed, t.Root.transform);
            wreck.name = "Wreck across the line";
            Vector3 at = new Vector3(24.5f, 2f, z);
            wreck.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, 90f + yaw, 0f));
            WreckSimulator.AddShape(wreck);
            return wreck;
        }

        /// <summary>
        /// A rear-end with the physics open from its start: the standing train is shoved along the line by the run. Returns
        /// its front engine's final distance along the line (z), and how much of it is inside <paramref name="wreck"/>.
        /// </summary>
        private static string ShovedInto(TestWorld t, int seed, float wreckAhead, float yaw, out float startZ, out float endZ,
                                         out float inside, out int contactDerails, out bool knocked)
        {
            startZ = endZ = inside = 0f;
            contactDerails = 0;
            knocked = false;
            t.Network.CrashSeed = seed;
            t.Network.Accidents = true;
            t.Network.WreckPhysics = true;
            BuildLine(t);
            TrainController standing = PlaceTrain(t, OnLine(t, 19f, 1), start: false);
            AddCars(standing, 2);
            float rearFace = 19f + standing.Engine.Overhang - standing.Length;
            TrainController mover = PlaceTrain(t, OnLine(t, 6f, 1)); // a run of 8 tiles: it hits at full speed
            startZ = standing.Engine.transform.position.z;
            float front = startZ + standing.Engine.length * 0.5f;
            // Its near side wreckAhead ahead of the engine's front face (half its width, more when slanted).
            float half = Flatbed.LocalBounds.extents.x / Mathf.Cos(yaw * Mathf.Deg2Rad);
            RollingStock wreck = wreckAhead > 0f ? LayAcross(t, front + wreckAhead + half, yaw) : null;
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            WreckSimulator.OpenAtCrashStart = true;
            string problem;
            try
            {
                problem = Simulate(t, new[] { standing, mover }, 30f, dt: 1f / 60f, each: () => simulator.Step(1f / 60f),
                                   until: () => AllCrashed(standing, mover) && !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
            }
            finally { WreckSimulator.OpenAtCrashStart = false; }
            if (problem != null) return problem;
            if (!AllCrashed(standing, mover)) return "no crash";
            RollingStock engine = standing.Engine;
            endZ = engine.transform.position.z;
            contactDerails = simulator.ContactDerails;
            knocked = engine.OffTrack;
            if (wreck != null)
            {
                var sets = CellSets(new[] { engine, wreck });
                Transform model = ModelOf(engine);
                int n = sets[engine].Count(c => Near(wreck, sets[wreck], model.TransformPoint((c + new Vector3(0.5f, 0.5f, 0.5f)) * VoxelMesher.Texel), 0));
                inside = n / (float)Mathf.Max(1, sets[engine].Count);
            }
            return null;
        }

        /// <summary>
        /// A wreck the run doesn't know of lies across the line ahead of a train the run shoves along it: the train's front
        /// engine stops at least half a tile short of where the run had it, or knocks it off the rails, and never ends more
        /// than 8 % inside the wreck. <paramref name="angled"/>: the wreck lies at a slant, and over seeds 1-5 the engine
        /// is knocked off the rails by the contact at least once.
        /// </summary>
        private static string TestWreckStops(bool angled)
        {
            const float gap = 0.05f;
            int knockedOff = 0, measured = 0;
            string log = "";
            for (int seed = 1; seed <= 5; seed++)
            {
                float start = 0f, free = 0f, blocked = 0f, inside = 0f;
                int derails = 0;
                bool knocked = false;
                int s = seed;
                string problem = WithPhysics(t => ShovedInto(t, s, 0f, 0f, out start, out free, out _, out _, out _));
                if (problem != null) return $"seed {seed}, free: {problem}";
                problem = WithPhysics(t => ShovedInto(t, s, gap, angled ? 35f : 0f, out _, out blocked, out inside, out derails, out knocked));
                if (problem != null) return $"seed {seed}: {problem}";
                if (knocked || derails > 0) knockedOff++;
                log += $"seed {seed}: the run shoves the engine {free - start:0.00}, with the wreck {gap} ahead {blocked - start:0.00}, " +
                       $"{inside * 100:0.0} % inside, {derails} knocked off by contact; ";
                if (inside > 0.08f) return $"seed {seed}: {inside * 100:0} % of the engine inside the wreck ({log})";
                if (free - start < gap + 0.1f) continue; // the run doesn't reach the wreck: nothing to stop
                measured++;
                // Stopped at the wreck (within 2 texels of touching it), or knocked off the rails by it.
                if (!knocked && blocked - start > gap + 2f * VoxelMesher.Texel)
                    return $"seed {seed}: the engine was shoved {blocked - start:0.00} with the wreck {gap} ahead ({log})";
            }
            Debug.Log($"[RailSelfTest] wreck across the line{(angled ? " (slanted)" : "")}: {log}");
            if (measured == 0) return "the run never shoved the engine as far as the wreck";
            return !angled || knockedOff > 0 ? null : "the guide never broke";
        }

        /// <summary>Head-ons, seeds 1-5: every guided vehicle that nothing got in the way of ends within a texel of the run's place.</summary>
        private static string TestRunsPlace()
        {
            float worst = 0f;
            int obstructed = 0, measured = 0;
            for (int seed = 1; seed <= 5; seed++)
            {
                int s = seed;
                string problem = WithPhysics(t =>
                {
                    WreckSimulator simulator = WreckSimulator.For(t.Network);
                    string p = PlayedOut(t, s, out _, out _);
                    worst = Mathf.Max(worst, simulator.MaxFreeOffset / t.World.VoxelSize);
                    measured += simulator.FreeParked;
                    obstructed += simulator.ObstructedSteps;
                    return p;
                });
                if (problem != null) return $"seed {seed}: {problem}";
            }
            Debug.Log($"[RailSelfTest] {measured} guided vehicles nothing got in the way of end at most {worst * 16f:0.00} texels from the run's place " +
                      $"({obstructed} obstructed steps)");
            if (measured == 0) return "no guided vehicle went unobstructed";
            return worst <= VoxelMesher.Texel ? null : $"a guided vehicle ended {worst * 16f:0.0} texels from the run's place";
        }

        /// <summary>The lowest point of a vehicle's model in the world (its lowest cell's bottom).</summary>
        private static float LowestOf(RollingStock v, out Vector3 at)
        {
            Transform model = ModelOf(v);
            float lowest = float.MaxValue;
            at = v.transform.position;
            foreach (Vector3Int c in ModelCells(v))
            {
                Vector3 w = model.TransformPoint((c + new Vector3(0.5f, 0f, 0.5f)) * VoxelMesher.Texel);
                if (w.y < lowest) { lowest = w.y; at = w; }
            }
            return lowest;
        }

        private static string TestPhysicsWithoutColliders()
        {
            int resting = 0;
            for (int seed = 1; seed <= 4; seed++)
            {
                string problem = WithPhysics(t =>
                {
                    if (t.World.GenerateColliders) return "the test world has colliders";
                    WreckSimulator simulator = WreckSimulator.For(t.Network);
                    string p = PlayedOut(t, seed, out TrainController a, out TrainController b);
                    if (p != null) return p;
                    if (simulator.BodiesCreated == 0) return $"seed {seed}: no rigid body was made";
                    if (simulator.GroundMilliseconds <= 0f) return $"seed {seed}: no crash ground was made";
                    List<RollingStock> all = a.Vehicles.Concat(b.Vehicles).Where(v => v != null).ToList();
                    Dictionary<RollingStock, HashSet<Vector3Int>> sets = CellSets(all);
                    float texel = VoxelMesher.Texel * t.World.VoxelSize;
                    foreach (RollingStock v in all)
                    {
                        if (!v.OffTrack) continue;
                        float low = LowestOf(v, out Vector3 at);
                        bool onGround = WreckPose.TryGround(t.World, at, out float ground) && low - ground <= 1f * texel;
                        bool touches = false;
                        Transform model = ModelOf(v);
                        if (!onGround)
                            foreach (Vector3Int c in sets[v])
                            {
                                Vector3 w = model.TransformPoint((c + new Vector3(0.5f, 0.5f, 0.5f)) * VoxelMesher.Texel);
                                if (all.Any(o => o != v && Near(o, sets[o], w, Touch))) { touches = true; break; }
                            }
                        if (!onGround && !touches)
                            return $"seed {seed}: {v.Train.TrainName} {v.displayName} is {(low - ground) / texel:0.0} texels above the ground";
                        resting++;
                    }
                    Debug.Log($"[RailSelfTest] crash ground built in {simulator.GroundMilliseconds:0.00} ms");
                    return null;
                });
                if (problem != null) return problem;
            }
            return resting > 0 ? null : "nothing was thrown";
        }

        private static string TestNoGroundInTunnels(TestWorld t)
        {
            string problem = CrashOnRun(t, 6, 2, true, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            problem = Settle(t, new[] { a, b }, 3f);
            if (problem != null) return problem;
            if (simulator.BodiesCreated != 0 || Count<Rigidbody>(t) != 0) return "a rigid body was made in the tunnel";
            // A crash opened by hand over the tunnel: its ground leaves out the tiles the tunnel runs through (z 25, x 2..29).
            WreckSimulator.Crash crash = simulator.Open(new[] { a, b });
            MeshCollider ground = simulator.GroundOf(crash);
            if (ground == null || ground.sharedMesh == null) return "no crash ground made";
            Mesh mesh = ground.sharedMesh;
            Vector3[] v = mesh.vertices;
            int[] tri = mesh.triangles;
            for (int i = 0; i < tri.Length; i += 3)
            {
                Vector3 c = ground.transform.TransformPoint((v[tri[i]] + v[tri[i + 1]] + v[tri[i + 2]]) / 3f);
                if (c.z > 25.05f && c.z < 25.95f && c.x > 2.05f && c.x < 29.95f) return $"a ground triangle over the tunnel at {c}";
            }
            return tri.Length > 0 ? null : "the crash ground is empty";
        }

        private static string TestSecondCrash()
        {
            int thrown = 0;
            for (int seed = 1; seed <= 6; seed++)
            {
                int s = seed;
                string problem = WithPhysics(t => SecondCrash(t, s, ref thrown));
                if (problem != null) return $"seed {seed}: {problem}";
            }
            return thrown > 0 ? null : "the second crash threw nothing";
        }

        /// <summary>
        /// A head-on, frozen; then a second head-on on the next track (x 25), at the same place: what the second throws
        /// lands on or against the first wreck, which is solid (static shapes), not inside it.
        /// </summary>
        private static string SecondCrash(TestWorld t, int seed, ref int thrown)
        {
            string problem = PlayedOut(t, 1, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            var first = a.Vehicles.Concat(b.Vehicles).Where(v => v != null).ToList();
            for (int i = 0; i < 5; i++) t.Place("Track_Long", 25, 4 + i * 4, 0);
            t.Network.CrashSeed = seed;
            TrainController c = PlaceTrain(t, At(t, 25, 8, 3f, 1)), d = PlaceTrain(t, At(t, 25, 16, 2f, -1));
            AddCars(c, 2);
            AddCars(d, 2);
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            problem = Simulate(t, new[] { a, b, c, d }, 30f, dt: 1f / 60f, each: () => simulator.Step(1f / 60f),
                               until: () => AllCrashed(c, d) && !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
            if (problem != null) return problem;
            if (!AllCrashed(c, d)) return $"the second pair is {c.State} and {d.State}";
            var second = c.Vehicles.Concat(d.Vehicles).Where(v => v != null).ToList();
            Dictionary<RollingStock, HashSet<Vector3Int>> sets = CellSets(first.Concat(second));
            float worst = 0f;
            string what = "";
            int near = 0;
            foreach (RollingStock v in second)
            {
                if (!v.OffTrack) continue;
                thrown++;
                Transform model = ModelOf(v);
                foreach (RollingStock o in first)
                {
                    int inside = 0, close = 0;
                    foreach (Vector3Int cell in sets[v])
                    {
                        Vector3 w = model.TransformPoint((cell + new Vector3(0.5f, 0.5f, 0.5f)) * VoxelMesher.Texel);
                        if (Near(o, sets[o], w, 0)) inside++;
                        else if (close == 0 && Near(o, sets[o], w, Touch)) close++;
                    }
                    if (inside + close > 0) near++;
                    float share = inside / (float)Mathf.Max(1, sets[v].Count);
                    if (share > worst) { worst = share; what = $"{v.Train.TrainName} {v.displayName} in {o.Train.TrainName} {o.displayName}"; }
                }
            }
            Debug.Log($"[RailSelfTest] second crash (seed {seed}): {second.Count(v => v.OffTrack)} thrown, {near} touching the first wreck, " +
                      $"at most {worst * 100:0.0} % of one inside it {what}");
            return worst <= 0.08f ? null : $"{worst * 100:0} % of {what}";
        }

        /// <summary>
        /// Head-ons and rear-ends over 6 seeds, colliders on and off: at every step no thrown body rises faster than
        /// <see cref="CrashConstants.WreckMaxRise"/> + 10 %, and none's lowest point is more than 0.6 tile above the ground or
        /// the vehicle under it.
        /// </summary>
        private static string TestNothingLaunched()
        {
            float topRise = 0f, topLift = 0f;
            int steps = 0, clamps = 0;
            foreach (bool colliders in new[] { true, false })
            foreach (bool rearEnd in new[] { false, true })
            for (int seed = 1; seed <= 6; seed++)
            {
                bool was = WorldColliders;
                WorldColliders = colliders;
                string problem;
                try
                {
                    problem = WithPhysics(t =>
                    {
                        t.Network.CrashSeed = seed;
                        t.Network.Accidents = true;
                        t.Network.WreckPhysics = true;
                        BuildLine(t);
                        TrainController a, b;
                        if (rearEnd)
                        {
                            a = PlaceTrain(t, OnLine(t, 20f, 1), start: false);
                            AddCars(a, 2);
                            float rearFace = 20f + a.Engine.Overhang - a.Length;
                            b = PlaceTrain(t, OnLine(t, rearFace - 4f - a.Engine.Overhang, 1));
                            AddCars(b, 1);
                        }
                        else
                        {
                            a = PlaceTrain(t, OnLine(t, 11f, 1));
                            b = PlaceTrain(t, OnLine(t, 18f, -1));
                            AddCars(a, 2);
                            AddCars(b, 2);
                        }
                        WreckSimulator simulator = WreckSimulator.For(t.Network);
                        TrainController first = a, second = b;
                        string kind = rearEnd ? "rear-end" : "head-on";
                        string bad = null;
                        string p = Simulate(t, new[] { a, b }, 30f, dt: 1f / 60f, each: () =>
                        {
                            simulator.Step(1f / 60f);
                            if (bad != null) return;
                            foreach (Rigidbody body in t.Root.GetComponentsInChildren<Rigidbody>())
                            {
                                if (body.isKinematic || !body.TryGetComponent(out RollingStock v)) continue;
                                float rise = body.linearVelocity.y;
                                topRise = Mathf.Max(topRise, rise);
                                if (rise > CrashConstants.WreckMaxRise * 1.1f)
                                    bad = $"{kind} seed {seed}, colliders {colliders}: {v.displayName} rises at {rise:0.00} tiles/s";
                                BoxCollider[] boxes = v.GetComponents<BoxCollider>();
                                if (boxes.Length == 0) continue;
                                Bounds bounds = boxes[0].bounds;
                                foreach (BoxCollider box in boxes) bounds.Encapsulate(box.bounds);
                                float under = WreckPose.TryGround(t.World, bounds.center, out float g) ? g : 0f;
                                // Or the top of a vehicle below it.
                                foreach (RollingStock o in first.Vehicles.Concat(second.Vehicles))
                                {
                                    if (o == null || o == v) continue;
                                    BoxCollider[] others = o.GetComponents<BoxCollider>();
                                    Bounds ob = others.Length > 0 ? others[0].bounds : new Bounds(o.transform.position + o.transform.rotation * o.LocalBounds.center, o.LocalBounds.size);
                                    foreach (BoxCollider box in others) ob.Encapsulate(box.bounds);
                                    if (ob.max.y <= bounds.min.y + 0.05f && bounds.min.x < ob.max.x && bounds.max.x > ob.min.x &&
                                        bounds.min.z < ob.max.z && bounds.max.z > ob.min.z)
                                        under = Mathf.Max(under, ob.max.y);
                                }
                                float lift = bounds.min.y - under;
                                topLift = Mathf.Max(topLift, lift);
                                if (lift > 0.6f)
                                    bad = $"{kind} seed {seed}, colliders {colliders}: {v.displayName} {lift:0.00} tiles up";
                            }
                        }, until: () => bad != null || AllCrashed(first, second) && !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
                        steps += simulator.GuardedSteps;
                        clamps += simulator.GuardClamps;
                        return bad ?? p;
                    });
                }
                finally { WorldColliders = was; }
                if (problem != null) return problem;
            }
            Debug.Log($"[RailSelfTest] nothing launched: top rise {topRise:0.00} tiles/s, top lift {topLift:0.00} tiles, " +
                      $"the guard clamped {clamps} of {steps} body steps ({(steps > 0 ? 100f * clamps / steps : 0f):0.0} %)");
            return steps == 0 || clamps < 0.01f * steps ? null : $"the fling guard clamped {100f * clamps / steps:0.0} % of the steps";
        }

        /// <summary>The cells of a vehicle's model as they are now (crumpled or not).</summary>
        private static IEnumerable<Vector3Int> ModelCells(RollingStock v)
        {
            if (v.TryGetComponent(out VehicleDamage damage) && damage.CellCount > 0) return damage.Cells.Keys;
            return v.voxelGrid != null && v.voxelGrid.cells != null ? v.voxelGrid.cells : Enumerable.Empty<Vector3Int>();
        }

        /// <summary>
        /// Texels between the models of two vehicles that rest on each other: the collision shapes stop 1.5 texels short
        /// of each coupler face (<see cref="WreckSimulator.AddShape"/>), so two ends that touch are 3 texels apart.
        /// </summary>
        private const int Touch = 3;

        private static Transform ModelOf(RollingStock v) => v.transform.Find("Body") ?? v.transform;

        /// <summary>Plays the head-on of seed <paramref name="seed"/> with physics to the end, wrecks frozen.</summary>
        private static string PlayedOut(TestWorld t, int seed, out TrainController a, out TrainController b)
        {
            t.Network.CrashSeed = seed;
            string p = UntilContact(t, out a, out b, true);
            if (p != null) return p;
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            TrainController first = a, second = b;
            return Simulate(t, new[] { a, b }, 30f, dt: 1f / 60f, each: () => simulator.Step(1f / 60f),
                            until: () => AllCrashed(first, second) && !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
        }

        /// <summary>Each vehicle's cells, as a set in its own model's texels.</summary>
        private static Dictionary<RollingStock, HashSet<Vector3Int>> CellSets(IEnumerable<RollingStock> vehicles) =>
            vehicles.ToDictionary(v => v, v => new HashSet<Vector3Int>(ModelCells(v)));

        /// <summary>Whether a world point is within <paramref name="reach"/> texels of a cell of <paramref name="other"/>.</summary>
        private static bool Near(RollingStock other, HashSet<Vector3Int> cells, Vector3 world, int reach)
        {
            Vector3 local = ModelOf(other).InverseTransformPoint(world) / VoxelMesher.Texel;
            var at = new Vector3Int(Mathf.FloorToInt(local.x), Mathf.FloorToInt(local.y), Mathf.FloorToInt(local.z));
            for (int x = -reach; x <= reach; x++)
            for (int y = -reach; y <= reach; y++)
            for (int z = -reach; z <= reach; z++)
                if (cells.Contains(at + new Vector3Int(x, y, z))) return true;
            return false;
        }

        private static string TestNothingInTheAir()
        {
            int checkedCount = 0;
            for (int seed = 1; seed <= 8; seed++)
            {
                string problem = WithPhysics(t =>
                {
                    string p = PlayedOut(t, seed, out TrainController a, out TrainController b);
                    if (p != null) return p;
                    List<RollingStock> all = a.Vehicles.Concat(b.Vehicles).Where(v => v != null).ToList();
                    Dictionary<RollingStock, HashSet<Vector3Int>> sets = CellSets(all);
                    float texel = VoxelMesher.Texel * t.World.VoxelSize;
                    foreach (RollingStock v in all)
                    {
                        if (!v.OffTrack) continue;
                        checkedCount++;
                        Transform model = ModelOf(v);
                        float lowest = float.MaxValue;
                        bool touches = false;
                        foreach (Vector3Int c in sets[v])
                        {
                            Vector3 w = model.TransformPoint((c + new Vector3(0.5f, 0.5f, 0.5f)) * VoxelMesher.Texel);
                            if (WreckPose.TryGround(t.World, w, out float ground)) lowest = Mathf.Min(lowest, w.y - ground);
                            if (!touches)
                                foreach (RollingStock o in all)
                                    if (o != v && Near(o, sets[o], w, Touch)) { touches = true; break; }
                        }
                        // Resting on the ground (its lowest cell centre within two texels of it), or on another vehicle.
                        if (lowest > 2f * texel && !touches)
                            return $"seed {seed}: {v.Train.TrainName} {v.displayName} is {lowest / texel:0.0} texels above the ground, touching nothing";
                    }
                    return null;
                });
                if (problem != null) return problem;
            }
            Debug.Log($"[RailSelfTest] wrecks at rest: {checkedCount} thrown vehicles over 8 crashes, none in the air");
            return checkedCount > 0 ? null : "nothing was thrown";
        }

        private static string TestNoneInside()
        {
            float worst = 0f;
            string worstWhat = "";
            for (int seed = 1; seed <= 8; seed++)
            {
                string problem = WithPhysics(t =>
                {
                    string p = PlayedOut(t, seed, out TrainController a, out TrainController b);
                    if (p != null) return p;
                    List<RollingStock> all = a.Vehicles.Concat(b.Vehicles).Where(v => v != null).ToList();
                    Dictionary<RollingStock, HashSet<Vector3Int>> sets = CellSets(all);
                    foreach (RollingStock v in all)
                    {
                        Transform model = ModelOf(v); // thrown or still on the rails (docs/CrashV2.md V3)
                        foreach (RollingStock o in all)
                        {
                            if (o == v) continue;
                            int inside = 0;
                            foreach (Vector3Int c in sets[v])
                                if (Near(o, sets[o], model.TransformPoint((c + new Vector3(0.5f, 0.5f, 0.5f)) * VoxelMesher.Texel), 0)) inside++;
                            float share = inside / (float)Mathf.Max(1, sets[v].Count);
                            if (share > worst) { worst = share; worstWhat = $"seed {seed}: {v.Train.TrainName} {v.displayName} in {o.Train.TrainName} {o.displayName}"; }
                        }
                    }
                    return null;
                });
                if (problem != null) return problem;
            }
            Debug.Log($"[RailSelfTest] wrecks: at most {worst * 100:0.0} % of a vehicle inside another ({worstWhat})");
            return worst <= 0.08f ? null : $"{worst * 100:0} % of a vehicle is inside another ({worstWhat})";
        }
    }
}
