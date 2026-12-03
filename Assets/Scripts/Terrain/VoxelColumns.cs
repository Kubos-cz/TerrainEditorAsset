using UnityEngine;

namespace TerrainEditor
{
    /// <summary>Resolves world columns to the block that owns them.</summary>
    public static class VoxelColumns
    {
        /// <summary>
        /// The block owning a world column and the column in its own coordinates, or null outside the map.
        /// A standalone terrain (no world) has ColumnOrigin (0, 0).
        /// </summary>
        public static VoxelTerrain Resolve(VoxelWorld world, VoxelTerrain terrain, Vector2Int column, out int lx, out int lz)
        {
            if (world != null) return world.BlockAtColumn(column, out lx, out lz);
            lx = column.x;
            lz = column.y;
            return terrain != null && terrain.InBounds(lx, lz) ? terrain : null;
        }
    }
}
