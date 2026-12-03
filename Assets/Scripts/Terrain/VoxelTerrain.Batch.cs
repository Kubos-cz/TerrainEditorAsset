using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>One column's data: the 4 corner heights (corner order as in VoxelTerrain) and its water level (0 = none).</summary>
    public struct ColumnEdit
    {
        public int x, z;
        public int c0, c1, c2, c3;
        public int water;

        public int this[int corner]
        {
            get => corner == 0 ? c0 : corner == 1 ? c1 : corner == 2 ? c2 : c3;
            set
            {
                if (corner == 0) c0 = value;
                else if (corner == 1) c1 = value;
                else if (corner == 2) c2 = value;
                else c3 = value;
            }
        }

        public int Max => Mathf.Max(Mathf.Max(c0, c1), Mathf.Max(c2, c3));
        public int Min => Mathf.Min(Mathf.Min(c0, c1), Mathf.Min(c2, c3));
        public bool SameAs(in ColumnEdit o) => c0 == o.c0 && c1 == o.c1 && c2 == o.c2 && c3 == o.c3 && water == o.water;
    }

    public enum ColumnEditResult { Unchanged, Changed, Refused }

    /// <summary>
    /// Batch editing for the area brush: write many columns without rebuilding, then rebuild every touched
    /// block once (docs/TerrainBrush.md section 3.1).
    /// </summary>
    public partial class VoxelTerrain
    {
        /// <summary>Reads a column into a <see cref="ColumnEdit"/>.</summary>
        public ColumnEdit ReadColumn(int x, int z) => new ColumnEdit
        {
            x = x, z = z,
            c0 = GetCorner(x, z, 0), c1 = GetCorner(x, z, 1), c2 = GetCorner(x, z, 2), c3 = GetCorner(x, z, 3),
            water = GetWater(x, z),
        };

        /// <summary>
        /// Writes one column without rebuilding. Unchanged when it already has these values. With
        /// <paramref name="check"/>, asks <see cref="GroundEditCheck"/> first: a refusal sets
        /// <see cref="LastEditRefusal"/>, writes nothing and returns Refused.
        /// </summary>
        public ColumnEditResult ApplyColumn(in ColumnEdit e, bool check)
        {
            if (!InBounds(e.x, e.z)) return ColumnEditResult.Unchanged;
            if (e.SameAs(ReadColumn(e.x, e.z))) return ColumnEditResult.Unchanged;
            if (check && GroundEditCheck != null)
            {
                string reason = GroundEditCheck.Invoke(this, e.x, e.z, new[] { e.c0, e.c1, e.c2, e.c3 }, e.water);
                if (reason != null)
                {
                    LastEditRefusal = reason;
                    return ColumnEditResult.Refused;
                }
            }
            SetCorner(e.x, e.z, 0, e.c0);
            SetCorner(e.x, e.z, 1, e.c1);
            SetCorner(e.x, e.z, 2, e.c2);
            SetCorner(e.x, e.z, 3, e.c3);
            SetWater(e.x, e.z, e.water);
            return ColumnEditResult.Changed;
        }

        /// <summary>Adds this block, and each neighbour whose shared border column (x, z) lies on, to the set (as RebuildAround does).</summary>
        public void AddRebuildSet(int x, int z, HashSet<VoxelTerrain> set)
        {
            set.Add(this);
            if (x == 0 && neighbourNegX != null) set.Add(neighbourNegX);
            if (x == sizeX - 1 && neighbourPosX != null) set.Add(neighbourPosX);
            if (z == 0 && neighbourNegZ != null) set.Add(neighbourNegZ);
            if (z == sizeZ - 1 && neighbourPosZ != null) set.Add(neighbourPosZ);
        }

#if UNITY_EDITOR
        /// <summary>Number of blocks rebuilt by the last <see cref="RebuildAll"/> (for the self-test).</summary>
        public static int LastRebuildAllCount { get; private set; }
#endif

        /// <summary>Calls Rebuild() once on every block in the set, then clears it.</summary>
        public static void RebuildAll(HashSet<VoxelTerrain> set)
        {
#if UNITY_EDITOR
            LastRebuildAllCount = set.Count;
#endif
            foreach (VoxelTerrain t in set)
                if (t != null) t.Rebuild();
            set.Clear();
        }
    }
}
