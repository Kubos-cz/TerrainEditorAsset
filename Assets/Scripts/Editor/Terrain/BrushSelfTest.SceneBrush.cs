using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    public static partial class BrushSelfTest
    {
        static partial void RunSceneBrushChecks()
        {
            Check("4.1 One drag is one undo step (undo, redo)", () => WithWorld(SceneUndo));
            Check("4.2 A cancelled stroke records no undo", () => WithWorld(SceneCancel));
        }

        private static string SceneUndo(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            for (int x = 4; x <= 6; x++)
                for (int z = 4; z <= 6; z++) b.SetHeight(x, z, 2);
            Undo.IncrementCurrentGroup();
            var s = Begin(w, b, TopHit(b, 5, 5), Sq(w, 5, 5, 3));
            s.SetSteps(2);
            VoxelSceneBrush.CommitWithUndo(s);
            for (int x = 4; x <= 6; x++)
                for (int z = 4; z <= 6; z++)
                    if (b.GetHeight(x, z) != 4) return $"after commit ({x},{z}) is {b.GetHeight(x, z)}";
            Undo.PerformUndo();
            for (int x = 4; x <= 6; x++)
                for (int z = 4; z <= 6; z++)
                    if (b.GetHeight(x, z) != 2) return $"after undo ({x},{z}) is {b.GetHeight(x, z)}";
            Undo.PerformRedo();
            for (int x = 4; x <= 6; x++)
                for (int z = 4; z <= 6; z++)
                    if (b.GetHeight(x, z) != 4) return $"after redo ({x},{z}) is {b.GetHeight(x, z)}";
            return null;
        }

        private static string SceneCancel(VoxelWorld w)
        {
            VoxelTerrain b = w.Blocks[0];
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            var s = Begin(w, b, TopHit(b, 5, 5), Sq(w, 5, 5, 3));
            s.SetSteps(2);
            s.Cancel();
            return Undo.GetCurrentGroup() == group ? null : "the undo group changed";
        }
    }
}
