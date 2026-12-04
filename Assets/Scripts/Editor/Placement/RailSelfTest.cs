using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Rail Self-Test: checks the rail maths and the track network on a small flat world
    /// built in a temporary scene (closed again afterwards). Logs one "[RailSelfTest] PASS/FAIL name" line per
    /// check and a summary. The train checks use the sample diesel and flatbed prefabs. Run it with Play mode stopped.
    /// </summary>
    public static partial class RailSelfTest
    {
        private static int passed, failed;

        // The ends of Tracks.md section 3, "Ends for every rotation": (point, outward) for rotations 0-3.
        private static readonly (Vector2 point, Vector2Int outward)[] Entry =
        {
            (new Vector2(0f, -0.5f), new Vector2Int(0, -1)), (new Vector2(-0.5f, 0f), new Vector2Int(-1, 0)),
            (new Vector2(0f, 0.5f), new Vector2Int(0, 1)), (new Vector2(0.5f, 0f), new Vector2Int(1, 0)),
        };

        private static readonly Dictionary<string, (Vector2 point, Vector2Int outward)[]> Exits =
            new Dictionary<string, (Vector2, Vector2Int)[]>
            {
                { "Track_Straight", new[] { (new Vector2(0f, 0.5f), Vector2Int.up), (new Vector2(0.5f, 0f), Vector2Int.right),
                                            (new Vector2(0f, -0.5f), Vector2Int.down), (new Vector2(-0.5f, 0f), Vector2Int.left) } },
                { "Track_Long", new[] { (new Vector2(0f, 3.5f), Vector2Int.up), (new Vector2(3.5f, 0f), Vector2Int.right),
                                        (new Vector2(0f, -3.5f), Vector2Int.down), (new Vector2(-3.5f, 0f), Vector2Int.left) } },
                { "Track_Curve", new[] { (new Vector2(2.5f, 2f), Vector2Int.right), (new Vector2(2f, -2.5f), Vector2Int.down),
                                         (new Vector2(-2.5f, -2f), Vector2Int.left), (new Vector2(-2f, 2.5f), Vector2Int.up) } },
                { "Track_CurveWide", new[] { (new Vector2(3.5f, 3f), Vector2Int.right), (new Vector2(3f, -3.5f), Vector2Int.down),
                                             (new Vector2(-3.5f, -3f), Vector2Int.left), (new Vector2(-3f, 3.5f), Vector2Int.up) } },
            };

        [MenuItem("Tools/Voxel Terrain/Rail Self-Test")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[RailSelfTest] Run it with Play mode stopped.");
                return;
            }
            passed = failed = 0;

            Check("TrackPaths.Rotate matches VoxelPlaceable.RotateCell", TestRotate);
            Check("Joint keys and axes for every piece and rotation", TestJointKeys);

            Scene previous = SceneManager.GetActiveScene();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                Check("Oval: 8 segments, 8 joints, no open sides", () => WithWorld(TestOval));
                Check("Joints need the same level", () => WithWorld(TestJointLevels));
                Check("Snap candidates close the open end they join", () => WithWorld(TestSnapCandidates));
                Check("Tile classes: ground, raised, water, tunnel, cut", () => WithWorld(TestTileClasses));
                Check("Tunnel pieces, overpasses and the face above a tunnel", () => WithWorld(TestPieceRules));
                Check("Bridges, piers, embankments and portals", () => WithWorld(TestStructures));
                Check("Ramp: joints a voxel apart, a train climbs exactly one", () => WithWorld(TestRamp));
                Check("Electrification is kept per piece", () => WithWorld(TestElectrify));
                Check("The mouse picks the piece it points at", () => WithWorld(TestPick));
                Check("Terrain edits respect track", () => WithWorld(TestGroundEdits));
                Check("Poles are four tiles apart on long runs", () => WithWorld(TestPoleSpacing));
                Check("Oval: removing one straight opens 2 sides", () => WithWorld(TestRemove));
                Check("Oval: Advance by its length returns to the start", () => WithWorld(TestAdvance));
                Check("TryDistanceToEnd: false on the oval, remaining length on a line", () => WithWorld(TestDistanceToEnd));
                Check("TryDistanceTo: ahead found, behind found only round a loop", () => WithWorld(TestDistanceTo));
                Check("Consist offsets", () => WithWorld(TestConsistOffsets));
                Check("Cars follow the track", () => WithWorld(TestCarsFollow));
                Check("No room behind", () => WithWorld(TestNoRoomBehind));
                Check("Push-pull reverse", () => WithWorld(TestPushPull));
                Check("Remove middle car", () => WithWorld(TestRemoveMiddleCar));
                Check("Engine start and stop", () => WithWorld(TestEngine));
                Check("Electric: only placed under wires", () => WithWorld(TestElectricPlacement));
                Check("Electric: the end of the wires is an open end", () => WithWorld(TestElectricStaysUnderWires));
                Check("Electric: wires taken down stop it, put back they start it", () => WithWorld(TestElectricNoPower));
                RunNetworkChecks();
                RunLineChecks();
                RunCrashChecks();
            }
            finally
            {
                SceneManager.SetActiveScene(previous);
                EditorSceneManager.CloseScene(scene, true);
            }

            string summary = $"[RailSelfTest] {passed} passed, {failed} failed";
            if (failed == 0) Debug.Log(summary);
            else Debug.LogError(summary);
        }

        /// <summary>Runs a check: it returns null when it passes, else what went wrong.</summary>
        private static void Check(string name, Func<string> test)
        {
            string problem;
            try { problem = test(); }
            catch (Exception e) { problem = e.ToString(); }
            if (problem == null)
            {
                passed++;
                Debug.Log($"[RailSelfTest] PASS {name}");
            }
            else
            {
                failed++;
                Debug.LogError($"[RailSelfTest] FAIL {name}: {problem}");
            }
        }

        private static string TestRotate()
        {
            for (int turns = 0; turns < 4; turns++)
            for (int x = -4; x <= 4; x++)
            for (int y = -4; y <= 4; y++)
            {
                Vector2 a = TrackPaths.Rotate(new Vector2(x, y), turns);
                Vector2Int b = VoxelPlaceable.RotateCell(new Vector2Int(x, y), turns);
                if (a != (Vector2)b) return $"({x}, {y}) turned {turns}: {a} instead of {b}";
            }
            return null;
        }

        private static string TestJointKeys()
        {
            var column = new Vector2Int(10, 20);
            foreach (var kv in Exits)
            {
                TrackPiece piece = Load(kv.Key).GetComponent<TrackPiece>();
                if (piece == null) return $"{kv.Key} has no TrackPiece (run Create Sample Track Pieces)";
                TrackRoute route = piece.Routes[0];
                for (int r = 0; r < 4; r++)
                for (int i = 0; i < 2; i++)
                {
                    TrackEnd data = piece.Ends[i == 0 ? route.from : route.to];
                    var expected = i == 0 ? Entry[r] : kv.Value[r];
                    Vector2 grid = (Vector2)column + new Vector2(0.5f, 0.5f) + expected.point;
                    var key = new Vector3Int(Mathf.RoundToInt(2f * grid.x), Mathf.RoundToInt(2f * grid.y), 5 + data.rise);
                    Vector3Int got = RailNetwork.JointKey(column, data, r, 5);
                    if (got != key) return $"{kv.Key} rot {r} end {i}: key {got}, expected {key}";
                    Vector2Int outward = VoxelPlaceable.RotateCell(data.outward, r);
                    if (outward != expected.outward) return $"{kv.Key} rot {r} end {i}: outward {outward}";
                    Vector2Int axis = RailNetwork.JointAxis(got);
                    if (axis != outward && axis != new Vector2Int(-outward.x, -outward.y))
                        return $"{kv.Key} rot {r} end {i}: axis {axis} is not along {outward}";
                }
            }
            TrackPiece curve = Load("Track_Curve").GetComponent<TrackPiece>();
            Vector3Int example = RailNetwork.JointKey(column, curve.Ends[1], 1, 7);
            if (example != new Vector3Int(25, 36, 7) || RailNetwork.JointAxis(example) != Vector2Int.up)
                return $"worked example gave key {example}";
            return null;
        }

        #region Test world

        private sealed class TestWorld
        {
            public GameObject Root;
            public VoxelWorld World;
            public VoxelTerrain Block;
            public RailNetwork Network;

            public GameObject Place(string piece, int x, int z, int rotation)
            {
                GameObject go = Block.PlaceObject(Load(piece).GetComponent<VoxelPlaceable>(), x, z, VoxelSlot.Center, rotation);
                if (go == null) throw new Exception($"couldn't place {piece} at ({x}, {z}) rotation {rotation}");
                return go;
            }

            /// <summary>Places a piece at a level.</summary>
            public GameObject PlaceAt(string piece, int x, int z, int rotation, int level)
            {
                var prefab = Load(piece).GetComponent<VoxelPlaceable>();
                if (!Block.CanPlaceTrack(prefab, x, z, rotation, level, out string why))
                    throw new Exception($"couldn't place {piece} at ({x}, {z}) r{rotation} level {level}: {why}");
                return Block.PlaceTrack(prefab, x, z, rotation, level);
            }

            /// <summary>Four small curves and four straights, driven clockwise.</summary>
            public void BuildOval()
            {
                Place("Track_Curve", 10, 12, 0);
                Place("Track_Straight", 13, 14, 1);
                Place("Track_Curve", 14, 14, 1);
                Place("Track_Straight", 16, 11, 2);
                Place("Track_Curve", 16, 10, 2);
                Place("Track_Straight", 13, 8, 3);
                Place("Track_Curve", 12, 8, 3);
                Place("Track_Straight", 10, 11, 0);
            }

            /// <summary>Places a piece by world column, on whichever block holds its pivot.</summary>
            public GameObject PlaceWorld(string piece, int x, int z, int rotation)
            {
                foreach (VoxelTerrain block in World.Blocks)
                {
                    Vector2Int o = block.ColumnOrigin;
                    if (x < o.x || z < o.y || x >= o.x + block.SizeX || z >= o.y + block.SizeZ) continue;
                    GameObject go = block.PlaceObject(Load(piece).GetComponent<VoxelPlaceable>(), x - o.x, z - o.y,
                                                      VoxelSlot.Center, rotation);
                    if (go == null) throw new Exception($"couldn't place {piece} at world ({x}, {z}) rotation {rotation}");
                    return go;
                }
                throw new Exception($"no block at ({x}, {z})");
            }

            /// <summary>A stop sign in an edge slot of a track tile.</summary>
            public TrackStop PlaceStop(int x, int z, VoxelSlot slot = VoxelSlot.EdgePosX)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<VoxelPlaceable>(VoxelSampleTrains.StopPath);
                GameObject go = Block.PlaceObject(prefab, x, z, slot);
                if (go == null) throw new Exception($"couldn't place a stop at ({x}, {z}) {slot}");
                Network.EnsureBuilt();
                var stop = go.GetComponent<TrackStop>();
                if (!stop.Attached) throw new Exception($"the stop at ({x}, {z}) didn't attach");
                return stop;
            }

            private RailLines lines;
            public RailLines Lines => lines != null ? lines : (lines = Root.AddComponent<RailLines>());

            public Segment SegmentAt(int x, int z)
            {
                GameObject go = Block.GetObject(x, z, VoxelSlot.Center);
                foreach (Segment s in Network.Segments)
                    if (s.Instance == go) return s;
                throw new Exception($"no segment at ({x}, {z})");
            }

            public int OpenSides()
            {
                int open = 0;
                foreach (Joint j in Network.Joints)
                    open += (j.IsOpen(1) ? 1 : 0) + (j.IsOpen(-1) ? 1 : 0);
                return open;
            }
        }

        private static GameObject Load(string piece)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>($"{VoxelSampleTracks.Folder}/{piece}.prefab");
            if (go == null) throw new Exception($"{piece}.prefab not found");
            return go;
        }

        /// <summary>Runs a check on a fresh flat 32 x 32 world with one block, then destroys it.</summary>
        private static string WithWorld(Func<TestWorld, string> test) => WithWorld(test, 1, 1);

        private static string WithWorld(Func<TestWorld, string> test, int blocksX, int blocksZ)
        {
            var root = new GameObject("RailSelfTest World");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                var so = new SerializedObject(world);
                so.FindProperty("blockCount").vector2IntValue = new Vector2Int(blocksX, blocksZ);
                so.FindProperty("blockSize").intValue = 32;
                so.FindProperty("maxHeight").intValue = 8;
                so.FindProperty("voxelSize").floatValue = 1f;
                so.FindProperty("blockPrefab").objectReferenceValue = null;
                so.FindProperty("saveBlocks").boolValue = true; // blocks live in the temporary scene
                so.FindProperty("baseHeight").intValue = 2;
                so.FindProperty("heightRange").intValue = 0;
                so.FindProperty("generateLakes").boolValue = false;
                so.FindProperty("seaLevel").intValue = 0;
                so.FindProperty("vegetation.enabled").boolValue = false;
                so.FindProperty("generateColliders").boolValue = WorldColliders;
                so.ApplyModifiedPropertiesWithoutUndo();
                world.Generate();

                var t = new TestWorld { Root = root, World = world, Block = world.Blocks[0], Network = root.AddComponent<RailNetwork>() };
                t.Network.CrashSeed = 1; // the tests were tuned on seed 1; the game defaults to 55
                return test(t);
            }
            finally
            {
                Object.DestroyImmediate(root);
                TrainController.All.RemoveAll(x => x == null); // the test's trains, listed by Enlist
            }
        }

        /// <summary>Whether the test world makes terrain colliders (the game's scene doesn't; docs/CrashV2.md 5).</summary>
        private static bool WorldColliders = true;

        /// <summary>Runs a check in a world without terrain colliders, as in the game.</summary>
        private static string WithoutColliders(Func<string> test)
        {
            bool was = WorldColliders;
            WorldColliders = false;
            try { return test(); }
            finally { WorldColliders = was; }
        }

        private static string TestOval(TestWorld t)
        {
            t.BuildOval();
            int segments = t.Network.Segments.Count, joints = t.Network.Joints.Count, open = t.OpenSides();
            return segments == 8 && joints == 8 && open == 0 ? null : $"{segments} segments, {joints} joints, {open} open sides";
        }

        private static string TestJointLevels(TestWorld t)
        {
            // Two straights end to end on columns 1 voxel apart in height: the ends share a tile edge but not a level.
            t.Block.SetHeight(24, 4, 3);
            t.Block.SetHeight(24, 5, 4);
            t.Block.Rebuild();
            t.Place("Track_Straight", 24, 4, 0);
            t.Place("Track_Straight", 24, 5, 0);
            if (t.OpenSides() != 4) return $"across a 1-voxel step: {t.OpenSides()} open sides, expected 4";

            t.Block.SetHeight(26, 4, 3);
            t.Block.SetHeight(26, 5, 3);
            t.Block.Rebuild();
            GameObject low = t.Place("Track_Straight", 26, 4, 0);
            t.Place("Track_Straight", 26, 5, 0);
            if (t.OpenSides() != 6) return $"at equal heights: {t.OpenSides()} open sides in all, expected 6";

            // Placed track keeps its level when the ground under it changes.
            float y = low.transform.position.y;
            t.Block.SetHeight(26, 4, 1);
            t.Block.Rebuild();
            return Mathf.Abs(low.transform.position.y - y) < 0.001f ? null : "the track followed the ground down";
        }

        private static readonly string[] SamplePieces =
        {
            "Track_Straight", "Track_Long", "Track_Curve", "Track_CurveWide", "Track_Ramp",
            "Track_Switch_R", "Track_Switch_L", "Track_Junction_R", "Track_Junction_L", "Track_Crossing",
            "Track_Crossover_R", "Track_Crossover_L", "Track_Scissors",
        };

        /// <summary>
        /// Snap candidates per open end. Candidates covering the same joints count once, so symmetric pieces give
        /// fewer than their ends: the crossing 1 (all four ways are the same piece), a crossover 2 (it is itself
        /// turned 180°).
        /// </summary>
        private static int ExpectedCandidates(string name) =>
            name.StartsWith("Track_Switch") || name.StartsWith("Track_Junction") ? 3 :
            name == "Track_Crossing" ? 1 :
            name.Contains("Curve") || name.Contains("Ramp") || name.StartsWith("Track_Crossover") || name == "Track_Scissors" ? 2 : 1;

        private static string TestSnapCandidates(TestWorld t)
        {
            var candidates = new List<TrackSnap.Candidate>();
            foreach (int level in new[] { 0, 2, 3 })
            for (int heading = 0; heading < 4; heading++)
            {
                VoxelPlaceable straight = Load("Track_Straight").GetComponent<VoxelPlaceable>();
                GameObject stub = t.Block.PlaceTrack(straight, 16, 16, heading, level);
                if (stub == null) return $"couldn't place the first straight at level {level}";
                Vector2Int ahead = VoxelPlaceable.RotateCell(Vector2Int.up, heading);
                OpenEnd open = default;
                foreach (OpenEnd e in t.Network.OpenEnds)
                    if (e.dir == ahead) open = e;
                if (open.joint == null || open.level != level || t.Network.OpenEnds.Count != 2)
                    return $"heading {heading} level {level}: no open end ahead among {t.Network.OpenEnds.Count}";

                foreach (string name in SamplePieces)
                {
                    VoxelPlaceable piece = Load(name).GetComponent<VoxelPlaceable>();
                    // Switches go only on the ground (level 2 here); plain pieces are tried in a tunnel and raised.
                    if (TrackPlacement.IsSwitch(piece) != (level == 2)) continue;
                    TrackSnap.Candidates(piece, open, candidates);
                    int expected = ExpectedCandidates(name);
                    if (candidates.Count != expected) return $"{name}: {candidates.Count} candidates, expected {expected}";
                    foreach (TrackSnap.Candidate c in candidates)
                    {
                        GameObject go = t.Block.PlaceTrack(piece, c.pivot.x, c.pivot.y, c.rotation, c.level);
                        if (go == null)
                        {
                            t.Block.CanPlaceTrack(piece, c.pivot.x, c.pivot.y, c.rotation, c.level, out string why);
                            return $"{name} heading {heading} level {level}: couldn't place at {c.pivot} r{c.rotation} L{c.level}: {why}";
                        }
                        Vector3Int key = open.joint.Key;
                        bool joined = false;
                        foreach (Joint j in t.Network.Joints)
                            if (j.Key == key) joined = !j.IsOpen(1) && !j.IsOpen(-1);
                        if (!joined) return $"{name} heading {heading} level {level} end {c.endIndex}: the joint stayed open";
                        t.Block.RemoveObject(go);
                        t.Block.Fill(2); // fill in any cutting it dug
                        t.Block.Rebuild();
                        // The network rebuilt, so take the open end again.
                        foreach (OpenEnd e in t.Network.OpenEnds)
                            if (e.dir == ahead) open = e;
                    }
                }
                t.Block.RemoveObject(stub);
            }
            return null;
        }

        /// <summary>
        /// On the flat world (height 2): a hill 4 voxels up at x 4..9, a valley down to 0 at x 12..19, a lake with
        /// its bed at 0 and water at 2 at x 22..27 (all at z 20..27), and a 1-voxel hump on (2, 2).
        /// </summary>
        private static void Landscape(TestWorld t)
        {
            for (int z = 20; z < 28; z++)
            {
                for (int x = 4; x < 10; x++) t.Block.SetHeight(x, z, 6);
                for (int x = 12; x < 20; x++) t.Block.SetHeight(x, z, 0);
                for (int x = 22; x < 28; x++) { t.Block.SetHeight(x, z, 0); t.Block.SetWater(x, z, 2); }
            }
            t.Block.SetHeight(2, 2, 3);
            t.Block.Rebuild();
        }

        private static string TestTileClasses(TestWorld t)
        {
            Landscape(t);
            VoxelPlaceable straight = Load("Track_Straight").GetComponent<VoxelPlaceable>();
            var tiles = new List<TrackTile>();
            var cases = new (string where, int x, int z, int level, bool autoCut, TrackTileClass expected)[]
            {
                ("flat", 10, 10, 2, true, TrackTileClass.Ground),
                ("above flat", 10, 10, 3, true, TrackTileClass.Raised),
                ("valley", 15, 23, 2, true, TrackTileClass.Raised),
                ("lake at the water level", 25, 23, 2, true, TrackTileClass.Raised),
                ("lake below the water", 25, 23, 1, true, TrackTileClass.Blocked),
                ("deep in the hill", 6, 23, 2, true, TrackTileClass.Tunnel),
                ("thin cover", 6, 23, 5, true, TrackTileClass.Cut),
                ("hump", 2, 2, 2, true, TrackTileClass.Cut),
                ("hump without auto-cut", 2, 2, 2, false, TrackTileClass.Blocked),
            };
            foreach (var c in cases)
            {
                bool ok = TrackPlacement.Evaluate(t.Block, straight, c.x, c.z, 0, c.level, c.autoCut, tiles, out string why);
                if (tiles.Count != 1 || tiles[0].type != c.expected)
                    return $"{c.where}: {(tiles.Count > 0 ? tiles[0].type.ToString() : "no tile")}, expected {c.expected}";
                if (ok == (c.expected == TrackTileClass.Blocked)) return $"{c.where}: passed = {ok} ({why})";
            }

            if (t.Block.CanPlaceTrack(straight, 2, 2, 0, 2, false, out string reason) || reason != "Ground in the way")
                return $"hump without auto-cut: '{reason}'";
            GameObject cut = t.Block.PlaceTrack(straight, 2, 2, 0, 2);
            return cut != null && t.Block.GetHeight(2, 2) == 2 && t.Block.IsFlat(2, 2)
                ? null
                : $"the hump wasn't dug flat ({t.Block.GetHeight(2, 2)})";
        }

        private static string TestPieceRules(TestWorld t)
        {
            Landscape(t);
            VoxelPlaceable straight = Load("Track_Straight").GetComponent<VoxelPlaceable>();
            VoxelPlaceable longPiece = Load("Track_Long").GetComponent<VoxelPlaceable>();
            if (t.Block.CanPlaceTrack(longPiece, 6, 17, 0, 2, out string reason) ||
                reason != "Tunnel must start at a piece end")
                return $"a long piece half in the hill: '{reason}'";

            if (t.Block.PlaceTrack(straight, 10, 10, 0, 2) == null) return "couldn't lay the lower track";
            if (t.Block.CanPlaceTrack(straight, 10, 10, 1, 3, out reason) || reason != "Track in the way")
                return $"crossing 1 level up: '{reason}'";
            GameObject over = t.Block.PlaceTrack(straight, 10, 10, 1, 4);
            if (over == null) return "couldn't cross 2 levels up";
            if (t.Network.Segments.Count != 2) return $"{t.Network.Segments.Count} segments";
            t.Block.RemoveObject(over);
            if (t.Network.Segments.Count != 1) return "removing the upper track removed the wrong one";

            VoxelPlaceable tree = AssetDatabase.LoadAssetAtPath<VoxelPlaceable>($"{VoxelSamplePlaceables.Folder}/Tree.prefab");
            if (!t.Block.CanPlace(tree, 6, 23, VoxelSlot.Center, 0, out reason)) return $"tree on the hill: '{reason}'";
            GameObject tunnel = t.Block.PlaceTrack(straight, 6, 23, 0, 2);
            if (tunnel == null) return "couldn't lay a tunnel";
            if (t.Block.GetHeight(6, 23) != 6) return "the tunnel dug into the hill";
            GameObject planted = t.Block.PlaceObject(tree, 6, 23, VoxelSlot.Center);
            if (planted == null) return "couldn't plant a tree above the tunnel";
            if (t.Block.GetObject(6, 23, VoxelSlot.Center) != planted) return "the slot doesn't show the tree";
            return null;
        }

        private static string TestStructures(TestWorld t)
        {
            Landscape(t);
            var structures = t.Root.AddComponent<TrackStructures>();
            var so = new SerializedObject(structures);
            so.FindProperty("portalPrefab").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<GameObject>(VoxelSampleTracks.PortalPath);
            so.ApplyModifiedPropertiesWithoutUndo();

            // A bridge over the valley (x 12..19, 2 deep): a long straight, then 1-tile straights.
            var deck = new List<GameObject> { t.PlaceAt("Track_Long", 12, 23, 1, 2) };
            for (int x = 16; x < 20; x++) deck.Add(t.PlaceAt("Track_Straight", x, 23, 1, 2));
            structures.Refresh();
            var piers = new List<int>();
            int abutments = 0;
            foreach (GameObject piece in deck)
            {
                TrackStructures.Built built = structures.Get(piece);
                if (built == null || built.Mesh == null) return $"{piece.name}: nothing built";
                foreach (TrackStructures.Support step in built.Steps)
                    if (step != TrackStructures.Support.Bridge) return $"{piece.name}: a step is {step}";
                foreach (Vector2Int pier in built.Piers) piers.Add(pier.x);
                abutments += built.Abutments;
            }
            piers.Sort();
            if (string.Join(",", piers) != "13,15,17,19") return $"piers at x {string.Join(",", piers)}";
            if (abutments != 2) return $"{abutments} abutments";

            int builds = structures.BuildCount;
            structures.Refresh();
            if (structures.BuildCount != builds) return "supports were rebuilt although nothing changed";

            t.PlaceAt("Track_Straight", 15, 23, 0, 0); // a track on the valley floor under the bridge
            structures.Refresh();
            if (structures.Get(deck[0]).Piers.Contains(new Vector2Int(15, 23))) return "a pier stands on the lower track";

            GameObject bank = t.PlaceAt("Track_Straight", 10, 10, 0, 3);
            structures.Refresh();
            foreach (TrackStructures.Support step in structures.Get(bank).Steps)
                if (step != TrackStructures.Support.Embankment) return $"1 voxel above the ground: {step}";

            // A tunnel through the hill (x 4..9): portals at both ends, none at an end inside it.
            for (int x = 2; x < 7; x++) t.PlaceAt("Track_Straight", x, 25, 1, 2);
            structures.Refresh();
            if (structures.PortalCount != 1) return $"a tunnel ending in the hill: {structures.PortalCount} portals";
            for (int x = 7; x < 12; x++) t.PlaceAt("Track_Straight", x, 25, 1, 2);
            structures.Refresh();
            return structures.PortalCount == 2 ? null : $"through the hill: {structures.PortalCount} portals";
        }

        private static string TestRamp(TestWorld t)
        {
            // Along +Z: a straight on the ground (level 2), the ramp, and a straight a voxel up.
            t.PlaceAt("Track_Straight", 24, 3, 0, 2);
            GameObject ramp = t.PlaceAt("Track_Ramp", 24, 4, 0, 2);
            t.PlaceAt("Track_Straight", 24, 8, 0, 3);
            if (t.OpenSides() != 2) return $"{t.OpenSides()} open sides";
            Segment climb = null, first = null;
            foreach (Segment s in t.Network.Segments)
            {
                if (s.Instance == ramp) climb = s;
                else if (s.Instance.transform.position.y < 2.5f) first = s;
            }
            if (climb.Joints[0].Level != 2 || climb.Joints[1].Level != 3)
                return $"ramp joints at levels {climb.Joints[0].Level} and {climb.Joints[1].Level}";

            var pos = new TrackPosition { Segment = first, S = 0.5f, Dir = 1 };
            float from = pos.Position.y;
            t.Network.Advance(ref pos, 2.5f);
            float half = pos.Position.y - from;
            t.Network.Advance(ref pos, 2.5f);
            float whole = pos.Position.y - from;
            if (Mathf.Abs(half - 0.5f) > 0.001f || Mathf.Abs(whole - 1f) > 0.001f) return $"rose {half} half way, {whole} in all";

            // Where the ramp runs over a lower track, the nearest point is the one nearest in height too.
            t.PlaceAt("Track_Ramp", 10, 10, 0, 4);
            t.PlaceAt("Track_Straight", 10, 12, 1, 2);
            var high = new Vector3(10.5f, 4.6f, 12.5f);
            if (!t.Network.TryGetNearest(t.World.transform.TransformPoint(high), 0.5f, out TrackPosition on) ||
                on.Position.y < 4f) return "the nearest point to the ramp was on the track under it";
            if (!t.Network.TryGetNearest(t.World.transform.TransformPoint(new Vector3(10.5f, 2.1f, 12.5f)), 0.5f, out on) ||
                on.Position.y > 2.5f) return "the nearest point to the lower track was on the ramp";
            return null;
        }

        private static string TestElectrify(TestWorld t)
        {
            GameObject wired = t.PlaceAt("Track_Straight", 24, 4, 0, 2);
            GameObject plain = t.PlaceAt("Track_Straight", 24, 5, 0, 2);
            if (!t.Block.SetTrackFlags(wired, VoxelTerrain.ElectrifiedFlag)) return "couldn't set the flag";

            string State()
            {
                t.Block.MarkOccupancyDirty(); // a full network rebuild
                string s = "";
                foreach (Segment segment in t.Network.Segments)
                    if (segment.Instance == wired) s += $"wired {segment.Electrified} {t.Block.GetTrackFlags(wired)};";
                foreach (Segment segment in t.Network.Segments)
                    if (segment.Instance == plain) s += $"plain {segment.Electrified} {t.Block.GetTrackFlags(plain)}";
                return s;
            }

            if (State() != "wired True 1;plain False 0") return State();
            int version = t.Network.Version;
            t.Block.SetTrackFlags(wired, 0);
            t.Network.EnsureBuilt();
            if (t.Network.Version == version) return "stripping didn't update the network";
            return State() == "wired False 0;plain False 0" ? null : State();
        }

        private static string TestPick(TestWorld t)
        {
            var line = new List<GameObject>();
            for (int z = 4; z < 9; z++) line.Add(t.PlaceAt("Track_Straight", 24, z, 0, 2));
            // Looking along the line from either end and from the side, at points on each middle piece.
            var eyes = new[] { new Vector3(24.5f, 12f, -8f), new Vector3(24.5f, 12f, 22f), new Vector3(10f, 14f, 3f),
                               new Vector3(24.51f, 30f, 6.48f) };
            for (int i = 1; i < 4; i++)
            foreach (float off in new[] { 0.2f, 0.5f, 0.8f })
            foreach (Vector3 eye in eyes)
            {
                var target = new Vector3(24.5f, 2.15f, 4 + i + off);
                if (!t.Network.PickSegment(new Ray(eye, (target - eye).normalized), out Segment picked))
                    return $"nothing picked at {target} from {eye}";
                if (picked.Instance != line[i]) return $"pointing at piece {i} ({off}) from {eye} picked another";
            }
            // A track behind and below another along the ray doesn't win over the nearer one.
            GameObject upper = t.PlaceAt("Track_Straight", 10, 10, 1, 5);
            t.PlaceAt("Track_Straight", 10, 13, 1, 2);
            var aim = new Vector3(10.5f, 5.15f, 10.5f);
            var from = aim + (aim - new Vector3(10.5f, 2.15f, 13.5f)) * 3f;
            return t.Network.PickSegment(new Ray(from, (aim - from).normalized), out Segment front) && front.Instance == upper
                ? null
                : "the track behind won";
        }

        private static string TestGroundEdits(TestWorld t)
        {
            Landscape(t);
            VoxelHit Top(int x, int z) => new VoxelHit { column = new Vector2Int(x, z), isTop = true, edge = -1, quad = -1 };
            VoxelHit Edge(int x, int z) { VoxelHit h = Top(x, z); h.edge = 0; return h; }

            string Refused(string what, bool changed, int x, int z, int height)
            {
                if (changed) return $"{what}: the edit went through";
                if (VoxelTerrain.LastEditRefusal != "Track in the way")
                    return $"{what}: reason '{VoxelTerrain.LastEditRefusal}'";
                return t.Block.GetHeight(x, z) == height && !t.Block.HasWater(x, z) ? null : $"{what}: something changed";
            }

            t.PlaceAt("Track_Straight", 10, 10, 0, 2); // ground track
            string problem = Refused("raising into ground track", t.Block.TryAddVoxel(Top(10, 10)), 10, 10, 2) ??
                             Refused("sloping into ground track", t.Block.TryAddVoxel(Edge(10, 10)), 10, 10, 2) ??
                             Refused("water on ground track", t.Block.TryAddWater(Top(10, 10)), 10, 10, 2) ??
                             Refused("flooding ground track", t.Block.FloodWater(10, 10, 3, 100000), 10, 10, 2);
            if (problem != null) return problem;
            if (!t.Block.TryRemoveVoxel(Top(10, 10)) || t.Block.GetHeight(10, 10) != 1) return "couldn't dig under ground track";

            t.PlaceAt("Track_Straight", 10, 14, 0, 4); // a bridge 2 up
            if (!t.Block.TryAddVoxel(Top(10, 14)) || !t.Block.TryAddVoxel(Top(10, 14))) return "couldn't fill up to a bridge";
            problem = Refused("raising into a bridge deck", t.Block.TryAddVoxel(Top(10, 14)), 10, 14, 4);
            if (problem != null) return problem;

            t.PlaceAt("Track_Straight", 6, 23, 0, 2); // a tunnel under the hill (height 6)
            for (int i = 0; i < 2; i++)
                if (!t.Block.TryRemoveVoxel(Top(6, 23))) return "couldn't lower the hill to the minimum cover";
            problem = Refused("leaving 1 voxel over a tunnel", t.Block.TryRemoveVoxel(Top(6, 23)), 6, 23, 4);
            if (problem != null) return problem;

            if (!t.Block.TryAddVoxel(Top(12, 10)) || VoxelTerrain.LastEditRefusal != null) return "an edit away from track failed";
            return null;
        }

        private static string TestPoleSpacing(TestWorld t)
        {
            var structures = t.Root.AddComponent<TrackStructures>();
            var line = new List<GameObject>();
            for (int i = 0; i < 5; i++) line.Add(t.PlaceAt("Track_Long", 24, 4 + i * 4, 0, 2)); // z 4..23
            foreach (GameObject piece in line) t.Block.SetTrackFlags(piece, VoxelTerrain.ElectrifiedFlag);
            structures.Refresh();
            var masts = new List<int>();
            foreach (GameObject piece in line)
                if (structures.Get(piece) != null)
                    foreach (Vector2Int column in structures.Get(piece).Masts) masts.Add(column.y);
            masts.Sort();
            // Every 4th tile, and one more near the far end so the wire doesn't hang out past the last pole.
            return string.Join(",", masts) == "4,8,12,16,20,22" ? null : $"poles at z {string.Join(",", masts)}";
        }

        private static string TestRemove(TestWorld t)
        {
            t.BuildOval();
            Segment removed = t.SegmentAt(13, 14);
            Segment kept = t.SegmentAt(10, 12);
            t.Block.RemoveObject(13, 14, VoxelSlot.Center);
            int open = t.OpenSides();
            if (open != 2) return $"{open} open sides";
            if (t.Network.Segments.Count != 7) return $"{t.Network.Segments.Count} segments";
            if (removed.IsValid) return "the removed piece's segment is still valid";
            if (!kept.IsValid || t.SegmentAt(10, 12) != kept) return "a kept piece didn't keep its segment object";
            return null;
        }

        private static string TestAdvance(TestWorld t)
        {
            t.BuildOval();
            float total = 0f;
            foreach (Segment s in t.Network.Segments) total += s.Length;
            foreach (int dir in new[] { 1, -1 })
            {
                var pos = new TrackPosition { Segment = t.SegmentAt(10, 12), S = 1.3f, Dir = dir };
                Vector3 start = pos.Position;
                Segment segment = pos.Segment;
                float moved = t.Network.Advance(ref pos, total);
                if (Mathf.Abs(moved - total) > 0.001f) return $"moved {moved} of {total}";
                if (pos.Segment != segment || pos.Dir != dir || Mathf.Abs(pos.S - 1.3f) > 0.001f ||
                    Vector3.Distance(pos.Position, start) > 0.001f)
                    return $"dir {dir}: ended {Vector3.Distance(pos.Position, start)} from the start (s {pos.S})";

                // And it never jumps: small steps round the oval stay small in the world.
                Vector3 last = pos.Position;
                for (int i = 0; i < 400; i++)
                {
                    t.Network.Advance(ref pos, total / 400f);
                    if (Vector3.Distance(pos.Position, last) > total / 400f + 0.001f) return $"jump at step {i}";
                    last = pos.Position;
                }
            }
            return null;
        }

        private static string TestDistanceToEnd(TestWorld t)
        {
            t.BuildOval();
            var onOval = new TrackPosition { Segment = t.SegmentAt(10, 12), S = 1f, Dir = 1 };
            if (t.Network.TryDistanceToEnd(onOval, RailNetwork.MaxSearchDistance, out float found))
                return $"found an end {found} away on the oval";

            t.Place("Track_Long", 24, 4, 0);   // z 4..7
            t.Place("Track_Straight", 24, 8, 0);
            if (t.OpenSides() != 2) return $"the line and the oval have {t.OpenSides()} open sides";
            var pos = new TrackPosition { Segment = t.SegmentAt(24, 4), S = 0.5f, Dir = 1 };
            if (!t.Network.TryDistanceToEnd(pos, RailNetwork.MaxSearchDistance, out float ahead) || Mathf.Abs(ahead - 4.5f) > 0.001f)
                return $"ahead {ahead}, expected 4.5";
            if (!t.Network.TryDistanceToEnd(pos.Reversed, RailNetwork.MaxSearchDistance, out float back) || Mathf.Abs(back - 0.5f) > 0.001f)
                return $"behind {back}, expected 0.5";
            float moved = t.Network.Advance(ref pos, 100f);
            return Mathf.Abs(moved - 4.5f) < 0.001f ? null : $"Advance past the end moved {moved}";
        }

        private static string TestDistanceTo(TestWorld t)
        {
            t.Place("Track_Long", 24, 4, 0);
            t.Place("Track_Straight", 24, 8, 0);
            Segment first = t.SegmentAt(24, 4), last = t.SegmentAt(24, 8);
            var pos = new TrackPosition { Segment = first, S = 2f, Dir = 1 };
            if (!t.Network.TryDistanceTo(pos, last, 0.5f, 100f, out float d) || Mathf.Abs(d - 2.5f) > 0.001f)
                return $"to the next piece: {d}, expected 2.5";
            if (t.Network.TryDistanceTo(pos, first, 1f, 100f, out _)) return "found a point behind on a dead-end line";
            if (!t.Network.TryDistanceTo(pos.Reversed, first, 1f, 100f, out d) || Mathf.Abs(d - 1f) > 0.001f)
                return $"reversed: {d}, expected 1";

            t.BuildOval();
            float total = 0f;
            foreach (Segment s in t.Network.Segments)
                if (s != first && s != last) total += s.Length;
            Segment oval = t.SegmentAt(10, 12);
            var onOval = new TrackPosition { Segment = oval, S = 2f, Dir = 1 };
            if (!t.Network.TryDistanceTo(onOval, oval, 1f, RailNetwork.MaxSearchDistance, out d) || Mathf.Abs(d - (total - 1f)) > 0.001f)
                return $"just behind on the oval: {d}, expected {total - 1f}";
            return t.Network.TryDistanceTo(onOval, first, 1f, RailNetwork.MaxSearchDistance, out _)
                ? "found the separate line from the oval"
                : null;
        }

        #endregion

        #region Trains

        private static RollingStock Vehicle(string path)
        {
            var stock = AssetDatabase.LoadAssetAtPath<RollingStock>(path);
            if (stock == null) throw new Exception($"{path} has no RollingStock (run Create Sample Trains)");
            return stock;
        }

        private static RollingStock Flatbed => Vehicle(VoxelSampleRollingStock.FlatbedPath);

        /// <summary>A diesel under the test world with its front bogie at <paramref name="front"/>, its engine
        /// started unless said otherwise.</summary>
        private static TrainController PlaceTrain(TestWorld t, TrackPosition front, bool start = true)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<TrainController>(VoxelSampleEngines.DieselPath);
            if (prefab == null) throw new Exception("the diesel not found (run Create Sample Trains)");
            TrainController train = Object.Instantiate(prefab, t.Root.transform);
            train.Init(t.Network, front);
            if (start) train.StartEngine();
            Enlist(train);
            return train;
        }

        /// <summary>
        /// Lists a test train in <see cref="TrainController.All"/> as OnEnable would in Play mode, so line edits and
        /// line removal reach it. Removed again when its world is destroyed.
        /// </summary>
        private static void Enlist(TrainController train)
        {
            if (!TrainController.All.Contains(train)) TrainController.All.Add(train);
        }

        private static void AddCars(TrainController train, int count)
        {
            for (int i = 0; i < count; i++)
                if (train.AddCar(Flatbed) == null)
                {
                    train.CanAddCar(Flatbed, out string reason);
                    throw new Exception($"couldn't add car {i + 1}: {reason}");
                }
        }

        /// <summary>A dead-end straight along +Z, 20 tiles long (x = 24, z = 4 .. 23).</summary>
        private static void BuildLine(TestWorld t)
        {
            for (int i = 0; i < 5; i++) t.Place("Track_Long", 24, 4 + i * 4, 0);
        }

        private static string TestConsistOffsets(TestWorld t)
        {
            t.BuildOval();
            TrainController train = PlaceTrain(t, new TrackPosition { Segment = t.SegmentAt(10, 12), S = 1f, Dir = 1 });
            AddCars(train, 2);
            float[] expected = { 0f, 1f, 2.25f, 3.25f, 4.5f, 5.5f };
            IReadOnlyList<float> got = train.BogieOffsets;
            if (got.Count != expected.Length) return $"{got.Count} bogies";
            for (int i = 0; i < expected.Length; i++)
                if (Mathf.Abs(got[i] - expected[i]) > 0.001f) return $"bogie {i} at {got[i]}, expected {expected[i]}";
            return Mathf.Abs(train.Span - 5.5f) < 0.001f ? null : $"span {train.Span}";
        }

        private static string TestCarsFollow(TestWorld t)
        {
            t.BuildOval();
            TrainController train = PlaceTrain(t, new TrackPosition { Segment = t.SegmentAt(10, 12), S = 1f, Dir = 1 });
            AddCars(train, 2);
            Vector3 start = train.Front.Position;
            for (int i = 0; i < 1500; i++)
            {
                train.Tick(0.02f);
                if (i % 50 != 49) continue;
                string problem = CheckOnTrack(t, train);
                if (problem != null) return $"after {(i + 1) * 0.02f:0} s: {problem}";
            }
            return Vector3.Distance(train.Front.Position, start) > 0.5f ? null : "the train didn't move";
        }

        /// <summary>Every bogie within 0.001 tile of the track, neighbouring vehicle centres a length apart along it,
        /// and every model midway between its bogies.</summary>
        private static string CheckOnTrack(TestWorld t, TrainController train)
        {
            IReadOnlyList<float> offsets = train.BogieOffsets;
            foreach (float offset in offsets)
            {
                TrackPosition bogie = TrainController.BogiePosition(t.Network, train.Front, offset, out float reach);
                if (reach < offset - 0.001f) return $"the bogie {offset} back has no track";
                if (!t.Network.TryGetNearest(bogie.Position, 0.5f, out TrackPosition on, bogie.Forward) ||
                    Vector3.Distance(on.Position, bogie.Position) > 0.001f)
                    return $"the bogie {offset} back is off the track";
            }

            var centres = new TrackPosition[train.Vehicles.Count];
            for (int i = 0; i < centres.Length; i++)
            {
                // The sample vehicles' bogies are 1 apart and don't overlap, so they pair up in order.
                float a = offsets[2 * i], b = offsets[2 * i + 1];
                centres[i] = TrainController.BogiePosition(t.Network, train.Front, (a + b) * 0.5f, out _);
                Vector3 pa = TrainController.BogiePosition(t.Network, train.Front, a, out _).Position;
                Vector3 pb = TrainController.BogiePosition(t.Network, train.Front, b, out _).Position;
                bool found = false;
                foreach (RollingStock v in train.Vehicles)
                    found |= Vector3.Distance(v.transform.position, (pa + pb) * 0.5f) < 0.001f;
                if (!found) return $"no model midway between the bogies {a} and {b} back";
            }
            for (int i = 0; i + 1 < centres.Length; i++)
            {
                // centres[i] heads backwards, towards the next vehicle.
                if (!t.Network.TryDistanceTo(centres[i], centres[i + 1].Segment, centres[i + 1].S, 100f, out float apart) ||
                    Mathf.Abs(apart - 2.25f) > 0.01f)
                    return $"vehicles {i} and {i + 1} are {apart} apart";
            }
            return null;
        }

        private static string TestNoRoomBehind(TestWorld t)
        {
            t.Place("Track_Long", 24, 4, 0); // z 4..7, 4 tiles
            TrainController train = PlaceTrain(t, new TrackPosition { Segment = t.SegmentAt(24, 4), S = 2.5f, Dir = 1 });
            if (train.CanAddCar(Flatbed, out string reason)) return "there was room";
            if (reason != "No track behind the train") return $"reason '{reason}'";
            return train.AddCar(Flatbed) == null && train.CarCount == 0 ? null : "a car was added anyway";
        }

        private static string TestPushPull(TestWorld t)
        {
            BuildLine(t);
            TrainController train = PlaceTrain(t, new TrackPosition { Segment = t.SegmentAt(24, 12), S = 1.5f, Dir = 1 });
            AddCars(train, 2);
            var before = new List<RollingStock>(train.Vehicles);
            Vector3 heading = train.Front.Forward;
            bool reversed = false;
            for (int i = 0; i < 3000 && !reversed; i++)
            {
                train.Tick(0.02f);
                reversed = Vector3.Dot(train.Front.Forward, heading) < 0f;
            }
            if (!reversed) return "never reversed";
            for (int i = 0; i < 100; i++) train.Tick(0.02f);

            for (int i = 0; i < before.Count; i++)
                if (train.Vehicles[i] != before[i]) return "the vehicle order changed";
            Vector3 travel = train.Front.Forward;
            float engineAlong = Vector3.Dot(train.Engine.transform.position, travel);
            for (int i = 1; i < train.Vehicles.Count; i++)
                if (Vector3.Dot(train.Vehicles[i].transform.position, travel) <= engineAlong)
                    return $"car {i} isn't ahead of the engine";
            if (Vector3.Dot(train.Engine.transform.forward, travel) > -0.99f) return "the engine faces the way it travels";
            if (train.State == TrainState.Derailed) return "derailed";
            return CheckOnTrack(t, train);
        }

        private static string TestRemoveMiddleCar(TestWorld t)
        {
            t.BuildOval();
            TrainController train = PlaceTrain(t, new TrackPosition { Segment = t.SegmentAt(10, 12), S = 1f, Dir = 1 });
            AddCars(train, 2);
            RollingStock rear = train.Vehicles[2];
            if (!train.RemoveCar(1)) return "RemoveCar refused";
            if (train.CarCount != 1 || train.Vehicles[1] != rear) return $"{train.CarCount} cars, or the wrong one left";
            if (Mathf.Abs(train.Span - 3.25f) > 0.001f) return $"span {train.Span}";
            train.Tick(0.02f);
            if (train.State == TrainState.Derailed) return "derailed";
            return CheckOnTrack(t, train);
        }

        private static string TestEngine(TestWorld t)
        {
            t.BuildOval();
            TrainController train = PlaceTrain(t, new TrackPosition { Segment = t.SegmentAt(10, 12), S = 1f, Dir = 1 },
                                               start: false);
            Vector3 placed = train.Front.Position;
            for (int i = 0; i < 100; i++) train.Tick(0.02f);
            if (train.EngineRunning || train.Speed != 0f || Vector3.Distance(train.Front.Position, placed) > 0.001f)
                return "a new train didn't stand still";

            train.StartEngine();
            for (int i = 0; i < 200; i++) train.Tick(0.02f);
            // On the oval's 2.5-tile curves the speed limit is 2 tiles/s (docs/RailNetwork.md section 11).
            if (train.Speed < 1.9f || train.Speed > 2.001f) return $"speed {train.Speed} 4 s after starting";

            train.StopEngine();
            train.Tick(0.02f);
            if (train.Speed <= 0f) return "stopped dead instead of braking";
            for (int i = 0; i < 200; i++) train.Tick(0.02f);
            Vector3 halted = train.Front.Position;
            for (int i = 0; i < 100; i++) train.Tick(0.02f);
            if (train.Speed != 0f || Vector3.Distance(train.Front.Position, halted) > 0.001f) return "didn't stay halted";
            return CheckOnTrack(t, train);
        }

        /// <summary>The dead-end line of <see cref="BuildLine"/> with the first <paramref name="wired"/> pieces
        /// electrified; returns all five.</summary>
        private static List<GameObject> BuildWiredLine(TestWorld t, int wired)
        {
            var pieces = new List<GameObject>();
            for (int i = 0; i < 5; i++) pieces.Add(t.Place("Track_Long", 24, 4 + i * 4, 0));
            for (int i = 0; i < wired; i++) t.Block.SetTrackFlags(pieces[i], VoxelTerrain.ElectrifiedFlag);
            t.Network.EnsureBuilt();
            return pieces;
        }

        private static Segment SegmentOf(TestWorld t, GameObject piece)
        {
            foreach (Segment s in t.Network.Segments)
                if (s.Instance == piece) return s;
            throw new Exception($"no segment for {piece.name}");
        }

        private static TrainController PlaceElectric(TestWorld t, TrackPosition front)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<TrainController>(VoxelSampleEngines.ElectricPath);
            if (prefab == null) throw new Exception("the electric not found (run Create Sample Trains)");
            TrainController train = Object.Instantiate(prefab, t.Root.transform);
            train.Init(t.Network, front);
            train.StartEngine();
            Enlist(train);
            return train;
        }

        private static string TestElectricPlacement(TestWorld t)
        {
            List<GameObject> pieces = BuildWiredLine(t, 3);
            RollingStock electric = Vehicle(VoxelSampleEngines.ElectricPath);
            RollingStock diesel = Vehicle(VoxelSampleEngines.DieselPath);
            if (electric.traction != TractionKind.Electric) return "the E60 isn't electric";

            var wired = new TrackPosition { Segment = SegmentOf(t, pieces[1]), S = 2f, Dir = 1 };
            var plain = new TrackPosition { Segment = SegmentOf(t, pieces[4]), S = 2f, Dir = 1 };
            // Front bogie on plain track, rear one still under the wires.
            TrackPosition across = new TrackPosition { Segment = SegmentOf(t, pieces[3]), S = 0.5f, Dir = 1 };
            if (!TrainTool.HasWiresFor(t.Network, wired, electric)) return "refused under wires";
            if (TrainTool.HasWiresFor(t.Network, plain, electric)) return "allowed on plain track";
            if (TrainTool.HasWiresFor(t.Network, across, electric)) return "allowed half off the wires";
            return TrainTool.HasWiresFor(t.Network, plain, diesel) ? null : "refused a diesel on plain track";
        }

        private static string TestElectricStaysUnderWires(TestWorld t)
        {
            List<GameObject> pieces = BuildWiredLine(t, 3);
            TrainController train = PlaceElectric(t,
                new TrackPosition { Segment = SegmentOf(t, pieces[1]), S = 1f, Dir = 1 });
            Vector3 heading = train.Front.Forward;
            bool reversed = false;
            for (int i = 0; i < 4000; i++)
            {
                train.Tick(0.02f);
                if (train.State == TrainState.NoPower) return "lost power";
                if (!train.Front.Segment.Electrified) return "ran past the end of the wires";
                reversed |= Vector3.Dot(train.Front.Forward, heading) < 0f;
            }
            return reversed ? null : "never turned back at the end of the wires";
        }

        private static string TestElectricNoPower(TestWorld t)
        {
            List<GameObject> pieces = BuildWiredLine(t, 5);
            TrainController train = PlaceElectric(t,
                new TrackPosition { Segment = SegmentOf(t, pieces[1]), S = 1f, Dir = 1 });
            for (int i = 0; i < 75; i++) train.Tick(0.02f);
            if (train.Speed <= 0.5f) return $"didn't get going: speed {train.Speed}";

            foreach (GameObject piece in pieces) t.Block.SetTrackFlags(piece, 0);
            float speed = train.Speed;
            train.Tick(0.02f);
            if (train.State != TrainState.NoPower || !train.HasWarning) return $"state {train.State}";
            if (train.Speed <= 0f || train.Speed >= speed) return $"didn't coast: speed {speed} -> {train.Speed}";
            for (int i = 0; i < 500; i++) train.Tick(0.02f);
            if (train.Speed != 0f) return $"still rolling at {train.Speed}";
            Vector3 stopped = train.Front.Position;
            for (int i = 0; i < 200; i++) train.Tick(0.02f);
            if (Vector3.Distance(stopped, train.Front.Position) > 0.001f) return "moved without power";

            foreach (GameObject piece in pieces) t.Block.SetTrackFlags(piece, VoxelTerrain.ElectrifiedFlag);
            for (int i = 0; i < 100; i++) train.Tick(0.02f);
            if (train.State == TrainState.NoPower) return "no power after rewiring";
            return Vector3.Distance(stopped, train.Front.Position) > 0.1f ? null : "didn't start again";
        }

        #endregion
    }
}
