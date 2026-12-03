using System.Collections.Generic;

namespace TerrainEditor
{
    /// <summary>In-game undo / redo of committed brush strokes (docs/TerrainBrush.md section 7).</summary>
    public sealed class VoxelBrushHistory
    {
        public const int Capacity = 20;
        private readonly List<VoxelBrushRecord> undo = new List<VoxelBrushRecord>();
        private readonly List<VoxelBrushRecord> redo = new List<VoxelBrushRecord>();

        public int UndoCount => undo.Count;
        public int RedoCount => redo.Count;

        /// <summary>Adds a committed stroke; null is ignored. Clears the redo stack and drops the oldest past Capacity.</summary>
        public void Push(VoxelBrushRecord r)
        {
            if (r == null) return;
            redo.Clear();
            undo.Add(r);
            if (undo.Count > Capacity) undo.RemoveAt(0);
        }

        public bool Undo(out string refusal) => Step(undo, redo, true, out refusal);
        public bool Redo(out string refusal) => Step(redo, undo, false, out refusal);

        private static bool Step(List<VoxelBrushRecord> from, List<VoxelBrushRecord> to, bool backwards, out string refusal)
        {
            refusal = null;
            if (from.Count == 0) return false;
            VoxelBrushRecord r = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);

            var rebuild = new HashSet<VoxelTerrain>();
            int refused = 0;
            string reason = null;
            for (int i = 0; i < r.blocks.Count; i++)
            {
                if (r.blocks[i] == null) continue;
                ColumnEdit target = backwards ? r.before[i] : r.after[i];
                ColumnEditResult res = r.blocks[i].ApplyColumn(target, true);
                if (res == ColumnEditResult.Refused) { refused++; reason = VoxelTerrain.LastEditRefusal; }
                else if (res == ColumnEditResult.Changed) r.blocks[i].AddRebuildSet(target.x, target.z, rebuild);
            }
            VoxelTerrain.RebuildAll(rebuild);
            to.Add(r);
            if (refused > 0) refusal = reason + " (" + refused + ")";
            return true;
        }
    }
}
