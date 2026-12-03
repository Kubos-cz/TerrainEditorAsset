using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerrainEditor
{
    /// <summary>
    /// The rail network checks of docs/RailNetwork.md (phases 1-6): multi-route paths and pieces, switches,
    /// routing, signals and reservations. Run from <see cref="Run"/> inside its temporary scene.
    /// </summary>
    public static partial class RailSelfTest
    {
        private static void RunNetworkChecks()
        {
            Check("Paths: CurveLeft mirrors CurveRight", TestCurveLeft);
            Check("Paths: S-curve ends, tangents and length", TestSCurve);
            Check("Paths: TransformedPath turns and shifts", TestTransformedPath);
            Check("Snap: candidates of a 3-ended test piece are counted once each", TestSnapThreeEnds);
            Check("Sample piece meshes and footprints unchanged", TestSampleMeshesUnchanged);
            Check("Switch pieces: joint keys and axes for every piece and rotation", TestSwitchJointKeys);
            Check("Passing loop: two switches and two longs, no open sides but the two toes", () => WithWorld(TestPassingLoop));
            Check("Crossover joins two parallel lines", () => WithWorld(TestCrossoverJoins));
            Check("Crossing: four joints, two segments, no shared joint", () => WithWorld(TestCrossing));
            Check("Switches refuse raised and tunnel tiles", () => WithWorld(TestSwitchesOnGround));
            Check("Points flag is kept and doesn't rebuild the network", () => WithWorld(TestPointsFlag));
            Check("Junction: Next follows the points", () => WithWorld(TestJunctionNext));
            Check("Points survive a rebuild", () => WithWorld(TestPointsSurviveRebuild));
            Check("Cars stay on the branch they came from", () => WithWorld(TestCarsStayOnBranch));
            Check("Push-pull through a switch", () => WithWorld(TestPushPullThroughSwitch));
            Check("Trailing move sets the points", () => WithWorld(TestTrailingSetsPoints));
            Check("Router: shortest of two loop tracks", () => WithWorld(TestRouterShortest));
            Check("Router: through a junction to the branch", () => WithWorld(TestRouterToBranch));
            Check("Router: reversing start when the stop is behind", () => WithWorld(TestRouterReversing));
            Check("Router: electric trains avoid unwired branches", () => WithWorld(TestRouterWires));
            Check("Router: no route across a gap", () => WithWorld(TestRouterGap));
            Check("Router: 2,000 segments in under 5 ms", () => WithWorld(TestRouterSpeed, 1, 64));
            Check("Stops and lines: a 3-stop line through switches is served in order", () => WithWorld(TestLineThroughSwitches));
            Check("Signals attach with the right direction", () => WithWorld(TestSignalDirection));
            Check("Signals refuse switches", () => WithWorld(TestSignalRefusesSwitches));
            Check("One-way signal: the router won't pass it backwards", () => WithWorld(TestOneWaySignal));
            Check("Signal arm: clear and stop poses", () => WithWorld(TestSignalArm));
            Check("Without signals trains still pass through each other", () => WithWorld(TestNoSignalsPassThrough));
            Check("Oval with 4 signals keeps two trains apart", () => WithWorld(TestOvalFourSignals));
            Check("Signalled single line with a passing loop: opposing trains cross", () => WithWorld(TestPassingLoopCrossing));
            Check("A train standing in a block holds its signal at Stop", () => WithWorld(TestStandingTrainHoldsSignal));
            Check("Two signals on an oval, two trains: the ring is released together", () => WithWorld(TestRingReleased));
            Check("Four signals, four trains (a full ring): they keep moving", () => WithWorld(TestFullRing));
            Check("Head-on deadlock at signals is flagged", () => WithWorld(TestDeadlockFlagged));
            Check("Crossover: parallel trains pass together", () => WithWorld(TestCrossoverParallel));
            Check("Crossing: one train at a time", () => WithWorld(TestCrossingOneAtATime));
            Check("Deleting a train frees its track", () => WithWorld(TestDeletingFreesTrack));
            Check("Derailed train keeps its track", () => WithWorld(TestDerailedKeepsTrack));
            Check("Flipping held points is refused", () => WithWorld(TestHeldPointsRefused));
            Check("Crossover: both hands, both directions", TestCrossoverDirections);
            Check("X crossing: all four ways across, diagonals exclusive", TestScissors);
            Check("Speed limit on the small curve", () => WithWorld(TestCurveSpeedLimit));
            Check("Router prefers the faster route at equal length", () => WithWorld(TestRouterTimeCost));
        }

        #region Phase 1: paths and multi-route groundwork

        private static string TestCurveLeft()
        {
            var right = new CurvePath(2.5f);
            var left = new CurveLeftPath(2.5f);
            if (Mathf.Abs(right.Length - left.Length) > 1e-5f) return $"lengths {right.Length} and {left.Length}";
            for (int i = 0; i <= 50; i++)
            {
                float s = left.Length * i / 50f;
                right.Sample(s, out Vector3 pr, out Vector3 fr);
                left.Sample(s, out Vector3 pl, out Vector3 fl);
                if (Mathf.Abs(pl.x + pr.x) > 1e-4f || Mathf.Abs(pl.z - pr.z) > 1e-4f) return $"at {s}: {pl} vs {pr}";
                if (Mathf.Abs(fl.x + fr.x) > 1e-4f || Mathf.Abs(fl.z - fr.z) > 1e-4f) return $"heading at {s}: {fl} vs {fr}";
            }
            left.Sample(left.Length, out Vector3 end, out Vector3 heading);
            if (Vector2.Distance(new Vector2(end.x, end.z), new Vector2(-2.5f, 2f)) > 1e-4f) return $"ends at {end}";
            return Vector3.Distance(heading, Vector3.left) < 1e-4f ? null : $"ends heading {heading}";
        }

        private static string TestSCurve()
        {
            foreach (float lateral in new[] { 1f, -1f })
            {
                var path = new SCurvePath(4f, lateral);
                if (Mathf.Abs(path.Length - 4.1647f) > 1e-3f) return $"lateral {lateral}: length {path.Length}";
                path.Sample(0f, out Vector3 start, out Vector3 f0);
                path.Sample(path.Length, out Vector3 end, out Vector3 f1);
                if (Vector3.Distance(start, new Vector3(0f, 0f, -0.5f)) > 1e-4f || Vector3.Distance(f0, Vector3.forward) > 1e-4f)
                    return $"lateral {lateral}: starts at {start} heading {f0}";
                if (Vector3.Distance(end, new Vector3(lateral, 0f, 3.5f)) > 1e-4f || Vector3.Distance(f1, Vector3.forward) > 1e-4f)
                    return $"lateral {lateral}: ends at {end} heading {f1}";
                path.Sample(path.Length * 0.5f, out Vector3 middle, out _);
                if (Vector3.Distance(middle, new Vector3(lateral * 0.5f, 0f, 1.5f)) > 1e-4f)
                    return $"lateral {lateral}: midpoint {middle}";
                Vector3 last = f0;
                Vector3 lastPos = start;
                for (float s = 1f / 64f; s <= path.Length; s += 1f / 64f)
                {
                    path.Sample(s, out Vector3 p, out Vector3 f);
                    if (Vector3.Angle(last, f) > 2f) return $"lateral {lateral}: heading jumps at {s}";
                    if (Vector3.Distance(p, lastPos) > 1f / 64f + 1e-4f) return $"lateral {lateral}: position jumps at {s}";
                    if (Mathf.Sign(f.x) != Mathf.Sign(lateral) && Mathf.Abs(f.x) > 1e-4f && s < path.Length * 0.5f)
                        return $"lateral {lateral}: turns the wrong way at {s}";
                    last = f;
                    lastPos = p;
                }
            }
            return null;
        }

        private static string TestTransformedPath()
        {
            // The crossing's second route: a 1-tile straight turned a quarter, from (-0.5, 0) to (0.5, 0).
            var path = new TransformedPath(new StraightPath(1f), 1, Vector2.zero);
            path.Sample(0f, out Vector3 a, out Vector3 fa);
            path.Sample(1f, out Vector3 b, out Vector3 fb);
            if (Vector3.Distance(a, new Vector3(-0.5f, 0f, 0f)) > 1e-5f || Vector3.Distance(b, new Vector3(0.5f, 0f, 0f)) > 1e-5f)
                return $"runs {a} to {b}";
            if (Vector3.Distance(fa, Vector3.right) > 1e-5f || Vector3.Distance(fb, Vector3.right) > 1e-5f)
                return $"heads {fa}";
            // The crossover's second straight: shifted one tile right.
            var shifted = new TransformedPath(new StraightPath(4f), 0, new Vector2(1f, 0f));
            shifted.Sample(4f, out Vector3 c, out _);
            if (Vector3.Distance(c, new Vector3(1f, 0f, 3.5f)) > 1e-5f) return $"shifted straight ends at {c}";
            // Through the piece data.
            var ends = new[]
            {
                new TrackEnd { point = new Vector2(0f, -0.5f), outward = Vector2Int.down },
                new TrackEnd { point = new Vector2(0f, 0.5f), outward = Vector2Int.up },
                new TrackEnd { point = new Vector2(-0.5f, 0f), outward = Vector2Int.left },
                new TrackEnd { point = new Vector2(0.5f, 0f), outward = Vector2Int.right },
            };
            TrackRoute route = TrackRoute.Plain(2, 3, TrackPathKind.Straight, 1f);
            route.turn = 1;
            ITrackPath made = TrackPiece.CreatePath(route, ends);
            made.Sample(0f, out Vector3 d, out _);
            if (!(made is TransformedPath) || Vector3.Distance(d, new Vector3(-0.5f, 0f, 0f)) > 1e-5f)
                return $"TrackPiece.CreatePath starts at {d}";
            return route.Points == -1 ? null : $"a plain route needs points {route.Points}";
        }

        /// <summary>The ends and routes of Track_Switch_R (docs/RailNetwork.md section 3.1).</summary>
        private static (TrackEnd[] ends, TrackRoute[] routes) SwitchRData()
        {
            var ends = new[]
            {
                new TrackEnd { point = new Vector2(0f, -0.5f), outward = Vector2Int.down },
                new TrackEnd { point = new Vector2(0f, 3.5f), outward = Vector2Int.up },
                new TrackEnd { point = new Vector2(1f, 3.5f), outward = Vector2Int.up },
            };
            TrackRoute straight = TrackRoute.Plain(0, 1, TrackPathKind.Straight, 4f);
            straight.Points = 0;
            TrackRoute diverging = TrackRoute.Plain(0, 2, TrackPathKind.SCurve, 4f);
            diverging.lateral = 1f;
            diverging.Points = 1;
            return (ends, new[] { straight, diverging });
        }

        private static string TestSnapThreeEnds()
        {
            var go = new GameObject("RailSelfTest switch");
            try
            {
                go.AddComponent<VoxelPlaceable>();
                var (ends, routes) = SwitchRData();
                var piece = go.AddComponent<TrackPiece>();
                piece.Set(ends, routes);
                if (!piece.HasPoints) return "HasPoints is false";
                // The diverging route must really end at end 2.
                piece.CreatePath(1).Sample(piece.CreatePath(1).Length, out Vector3 tip, out _);
                if (Vector2.Distance(new Vector2(tip.x, tip.z), ends[2].point) > 1e-4f) return $"route 1 ends at {tip}";

                var candidates = new List<TrackSnap.Candidate>();
                for (int heading = 0; heading < 4; heading++)
                {
                    Vector2Int dir = VoxelPlaceable.RotateCell(Vector2Int.up, heading);
                    var open = new OpenEnd
                    {
                        point = new Vector2(10.5f, 10.5f) + (Vector2)dir * 0.5f,
                        level = 2,
                        dir = dir,
                    };
                    TrackSnap.Candidates(go.GetComponent<VoxelPlaceable>(), open, candidates);
                    if (candidates.Count != 3) return $"heading {heading}: {candidates.Count} candidates, expected 3";
                    var used = new HashSet<int>();
                    foreach (TrackSnap.Candidate c in candidates)
                    {
                        if (!used.Add(c.endIndex)) return $"heading {heading}: end {c.endIndex} twice";
                        Vector3Int key = RailNetwork.JointKey(c.pivot, ends[c.endIndex], c.rotation, c.level);
                        var expected = new Vector3Int(Mathf.RoundToInt(open.point.x * 2f), Mathf.RoundToInt(open.point.y * 2f), 2);
                        if (key != expected) return $"heading {heading} end {c.endIndex}: joint {key}, expected {expected}";
                    }
                }
                return null;
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // Vertex counts and bounds (centre, size) of the sample piece meshes before the multi-route work
        // (2026-11-29), and the tile footprints.
        private static readonly (string mesh, int vertices, Vector3 centre, Vector3 size)[] SampleMeshes =
        {
            ("Track_Curve_Ballast", 392, new Vector3(1.0625f, 0.0313f, 0.9375f), new Vector3(2.8750f, 0.0625f, 2.8750f)),
            ("Track_Curve_Rails", 784, new Vector3(1.1563f, 0.1563f, 0.8438f), new Vector3(2.6875f, 0.0625f, 2.6875f)),
            ("Track_Curve_Sleepers", 384, new Vector3(1.0715f, 0.0938f, 0.9285f), new Vector3(2.7673f, 0.0625f, 2.7673f)),
            ("Track_CurveWide_Ballast", 536, new Vector3(1.5625f, 0.0313f, 1.4375f), new Vector3(3.8750f, 0.0625f, 3.8750f)),
            ("Track_CurveWide_Rails", 1072, new Vector3(1.6563f, 0.1563f, 1.3438f), new Vector3(3.6875f, 0.0625f, 3.6875f)),
            ("Track_CurveWide_Sleepers", 528, new Vector3(1.5682f, 0.0938f, 1.4318f), new Vector3(3.7610f, 0.0625f, 3.7610f)),
            ("Track_Long_Ballast", 20, new Vector3(0f, 0.0313f, 1.5f), new Vector3(0.75f, 0.0625f, 4f)),
            ("Track_Long_Rails", 40, new Vector3(0f, 0.1563f, 1.5f), new Vector3(0.375f, 0.0625f, 4f)),
            ("Track_Long_Sleepers", 384, new Vector3(0f, 0.0938f, 1.5f), new Vector3(0.625f, 0.0625f, 3.875f)),
            ("Track_Ramp_Ballast", 20, new Vector3(0f, 0.5313f, 1.5f), new Vector3(0.75f, 1.0625f, 4f)),
            ("Track_Ramp_Rails", 40, new Vector3(0f, 0.6563f, 1.5f), new Vector3(0.375f, 1.0625f, 4f)),
            ("Track_Ramp_Sleepers", 384, new Vector3(0f, 0.5938f, 1.5f), new Vector3(0.625f, 1.0285f, 3.8864f)),
            ("Track_Straight_Ballast", 20, new Vector3(0f, 0.0313f, 0f), new Vector3(0.75f, 0.0625f, 1f)),
            ("Track_Straight_Rails", 40, new Vector3(0f, 0.1563f, 0f), new Vector3(0.375f, 0.0625f, 1f)),
            ("Track_Straight_Sleepers", 96, new Vector3(0f, 0.0938f, 0f), new Vector3(0.625f, 0.0625f, 0.875f)),
        };

        private static readonly (string piece, int tiles, int fine)[] SampleFootprints =
        {
            ("Track_Straight", 0, 16), ("Track_Long", 3, 64), ("Track_Curve", 6, 56), ("Track_CurveWide", 8, 80),
            ("Track_Ramp", 3, 64),
        };

        private static string TestSampleMeshesUnchanged()
        {
            foreach (var (name, vertices, centre, size) in SampleMeshes)
            {
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>($"{VoxelSampleTracks.Folder}/Meshes/{name}.asset");
                if (mesh == null) return $"{name} not found";
                if (mesh.vertexCount != vertices) return $"{name}: {mesh.vertexCount} vertices, expected {vertices}";
                if (Vector3.Distance(mesh.bounds.center, centre) > 2e-4f || Vector3.Distance(mesh.bounds.size, size) > 2e-4f)
                    return $"{name}: bounds {mesh.bounds.center:F4} {mesh.bounds.size:F4}";
            }
            foreach (var (name, tiles, fine) in SampleFootprints)
            {
                var placeable = Load(name).GetComponent<VoxelPlaceable>();
                if (placeable.Footprint.Count != tiles || placeable.FineFootprint.Count != fine)
                    return $"{name}: {placeable.Footprint.Count} tiles and {placeable.FineFootprint.Count} fine cells";
                var piece = placeable.GetComponent<TrackPiece>();
                if (piece.HasPoints || piece.Routes.Count != 1 || piece.Routes[0].Points != -1)
                    return $"{name}: reads as a piece with points";
            }
            return null;
        }

        #endregion

        #region Phase 2: the switch pieces

        // The ends of docs/RailNetwork.md section 3.1 at rotation 0: (point, outward).
        private static readonly Dictionary<string, (Vector2, Vector2Int)[]> SwitchEnds =
            new Dictionary<string, (Vector2, Vector2Int)[]>
            {
                { "Track_Switch_R", new[] { (new Vector2(0f, -0.5f), Vector2Int.down), (new Vector2(0f, 3.5f), Vector2Int.up), (new Vector2(1f, 3.5f), Vector2Int.up) } },
                { "Track_Switch_L", new[] { (new Vector2(0f, -0.5f), Vector2Int.down), (new Vector2(0f, 3.5f), Vector2Int.up), (new Vector2(-1f, 3.5f), Vector2Int.up) } },
                { "Track_Junction_R", new[] { (new Vector2(0f, -0.5f), Vector2Int.down), (new Vector2(0f, 2.5f), Vector2Int.up), (new Vector2(2.5f, 2f), Vector2Int.right) } },
                { "Track_Junction_L", new[] { (new Vector2(0f, -0.5f), Vector2Int.down), (new Vector2(0f, 2.5f), Vector2Int.up), (new Vector2(-2.5f, 2f), Vector2Int.left) } },
                { "Track_Crossing", new[] { (new Vector2(0f, -0.5f), Vector2Int.down), (new Vector2(0f, 0.5f), Vector2Int.up), (new Vector2(-0.5f, 0f), Vector2Int.left), (new Vector2(0.5f, 0f), Vector2Int.right) } },
                { "Track_Crossover_R", new[] { (new Vector2(0f, -0.5f), Vector2Int.down), (new Vector2(0f, 3.5f), Vector2Int.up), (new Vector2(1f, -0.5f), Vector2Int.down), (new Vector2(1f, 3.5f), Vector2Int.up) } },
                { "Track_Scissors", new[] { (new Vector2(0f, -0.5f), Vector2Int.down), (new Vector2(0f, 3.5f), Vector2Int.up), (new Vector2(1f, -0.5f), Vector2Int.down), (new Vector2(1f, 3.5f), Vector2Int.up) } },
                { "Track_Crossover_L", new[] { (new Vector2(0f, -0.5f), Vector2Int.down), (new Vector2(0f, 3.5f), Vector2Int.up), (new Vector2(-1f, -0.5f), Vector2Int.down), (new Vector2(-1f, 3.5f), Vector2Int.up) } },
            };

        private static string TestSwitchJointKeys()
        {
            var column = new Vector2Int(10, 20);
            foreach (var kv in SwitchEnds)
            {
                TrackPiece piece = Load(kv.Key).GetComponent<TrackPiece>();
                if (piece == null || piece.Ends.Count != kv.Value.Length) return $"{kv.Key}: wrong ends";
                for (int i = 0; i < kv.Value.Length; i++)
                {
                    var (point, outward) = kv.Value[i];
                    if (piece.Ends[i].point != point || piece.Ends[i].outward != outward)
                        return $"{kv.Key} end {i}: {piece.Ends[i].point} {piece.Ends[i].outward}";
                    for (int r = 0; r < 4; r++)
                    {
                        // Turned by hand, a quarter at a time: (x, y) -> (y, -x).
                        Vector2 p = point;
                        Vector2Int o = outward;
                        for (int k = 0; k < r; k++)
                        {
                            p = new Vector2(p.y, -p.x);
                            o = new Vector2Int(o.y, -o.x);
                        }
                        Vector2 grid = (Vector2)column + new Vector2(0.5f, 0.5f) + p;
                        var key = new Vector3Int(Mathf.RoundToInt(2f * grid.x), Mathf.RoundToInt(2f * grid.y), 5);
                        Vector3Int got = RailNetwork.JointKey(column, piece.Ends[i], r, 5);
                        if (got != key) return $"{kv.Key} rot {r} end {i}: key {got}, expected {key}";
                        if (VoxelPlaceable.RotateCell(piece.Ends[i].outward, r) != o) return $"{kv.Key} rot {r} end {i}: outward";
                        Vector2Int axis = RailNetwork.JointAxis(got);
                        if (axis != o && axis != new Vector2Int(-o.x, -o.y)) return $"{kv.Key} rot {r} end {i}: axis {axis} not along {o}";
                    }
                }
                // Every route really runs between its ends.
                for (int route = 0; route < piece.Routes.Count; route++)
                {
                    ITrackPath path = piece.CreatePath(route);
                    path.Sample(0f, out Vector3 a, out _);
                    path.Sample(path.Length, out Vector3 b, out _);
                    if (Vector2.Distance(new Vector2(a.x, a.z), piece.Ends[piece.Routes[route].from].point) > 1e-3f ||
                        Vector2.Distance(new Vector2(b.x, b.z), piece.Ends[piece.Routes[route].to].point) > 1e-3f)
                        return $"{kv.Key} route {route} runs {a} to {b}";
                }
            }
            return null;
        }

        /// <summary>
        /// The passing loop of docs/RailNetwork.md section 3.1: a Switch_R with its toe at (x + 0.5, z), two longs
        /// side by side, and a Switch_L turned round with its toe at (x + 0.5, z + 12). Returns the two switches.
        /// </summary>
        private static (GameObject lower, GameObject upper) BuildPassingLoop(TestWorld t, int x = 24, int z = 8)
        {
            GameObject lower = t.Place("Track_Switch_R", x, z, 0);
            t.Place("Track_Long", x, z + 4, 0);
            t.Place("Track_Long", x + 1, z + 4, 0);
            GameObject upper = t.Place("Track_Switch_L", x, z + 11, 2);
            return (lower, upper);
        }

        private static string TestPassingLoop(TestWorld t)
        {
            BuildPassingLoop(t);
            int joints = t.Network.Joints.Count, open = t.OpenSides(), segments = t.Network.Segments.Count;
            if (joints != 6 || open != 2 || segments != 6) return $"{joints} joints, {open} open sides, {segments} segments";
            var toes = new HashSet<Vector3Int> { new Vector3Int(49, 16, 2), new Vector3Int(49, 40, 2) };
            foreach (OpenEnd e in t.Network.OpenEnds)
                if (!toes.Contains(e.joint.Key)) return $"open end at {e.joint.Key}";
            return null;
        }

        private static string TestCrossoverJoins(TestWorld t)
        {
            t.Place("Track_Long", 10, 4, 0);
            t.Place("Track_Long", 11, 4, 0);
            GameObject crossover = t.Place("Track_Crossover_R", 10, 8, 0);
            t.Place("Track_Long", 10, 12, 0);
            t.Place("Track_Long", 11, 12, 0);
            if (t.OpenSides() != 4) return $"{t.OpenSides()} open sides";
            Segment s = t.Network.GetSegment(crossover, 2);
            if (s == null || s.Joints[0].Key != new Vector3Int(21, 16, 2) || s.Joints[1].Key != new Vector3Int(23, 24, 2))
                return "the S route doesn't run from line to line";
            foreach (Joint j in s.Joints)
                if (j.IsOpen(1) || j.IsOpen(-1)) return $"joint {j.Key} is open";
            return null;
        }

        private static string TestCrossing(TestWorld t)
        {
            GameObject crossing = t.Place("Track_Crossing", 5, 5, 0);
            if (t.Network.Joints.Count != 4 || t.Network.Segments.Count != 2)
                return $"{t.Network.Joints.Count} joints, {t.Network.Segments.Count} segments";
            Segment a = t.Network.GetSegment(crossing, 0), b = t.Network.GetSegment(crossing, 1);
            foreach (Joint j in a.Joints)
                if (j == b.Joints[0] || j == b.Joints[1]) return "the routes share a joint";
            var piece = crossing.GetComponent<TrackPiece>();
            if (!piece.Conflicts(0, 1) || piece.HasPoints) return "the routes don't conflict, or it has points";
            return null;
        }

        private static string TestSwitchesOnGround(TestWorld t)
        {
            Landscape(t);
            foreach (string name in new[] { "Track_Switch_R", "Track_Junction_L", "Track_Crossing", "Track_Crossover_R" })
            {
                var prefab = Load(name).GetComponent<VoxelPlaceable>();
                if (t.Block.CanPlaceTrack(prefab, 14, 21, 0, 2, out string reason) || reason != "Switches go on the ground")
                    return $"{name} over the valley: '{reason}'";
                if (t.Block.CanPlaceTrack(prefab, 6, 21, 0, 2, out reason) || reason != "Switches go on the ground")
                    return $"{name} in the hill: '{reason}'";
                if (t.Block.CanPlaceTrack(prefab, 14, 6, 0, 3, out reason) || reason != "Switches go on the ground")
                    return $"{name} raised over flat ground: '{reason}'";
                if (!t.Block.CanPlaceTrack(prefab, 14, 6, 0, 2, out reason)) return $"{name} on flat ground: '{reason}'";
            }
            return null;
        }

        private static string TestPointsFlag(TestWorld t)
        {
            var (lower, _) = BuildPassingLoop(t);
            t.Network.EnsureBuilt();
            int version = t.Network.Version;
            var view = lower.GetComponent<TrackSwitchView>();
            if (view == null) return "no TrackSwitchView";
            view.Refresh();
            if (view.ShowsReverse) return "a new switch shows reverse";
            if (!t.Block.SetPointsReversed(lower, true)) return "SetPointsReversed refused";
            if (!t.Block.IsPointsReversed(lower)) return "the flag wasn't kept";
            t.Network.EnsureBuilt();
            if (t.Network.Version != version) return "the network was rebuilt";
            if (!view.ShowsReverse) return "the view didn't switch";
            Transform reverse = lower.transform.Find(TrackSwitchView.ReverseName);
            Transform normal = lower.transform.Find(TrackSwitchView.NormalName);
            if (reverse == null || normal == null || !reverse.gameObject.activeSelf || normal.gameObject.activeSelf)
                return "the points children don't match";
            t.Block.SetTrackFlags(lower, t.Block.GetTrackFlags(lower) | VoxelTerrain.ElectrifiedFlag);
            if (!t.Block.IsPointsReversed(lower)) return "electrifying reset the points";
            return null;
        }

        #endregion

        #region Phase 3: junctions, points and the occupied path

        /// <summary>
        /// The passing loop of <see cref="BuildPassingLoop"/> at (24, 8) with a long of single line below the lower
        /// toe (z 4 .. 7) and above the upper one (z 20 .. 23).
        /// </summary>
        private static (GameObject lower, GameObject upper, GameObject below, GameObject above) BuildLoopLine(TestWorld t)
        {
            GameObject below = t.Place("Track_Long", 24, 4, 0);
            var (lower, upper) = BuildPassingLoop(t);
            GameObject above = t.Place("Track_Long", 24, 20, 0);
            t.Network.EnsureBuilt();
            return (lower, upper, below, above);
        }

        private static string TestJunctionNext(TestWorld t)
        {
            var (lower, upper, below, above) = BuildLoopLine(t);
            if (t.Network.Junctions.Count != 2) return $"{t.Network.Junctions.Count} junctions";
            Segment fromBelow = t.Network.GetSegment(below, 0), fromAbove = t.Network.GetSegment(above, 0);
            foreach (bool reverse in new[] { false, true })
            {
                t.Network.SetPoints(lower, reverse);
                t.Network.SetPoints(upper, reverse);
                int route = reverse ? 1 : 0;
                if (!t.Network.TryGetNext(fromBelow, 1, out SegmentEnd a) || a.Segment != t.Network.GetSegment(lower, route))
                    return $"from below with the points {(reverse ? "reverse" : "normal")}: {a.Segment?.Instance?.name} #{a.Segment?.Route}";
                if (!t.Network.TryGetNext(fromAbove, 0, out SegmentEnd b) || b.Segment != t.Network.GetSegment(upper, route))
                    return $"from above with the points {(reverse ? "reverse" : "normal")}: {b.Segment?.Instance?.name} #{b.Segment?.Route}";
                if (!t.Network.TryGetJunction(fromBelow, 1, out Junction j) || j.Piece != lower || j.Ends.Count != 2)
                    return "TryGetJunction found no junction at the lower toe";
            }
            var all = new List<SegmentEnd>();
            t.Network.GetNextAll(fromBelow, 1, all);
            return all.Count == 2 ? null : $"GetNextAll gave {all.Count}";
        }

        private static string TestPointsSurviveRebuild(TestWorld t)
        {
            var (lower, _, below, _) = BuildLoopLine(t);
            t.Network.SetPoints(lower, true);
            int version = t.Network.Version;
            t.Place("Track_Straight", 5, 5, 0);
            t.Network.EnsureBuilt();
            if (t.Network.Version == version) return "the network wasn't rebuilt";
            if (!t.Network.IsPointsReversed(lower)) return "the points were reset";
            return t.Network.TryGetNext(t.Network.GetSegment(below, 0), 1, out SegmentEnd next) &&
                   next.Segment == t.Network.GetSegment(lower, 1)
                ? null
                : "the choice changed";
        }

        /// <summary>
        /// Every bogie on track along the train's own path, neighbouring bogies as far apart in the world as along
        /// the track (a jump to another track breaks this), and every model midway between its bogies.
        /// </summary>
        private static string CheckBogies(TrainController train)
        {
            IReadOnlyList<float> offsets = train.BogieOffsets;
            Vector3 last = default;
            for (int i = 0; i < offsets.Count; i++)
            {
                TrackPosition p = train.BehindFront(offsets[i], out float reach);
                if (!p.IsValid || reach < offsets[i] - 0.001f) return $"bogie {offsets[i]} back has no track";
                Vector3 at = p.Position;
                if (i > 0)
                {
                    float along = offsets[i] - offsets[i - 1], apart = Vector3.Distance(at, last);
                    if (apart > along + 0.001f || apart < along * 0.85f)
                        return $"bogies {offsets[i - 1]} and {offsets[i]} are {apart:0.000} apart, {along} along the track";
                }
                last = at;
            }
            for (int i = 0; i < train.Vehicles.Count; i++)
            {
                Vector3 a = train.BehindFront(offsets[2 * i], out _).Position, b = train.BehindFront(offsets[2 * i + 1], out _).Position;
                bool found = false;
                foreach (RollingStock v in train.Vehicles)
                    found |= Vector3.Distance(v.transform.position, (a + b) * 0.5f) < 0.001f;
                if (!found) return $"no model midway between the bogies {offsets[2 * i]} and {offsets[2 * i + 1]}";
            }
            return null;
        }

        /// <summary>A diesel with 3 flatbeds on the loop's diverging track (x 25), front at z 14 heading -Z.</summary>
        private static TrainController PlaceOnDiverging(TestWorld t)
        {
            Segment diverging = t.SegmentAt(25, 12);
            TrainController train = PlaceTrain(t, new TrackPosition { Segment = diverging, S = 2f, Dir = -1 });
            AddCars(train, 3);
            return train;
        }

        private static string TestCarsStayOnBranch(TestWorld t)
        {
            var (lower, _, _, _) = BuildLoopLine(t);
            t.Network.SetPoints(lower, false);
            TrainController train = PlaceOnDiverging(t);
            Segment sRoute = t.Network.GetSegment(lower, 1);
            bool frontPastToe = false, rearOnS = false, setBack = false;
            for (int i = 0; i < 1500; i++)
            {
                train.Tick(0.02f);
                string problem = CheckBogies(train);
                if (problem != null) return $"after {(i + 1) * 0.02f:0.00} s: {problem}";
                frontPastToe |= train.Front.Segment == t.SegmentAt(24, 4);
                if (frontPastToe && !setBack)
                {
                    t.Network.SetPoints(lower, false); // set back to normal under the train
                    setBack = true;
                }
                if (setBack && train.BehindFront(train.Span, out _).Segment == sRoute && !t.Network.IsPointsReversed(lower))
                    rearOnS = true;
                if (train.State == TrainState.WaitingAtEnd) break;
            }
            if (!frontPastToe) return "the front never got past the toe";
            return rearOnS ? null : "the rear never came out of the diverging track";
        }

        private static string TestPushPullThroughSwitch(TestWorld t)
        {
            var (lower, _, _, _) = BuildLoopLine(t);
            TrainController train = PlaceOnDiverging(t);
            Segment sRoute = t.Network.GetSegment(lower, 1);
            bool reversed = false, backOnS = false;
            Vector3 heading = train.Front.Forward;
            for (int i = 0; i < 3000; i++)
            {
                train.Tick(0.02f);
                string problem = CheckBogies(train);
                if (problem != null) return $"after {(i + 1) * 0.02f:0.00} s: {problem}";
                if (!reversed && Vector3.Dot(train.Front.Forward, heading) < 0f)
                {
                    reversed = true;
                    t.Network.SetPoints(lower, false); // normal again, under the standing train
                }
                // Backing out, the cars that were past the toe go back into the diverging track.
                if (reversed && train.BehindFront(train.Span, out _).Segment == sRoute) backOnS = true;
            }
            if (!reversed) return "never reversed";
            if (!backOnS) return "the last car didn't go back through the diverging route";
            return train.State != TrainState.Derailed ? null : "derailed";
        }

        private static string TestTrailingSetsPoints(TestWorld t)
        {
            var (lower, _, _, _) = BuildLoopLine(t);
            t.Network.SetPoints(lower, false);
            TrainController train = PlaceTrain(t, new TrackPosition { Segment = t.SegmentAt(25, 12), S = 1f, Dir = -1 });
            for (int i = 0; i < 200 && train.Front.Segment.Instance != lower; i++) train.Tick(0.02f);
            if (train.Front.Segment != t.Network.GetSegment(lower, 1)) return "the train didn't enter the switch's diverging route";
            return t.Network.IsPointsReversed(lower) ? null : "the points still read normal";
        }

        #endregion

        #region Phase 4: routing

        /// <summary>
        /// Ticks the trains (and, from phase 6, the network's signals) for <paramref name="seconds"/>; returns the
        /// first problem <paramref name="invariant"/> reports, or null. <paramref name="each"/> runs after every tick.
        /// </summary>
        private static string Simulate(TestWorld t, IList<TrainController> trains, float seconds, float dt = 0.02f,
                                       Func<string> invariant = null, Action each = null, Func<bool> until = null)
        {
            int ticks = Mathf.CeilToInt(seconds / dt);
            for (int i = 0; i < ticks; i++)
            {
                SimulateNetwork(t, dt);
                foreach (TrainController train in trains)
                    if (train != null) train.Tick(dt);
                each?.Invoke();
                string problem = invariant?.Invoke();
                if (problem != null) return $"after {(i + 1) * dt:0.00} s: {problem}";
                if (until != null && until()) return null;
            }
            return null;
        }

        /// <summary>The network's own per-frame work (signals and reservations from phase 6).</summary>
        static partial void SimulateNetwork(TestWorld t, float dt);

        private static TrackPosition At(TestWorld t, int x, int z, float s, int dir) =>
            new TrackPosition { Segment = t.SegmentAt(x, z), S = s, Dir = dir };

        private static string TestRouterShortest(TestWorld t)
        {
            BuildLoopLine(t);
            var request = new RouteRequest { From = At(t, 24, 4, 1f, 1), To = At(t, 24, 20, 2f, 1) };
            if (!t.Network.Router.TryFindRoute(request, out TrainRoute route)) return "no route";
            if (Mathf.Abs(route.Length - 17f) > 1e-3f) return $"length {route.Length}, expected 17 (the straight track)";
            if (route.IndexOf(t.SegmentAt(24, 12), 1) < 0) return "it doesn't use the straight loop track";
            request.Forbidden = new HashSet<Segment> { t.SegmentAt(24, 12) };
            if (!t.Network.Router.TryFindRoute(request, out route)) return "no route with the straight track forbidden";
            float expected = 3f + 4f + 2f * new SCurvePath(4f, 1f).Length + 2f;
            if (Mathf.Abs(route.Length - expected) > 1e-3f) return $"other way: length {route.Length}, expected {expected}";
            return route.IndexOf(t.SegmentAt(25, 12), 1) >= 0 ? null : "it doesn't use the other loop track";
        }

        /// <summary>
        /// A junction at (10, 4) with a long below (z 0 .. 3), one above its straight (z 7 .. 10) and the branch
        /// running +X from (13, 6.5) as a long at (13, 6) turned once. Returns the junction and the branch.
        /// </summary>
        private static (GameObject junction, GameObject branch) BuildJunction(TestWorld t)
        {
            t.Place("Track_Long", 10, 0, 0);
            GameObject junction = t.Place("Track_Junction_R", 10, 4, 0);
            t.Place("Track_Long", 10, 7, 0);
            GameObject branch = t.Place("Track_Long", 13, 6, 1);
            t.Network.EnsureBuilt();
            if (t.OpenSides() != 3) throw new Exception($"the junction layout has {t.OpenSides()} open sides");
            return (junction, branch);
        }

        private static string TestRouterToBranch(TestWorld t)
        {
            var (junction, _) = BuildJunction(t);
            TrackStop stop = t.PlaceStop(15, 6, VoxelSlot.EdgePosZ);
            TrackPosition from = At(t, 10, 0, 1f, 1);
            if (!t.Network.Router.TryFindRoute(new RouteRequest { From = from, To = stop.Position }, out TrainRoute route))
                return "no route";
            TrackStep last = route.Steps[route.Steps.Count - 1];
            float sum = 3f + t.Network.GetSegment(junction, 1).Length +
                        (last.Dir > 0 ? stop.Position.S : last.Segment.Length - stop.Position.S);
            if (Mathf.Abs(route.Length - sum) > 1e-3f) return $"length {route.Length}, the segments add up to {sum}";

            TrainController train = PlaceTrain(t, from);
            train.SetLine(t.Lines.Create(new[] { stop }));
            string problem = Simulate(t, new[] { train }, 20f, until: () => train.State == TrainState.Dwelling);
            if (problem != null) return problem;
            if (train.State != TrainState.Dwelling) return $"state {train.State}";
            float off = Vector3.Distance(train.Front.Position, stop.Position.Position);
            return off <= 0.01f ? null : $"halted {off} from the stop";
        }

        private static string TestRouterReversing(TestWorld t)
        {
            BuildLine(t);
            TrackStop stop = t.PlaceStop(24, 6);
            TrainController train = PlaceTrain(t, At(t, 24, 12, 2f, 1));
            AddCars(train, 1);
            train.SetLine(t.Lines.Create(new[] { stop }));
            if (train.Route == null || !train.Route.Reversed) return "the route doesn't start by reversing";
            int reversals = 0;
            Vector3 heading = train.Front.Forward;
            string problem = Simulate(t, new[] { train }, 30f, each: () =>
            {
                if (Vector3.Dot(train.Front.Forward, heading) < 0f)
                {
                    reversals++;
                    heading = train.Front.Forward;
                }
            }, until: () => train.State == TrainState.Dwelling);
            if (problem != null) return problem;
            if (train.State != TrainState.Dwelling) return $"state {train.State}";
            if (reversals != 1) return $"{reversals} reversals";
            return Vector3.Distance(train.Front.Position, stop.Position.Position) <= 0.01f ? null : "not at the stop";
        }

        private static string TestRouterWires(TestWorld t)
        {
            var (junction, branch) = BuildJunction(t);
            foreach (GameObject piece in new[] { t.Block.GetObject(10, 0, VoxelSlot.Center), junction, t.Block.GetObject(10, 7, VoxelSlot.Center) })
                t.Block.SetTrackFlags(piece, VoxelTerrain.ElectrifiedFlag);
            t.Network.EnsureBuilt();
            TrackStop stop = t.PlaceStop(15, 6, VoxelSlot.EdgePosZ);
            var request = new RouteRequest { From = At(t, 10, 0, 1f, 1), To = stop.Position, WiredOnly = true };
            if (t.Network.Router.TryFindRoute(request, out _)) return "the electric found a way onto the unwired branch";
            request.WiredOnly = false;
            if (!t.Network.Router.TryFindRoute(request, out _)) return "the diesel found no route";

            TrainController electric = PlaceElectric(t, At(t, 10, 0, 1.5f, 1));
            electric.SetLine(t.Lines.Create(new[] { stop }));
            return electric.State == TrainState.NoRoute ? null : $"the E60 is {electric.State}";
        }

        private static string TestRouterGap(TestWorld t)
        {
            t.Place("Track_Long", 24, 4, 0);
            t.Place("Track_Long", 24, 8, 0);
            t.Place("Track_Long", 24, 16, 0);
            t.Network.EnsureBuilt();
            TrackStop stop = t.PlaceStop(24, 18);
            TrainController train = PlaceTrain(t, At(t, 24, 8, 1f, 1));
            train.SetLine(t.Lines.Create(new[] { stop }));
            Simulate(t, new[] { train }, 1f);
            if (train.State != TrainState.NoRoute) return $"state {train.State} across the gap";
            t.Place("Track_Long", 24, 12, 0);
            string problem = Simulate(t, new[] { train }, 20f, until: () => train.State == TrainState.Dwelling);
            if (problem != null) return problem;
            return train.State == TrainState.Dwelling ? null : $"state {train.State} after closing the gap";
        }

        private static string TestRouterSpeed(TestWorld t)
        {
            // 100 passing loops in a row, their tracks and the runs between them made of 1-tile straights:
            // 20 segments each (2 per switch, 8 per loop, 8 between loops).
            int z = 2;
            for (int loop = 0; loop < 100; loop++)
            {
                t.PlaceWorld("Track_Switch_R", 4, z, 0);
                for (int i = 0; i < 4; i++)
                {
                    t.PlaceWorld("Track_Straight", 4, z + 4 + i, 0);
                    t.PlaceWorld("Track_Straight", 5, z + 4 + i, 0);
                }
                t.PlaceWorld("Track_Switch_L", 4, z + 11, 2);
                for (int i = 0; i < 8; i++) t.PlaceWorld("Track_Straight", 4, z + 12 + i, 0);
                z += 20;
            }
            t.Network.EnsureBuilt();
            int segments = t.Network.Segments.Count;
            if (segments < 2000) return $"only {segments} segments";
            Segment first = null, last = null;
            foreach (Segment s in t.Network.Segments)
            {
                if (s.Instance.name.Contains("Switch") || s.Joints[0] == null) continue;
                if (first == null || s.Joints[0].Key.y < first.Joints[0].Key.y) first = s;
                if (last == null || s.Joints[0].Key.y > last.Joints[0].Key.y) last = s;
            }
            var request = new RouteRequest
            {
                From = new TrackPosition { Segment = first, S = 0.5f, Dir = 1 },
                To = new TrackPosition { Segment = last, S = 0.5f, Dir = 1 },
            };
            var times = new List<double>();
            TrainRoute route = null;
            for (int run = 0; run < 5; run++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                if (!t.Network.Router.TryFindRoute(request, out route)) return "no route";
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            Debug.Log($"[RailSelfTest] router over {segments} segments: median {times[2]:0.00} ms, {t.Network.Router.LastExpanded} nodes, route {route.Length:0.0} tiles in {route.Steps.Count} steps");
            return times[2] < 5.0 ? null : $"median {times[2]:0.00} ms";
        }

        private static string TestLineThroughSwitches(TestWorld t)
        {
            // A dead-end line: A below the loop, B on its diverging track, C on a junction's branch above it.
            // A must be far enough from the toe for the whole train to stand clear of the switch.
            t.Place("Track_Long", 24, 0, 0);
            t.Place("Track_Long", 24, 4, 0);
            var (lower, _) = BuildPassingLoop(t);
            t.Place("Track_Junction_R", 24, 20, 0);
            t.Place("Track_Long", 27, 22, 1);
            t.Place("Track_Long", 24, 23, 0);
            t.Network.EnsureBuilt();
            TrackStop a = t.PlaceStop(24, 3), b = t.PlaceStop(25, 13), c = t.PlaceStop(29, 22, VoxelSlot.EdgePosZ);
            TrainController train = PlaceTrain(t, new TrackPosition { Segment = t.Network.GetSegment(lower, 0), S = 1f, Dir = -1 });
            AddCars(train, 1);
            TrainLine line = t.Lines.Create(new[] { a, b, c });
            train.SetLine(line);
            var order = new List<TrackStop>();
            TrainState was = train.State;
            string problem = Simulate(t, new[] { train }, 240f, invariant: () => CheckBogies(train), each: () =>
            {
                if (train.State == TrainState.Dwelling && was != TrainState.Dwelling) order.Add(line.Stops[train.NextStop].Stop);
                was = train.State;
            }, until: () => order.Count >= 4);
            if (problem != null) return problem;
            string got = string.Join(", ", order.ConvertAll(s => s == a ? "A" : s == b ? "B" : s == c ? "C" : "?"));
            return got == "A, B, C, A" ? null : $"served {got} (state {train.State})";
        }

        #endregion

        #region Phase 5: signals

        /// <summary>
        /// A signal in an edge slot of tile (x, z). Rotation 1 is the tool's default: it governs the trains that have
        /// it on their right; 3 the other way.
        /// </summary>
        private static TrackSignal PlaceSignal(TestWorld t, int x, int z, VoxelSlot slot, int rotation, bool oneWay = false)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<VoxelPlaceable>(oneWay ? VoxelSampleSignals.OneWayPath : VoxelSampleSignals.SignalPath);
            if (prefab == null) throw new Exception("the signal prefabs are missing (run Create Sample Trains)");
            GameObject go = t.Block.PlaceObject(prefab, x, z, slot, rotation);
            if (go == null)
            {
                t.Block.CanPlace(prefab, x, z, slot, rotation, out string why);
                throw new Exception($"couldn't place a signal at ({x}, {z}) {slot}: {why}");
            }
            t.Network.EnsureBuilt();
            return go.GetComponent<TrackSignal>();
        }

        private static string TestSignalDirection(TestWorld t)
        {
            t.Place("Track_Long", 10, 4, 0); // runs +Z
            t.Network.EnsureBuilt();
            var cases = new (int z, VoxelSlot slot, int rotation, float governsZ)[]
            {
                (5, VoxelSlot.EdgePosX, 1, 1f),   // east side, default: governs +Z
                (6, VoxelSlot.EdgePosX, 3, -1f),  // turned round: governs -Z
                (7, VoxelSlot.EdgeNegX, 1, -1f),  // west side, default: governs -Z
            };
            foreach (var c in cases)
            {
                TrackSignal signal = PlaceSignal(t, 10, c.z, c.slot, c.rotation);
                if (!signal.Attached) return $"({c.z}) {c.slot} r{c.rotation}: not attached ({signal.Problem})";
                float along = signal.Position.Forward.z;
                if (Mathf.Abs(along - c.governsZ) > 0.01f) return $"({c.z}) {c.slot} r{c.rotation}: governs {signal.Position.Forward}";
                // It faces the trains it governs.
                if (Vector3.Dot(signal.transform.forward, signal.Position.Forward) > -0.99f) return $"({c.z}): doesn't face its trains";
                // The arm reaches over the track.
                Transform tip = signal.transform.Find(TrackSignal.ArmName).Find("Tip");
                Vector3 toTrack = signal.Position.Position - signal.transform.position, toTip = tip.position - signal.transform.position;
                toTrack.y = toTip.y = 0f;
                if (Vector3.Dot(toTrack, toTip) <= 0f) return $"({c.z}) {c.slot} r{c.rotation}: the arm points away from the track";
                // The boundary is on its own tile.
                float z = signal.Position.Position.z;
                if (z < c.z || z > c.z + 1) return $"({c.z}): boundary at z {z}";
            }
            return null;
        }

        private static string TestSignalRefusesSwitches(TestWorld t)
        {
            var (lower, _) = BuildPassingLoop(t);
            TrackSignal signal = PlaceSignal(t, 24, 9, VoxelSlot.EdgeNegX, 1);
            if (signal.Attached || signal.Problem != "Not on a switch") return $"on a switch: attached {signal.Attached}, '{signal.Problem}'";
            Vector3 tile = t.Block.transform.TransformPoint(new Vector3(24.5f, 2f, 9.5f));
            if (!t.Network.HasSwitchAt(tile)) return "HasSwitchAt (the tool's check) says no switch";
            Vector3 plain = t.Block.transform.TransformPoint(new Vector3(24.5f, 2f, 13.5f));
            return t.Network.HasSwitchAt(plain) ? "HasSwitchAt sees a switch on the loop's long" : null;
        }

        private static string TestOneWaySignal(TestWorld t)
        {
            t.BuildOval();
            TrackStop stop = t.PlaceStop(16, 11);
            TrainController train = PlaceTrain(t, At(t, 10, 11, 0.5f, 1));
            train.SetLine(t.Lines.Create(new[] { stop }));
            if (train.Route == null || train.Route.Reversed) return "without a signal it didn't take the forward way";
            Segment top = t.SegmentAt(13, 14);
            int forwardDir = train.Route.Steps[train.Route.IndexOf(top, 1) >= 0 ? train.Route.IndexOf(top, 1) : train.Route.IndexOf(top, -1)].Dir;

            // A one-way signal on the top straight against the forward way.
            TrackSignal signal = PlaceSignal(t, 13, 14, VoxelSlot.EdgePosZ, 1, oneWay: true);
            if (!signal.Attached) return $"not attached: {signal.Problem}";
            if (signal.Position.Dir == forwardDir)
            {
                t.Block.RemoveObject(signal.gameObject);
                signal = PlaceSignal(t, 13, 14, VoxelSlot.EdgePosZ, 3, oneWay: true);
            }
            if (signal.Position.Dir == forwardDir) return "couldn't turn the signal against the forward way";
            if (t.Network.MayEnter(new TrackStep(top, forwardDir))) return "MayEnter allows passing it backwards";
            var request = new RouteRequest { From = train.Front, To = stop.Position };
            if (t.Network.Router.TryFindRoute(request, out _)) return "the router passed the one-way signal backwards";

            train.SetLine(t.Lines.Create(new[] { stop }));
            if (train.Route == null || !train.Route.Reversed) return "the train didn't go the long way round";
            string problem = Simulate(t, new[] { train }, 30f, until: () => train.State == TrainState.Dwelling);
            if (problem != null) return problem;
            return train.State == TrainState.Dwelling ? null : $"state {train.State}";
        }

        private static string TestSignalArm(TestWorld t)
        {
            t.Place("Track_Long", 10, 4, 0);
            TrackSignal signal = PlaceSignal(t, 10, 5, VoxelSlot.EdgePosX, 1);
            Transform arm = signal.transform.Find(TrackSignal.ArmName);
            Transform stopLamp = arm.Find(TrackSignal.StopLampName), clearLamp = arm.Find(TrackSignal.ClearLampName);
            if (signal.Aspect != SignalAspect.Stop || Mathf.Abs(signal.ArmAngle) > 0.01f) return "a new signal isn't at Stop";
            signal.SetAspect(SignalAspect.Clear);
            signal.AdvanceAnimation(0.2f);
            if (!stopLamp.gameObject.activeSelf) return "the lamp changed before halfway";
            signal.AdvanceAnimation(1f);
            float angle = Vector3.SignedAngle(Vector3.right, arm.localRotation * Vector3.right, Vector3.forward);
            if (Mathf.Abs(angle - 45f) > 0.5f || Mathf.Abs(signal.ArmAngle - 45f) > 0.5f) return $"clear at {angle}°";
            if ((arm.rotation * Vector3.right).y <= 0f) return "the arm dropped instead of rising";
            if (stopLamp.gameObject.activeSelf || !clearLamp.gameObject.activeSelf) return "the clear lamp isn't lit";
            signal.SetAspect(SignalAspect.Stop);
            signal.AdvanceAnimation(1f);
            angle = Vector3.SignedAngle(Vector3.right, arm.localRotation * Vector3.right, Vector3.forward);
            if (Mathf.Abs(angle) > 0.5f) return $"stop at {angle}°";
            return stopLamp.gameObject.activeSelf && !clearLamp.gameObject.activeSelf ? null : "the stop lamp isn't lit";
        }

        #endregion

        #region Phase 6: occupancy, reservations and passing signals

        static partial void SimulateNetwork(TestWorld t, float dt)
        {
            t.Network.TickSignals(dt);
            t.Network.TickCrashes();
            t.Network.TickPlaybacks(dt);
        }

        /// <summary>A signal on tile (x, z) that governs the travel <paramref name="wants"/> accepts (tries every side slot and turn).</summary>
        private static TrackSignal SignalWhere(TestWorld t, int x, int z, Func<TrackPosition, bool> wants)
        {
            foreach (VoxelSlot slot in new[] { VoxelSlot.EdgePosX, VoxelSlot.EdgeNegX, VoxelSlot.EdgePosZ, VoxelSlot.EdgeNegZ })
            foreach (int rotation in new[] { 1, 3 })
            {
                var prefab = AssetDatabase.LoadAssetAtPath<VoxelPlaceable>(VoxelSampleSignals.SignalPath);
                if (!t.Block.CanPlace(prefab, x, z, slot, rotation, out _)) continue;
                TrackSignal signal = PlaceSignal(t, x, z, slot, rotation);
                if (signal.Attached && wants(signal.Position)) return signal;
                t.Block.RemoveObject(signal.gameObject);
                t.Network.EnsureBuilt();
            }
            throw new Exception($"no signal on ({x}, {z}) governs the wanted way");
        }

        private static TrackSignal SignalAlong(TestWorld t, int x, int z, Vector3 heading) =>
            SignalWhere(t, x, z, p => Vector3.Dot(p.Forward, heading) > 0.7f);

        /// <summary>The oval of <see cref="TestWorld.BuildOval"/> with a signal on each straight for clockwise travel (Dir +1).</summary>
        private static List<TrackSignal> BuildSignalledOval(TestWorld t)
        {
            t.BuildOval();
            t.Network.EnsureBuilt();
            var signals = new List<TrackSignal>();
            foreach (var (x, z) in new[] { (10, 11), (13, 14), (16, 11), (13, 8) })
                signals.Add(SignalWhere(t, x, z, p => p.Dir > 0));
            return signals;
        }

        /// <summary>
        /// Invariant NoOverlap: every bogie of one train at least 1.2 tiles (XZ) from every bogie of another, and no
        /// two trains' reservations overlap on a segment.
        /// </summary>
        private static string NoOverlap(TestWorld t, IList<TrainController> trains)
        {
            for (int a = 0; a < trains.Count; a++)
            for (int b = a + 1; b < trains.Count; b++)
            {
                foreach (float oa in trains[a].BogieOffsets)
                foreach (float ob in trains[b].BogieOffsets)
                {
                    TrackPosition qa = trains[a].BehindFront(oa, out _), qb = trains[b].BehindFront(ob, out _);
                    if (!SameTrack(qa.Segment, qb.Segment)) continue; // parallel tracks are a tile apart
                    Vector3 pa = qa.Position, pb = qb.Position;
                    float d = Vector2.Distance(new Vector2(pa.x, pa.z), new Vector2(pb.x, pb.z));
                    if (d < 1.2f) return $"{trains[a].TrainName} and {trains[b].TrainName} bogies {d:0.00} apart";
                }
                // A train released in a ring may hold track the train it follows still holds; it keeps its
                // distance by its follow limit (the bogie check above), not by the reservation.
                if (trains[a].Following == trains[b] || trains[b].Following == trains[a]) continue;
                foreach (ReserveSpan sa in t.Network.ReservationOf(trains[a]))
                foreach (ReserveSpan sb in t.Network.ReservationOf(trains[b]))
                    if (sa.Overlaps(sb)) return $"{trains[a].TrainName} and {trains[b].TrainName} hold the same track";
            }
            return null;
        }

/// <summary>Whether two bogies' segments are one track: the same, joined at a joint, or conflicting routes of a piece.</summary>
        private static bool SameTrack(Segment a, Segment b)
        {
            if (a == null || b == null) return false;
            if (a == b) return true;
            foreach (Joint ja in a.Joints)
                foreach (Joint jb in b.Joints)
                    if (ja != null && ja == jb) return true;
            return a.Instance == b.Instance && a.Piece.Conflicts(a.Route, b.Route);
        }

                private static string TestNoSignalsPassThrough(TestWorld t)
        {
            BuildLine(t);
            t.BuildOval();
            var trains = new List<TrainController>
            {
                PlaceTrain(t, At(t, 24, 8, 1f, 1)), PlaceTrain(t, At(t, 24, 16, 3f, -1)),
                PlaceTrain(t, At(t, 10, 11, 0.5f, 1)), PlaceTrain(t, At(t, 16, 11, 0.5f, 1)),
            };
            var distance = new float[trains.Count];
            string problem = Simulate(t, trains, 120f, invariant: () =>
            {
                foreach (TrainController train in trains)
                    if (train.State == TrainState.WaitingAtSignal || train.BlockedBy != null) return $"{train.TrainName} waited";
                return null;
            }, each: () => { for (int i = 0; i < trains.Count; i++) distance[i] += trains[i].Speed * 0.02f; });
            if (problem != null) return problem;
            // The oval trains never stop: 120 s at about 2 tiles/s (its curves are limited to 2, the straights are short).
            for (int i = 2; i < 4; i++)
                if (distance[i] < 220f) return $"{trains[i].TrainName} covered only {distance[i]:0} tiles on the oval";
            return null;
        }

        private static string TestOvalFourSignals(TestWorld t)
        {
            BuildSignalledOval(t);
            // The second train starts in the block ahead of the first, so the first has to wait at least once.
            var trains = new List<TrainController> { PlaceTrain(t, At(t, 10, 11, 0.5f, 1)), PlaceTrain(t, At(t, 10, 12, 2.5f, 1)) };
            var distance = new float[2];
            bool waited = false;
            string problem = Simulate(t, trains, 300f, invariant: () => NoOverlap(t, trains), each: () =>
            {
                for (int i = 0; i < 2; i++) distance[i] += trains[i].Speed * 0.02f;
                waited |= trains[0].State == TrainState.WaitingAtSignal || trains[1].State == TrainState.WaitingAtSignal;
            });
            if (problem != null) return problem;
            for (int i = 0; i < 2; i++)
                if (distance[i] < 300f)
                    return $"{trains[i].TrainName} covered only {distance[i]:0} tiles: " + string.Join("; ", trains.ConvertAll(x =>
                        $"{x.TrainName} {x.State} at {x.Front.Segment.Instance.name} {x.Front.S:0.00} ahead {x.SignalAhead?.Name} blocked by {x.BlockedBy?.TrainName} holds {t.Network.ReservationOf(x).Count}/{t.Network.OccupancyOf(x).Count}"));
            Debug.Log($"[RailSelfTest] oval with 4 signals: {distance[0]:0} and {distance[1]:0} tiles in 300 s, waited at a signal: {waited}");
            return waited ? null : "no train ever waited at a signal";
        }

        /// <summary>
        /// A single line with a passing loop: A (z 1) below, B (z 26) above, signals at both loop entries and at both
        /// ends of both loop tracks, facing out of the loop.
        /// </summary>
        private static (TrackStop a, TrackStop b) BuildSignalledLoopLine(TestWorld t)
        {
            t.Place("Track_Long", 24, 0, 0);
            t.Place("Track_Long", 24, 4, 0);
            BuildPassingLoop(t);
            t.Place("Track_Long", 24, 20, 0);
            t.Place("Track_Long", 24, 24, 0);
            t.Network.EnsureBuilt();
            SignalAlong(t, 24, 6, Vector3.forward);   // into the loop from below
            SignalAlong(t, 24, 21, Vector3.back);     // into the loop from above
            foreach (int x in new[] { 24, 25 })
            {
                SignalAlong(t, x, 12, Vector3.back);  // out of the loop, down
                SignalAlong(t, x, 15, Vector3.forward); // out of the loop, up
            }
            return (t.PlaceStop(24, 1), t.PlaceStop(24, 26));
        }

        private static string TestPassingLoopCrossing(TestWorld t)
        {
            var (a, b) = BuildSignalledLoopLine(t);
            TrainController up = PlaceTrain(t, At(t, 24, 0, 2.5f, 1)), down = PlaceTrain(t, At(t, 24, 24, 1.5f, -1));
            up.SetLine(t.Lines.Create(new[] { b, a }));
            down.SetLine(t.Lines.Create(new[] { a, b }));
            var trains = new List<TrainController> { up, down };
            var arrivals = new int[2];
            var was = new TrainState[2];
            string problem = Simulate(t, trains, 600f, invariant: () => NoOverlap(t, trains), each: () =>
            {
                for (int i = 0; i < 2; i++)
                {
                    if (trains[i].State == TrainState.Dwelling && was[i] != TrainState.Dwelling) arrivals[i]++;
                    was[i] = trains[i].State;
                }
            });
            if (problem != null) return problem;
            Debug.Log($"[RailSelfTest] passing loop: {arrivals[0]} and {arrivals[1]} arrivals in 600 s");
            for (int i = 0; i < 2; i++)
                if (arrivals[i] < 6) return $"{trains[i].TrainName} made {arrivals[i] / 2} round trips (state {trains[i].State}, {RailScreens.StateText(trains[i])})";
            return null;
        }

        private static string TestStandingTrainHoldsSignal(TestWorld t)
        {
            List<TrackSignal> signals = BuildSignalledOval(t);
            // A train standing well inside the block of the top straight's signal (more than the clearance past its
            // boundary, or it would hold the block before too), its engine stopped.
            TrainController standing = PlaceTrain(t, At(t, 14, 14, 3f, 1), start: false);
            TrainController runner = PlaceTrain(t, At(t, 10, 11, 0.5f, 1));
            TrackSignal guard = signals[1];
            var trains = new List<TrainController> { standing, runner };
            bool waited = false;
            string problem = Simulate(t, trains, 30f, invariant: () =>
                guard.Aspect == SignalAspect.Clear ? "the signal into the occupied block cleared" : NoOverlap(t, trains),
                each: () => waited |= runner.State == TrainState.WaitingAtSignal && runner.SignalAhead == guard);
            if (problem != null) return problem;
            if (!waited) return $"the runner never waited at the signal: {runner.State}, ahead {runner.SignalAhead?.Name}, guard {guard.Name}, blocked by {runner.BlockedBy?.TrainName}, front {runner.Front.Segment.Instance.name} {runner.Front.S:0.00}, standing holds {t.Network.OccupancyOf(standing).Count} spans";
            standing.StartEngine();
            bool cleared = false;
            problem = Simulate(t, trains, 30f, invariant: () => NoOverlap(t, trains),
                               each: () => cleared |= guard.Aspect == SignalAspect.Clear);
            if (problem != null) return problem;
            return cleared ? null : "the signal never cleared once the block was free";
        }

        /// <summary>
        /// Kubos's case (2026-12-01): two signals on the oval, each train just short of a signal, standing in the block
        /// the other needs. Every block holds a train, so neither could ever be cleared on its own; the trains run the
        /// same way round, so they are released together and follow each other.
        /// </summary>
        private static string TestRingReleased(TestWorld t)
        {
            t.BuildOval();
            t.Network.EnsureBuilt();
            SignalWhere(t, 10, 11, p => p.Dir > 0);
            SignalWhere(t, 16, 11, p => p.Dir > 0);
            TrainController a = PlaceTrain(t, At(t, 12, 8, 3f, 1)), b = PlaceTrain(t, At(t, 14, 14, 3f, 1));
            return KeepsMoving(t, new List<TrainController> { a, b }, 180f, 120f);
        }

        private static string TestFullRing(TestWorld t)
        {
            BuildSignalledOval(t);
            // One train just short of each signal: every block holds one.
            var trains = new List<TrainController>
            {
                PlaceTrain(t, At(t, 12, 8, 3f, 1)), PlaceTrain(t, At(t, 10, 12, 3f, 1)),
                PlaceTrain(t, At(t, 14, 14, 3f, 1)), PlaceTrain(t, At(t, 16, 10, 3f, 1)),
            };
            return KeepsMoving(t, trains, 180f, 80f);
        }

        /// <summary>Simulates; every train must cover <paramref name="minimum"/> tiles, with NoOverlap throughout.</summary>
        private static string KeepsMoving(TestWorld t, List<TrainController> trains, float seconds, float minimum)
        {
            var distance = new float[trains.Count];
            string problem = Simulate(t, trains, seconds, invariant: () => NoOverlap(t, trains),
                                      each: () => { for (int i = 0; i < trains.Count; i++) distance[i] += trains[i].Speed * 0.02f; });
            if (problem != null) return problem;
            Debug.Log($"[RailSelfTest] ring of {trains.Count}: " + string.Join(", ", System.Array.ConvertAll(distance, d => d.ToString("0"))) + $" tiles in {seconds:0} s");
            for (int i = 0; i < trains.Count; i++)
                if (distance[i] < minimum)
                    return $"{trains[i].TrainName} covered only {distance[i]:0} tiles ({RailScreens.StateText(trains[i])}, blocked by {trains[i].BlockedBy?.TrainName})";
            return null;
        }

        /// <summary>Two trains head-on at two signals on a dead-end line: a real deadlock, flagged, and they stay apart.</summary>
        private static string TestDeadlockFlagged(TestWorld t)
        {
            BuildLine(t); // x 24, z 4 .. 23
            SignalAlong(t, 24, 10, Vector3.forward);
            SignalAlong(t, 24, 17, Vector3.back);
            TrackStop low = t.PlaceStop(24, 5), high = t.PlaceStop(24, 22);
            TrainController a = PlaceTrain(t, At(t, 24, 8, 1f, 1)), b = PlaceTrain(t, At(t, 24, 16, 3f, -1));
            a.SetLine(t.Lines.Create(new[] { high }));
            b.SetLine(t.Lines.Create(new[] { low }));
            var trains = new List<TrainController> { a, b };
            string problem = Simulate(t, trains, 25f, invariant: () => NoOverlap(t, trains));
            if (problem != null) return problem;
            if (a.BlockedBy != b || b.BlockedBy != a) return $"blocked by {a.BlockedBy?.TrainName} and {b.BlockedBy?.TrainName}";
            if (a.FollowingBlocker || b.FollowingBlocker) return "a head-on wait was taken for a following one";
            if (!a.InDeadlock || !b.InDeadlock) return "the deadlock wasn't found";
            if (!a.HasWarning || !b.HasWarning) return "no warning after 20 s";
            return RailScreens.StateText(a) == $"Waiting for {b.TrainName}" ? null : $"state text '{RailScreens.StateText(a)}'";
        }

        private static string TestCrossoverParallel(TestWorld t)
        {
            foreach (int x in new[] { 10, 11 })
            {
                t.Place("Track_Long", x, 0, 0);
                t.Place("Track_Long", x, 4, 0);
                t.Place("Track_Long", x, 12, 0);
                t.Place("Track_Long", x, 16, 0);
            }
            GameObject crossover = t.Place("Track_Crossover_R", 10, 8, 0);
            t.Network.EnsureBuilt();
            foreach (int x in new[] { 10, 11 })
            {
                SignalAlong(t, x, 6, Vector3.forward);
                SignalAlong(t, x, 13, Vector3.back);
            }
            TrainController left = PlaceTrain(t, At(t, 10, 0, 2f, 1)), right = PlaceTrain(t, At(t, 11, 16, 2f, -1));
            var trains = new List<TrainController> { left, right };
            Segment r0 = t.Network.GetSegment(crossover, 0), r1 = t.Network.GetSegment(crossover, 1), r2 = t.Network.GetSegment(crossover, 2);
            bool together = false;
            bool Holds(TrainController train, Segment s)
            {
                foreach (ReserveSpan span in t.Network.ReservationOf(train)) if (span.Segment == s) return true;
                return false;
            }
            string problem = Simulate(t, trains, 120f, invariant: () =>
            {
                bool straight = Holds(left, r0) || Holds(left, r1) || Holds(right, r0) || Holds(right, r1);
                if (straight && (Holds(left, r2) || Holds(right, r2))) return "the S route was held with a straight";
                return NoOverlap(t, trains);
            }, each: () => together |= Holds(left, r0) && Holds(right, r1));
            if (problem != null) return problem;
            return together ? null : "the two straights were never held at once";
        }

        private static string TestCrossingOneAtATime(TestWorld t)
        {
            GameObject crossing = t.Place("Track_Crossing", 12, 12, 0);
            t.Place("Track_Long", 12, 4, 0);
            t.Place("Track_Long", 12, 8, 0);
            t.Place("Track_Long", 12, 13, 0);
            t.Place("Track_Long", 12, 17, 0);
            t.Place("Track_Long", 4, 12, 1);
            t.Place("Track_Long", 8, 12, 1);
            t.Place("Track_Long", 13, 12, 1);
            t.Place("Track_Long", 17, 12, 1);
            t.Network.EnsureBuilt();
            SignalAlong(t, 12, 10, Vector3.forward);
            SignalAlong(t, 12, 14, Vector3.back);
            SignalAlong(t, 10, 12, Vector3.right);
            SignalAlong(t, 14, 12, Vector3.left);
            TrainController north = PlaceTrain(t, At(t, 12, 4, 1.5f, 1)), east = PlaceTrain(t, At(t, 4, 12, 1.5f, 1));
            var trains = new List<TrainController> { north, east };
            bool Inside(TrainController train)
            {
                foreach (float o in train.BogieOffsets)
                {
                    Vector3 p = train.BehindFront(o, out _).Position;
                    if (p.x > 12f && p.x < 13f && p.z > 12f && p.z < 13f) return true;
                }
                return false;
            }
            int crossings = 0;
            bool wasInside = false;
            string problem = Simulate(t, trains, 120f, invariant: () =>
                Inside(north) && Inside(east) ? "both trains inside the crossing" : NoOverlap(t, trains),
                each: () =>
                {
                    bool inside = Inside(north) || Inside(east);
                    if (inside && !wasInside) crossings++;
                    wasInside = inside;
                });
            if (problem != null) return problem;
            return crossings >= 4 ? null : $"only {crossings} passes through the crossing";
        }

        private static string TestDeletingFreesTrack(TestWorld t)
        {
            BuildSignalledOval(t);
            TrainController standing = PlaceTrain(t, At(t, 14, 14, 3f, 1), start: false);
            TrainController runner = PlaceTrain(t, At(t, 10, 11, 0.5f, 1));
            var trains = new List<TrainController> { standing, runner };
            Simulate(t, trains, 15f);
            if (runner.State != TrainState.WaitingAtSignal) return $"the runner is {runner.State}, not waiting";
            t.Lines.DeleteTrain(standing);
            if (t.Network.OccupancyOf(standing).Count > 0 || t.Network.ReservationOf(standing).Count > 0)
                return "the deleted train still holds track";
            trains.Remove(standing);
            Simulate(t, trains, 2f);
            return runner.State == TrainState.Driving && runner.Speed > 0f ? null : $"the runner is {runner.State} 2 s later";
        }

        private static string TestDerailedKeepsTrack(TestWorld t)
        {
            BuildSignalledOval(t);
            // A train with a car on the top-right curve, its car back on the top straight past that straight's signal,
            // its engine stopped: inside the block that signal guards.
            TrainController stuck = PlaceTrain(t, At(t, 14, 14, 3f, 1), start: false);
            AddCars(stuck, 1);
            TrainController runner = PlaceTrain(t, At(t, 10, 11, 0.5f, 1));
            var trains = new List<TrainController> { stuck, runner };
            Simulate(t, trains, 1f);
            t.Block.RemoveObject(t.Block.GetObject(14, 14, VoxelSlot.Center)); // the curve under it
            Simulate(t, trains, 1f);
            if (stuck.State != TrainState.Derailed) return $"the train is {stuck.State}, not derailed";
            string problem = Simulate(t, trains, 20f, invariant: () =>
                runner.Front.Segment != null && runner.Front.Segment.Instance == t.Block.GetObject(13, 14, VoxelSlot.Center) &&
                runner.Front.S > 0.9f ? "the runner drove into the derailed train's block" : null);
            if (problem != null) return problem;
            return runner.State == TrainState.WaitingAtSignal ? null : $"the runner is {runner.State}";
        }

        private static string TestHeldPointsRefused(TestWorld t)
        {
            t.Place("Track_Long", 24, 0, 0);
            t.Place("Track_Long", 24, 4, 0);
            var (lower, _) = BuildPassingLoop(t);
            t.Network.EnsureBuilt();
            SignalAlong(t, 24, 6, Vector3.forward);
            TrainController train = PlaceTrain(t, At(t, 24, 0, 2f, 1));
            string problem = Simulate(t, new[] { train }, 10f, until: () => t.Network.IsReserved(lower));
            if (problem != null) return problem;
            if (!t.Network.IsReserved(lower)) return "the train never reserved the switch";
            bool reversed = t.Network.IsPointsReversed(lower);
            if (t.Network.TryFlipPoints(lower, out string reason)) return "the points were flipped under a reservation";
            if (reason != $"Switch is in use by {train.TrainName}") return $"reason '{reason}'";
            return t.Network.IsPointsReversed(lower) == reversed ? null : "the points moved anyway";
        }

        #endregion

        #region Phase 11: speed limits

        private static string TestCurveSpeedLimit(TestWorld t)
        {
            t.Place("Track_Long", 10, 0, 0);
            t.Place("Track_Long", 10, 4, 0);
            t.Place("Track_Long", 10, 8, 0);
            GameObject curve = t.Place("Track_Curve", 10, 12, 0);
            t.Place("Track_Long", 13, 14, 1);
            t.Network.EnsureBuilt();
            Segment arc = t.Network.GetSegment(curve, 0);
            if (Mathf.Abs(arc.SpeedLimit - 2f) > 1e-4f) return $"the small curve's limit is {arc.SpeedLimit} (run Create Sample Track Pieces)";
            TrainController train = PlaceTrain(t, At(t, 10, 0, 3.8f, 1));
            AddCars(train, 1);
            float top = 0f;
            bool onCurve = false, past = false;
            string problem = Simulate(t, new[] { train }, 20f, invariant: () =>
            {
                bool any = false;
                foreach (float o in train.BogieOffsets) any |= train.BehindFront(o, out _).Segment == arc;
                onCurve |= any;
                if (any && train.Speed > 2f + 1e-3f) return $"{train.Speed:0.000} tiles/s with a bogie on the curve";
                return null;
            }, each: () =>
            {
                if (!onCurve) top = Mathf.Max(top, train.Speed);
                past |= train.Front.Segment.Instance != null && train.Front.Segment.Instance.transform.position.x > 13f;
            }, until: () => past);
            if (problem != null) return problem;
            if (!onCurve) return "never reached the curve";
            return top >= 2.9f ? null : $"only reached {top:0.00} before the curve";
        }

        private static string TestRouterTimeCost(TestWorld t)
        {
            // The loop's two tracks are about the same length; the diverging S-curves are limited to 1.5 tiles/s.
            BuildLoopLine(t);
            var request = new RouteRequest { From = At(t, 24, 4, 1f, 1), To = At(t, 24, 20, 2f, 1), MaxSpeed = 3f };
            if (!t.Network.Router.TryFindRoute(request, out TrainRoute route)) return "no route";
            if (route.IndexOf(t.SegmentAt(24, 12), 1) < 0) return "it took the diverging track";
            request.Forbidden = new HashSet<Segment> { t.SegmentAt(24, 12) };
            t.Network.Router.TryFindRoute(request, out TrainRoute timed);
            request.MaxSpeed = 0f;
            t.Network.Router.TryFindRoute(request, out TrainRoute plain);
            float s = new SCurvePath(4f, 1f).Length, expected = 2f * s * (3f / 1.5f - 1f);
            float extra = timed.Cost - plain.Cost;
            return Mathf.Abs(extra - expected) < 0.01f ? null : $"the diverging way costs {extra:0.000} more in time, expected {expected:0.000}";
        }

        #endregion

        #region Crossover directions (Kubos, 2026-11-30)

        /// <summary>Two parallel lines at x 10 and 11, z 0 .. 15, with a crossover piece (or the scissors) on z 8 .. 11.</summary>
        private static GameObject BuildDoubleTrack(TestWorld t, string piece)
        {
            foreach (int x in new[] { 10, 11 })
            {
                t.Place("Track_Long", x, 0, 0);
                t.Place("Track_Long", x, 4, 0);
                t.Place("Track_Long", x, 12, 0);
            }
            GameObject cross = t.Place(piece, piece.EndsWith("_L") ? 11 : 10, 8, 0);
            t.Network.EnsureBuilt();
            if (t.OpenSides() != 4) throw new Exception($"{piece}: {t.OpenSides()} open sides");
            return cross;
        }

        /// <summary>Whether a train can get from one track to the other heading up (+Z) or down.</summary>
        private static bool CanCross(TestWorld t, int fromX, int toX, bool up)
        {
            var request = new RouteRequest
            {
                From = up ? At(t, fromX, 0, 1f, 1) : At(t, fromX, 12, 3f, -1),
                To = up ? At(t, toX, 12, 3f, 1) : At(t, toX, 0, 1f, -1),
            };
            return t.Network.Router.TryFindRoute(request, out _);
        }

        private static string TestCrossoverDirections()
        {
            // A single crossover has one diagonal: Crossover_R joins x 10 below to x 11 above, so a train goes 10 -> 11
            // heading up and 11 -> 10 heading down. Crossover_L is the other diagonal. Both directions of each must work,
            // with a train too.
            foreach (var (piece, a, b) in new[] { ("Track_Crossover_R", 10, 11), ("Track_Crossover_L", 11, 10) })
            {
                string problem = WithWorld(t =>
                {
                    BuildDoubleTrack(t, piece);
                    if (!CanCross(t, a, b, true)) return $"{piece}: no route from x {a} to x {b} heading up";
                    if (!CanCross(t, b, a, false)) return $"{piece}: no route from x {b} to x {a} heading down";
                    foreach (bool up in new[] { true, false })
                    {
                        int from = up ? a : b, to = up ? b : a;
                        TrackStop stop = up ? t.PlaceStop(to, 14) : t.PlaceStop(to, 1);
                        TrainController train = PlaceTrain(t, up ? At(t, from, 0, 2f, 1) : At(t, from, 12, 2f, -1));
                        train.SetLine(t.Lines.Create(new[] { stop }));
                        string p = Simulate(t, new[] { train }, 30f, invariant: () => CheckBogies(train),
                                            until: () => train.State == TrainState.Dwelling);
                        if (p != null) return $"{piece} {(up ? "up" : "down")}: {p}";
                        if (train.State != TrainState.Dwelling) return $"{piece} {(up ? "up" : "down")}: the train is {train.State}";
                        t.Lines.DeleteTrain(train);
                    }
                    return null;
                });
                if (problem != null) return problem;
            }
            return null;
        }

        private static string TestScissors()
        {
            string problem = WithWorld(t =>
            {
                GameObject piece = BuildDoubleTrack(t, "Track_Scissors");
                var data = piece.GetComponent<TrackPiece>();
                if (data.Routes.Count != 4 || !data.HasPoints) return "not a 4-route piece with points";
                if (!data.Conflicts(2, 3) || data.Conflicts(0, 1) || !data.Conflicts(0, 2) || !data.Conflicts(1, 3))
                    return "wrong conflicts: the diagonals cross each other and each shares rails with a straight";
                foreach (var (a, b, up) in new[] { (10, 11, true), (11, 10, true), (10, 11, false), (11, 10, false) })
                    if (!CanCross(t, a, b, up)) return $"no route from x {a} to x {b} heading {(up ? "up" : "down")}";
                return null;
            });
            if (problem != null) return problem;
            foreach (var (a, b, up) in new[] { (10, 11, true), (11, 10, true), (10, 11, false), (11, 10, false) })
            {
                problem = WithWorld(t =>
                {
                    BuildDoubleTrack(t, "Track_Scissors");
                    TrackStop stop = up ? t.PlaceStop(b, 14) : t.PlaceStop(b, 1);
                    TrainController train = PlaceTrain(t, up ? At(t, a, 4, 2f, 1) : At(t, a, 12, 0.5f, -1));
                    AddCars(train, 1);
                    train.SetLine(t.Lines.Create(new[] { stop }));
                    string p = Simulate(t, new[] { train }, 30f, invariant: () => CheckBogies(train),
                                        until: () => train.State == TrainState.Dwelling);
                    if (p != null) return p;
                    return train.State == TrainState.Dwelling ? null : $"the train is {train.State}";
                });
                if (problem != null) return $"x {a} to x {b} heading {(up ? "up" : "down")}: {problem}";
            }
            return null;
        }

        #endregion
    }
}
