using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// A vehicle's small-voxel model as data (docs/TrainCollisions.md section 6.4, docs/ContentPipeline.md method A):
    /// which 1/16-tile cells are filled and in which palette colour, so a crash can carve it at runtime. Written by the
    /// sample engine and rolling stock menus next to the vehicle's mesh.
    /// </summary>
    public sealed class VoxelVehicleGrid : ScriptableObject
    {
        /// <summary>Texel coordinates of every filled cell (the cell spans key to key + 1).</summary>
        public Vector3Int[] cells;
        /// <summary>Index into the vehicle's palette of each cell's colour.</summary>
        public byte[] colours;
        public int paletteCount;
    }
}
