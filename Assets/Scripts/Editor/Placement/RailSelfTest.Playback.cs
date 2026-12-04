using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>The crash playback checks of docs/CrashTimeline.md phase R2.</summary>
    public static partial class RailSelfTest
    {
        private static void RunPlaybackChecks()
        {
            Check("Playback: Crashing, then Crashed", () => WithPhysics(TestCrashingThenCrashed));
            Check("Playback: smooth, nothing jumps", () => WithWorld(TestPlaybackSmooth));
            Check("Playback: hand-over on time (physics)", () => WithPhysics(t => TestHandOverOnTime(t, false)));
            Check("Playback: hand-over on time (tunnel pose)", () => WithPhysics(t => TestHandOverOnTime(t, true)));
            Check("Playback: delete during the crash", () => WithPhysics(TestDeleteDuringCrash));
            Check("Physics: a car on the rails doesn't bulldoze a thrown one", TestNeighboursPush);
            Check("Physics: not all the same", TestNotAllTheSame);
            Check("Physics: some stay upright, some roll", TestSomeUpright);
            Check("Physics: nothing flies off", TestNothingFlies);
            Check("Debris: where it broke", () => WithPhysics(TestDebrisWhereBroke));
            Check("Debris: light damage, little debris", () => WithPhysics(TestLightDamageLittleDebris));
        }

        /// <summary>Two engines with two cars each, head-on on the line, run until the first contact; returns after it.</summary>
        private static string UntilContact(TestWorld t, out TrainController a, out TrainController b, bool physics)
        {
            t.Network.Accidents = true;
            t.Network.WreckPhysics = physics;
            BuildLine(t);
            a = PlaceTrain(t, OnLine(t, 11f, 1));
            b = PlaceTrain(t, OnLine(t, 18f, -1));
            AddCars(a, 2);
            AddCars(b, 2);
            TrainController first = a, second = b;
            string problem = Simulate(t, new[] { a, b }, 20f, dt: 1f / 60f, until: () => first.State == TrainState.Crashing);
            if (problem != null) return problem;
            return first.State == TrainState.Crashing && second.State == TrainState.Crashing ? null : "no contact within 20 s";
        }

        private static string TestCrashingThenCrashed(TestWorld t)
        {
            string problem = UntilContact(t, out TrainController a, out TrainController b, true);
            if (problem != null) return problem;
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            float crashing = 0f;
            problem = Simulate(t, new[] { a, b }, 20f, dt: 1f / 60f, each: () =>
            {
                simulator.Step(1f / 60f);
                if (a.State == TrainState.Crashing) crashing += 1f / 60f;
            }, invariant: () =>
                t.Network.OccupancyOf(a).Count == 0 || t.Network.OccupancyOf(b).Count == 0 ? "a crashing train's occupancy was dropped" : null,
                until: () => AllCrashed(a, b));
            if (problem != null) return problem;
            if (!AllCrashed(a, b)) return $"still {a.State} and {b.State} after 20 s";
            if (crashing < 0.5f) return $"it was Crashing for only {crashing:0.00} s";
            return t.Network.CrashPlaying ? "the playback goes on after the trains crashed" : null;
        }

        private static string TestPlaybackSmooth(TestWorld t)
        {
            string problem = UntilContact(t, out TrainController a, out TrainController b, false);
            if (problem != null) return problem;
            var last = new Dictionary<RollingStock, Vector3>();
            foreach (TrainController train in new[] { a, b })
                foreach (RollingStock v in train.Vehicles) last[v] = v.transform.position;
            float limit = a.MaxSpeed * 1f / 60f + 0.05f;
            problem = Simulate(t, new[] { a, b }, 20f, dt: 1f / 60f, each: () =>
            {
                foreach (TrainController train in new[] { a, b })
                    foreach (RollingStock v in train.Vehicles)
                        last[v] = v.transform.position;
            }, invariant: () =>
            {
                foreach (TrainController train in new[] { a, b })
                {
                    IReadOnlyList<RollingStock> vs = train.Vehicles;
                    for (int i = 0; i < vs.Count; i++)
                    {
                        if (vs[i].OffTrack) continue;
                        float moved = Vector3.Distance(last[vs[i]], vs[i].transform.position);
                        if (moved > limit + 0.01f) return $"{train.TrainName} vehicle {i} jumped {moved:0.000} tiles in a frame";
                        // Neighbours on the rails never end up on top of each other.
                        if (i + 1 < vs.Count && !vs[i + 1].OffTrack &&
                            Vector3.Distance(vs[i].transform.position, vs[i + 1].transform.position) < 1f)
                            return $"{train.TrainName} vehicles {i} and {i + 1} are {Vector3.Distance(vs[i].transform.position, vs[i + 1].transform.position):0.00} apart";
                    }
                }
                return null;
            }, until: () => AllCrashed(a, b));
            return problem;
        }

        /// <summary>A crash is played; each vehicle leaves the rails in the frame its event time is passed, not before.</summary>
        private static string TestHandOverOnTime(TestWorld t, bool tunnel)
        {
            TrainController a, b;
            string problem;
            if (!tunnel) problem = UntilContact(t, out a, out b, true);
            else
            {
                // A long tunnel through a hill along +X at level 2, the same two trains in it.
                t.Network.Accidents = true;
                t.Network.WreckPhysics = true;
                for (int x = 2; x < 30; x++)
                    for (int z = 23; z < 28; z++)
                        t.Block.SetHeight(x, z, 6);
                t.Block.Rebuild();
                for (int x = 2; x < 30; x++) t.PlaceAt("Track_Straight", x, 25, 1, 2);
                t.Root.AddComponent<TrackStructures>().Refresh();
                TrackPosition At(float x, float dir) =>
                    t.Network.TryGetNearest(new Vector3(x, 2f, 25.5f), 0.5f, out TrackPosition p, new Vector3(dir, 0f, 0f))
                        ? p : throw new Exception($"no track at x {x}");
                a = PlaceTrain(t, At(8f, 1f));
                b = PlaceTrain(t, At(23f, -1f));
                AddCars(a, 2);
                AddCars(b, 2);
                TrainController first = a, second = b;
                problem = Simulate(t, new[] { a, b }, 20f, dt: 1f / 60f, until: () => first.State == TrainState.Crashing);
                if (problem == null && second.State != TrainState.Crashing) problem = "no contact";
            }
            if (problem != null) return problem;

            WreckSimulator simulator = WreckSimulator.For(t.Network);
            RunResult run = t.Network.LastRun;
            if (run == null) return "no run was made";
            var events = run.Events.Where(e => e.Kind == RunEventKind.Derail).Select(e => e.Time).OrderBy(x => x).ToList();
            var flips = new List<float>();
            var wasOff = new HashSet<RollingStock>();
            float time = 0f;
            problem = Simulate(t, new[] { a, b }, 20f, dt: 1f / 60f, each: () =>
            {
                time += 1f / 60f;
                simulator.Step(1f / 60f);
                foreach (TrainController train in new[] { a, b })
                    foreach (RollingStock v in train.Vehicles)
                        if (v.OffTrack && wasOff.Add(v)) flips.Add(time);
            }, until: () => AllCrashed(a, b) && !t.Network.CrashPlaying);
            if (problem != null) return problem;
            if (events.Count == 0) return "the crash derailed nothing";
            if (flips.Count != events.Count) return $"{flips.Count} vehicles left the rails, the run has {events.Count} derailments";
            flips.Sort();
            // The playback starts with the contact (time 0 of the run) one frame before this loop's first tick.
            for (int i = 0; i < events.Count; i++)
                if (Mathf.Abs(flips[i] - events[i]) > 2.5f / 60f)
                    return $"derailment {i}: the run says {events[i]:0.000} s, the vehicle left the rails at {flips[i]:0.000} s";
            if (tunnel)
            {
                if (simulator.BodiesCreated != 0) return "a rigid body was made in the tunnel";
                foreach (TrainController train in new[] { a, b })
                    foreach (RollingStock v in train.Vehicles)
                        if (v.OffTrack && v.GetComponent<WreckPose>() == null) return "a derailed vehicle in the tunnel isn't posed";
            }
            return null;
        }

        private static string TestDeleteDuringCrash(TestWorld t)
        {
            string problem = UntilContact(t, out TrainController a, out TrainController b, true);
            if (problem != null) return problem;
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            problem = Simulate(t, new[] { a, b }, 0.5f, dt: 1f / 60f, each: () => simulator.Step(1f / 60f));
            if (problem != null) return problem;
            if (a.State != TrainState.Crashing) return $"{a.State} after 0.5 s: nothing to delete into";
            t.Lines.DeleteTrain(a);
            problem = Simulate(t, new[] { b }, 20f, dt: 1f / 60f, each: () => simulator.Step(1f / 60f),
                               until: () => b.State == TrainState.Crashed && !t.Network.CrashPlaying);
            if (problem != null) return problem;
            return b.State == TrainState.Crashed ? null : $"the other train is {b.State}";
        }

        /// <summary>A head-on of two trains (engine and 2 cars), played out with its physics until everything is still.</summary>
        private static string Played(TestWorld t, int seed, out TrainController a, out TrainController b)
        {
            t.Network.CrashSeed = seed;
            string problem = UntilContact(t, out a, out b, true);
            if (problem != null) return problem;
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            TrainController first = a, second = b;
            problem = Simulate(t, new[] { a, b }, 30f, dt: 1f / 60f, each: () => simulator.Step(1f / 60f),
                               until: () => AllCrashed(first, second) && !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
            if (problem != null) return problem;
            return AllCrashed(a, b) && simulator.ActiveCrashes == 0 ? null : "the crash didn't end within 30 s";
        }

        /// <summary>Where along the line (z) the first derailed vehicle ended that has a vehicle behind it still on the rails.</summary>
        /// <summary>Where each thrown vehicle with one still on the rails behind it ended along the line, by train and place.</summary>
        private static string Pushed(int seed, bool staticNeighbours, Dictionary<(int, int), float> along)
        {
            WreckSimulator.StaticNeighbours = staticNeighbours;
            string problem = WithPhysics(t =>
            {
                string p = Played(t, seed, out TrainController a, out TrainController b);
                if (p != null) return p;
                TrainController[] trains = { a, b };
                for (int k = 0; k < 2; k++)
                    for (int i = 0; i + 1 < trains[k].Vehicles.Count; i++)
                        if (trains[k].Vehicles[i].OffTrack && !trains[k].Vehicles[i + 1].OffTrack)
                            along[(k, i)] = trains[k].Vehicles[i].transform.position.z;
                return null;
            });
            WreckSimulator.StaticNeighbours = false;
            return problem;
        }

        private static string TestNeighboursPush()
        {
            // The same crash twice: the neighbours carried along, and held still. Until docs/CrashV2.md V3 a car thrown with
            // one behind it that stayed on the rails was shoved on by it (kinematic, it pushed with no limit) and had to end
            // 0.3 tile further; on a guide, the car behind pushes it only as hard as the run's plough push (GuidePush), so it
            // ends where it would have anyway, give or take. The same vehicle is compared (the two crashes can throw
            // different ones: the contact derailments of V3 depend on what is moving).
            int compared = 0;
            float most = 0f;
            for (int seed = 1; seed <= 6; seed++)
            {
                var moving = new Dictionary<(int, int), float>();
                var held = new Dictionary<(int, int), float>();
                string problem = Pushed(seed, false, moving);
                if (problem != null) return problem;
                problem = Pushed(seed, true, held);
                if (problem != null) return problem;
                foreach (var pair in moving)
                {
                    if (!held.TryGetValue(pair.Key, out float still)) continue;
                    compared++;
                    float d = Mathf.Abs(pair.Value - still);
                    most = Mathf.Max(most, d);
                    if (d >= 0.3f) return $"seed {seed}: the thrown car ended {d:0.00} tile further when its neighbour was carried along";
                }
            }
            Debug.Log($"[RailSelfTest] neighbours on guides: a thrown car ends at most {most:0.00} tile further for being pushed ({compared} vehicles)");
            return compared > 0 ? null : "nothing thrown with a vehicle on the rails behind it";
        }

        /// <summary>The thrown vehicles of a played crash: their yaw to the track (degrees), their distance from it and their tilt.</summary>
        private static string Thrown(int seed, List<float> yaws, List<float> distances, List<float> tilts)
        {
            return WithPhysics(t =>
            {
                string problem = Played(t, seed, out TrainController a, out TrainController b);
                if (problem != null) return problem;
                foreach (TrainController train in new[] { a, b })
                    foreach (RollingStock v in train.Vehicles)
                    {
                        if (!v.OffTrack) continue;
                        Vector3 f = v.transform.forward;
                        yaws.Add(Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 0f)) % 180f);
                        distances.Add(Mathf.Abs(v.transform.position.x - 24.5f));
                        tilts.Add(Vector3.Angle(v.transform.up, Vector3.up));
                    }
                return null;
            });
        }

        private static string TestNotAllTheSame()
        {
            var yaws = new List<float>(); var distances = new List<float>(); var tilts = new List<float>();
            string problem = Thrown(5, yaws, distances, tilts);
            if (problem != null) return problem;
            if (yaws.Count < 3) return $"only {yaws.Count} thrown vehicles";
            float mean = yaws.Average(), sd = Mathf.Sqrt(yaws.Sum(y => (y - mean) * (y - mean)) / yaws.Count);
            float spread = distances.Max() - distances.Min();
            Debug.Log($"[RailSelfTest] thrown {yaws.Count}: yaw sd {sd:0} deg, distance spread {spread:0.00} tile, tilts {string.Join(" ", tilts.Select(x => x.ToString("0")))}");
            if (sd <= 15f) return $"yaw to the track varies by only {sd:0} degrees";
            return spread > 0.3f ? null : $"they lie {spread:0.00} tile apart from nearest to furthest";
        }

        private static string TestSomeUpright()
        {
            var yaws = new List<float>(); var distances = new List<float>(); var tilts = new List<float>();
            for (int seed = 1; seed <= 10; seed++)
            {
                string problem = Thrown(seed, yaws, distances, tilts);
                if (problem != null) return problem;
            }
            int upright = tilts.Count(x => x < 30f), rolled = tilts.Count(x => x > 60f);
            Debug.Log($"[RailSelfTest] 10 crashes, {tilts.Count} thrown: {upright} upright, {rolled} on their side");
            return upright > 0 && rolled > 0 ? null : $"{upright} upright, {rolled} rolled of {tilts.Count} thrown";
        }

        private static void StepDebris(params TrainController[] trains)
        {
            foreach (TrainController train in trains)
                foreach (GameObject holder in train.CrashObjects)
                    if (holder != null && holder.TryGetComponent(out CrashDebris d)) d.Step(1f / 60f);
        }

        private static string TestDebrisWhereBroke(TestWorld t)
        {
            string problem = UntilContact(t, out TrainController a, out TrainController b, true);
            if (problem != null) return problem;
            WreckSimulator simulator = WreckSimulator.For(t.Network);
            // One second into the crash.
            problem = Simulate(t, new[] { a, b }, 1f, dt: 1f / 60f, each: () => { simulator.Step(1f / 60f); StepDebris(a, b); });
            if (problem != null) return problem;
            int cubes = 0, near = 0;
            foreach (TrainController train in new[] { a, b })
                foreach (RollingStock v in train.Vehicles)
                {
                    CrashDebris debris = train.DebrisOf(v);
                    if (debris == null) continue;
                    // Its two ends, as they are now.
                    Vector3 ends0 = v.transform.TransformPoint(0f, 0.4f, v.length * 0.5f), ends1 = v.transform.TransformPoint(0f, 0.4f, -v.length * 0.5f);
                    int mine = 0, close = 0;
                    foreach (Vector3 at in debris.Positions)
                    {
                        mine++;
                        if (Vector3.Distance(at, ends0) <= 1.5f || Vector3.Distance(at, ends1) <= 1.5f) close++;
                    }
                    cubes += mine;
                    near += close;
                    if (mine >= 10 && close < 0.7f * mine) return $"{train.TrainName} {v.displayName}: {close} of its {mine} cubes are by its ends";
                }
            if (cubes == 0) return "no debris one second into the crash";
            return near >= 0.7f * cubes ? null : $"{near} of {cubes} cubes are within 1.5 tiles of an end";
        }

        private static string TestLightDamageLittleDebris(TestWorld t)
        {
            string problem = Played(t, 5, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            int light = 0;
            foreach (TrainController train in new[] { a, b })
                foreach (RollingStock v in train.Vehicles)
                {
                    if (v.Condition <= 80f) continue;
                    light++;
                    CrashDebris debris = train.DebrisOf(v);
                    if (debris != null && debris.Count > 40) return $"{train.TrainName} {v.displayName} is at {v.Condition:0} and shed {debris.Count} cubes";
                }
            Debug.Log($"[RailSelfTest] {light} vehicles above 80 after the crash");
            return null;
        }

        /// <summary>
        /// Colliding bodies that start overlapping can be thrown apart at silly speeds. Over many crashes, no thrown vehicle may
        /// ever move faster than a train can run (plus a margin), and none may end far from the line.
        /// </summary>
        private static string TestNothingFlies()
        {
            float fastest = 0f, furthest = 0f, fastestAngular = 0f;
            int worstSeed = 0;
            for (int seed = 1; seed <= 12; seed++)
            {
                float top = 0f, far = 0f, spin = 0f;
                string problem = WithPhysics(t =>
                {
                    t.Network.CrashSeed = seed;
                    string p = UntilContact(t, out TrainController a, out TrainController b, true);
                    if (p != null) return p;
                    WreckSimulator simulator = WreckSimulator.For(t.Network);
                    return Simulate(t, new[] { a, b }, 30f, dt: 1f / 60f, each: () =>
                    {
                        simulator.Step(1f / 60f);
                        foreach (TrainController train in new[] { a, b })
                            foreach (RollingStock v in train.Vehicles)
                                if (v.OffTrack && v.TryGetComponent(out Rigidbody body) && !body.isKinematic)
                                {
                                    top = Mathf.Max(top, body.linearVelocity.magnitude);
                                    spin = Mathf.Max(spin, body.angularVelocity.magnitude);
                                }
                    }, until: () => AllCrashed(a, b) && !t.Network.CrashPlaying && simulator.ActiveCrashes == 0);
                });
                if (problem != null) return problem;
                // Where they ended: from the line (x 24.5).
                problem = WithPhysics(t =>
                {
                    string p = Played(t, seed, out TrainController a, out TrainController b);
                    if (p != null) return p;
                    foreach (TrainController train in new[] { a, b })
                        foreach (RollingStock v in train.Vehicles)
                            if (v.OffTrack) far = Mathf.Max(far, Mathf.Abs(v.transform.position.x - 24.5f));
                    return null;
                });
                if (problem != null) return problem;
                if (top > fastest) { fastest = top; worstSeed = seed; }
                furthest = Mathf.Max(furthest, far);
                fastestAngular = Mathf.Max(fastestAngular, spin);
            }
            Debug.Log($"[RailSelfTest] thrown vehicles over 12 crashes: top speed {fastest:0.0} tiles/s (seed {worstSeed}), top spin {fastestAngular:0.0} rad/s, " +
                      $"furthest {furthest:0.0} tiles from the line");
            if (fastest > CrashConstants.WreckMaxSpeed + 0.2f) return $"a thrown vehicle reached {fastest:0.0} tiles/s (seed {worstSeed})";
            if (fastestAngular > CrashConstants.WreckMaxSpin + 0.5f) return $"a thrown vehicle spun at {fastestAngular:0.0} rad/s";
            return furthest <= 8f ? null : $"a vehicle ended {furthest:0.0} tiles from the line";
        }
    }
}
