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
    /// Tools > Voxel Terrain > Brush Self-Test: checks the brush stroke, the area footprints and the in-game undo
    /// (docs/TerrainBrush.md section 11) on small flat worlds built in a temporary scene. Logs one
    /// "[BrushSelfTest] PASS/FAIL name" line per check and a summary. Run it with Play mode stopped.
    /// </summary>
    public static partial class BrushSelfTest
    {
        private static int passed, failed;

        [MenuItem("Tools/Voxel Terrain/Brush Self-Test")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[BrushSelfTest] Run it with Play mode stopped.");
                return;
            }
            passed = failed = 0;
            var oldCheck = VoxelTerrain.GroundEditCheck;
            VoxelTerrain.GroundEditCheck = null;

            Scene previous = SceneManager.GetActiveScene();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                // Phase 1
                Check("1.1 Flat column +1 -> 3", () => WithWorld(w => Flat(w, 1, 3)));
                Check("1.2 Flat column -1 -> 1", () => WithWorld(w => Flat(w, -1, 1)));
                Check("1.3 Slope +1 -> top, -1 -> bottom", () => WithWorld(Slope));
                Check("1.4 Edge stroke equals two edge clicks", () => WithWorld(EdgeStroke));
                Check("1.5 Wall press cuts its own column", () => WithWorld(WallCut));
                Check("1.6 Cancel restores the snapshot", () => WithWorld(CancelRestores));
                Check("1.7 Up and back keeps the water", () => WithWorld(WaterKept));
                Check("1.8 Raised column loses its water on commit", () => WithWorld(WaterLost));
                Check("1.9 Clamped at max height", () => WithWorld(MaxClamp));
                Check("1.10 Refused column stays", () => WithWorld(Refusal));
                Check("1.11 Water stroke", () => WithWorld(WaterStroke));
                Check("1.12 StepsFromPointer", StepsMath);
                // Phase 2
                Check("2.1 Square footprint, clipped at the corner", () => WithWorld(Squares));
                Check("2.2 3x3 relative +2 keeps the bumps", () => WithWorld(RelativeArea));
                Check("2.3 3x3 level flattens, then +1", () => WithWorld(LevelArea));
                Check("2.4 5x5 across a block border rebuilds both blocks", () => WithWorld(BorderArea, 2, 1));
                Check("2.5 Refusal on one of nine", () => WithWorld(AreaRefusal));
                Check("2.6 Outline counts", () => WithWorld(Outlines));
                Check("2.7 BrushSize setter", BrushSizeSetter);
                // Phase 3
                Check("3.1 Rect sizes", () => WithWorld(Rects));
                Check("3.2 10x6 rectangle +1 changes 60 columns", () => WithWorld(RectStroke));
                Check("3.3 40x40 rectangle touches 4 blocks", () => WithWorld(BigRect, 2, 2));
                // Phase 5
                Check("5.1 Undo twice, redo once", () => WithWorld(UndoRedo));
                Check("5.2 History keeps 20", () => WithWorld(HistoryCap));
                Check("5.3 Undo with a refused column", () => WithWorld(UndoRefused));
                RunSceneBrushChecks();
            }
            finally
            {
                VoxelTerrain.GroundEditCheck = oldCheck;
                SceneManager.SetActiveScene(previous);
                EditorSceneManager.CloseScene(scene, true);
            }

            string summary = $"[BrushSelfTest] {passed} passed, {failed} failed";
            if (failed == 0) Debug.Log(summary);
            else Debug.LogError(summary);
        }

        private static void Check(string name, Func<string> test)
        {
            string problem;
            try { problem = test(); }
            catch (Exception e) { problem = e.ToString(); }
            if (problem == null)
            {
                passed++;
                Debug.Log($"[BrushSelfTest] PASS {name}");
            }
            else
            {
                failed++;
                Debug.LogError($"[BrushSelfTest] FAIL {name}: {problem}");
            }
        }

        #region Harness

        private static string WithWorld(Func<VoxelWorld, string> test) => WithWorld(test, 1, 1);

        private static string WithWorld(Func<VoxelWorld, string> test, int blocksX, int blocksZ)
        {
            var root = new GameObject("BrushSelfTest World");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                var so = new SerializedObject(world);
                so.FindProperty("blockCount").vector2IntValue = new Vector2Int(blocksX, blocksZ);
                so.FindProperty("blockSize").intValue = 32;
                so.FindProperty("maxHeight").intValue = 8;
                so.FindProperty("voxelSize").floatValue = 1f;
                so.FindProperty("blockPrefab").objectReferenceValue = null;
                so.FindProperty("saveBlocks").boolValue = true;
                so.FindProperty("baseHeight").intValue = 2;
                so.FindProperty("heightRange").intValue = 0;
                so.FindProperty("generateLakes").boolValue = false;
                so.FindProperty("seaLevel").intValue = 0;
                so.FindProperty("vegetation.enabled").boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
                world.Generate();
                return test(world);
            }
            finally
            {
                VoxelTerrain.GroundEditCheck = null;
                Object.DestroyImmediate(root);
            }
        }

        internal static VoxelHit TopHit(VoxelTerrain b, int x, int z, int edge = -1)
        {
            Vector3 centre = (b.CornerWorld(x, z, 0) + b.CornerWorld(x, z, 1) + b.CornerWorld(x, z, 2) + b.CornerWorld(x, z, 3)) * 0.25f;
            return new VoxelHit { column = new Vector2Int(x, z), isTop = true, edge = edge, normal = Vector3Int.up, point = centre, quad = -1 };
        }

        internal static VoxelHit WallHit(VoxelTerrain b, int x, int z, Vector3Int normal, int layer)
        {
            Vector3 p = b.CornerWorld(x, z, 0);
            return new VoxelHit { column = new Vector2Int(x, z), normal = normal, layer = layer, edge = -1, point = p, quad = -1 };
        }

        internal static int[] Corners(VoxelTerrain b, int x, int z) =>
            new[] { b.GetCorner(x, z, 0), b.GetCorner(x, z, 1), b.GetCorner(x, z, 2), b.GetCorner(x, z, 3) };

        private static string Is(string what, int[] got, params int[] want)
        {
            for (int i = 0; i < 4; i++)
                if (got[i] != want[i]) return $"{what}: got {string.Join("/", got)}, wanted {string.Join("/", want)}";
            return null;
        }

        private static Vector2Int Col(VoxelTerrain b, int x, int z) => b.ColumnOrigin + new Vector2Int(x, z);

        private static VoxelBrushStroke Begin(VoxelWorld w, VoxelTerrain b, VoxelHit hit, IReadOnlyList<Vector2Int> cols,
            VoxelBrushStroke.Kind kind = VoxelBrushStroke.Kind.Ground, VoxelBrushStroke.Shape shape = VoxelBrushStroke.Shape.Relative)
            => VoxelBrushStroke.Begin(w, null, hit, b, b.ColumnOrigin + hit.column, cols, kind, shape);

        private static VoxelBrushStroke Begin1(VoxelWorld w, VoxelTerrain b, VoxelHit hit,
            VoxelBrushStroke.Kind kind = VoxelBrushStroke.Kind.Ground)
            => Begin(w, b, hit, new List<Vector2Int> { b.ColumnOrigin + hit.column }, kind);

        #endregion

        #region Phase 1

        private static string Flat(VoxelWorld w, int steps, int want)
        {
            VoxelTerrain b = w.Blocks[0];
            b.SetHeight(5, 5, 2);
            var s = Begin1(w, b, TopHit(b, 5, 5));
            s.SetSteps(steps);
            s.Commit();
            return Is("flat", Corners(b, 5, 5), want, want, want, want);
        }

        private static string Slope(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            void Set() { b.SetCorner(5, 5, 0, 2); b.SetCorner(5, 5, 1, 2); b.SetCorner(5, 5, 2, 3); b.SetCorner(5, 5, 3, 3); }
            Set();
            var s = Begin1(w, b, TopHit(b, 5, 5));
            s.SetSteps(1); s.Commit();
            string p = Is("slope +1", Corners(b, 5, 5), 3, 3, 3, 3);
            if (p != null) return p;
            Set();
            s = Begin1(w, b, TopHit(b, 5, 5));
            s.SetSteps(-1); s.Commit();
            return Is("slope -1", Corners(b, 5, 5), 2, 2, 2, 2);
        }

        private static string EdgeStroke(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            b.SetHeight(7, 7, 2);
            b.SetHeight(8, 8, 2);
            var s = Begin1(w, b, TopHit(b, 7, 7, 0));
            if (!s.EdgeMode) return "EdgeMode is off";
            s.SetSteps(2); s.Commit();
            VoxelHit h = TopHit(b, 8, 8, 0);
            b.TryAddVoxel(h);
            b.TryAddVoxel(h);
            int[] want = Corners(b, 8, 8);
            return Is("edge", Corners(b, 7, 7), want[0], want[1], want[2], want[3]);
        }

        private static string WallCut(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            b.SetHeight(5, 5, 4);
            b.SetHeight(5, 4, 2);
            var s = Begin1(w, b, WallHit(b, 5, 5, new Vector3Int(0, 0, -1), 3));
            s.SetSteps(-2); s.Commit();
            string p = Is("wall column", Corners(b, 5, 5), 2, 2, 2, 2);
            return p ?? Is("neighbour", Corners(b, 5, 4), 2, 2, 2, 2);
        }

        private static string CancelRestores(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            b.SetHeight(5, 5, 2);
            b.SetWater(5, 5, 4);
            var s = Begin1(w, b, TopHit(b, 5, 5));
            s.SetSteps(3);
            s.Cancel();
            return Is("cancel", Corners(b, 5, 5), 2, 2, 2, 2) ?? (b.GetWater(5, 5) == 4 ? null : "water changed");
        }

        private static string WaterKept(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            b.SetHeight(5, 5, 2);
            b.SetWater(5, 5, 4);
            var s = Begin1(w, b, TopHit(b, 5, 5));
            s.SetSteps(3); s.SetSteps(0);
            var r = s.Commit();
            if (r != null) return "Commit returned a record";
            return b.GetWater(5, 5) == 4 ? null : $"water is {b.GetWater(5, 5)}";
        }

        private static string WaterLost(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            b.SetHeight(5, 5, 2);
            b.SetWater(5, 5, 4);
            var s = Begin1(w, b, TopHit(b, 5, 5));
            s.SetSteps(1); s.Commit();
            return b.GetWater(5, 5) == 0 ? null : $"water is {b.GetWater(5, 5)}";
        }

        private static string MaxClamp(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            b.SetHeight(5, 5, 7);
            var s = Begin1(w, b, TopHit(b, 5, 5));
            s.SetSteps(5); s.Commit();
            return Is("max", Corners(b, 5, 5), 8, 8, 8, 8);
        }

        private static string Refusal(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            b.SetHeight(5, 5, 2);
            VoxelTerrain.GroundEditCheck = (t, x, z, c, wa) => x == 5 && z == 5 ? "Track in the way" : null;
            var s = Begin1(w, b, TopHit(b, 5, 5));
            s.SetSteps(1);
            string p = Is("refused", Corners(b, 5, 5), 2, 2, 2, 2);
            if (p != null) return p;
            if (!s.IsRefused(0) || s.RefusedCount != 1) return "not marked refused";
            return s.RefusalReason == "Track in the way" ? null : "reason is " + s.RefusalReason;
        }

        private static string WaterStroke(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            const VoxelBrushStroke.Kind water = VoxelBrushStroke.Kind.Water;
            b.SetHeight(5, 5, 2);
            var s = Begin1(w, b, TopHit(b, 5, 5), water);
            s.SetSteps(1); s.Commit();
            if (b.GetWater(5, 5) != 3) return $"dry flat +1: water {b.GetWater(5, 5)}";

            b.SetHeight(6, 6, 2);
            b.SetWater(6, 6, 5);
            s = Begin1(w, b, TopHit(b, 6, 6), water);
            s.SetSteps(-3); s.Commit();
            if (b.GetWater(6, 6) != 0) return $"lake -3: water {b.GetWater(6, 6)}";

            // A wall hit in Water mode targets the column in front of the wall.
            b.SetHeight(9, 9, 4);
            b.SetHeight(9, 8, 2);
            VoxelHit wall = WallHit(b, 9, 9, new Vector3Int(0, 0, -1), 2);
            Vector2Int front = Col(b, 9, 9) + new Vector2Int(wall.normal.x, wall.normal.z);
            s = VoxelBrushStroke.Begin(w, null, wall, b, front, new List<Vector2Int> { front }, water, VoxelBrushStroke.Shape.Relative);
            s.SetSteps(1); s.Commit();
            return b.GetWater(9, 8) == 3 && b.GetWater(9, 9) == 0 ? null : $"wall: front {b.GetWater(9, 8)}, wall column {b.GetWater(9, 9)}";
        }

        private static string StepsMath()
        {
            var anchor = new Vector2(100f, 100f);
            var up = new Vector2(100f, 125f);
            int a = VoxelBrushStroke.StepsFromPointer(new Vector2(100f, 200f), Vector2.zero, anchor, up, 0);
            if (a != 4) return $"100 px: {a}";
            int b = VoxelBrushStroke.StepsFromPointer(new Vector2(100f, 115f), Vector2.zero, anchor, up, 0);
            if (b != 0) return $"15 px: {b}";
            int c = VoxelBrushStroke.StepsFromPointer(new Vector2(100f, 120f), Vector2.zero, anchor, up, 0);
            if (c != 1) return $"20 px: {c}";
            int d = VoxelBrushStroke.StepsFromPointer(new Vector2(100f, 124f), Vector2.zero, anchor, new Vector2(100f, 100.5f), 0);
            return d == 2 ? null : $"short axis: {d}";
        }

        #endregion

        #region Phase 2

        private static List<Vector2Int> Sq(VoxelWorld w, int x, int z, int size) => VoxelBrushFootprint.Square(w, null, new Vector2Int(x, z), size);

        private static string Squares(VoxelWorld w)
        {
            int n3 = Sq(w, 5, 5, 3).Count, n0 = Sq(w, 0, 0, 3).Count;
            return n3 == 9 && n0 == 4 ? null : $"size 3 at (5,5): {n3}, at (0,0): {n0}";
        }

        private static string RelativeArea(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            for (int x = 4; x <= 6; x++)
            {
                b.SetHeight(x, 4, 2); b.SetHeight(x, 5, 3); b.SetHeight(x, 6, 4);
            }
            var s = Begin(w, b, TopHit(b, 5, 5), Sq(w, 5, 5, 3));
            s.SetSteps(2); s.Commit();
            for (int x = 4; x <= 6; x++)
            {
                if (b.GetHeight(x, 4) != 4 || b.GetHeight(x, 5) != 5 || b.GetHeight(x, 6) != 6) return $"column x={x}: {b.GetHeight(x, 4)}/{b.GetHeight(x, 5)}/{b.GetHeight(x, 6)}";
            }
            return null;
        }

        private static string LevelArea(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            for (int x = 4; x <= 6; x++)
            {
                b.SetHeight(x, 4, 2); b.SetHeight(x, 5, 3); b.SetHeight(x, 6, 4);
            }
            var s = Begin(w, b, TopHit(b, 5, 5), Sq(w, 5, 5, 3), VoxelBrushStroke.Kind.Ground, VoxelBrushStroke.Shape.Level);
            for (int x = 4; x <= 6; x++)
                for (int z = 4; z <= 6; z++)
                    if (b.GetHeight(x, z) != 3 || !b.IsFlat(x, z)) return $"after press ({x},{z}) is {b.GetHeight(x, z)}";
            s.SetSteps(1);
            for (int x = 4; x <= 6; x++)
                for (int z = 4; z <= 6; z++)
                    if (b.GetHeight(x, z) != 4) return $"after +1 ({x},{z}) is {b.GetHeight(x, z)}";
            return null;
        }

        private static string BorderArea(VoxelWorld w)
        {
            VoxelTerrain b0 = w.Blocks[0], b1 = w.Blocks[1];
            b0.SetHeight(31, 5, 2);
            var s = Begin(w, b0, TopHit(b0, 31, 5), Sq(w, 31, 5, 5));
            s.SetSteps(1);
            if (b0.GetHeight(31, 5) != 3 || b1.GetHeight(1, 5) != 3) return $"heights {b0.GetHeight(31, 5)} / {b1.GetHeight(1, 5)}";
            return VoxelTerrain.LastRebuildAllCount == 2 ? null : $"rebuilt {VoxelTerrain.LastRebuildAllCount} blocks";
        }

        private static string AreaRefusal(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            VoxelTerrain.GroundEditCheck = (t, x, z, c, wa) => x == 5 && z == 5 ? "Track in the way" : null;
            var s = Begin(w, b, TopHit(b, 5, 5), Sq(w, 5, 5, 3));
            s.SetSteps(1);
            int moved = 0;
            for (int x = 4; x <= 6; x++)
                for (int z = 4; z <= 6; z++)
                    if (b.GetHeight(x, z) == 3) moved++;
            return moved == 8 && s.RefusedCount == 1 ? null : $"moved {moved}, refused {s.RefusedCount}";
        }

        private static string Outlines(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            var outer = new List<(Vector3, Vector3)>();
            var inner = new List<(Vector3, Vector3)>();
            VoxelBrushFootprint.Outline(w, null, Sq(w, 5, 5, 3), outer, inner);
            if (outer.Count != 12 || inner.Count != 12) return $"flat: {outer.Count} outer, {inner.Count} inner";
            b.SetHeight(5, 5, 3);
            VoxelBrushFootprint.Outline(w, null, Sq(w, 5, 5, 3), outer, inner);
            if (outer.Count != 12) return $"centre up: {outer.Count} outer";
            b.SetHeight(5, 5, 2);
            b.SetHeight(4, 4, 3);
            VoxelBrushFootprint.Outline(w, null, Sq(w, 5, 5, 3), outer, inner);
            return outer.Count == 14 ? null : $"corner up: {outer.Count} outer";
        }

        private static string BrushSizeSetter()
        {
            const string key = "VoxelTerrainBrush.Size";
            bool had = PlayerPrefs.HasKey(key);
            int old = PlayerPrefs.GetInt(key, 1);
            var go = new GameObject("BrushSelfTest Brush");
            try
            {
                var brush = go.AddComponent<VoxelTerrainBrush>();
                brush.BrushSize = 9 + 2;
                if (brush.BrushSize != 9) return "9 + 2 -> " + brush.BrushSize;
                brush.BrushSize = 1 - 2;
                if (brush.BrushSize != 1) return "1 - 2 -> " + brush.BrushSize;
                brush.BrushSize = 4;
                return brush.BrushSize == 5 ? null : "4 -> " + brush.BrushSize;
            }
            finally
            {
                Object.DestroyImmediate(go);
                if (had) PlayerPrefs.SetInt(key, old); else PlayerPrefs.DeleteKey(key);
            }
        }

        #endregion

        #region Phase 3

        private static string Rects(VoxelWorld w)
        {
            int a = VoxelBrushFootprint.Rect(w, null, new Vector2Int(2, 2), new Vector2Int(11, 7)).Count;
            if (a != 60) return "10x6: " + a;
            int c = VoxelBrushFootprint.Rect(w, null, new Vector2Int(0, 0), new Vector2Int(99, 2)).Count;
            return c == 32 * 3 ? null : $"100x3 on a 32 wide world: {c}";
        }

        private static string RectStroke(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            var cols = VoxelBrushFootprint.Rect(w, null, new Vector2Int(2, 2), new Vector2Int(11, 7));
            var s = Begin(w, b, TopHit(b, 5, 5), cols);
            s.SetSteps(1); s.Commit();
            int changed = 0;
            for (int x = 0; x < 32; x++)
                for (int z = 0; z < 32; z++)
                    if (b.GetHeight(x, z) == 3) changed++;
            return changed == 60 ? null : $"{changed} columns changed";
        }

        private static string BigRect(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            var cols = VoxelBrushFootprint.Rect(w, null, new Vector2Int(10, 10), new Vector2Int(49, 49));
            if (cols.Count != 1600) return cols.Count + " columns";
            var s = Begin(w, b, TopHit(b, 10, 10), cols);
            s.SetSteps(1);
            return VoxelTerrain.LastRebuildAllCount == 4 ? null : $"rebuilt {VoxelTerrain.LastRebuildAllCount} blocks";
        }

        #endregion

        #region Phase 5

        private static VoxelBrushRecord StrokeAt(VoxelWorld w, VoxelTerrain b, int x, int z, int steps)
        {
            var s = Begin1(w, b, TopHit(b, x, z));
            s.SetSteps(steps);
            return s.Commit();
        }

        private static string UndoRedo(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            var h = new VoxelBrushHistory();
            h.Push(StrokeAt(w, b, 5, 5, 1));
            h.Push(StrokeAt(w, b, 10, 10, 1));
            h.Undo(out _); h.Undo(out _);
            if (b.GetHeight(5, 5) != 2 || b.GetHeight(10, 10) != 2) return "undo twice did not restore";
            h.Redo(out _);
            return b.GetHeight(5, 5) == 3 && b.GetHeight(10, 10) == 2 ? null : "redo once wrong";
        }

        private static string HistoryCap(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            var h = new VoxelBrushHistory();
            for (int i = 0; i < 25; i++)
            {
                b.SetHeight(5, 5, 2);
                h.Push(StrokeAt(w, b, 5, 5, 1));
            }
            return h.UndoCount == 20 ? null : "kept " + h.UndoCount;
        }

        private static string UndoRefused(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            var h = new VoxelBrushHistory();
            var s = Begin(w, b, TopHit(b, 5, 5), Sq(w, 5, 5, 3));
            s.SetSteps(1);
            h.Push(s.Commit());
            VoxelTerrain.GroundEditCheck = (t, x, z, c, wa) => x == 5 && z == 5 ? "Track in the way" : null;
            h.Undo(out string refusal);
            if (b.GetHeight(5, 5) != 3) return "refused column moved";
            if (b.GetHeight(4, 4) != 2) return "the rest did not go back";
            return refusal != null && refusal.Contains("(1)") ? null : "refusal text: " + refusal;
        }

        #endregion

        // Phase 4 adds its checks in BrushSelfTest.SceneBrush.cs; until then this stays empty.
        static partial void RunSceneBrushChecks();
    }
}
