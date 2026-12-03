using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainEditor
{
    /// <summary>Result of <see cref="VoxelTerrain.Raycast"/>.</summary>
    public struct VoxelHit
    {
        /// <summary>Grid column (x, z) the hit face belongs to.</summary>
        public Vector2Int column;
        /// <summary>Axis-aligned outward direction of the face: up for tops/ground, ±X/±Z for walls.</summary>
        public Vector3Int normal;
        /// <summary>True for the (possibly sloped) top face of a column.</summary>
        public bool isTop;
        /// <summary>True when the ray hit the floor of an empty column.</summary>
        public bool isGround;
        /// <summary>
        /// Selected edge of a top face (0 = -Z, 1 = +X, 2 = +Z, 3 = -X), or -1 when the whole face is selected.
        /// Edge e runs between corners e and (e + 1) % 4.
        /// </summary>
        public int edge;
        /// <summary>For wall hits: the voxel layer (y) of the wall quad that was hit.</summary>
        public int layer;
        /// <summary>Index of the mesh quad that was hit (-1 for ground). Valid until the next rebuild.</summary>
        public int quad;
        /// <summary>True when the ray hit a water surface (the column is the one under the water).</summary>
        public bool isWater;
        /// <summary>World-space hit point.</summary>
        public Vector3 point;
        public float distance;

        public bool IsEdge => edge >= 0;
    }

    /// <summary>
    /// Editable voxel-style terrain. Each grid column stores the height of its 4 top corners,
    /// so a column is a stack of cubes, optionally capped by a slope (wedge) when corners differ.
    /// Every face is its own quad with 4 unshared vertices, giving hard edges and flat normals.
    ///
    /// Corner order (looking down, X right, Z up):   3 ── 2
    ///                                                │    │
    ///                                                0 ── 1
    /// Edges: 0 = corners 0-1 (-Z), 1 = 1-2 (+X), 2 = 2-3 (+Z), 3 = 3-0 (-X).
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public partial class VoxelTerrain : MonoBehaviour
    {
        private static readonly Vector2Int[] CornerOffset =
            { new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(1, 1), new Vector2Int(0, 1) };

        private static readonly Vector3Int[] EdgeNormal =
            { new Vector3Int(0, 0, -1), new Vector3Int(1, 0, 0), new Vector3Int(0, 0, 1), new Vector3Int(-1, 0, 0) };

        [Header("Grid Size (in voxels)")]
        [SerializeField, Min(1)] private int sizeX = 16;
        [Tooltip("Number of cubes along the Z axis (depth).")]
        [SerializeField, Min(1)] private int sizeZ = 16;
        [Tooltip("Tallest a column can get, in cubes.")]
        [SerializeField, Min(1)] private int maxHeight = 32;

        [Header("Height")]
        [Tooltip("Base terrain height in cubes. Changing it raises or lowers the whole terrain, keeping your edits.")]
        [SerializeField, Min(0)] private int height = 1;

        [Header("Voxel")]
        [Tooltip("World-space edge length of a single cube.")]
        [SerializeField, Min(0.01f)] private float voxelSize = 1f;

        [Header("Texture Atlas")]
        [Tooltip("Work out the number of atlas columns from the material's texture, assuming square tiles. " +
                 "Keeps working when you add tiles to the image.")]
        [SerializeField] private bool atlasGridFromTexture = true;
        [Tooltip("How many tiles the atlas texture has across and down (columns are overridden when the option above is on).")]
        [SerializeField] private Vector2Int atlasGrid = new Vector2Int(3, 1);
        [Tooltip("Atlas tile (column, row from the top) used on top faces, including slopes.")]
        [SerializeField] private Vector2Int topTile = new Vector2Int(0, 0);
        [Tooltip("Atlas tile (column, row from the top) used on vertical (side) faces.")]
        [SerializeField] private Vector2Int sideTile = new Vector2Int(1, 0);
        [Tooltip("Atlas tile (column, row from the top) used on top faces at or above the snow height.")]
        [SerializeField] private Vector2Int snowTile = new Vector2Int(2, 0);
        [Tooltip("Atlas tile (column, row from the top) used on side faces at or above the snow height.")]
        [SerializeField] private Vector2Int rockTile = new Vector2Int(3, 0);
        [Tooltip("Top faces whose highest corner is at or above this many voxels use the snow tile, " +
                 "and side faces of voxels reaching that height use the rock tile. 0 = off.")]
        [SerializeField, Min(0)] private int snowHeight = 6;
        [Tooltip("Atlas tile (column, row from the top) used on top faces that are completely under water (lake beds).")]
        [SerializeField] private Vector2Int bedTile = new Vector2Int(1, 0);

        [Header("Water")]
        [Tooltip("Material for water surfaces (drawn as a second submesh). If empty, a plain transparent one is created.")]
        [SerializeField] private Material waterMaterial;
        [Tooltip("How far below its level the water surface sits, in voxels, so shores show a small lip.")]
        [SerializeField, Range(0f, 0.5f)] private float waterSurfaceOffset = 0.15f;

        [Header("Object Slots")]
        [Tooltip("How far the 4 edge slots sit in from the face border, as a fraction of the face (0 = on the edge).")]
        [SerializeField, Range(0f, 0.45f)] private float edgeSlotInset = 0.2f;

        [Header("Brush")]
        [Tooltip("How close to a top face's border (as a fraction of the face) the cursor must be to select that edge " +
                 "instead of the whole face. 0 = faces only, 0.5 = always the nearest edge.")]
        [SerializeField, Range(0f, 0.5f)] private float edgeSelectWidth = 0.25f;

        [Header("Options")]
        [SerializeField] private bool generateCollider = true;

        // Set when this terrain is a block (chunk) spawned by a VoxelWorld. The world then supplies the
        // texture/snow/brush/collider settings, and the neighbours let walls and edits cross block borders.
        [SerializeField, HideInInspector] private VoxelWorld world;
        [SerializeField, HideInInspector] private VoxelTerrain neighbourNegX, neighbourPosX, neighbourNegZ, neighbourPosZ;

        // Top-corner heights, 4 per column: index = (x + z * sizeX) * 4 + corner. All 0 = empty column.
        [SerializeField, HideInInspector] private int[] corners;
        // Legacy one-height-per-column data from earlier versions; converted into corners on load.
        [SerializeField, HideInInspector] private int[] heights;
        // Water level per column (in voxels): index = x + z * sizeX. A column shows water when its level is
        // above the column's lowest corner. 0 = no water.
        [SerializeField, HideInInspector] private int[] water;
        [SerializeField, HideInInspector] private int storedSizeX;
        [SerializeField, HideInInspector] private int storedSizeZ;
        [SerializeField, HideInInspector] private int storedHeight = -1;

        private Mesh mesh;
        private bool dirty = true;
        // Set when the serialized voxel data was changed by code (brush, migration, Height shift, ...).
        // In the editor those changes must be reported to Unity, see RecordDataChange.
        private bool dataChanged;

        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<Vector2> uvs = new List<Vector2>();
        private readonly List<int> triangles = new List<int>();
        // Water quads go into a second submesh. Their vertices are appended after all terrain vertices,
        // so terrain quad q still owns vertices 4q..4q+3 (used by Raycast and the selection outline).
        private readonly List<Vector3> waterVertices = new List<Vector3>();
        private readonly List<Vector3> waterNormals = new List<Vector3>();
        private readonly List<Vector2> waterUVs = new List<Vector2>();
        private readonly List<int> waterTriangles = new List<int>();
        private Mesh colliderMesh;            // terrain only (no water); used only when the block has water
        private static Material defaultWaterMaterial;

        // Per-quad info and per-column quad ranges, used by Raycast.
        private struct QuadInfo { public bool isTop; public int edge; public int layer; }
        private readonly List<QuadInfo> quadInfo = new List<QuadInfo>();
        private int[] columnQuadStart;
        private int[] columnQuadCount;

        public int SizeX => sizeX;
        public int SizeZ => sizeZ;
        public int MaxHeight => maxHeight;
        public int Height => height;
        public float VoxelSize => voxelSize;
        public float EdgeSelectWidth => world != null ? world.EdgeSelectWidth : edgeSelectWidth;
        public float EdgeSlotInset => world != null ? world.EdgeSlotInset : edgeSlotInset;
        public float WaterSurfaceOffset => world != null ? world.WaterSurfaceOffset : waterSurfaceOffset;
        public Material WaterMaterial => world != null && world.WaterMaterial != null ? world.WaterMaterial : waterMaterial;
        public Mesh Mesh => mesh;
        /// <summary>The world that spawned this block, or null for a standalone terrain.</summary>
        public VoxelWorld World => world;
        /// <summary>True for a block that isn't saved (a world with Save Blocks off): its edits last until the world reloads.</summary>
        public bool IsTransient => (gameObject.hideFlags & HideFlags.DontSaveInEditor) != 0;

        #region World chunk setup

        /// <summary>Called by <see cref="VoxelWorld"/> to turn this terrain into one block of the world.</summary>
        internal void ConfigureAsChunk(VoxelWorld owner, int chunkSizeX, int chunkSizeZ, int maxH, float size,
                                       int baseHeight, int[] cornerData, int[] waterData = null)
        {
            world = owner;
            sizeX = storedSizeX = Mathf.Max(1, chunkSizeX);
            sizeZ = storedSizeZ = Mathf.Max(1, chunkSizeZ);
            maxHeight = Mathf.Max(1, maxH);
            voxelSize = size;
            height = storedHeight = Mathf.Clamp(baseHeight, 0, maxHeight);
            heights = null;
            corners = cornerData;
            water = waterData != null && waterData.Length == sizeX * sizeZ ? waterData : new int[sizeX * sizeZ];
            dataChanged = true;
            dirty = true;
        }

        /// <summary>Links the 4 neighbouring blocks (null at the world's edge).</summary>
        internal void SetNeighbours(VoxelTerrain negX, VoxelTerrain posX, VoxelTerrain negZ, VoxelTerrain posZ)
        {
            if (neighbourNegX == negX && neighbourPosX == posX && neighbourNegZ == negZ && neighbourPosZ == posZ)
                return;
            dataChanged = true; // serialized references: must be recorded like voxel edits (see RecordDataChange)
            neighbourNegX = negX;
            neighbourPosX = posX;
            neighbourNegZ = negZ;
            neighbourPosZ = posZ;
            dirty = true;
        }

        /// <summary>This block plus its neighbours: everything one brush edit can change (useful for Undo).</summary>
        public VoxelTerrain[] GetSelfAndNeighbours()
        {
            var list = new List<VoxelTerrain>(5) { this };
            if (neighbourNegX != null) list.Add(neighbourNegX);
            if (neighbourPosX != null) list.Add(neighbourPosX);
            if (neighbourNegZ != null) list.Add(neighbourNegZ);
            if (neighbourPosZ != null) list.Add(neighbourPosZ);
            return list.ToArray();
        }

        /// <summary>
        /// Finds which block owns column (x, z), given in this block's coordinates. Columns one step
        /// outside the block resolve to the neighbouring block, with (lx, lz) converted to its coordinates.
        /// </summary>
        private VoxelTerrain Owner(int x, int z, out int lx, out int lz)
        {
            lx = x;
            lz = z;
            if (InBounds(x, z)) return this;

            VoxelTerrain n = null;
            bool xIn = x >= 0 && x < sizeX, zIn = z >= 0 && z < sizeZ;
            if (x < 0 && zIn) { n = neighbourNegX; if (n != null) lx = x + n.sizeX; }
            else if (x >= sizeX && zIn) { n = neighbourPosX; lx = x - sizeX; }
            else if (z < 0 && xIn) { n = neighbourNegZ; if (n != null) lz = z + n.sizeZ; }
            else if (z >= sizeZ && xIn) { n = neighbourPosZ; lz = z - sizeZ; }

            return n != null && n.InBounds(lx, lz) ? n : null;
        }

        /// <summary>Like <see cref="GetCorner"/>, but looks into neighbouring blocks for columns just outside this one.</summary>
        private int GetCornerAcrossBlocks(int x, int z, int corner)
        {
            VoxelTerrain owner = Owner(x, z, out int lx, out int lz);
            return owner != null ? owner.GetCorner(lx, lz, corner) : 0;
        }

        /// <summary>Rebuilds this block, and the neighbouring block too when (x, z) is on the shared border.</summary>
        private void RebuildAround(int x, int z)
        {
            Rebuild();
            if (x == 0 && neighbourNegX != null) neighbourNegX.Rebuild();
            if (x == sizeX - 1 && neighbourPosX != null) neighbourPosX.Rebuild();
            if (z == 0 && neighbourNegZ != null) neighbourNegZ.Rebuild();
            if (z == sizeZ - 1 && neighbourPosZ != null) neighbourPosZ.Rebuild();
        }

        #endregion

        #region Unity callbacks

        private void OnEnable()
        {
            EnsureData();
            MarkOccupancyDirty();
            Rebuild();
            RebuildDecorations();
        }

        private void OnDisable()
        {
            MarkOccupancyDirty();
            ReleaseDecorations();
        }

        private void OnValidate()
        {
            MarkOccupancyDirty(); // also runs after Undo/Redo and inspector edits of the placed objects
            // Mesh/collider assignment isn't allowed inside OnValidate, so defer to Update.
            EnsureData();
            dirty = true;
        }

        private void Update()
        {
            if (dirty)
                Rebuild();
            UpdateDecorations();
        }

        private void OnDestroy()
        {
            DestroySafe(mesh);
            DestroySafe(colliderMesh);
            ReleaseDecorations();
            DestroyDecorationsObject();
        }

        private static void DestroySafe(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        #endregion

        #region Data access

        public bool InBounds(int x, int z) => x >= 0 && z >= 0 && x < sizeX && z < sizeZ;

        private int ColumnIndex(int x, int z) => (x + z * sizeX) * 4;

        /// <summary>Height of one top corner (0-3) of a column. 0 outside the grid.</summary>
        public int GetCorner(int x, int z, int corner) => InBounds(x, z) ? corners[ColumnIndex(x, z) + corner] : 0;

        public void SetCorner(int x, int z, int corner, int value)
        {
            if (!InBounds(x, z)) return;
            int i = ColumnIndex(x, z) + corner;
            value = Mathf.Clamp(value, 0, maxHeight);
            if (corners[i] == value) return;
            corners[i] = value;
            dirty = true;
            dataChanged = true;
        }

        /// <summary>Highest corner of the column (top of the column).</summary>
        public int GetHeight(int x, int z)
        {
            if (!InBounds(x, z)) return 0;
            int i = ColumnIndex(x, z);
            return Mathf.Max(Mathf.Max(corners[i], corners[i + 1]), Mathf.Max(corners[i + 2], corners[i + 3]));
        }

        /// <summary>Lowest corner of the column (top of the solid cube stack under any slope).</summary>
        public int GetMinHeight(int x, int z)
        {
            if (!InBounds(x, z)) return 0;
            int i = ColumnIndex(x, z);
            return Mathf.Min(Mathf.Min(corners[i], corners[i + 1]), Mathf.Min(corners[i + 2], corners[i + 3]));
        }

        public bool IsFlat(int x, int z) => GetHeight(x, z) == GetMinHeight(x, z);

        /// <summary>Sets all 4 corners of a column, making it a flat stack of cubes.</summary>
        public void SetHeight(int x, int z, int newHeight)
        {
            for (int c = 0; c < 4; c++) SetCorner(x, z, c, newHeight);
        }

        public void AddHeight(int x, int z, int delta) => SetHeight(x, z, GetHeight(x, z) + delta);

        /// <summary>Sets every column to the same flat height.</summary>
        public void Fill(int newHeight)
        {
            newHeight = Mathf.Clamp(newHeight, 0, maxHeight);
            for (int i = 0; i < corners.Length; i++) corners[i] = newHeight;
            dirty = true;
            dataChanged = true;
        }

        /// <summary>Changes the grid size, keeping existing columns where they overlap.</summary>
        public void Resize(int newSizeX, int newSizeZ)
        {
            sizeX = Mathf.Max(1, newSizeX);
            sizeZ = Mathf.Max(1, newSizeZ);
            EnsureData();
            dirty = true;
        }

        /// <summary>Flags the mesh for regeneration on the next Update.</summary>
        public void MarkDirty() => dirty = true;

        public bool WorldToCell(Vector3 worldPos, out int x, out int z)
        {
            Vector3 local = transform.InverseTransformPoint(worldPos) / voxelSize;
            x = Mathf.FloorToInt(local.x);
            z = Mathf.FloorToInt(local.z);
            return InBounds(x, z);
        }

        /// <summary>Converts a grid-space position (in voxel units) to world space.</summary>
        public Vector3 GridToWorld(Vector3 gridPos) => transform.TransformPoint(gridPos * voxelSize);

        /// <summary>World position of a column's top corner.</summary>
        public Vector3 CornerWorld(int x, int z, int corner)
        {
            Vector2Int o = CornerOffset[corner];
            return GridToWorld(new Vector3(x + o.x, GetCorner(x, z, corner), z + o.y));
        }

        #endregion

        #region Editing operations

        /// <summary>
        /// Asked before a brush edit changes a column: (block, x, z, the 4 new corner heights, the new water level).
        /// A returned reason refuses the edit, which then changes nothing. The rail network sets it, so ground
        /// edits can't break track.
        /// </summary>
        public static System.Func<VoxelTerrain, int, int, int[], int, string> GroundEditCheck;

        /// <summary>Why the last <c>Try...</c>, flood or drain edit was refused, or null.</summary>
        public static string LastEditRefusal { get; private set; }

        private int[] CopyCorners(int x, int z) =>
            new[] { GetCorner(x, z, 0), GetCorner(x, z, 1), GetCorner(x, z, 2), GetCorner(x, z, 3) };

        /// <summary>Whether the hook lets a column get these corners and water; remembers the reason if not.</summary>
        private bool EditAllowed(int x, int z, int[] newCorners, int newWater)
        {
            string reason = GroundEditCheck?.Invoke(this, x, z, newCorners, newWater);
            if (reason != null) LastEditRefusal = reason;
            return reason == null;
        }

        /// <summary>Gives a column new corners and water, if they differ and the hook allows it. No rebuild.</summary>
        private bool Commit(int x, int z, int[] newCorners, int newWater)
        {
            bool changed = newWater != GetWater(x, z);
            for (int c = 0; c < 4; c++) changed |= newCorners[c] != GetCorner(x, z, c);
            if (!changed || !EditAllowed(x, z, newCorners, newWater)) return false;
            for (int c = 0; c < 4; c++) SetCorner(x, z, c, newCorners[c]);
            SetWater(x, z, newWater);
            return true;
        }

        /// <summary>
        /// Left-click behaviour, shared by the Scene view and in-game brushes:
        /// - top face, whole face: a sloped top is filled up flat; a flat top gets one cube higher.
        /// - top face, edge: that edge (2 corners) goes up one step, making a slope.
        /// - wall: a cube is placed against it in the neighbouring column.
        /// - ground: the empty column gets one cube.
        /// Returns true and rebuilds the mesh if anything changed.
        /// </summary>
        public bool TryAddVoxel(VoxelHit hit)
        {
            LastEditRefusal = null;
            int x = hit.column.x, z = hit.column.y;

            if (!hit.isTop && !hit.isGround)
            {
                // The new cube goes into the neighbouring column, which may belong to the next block.
                VoxelTerrain owner = Owner(x + hit.normal.x, z + hit.normal.z, out int lx, out int lz);
                if (owner == null) return false;
                int[] raised = owner.CopyCorners(lx, lz);
                // A cube built in water replaces that column's water for good.
                if (!RaiseTo(raised, hit.layer + 1, owner.maxHeight) || !owner.Commit(lx, lz, raised, 0)) return false;
                owner.RebuildAround(lx, lz);
                return true;
            }

            if (!InBounds(x, z)) return false;
            int[] next = CopyCorners(x, z);
            bool changed;
            if (hit.isGround)
                changed = RaiseTo(next, 1, maxHeight);
            else if (hit.IsEdge)
                changed = RaiseEdge(next, hit.edge, maxHeight);
            else
            {
                int max = GetHeight(x, z);
                changed = RaiseTo(next, IsFlat(x, z) ? max + 1 : max, maxHeight);
            }

            // Ground built under water replaces the water: the column's water is removed permanently, so digging
            // the ground out again leaves an empty (dry) space instead of bringing the water back.
            if (!changed || !Commit(x, z, next, 0)) return false;
            RebuildAround(x, z);
            return true;
        }

        /// <summary>
        /// Right-click behaviour:
        /// - top face, whole face: a slope is removed (cut down flat); a flat top loses one cube.
        /// - top face, edge: that edge goes down one step, making a slope.
        /// - wall: the column is cut down to below the clicked layer.
        /// Returns true and rebuilds the mesh if anything changed.
        /// </summary>
        public bool TryRemoveVoxel(VoxelHit hit)
        {
            LastEditRefusal = null;
            if (hit.isGround) return false;
            int x = hit.column.x, z = hit.column.y;
            if (!InBounds(x, z)) return false;
            int[] next = CopyCorners(x, z);
            bool changed;

            if (!hit.isTop)
                changed = LowerTo(next, hit.layer);
            else if (hit.IsEdge)
                changed = LowerEdge(next, hit.edge);
            else
            {
                int min = GetMinHeight(x, z);
                changed = LowerTo(next, IsFlat(x, z) ? min - 1 : min);
            }

            if (!changed || !Commit(x, z, next, GetWater(x, z))) return false;
            RebuildAround(x, z);
            return true;
        }

        /// <summary>Raises every corner to at least <paramref name="target"/>.</summary>
        internal static bool RaiseTo(int[] c, int target, int maxHeight)
        {
            if (target > maxHeight) return false;
            bool changed = false;
            for (int i = 0; i < 4; i++)
            {
                if (c[i] >= target) continue;
                c[i] = target;
                changed = true;
            }
            return changed;
        }

        /// <summary>Lowers every corner to at most <paramref name="target"/>.</summary>
        internal static bool LowerTo(int[] c, int target)
        {
            target = Mathf.Max(0, target);
            bool changed = false;
            for (int i = 0; i < 4; i++)
            {
                if (c[i] <= target) continue;
                c[i] = target;
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// Raises an edge's two corners one step. The other corners are pulled up so no corner is
        /// more than one step below the edge, which keeps every slope exactly one voxel high.
        /// </summary>
        internal static bool RaiseEdge(int[] c, int edge, int maxHeight)
        {
            int a = edge, b = (edge + 1) % 4;
            int v = Mathf.Min(c[a], c[b]) + 1;
            if (v > maxHeight) return false;

            c[a] = c[b] = v;
            for (int i = 0; i < 4; i++)
                if (i != a && i != b && c[i] < v - 1) c[i] = v - 1;
            return true;
        }

        /// <summary>Lowers an edge's two corners one step, pulling other corners down to stay within one step.</summary>
        internal static bool LowerEdge(int[] c, int edge)
        {
            int a = edge, b = (edge + 1) % 4;
            int v = Mathf.Max(c[a], c[b]) - 1;
            if (v < 0) return false;

            c[a] = c[b] = v;
            for (int i = 0; i < 4; i++)
                if (i != a && i != b && c[i] > v + 1) c[i] = v + 1;
            return true;
        }

        #endregion

        #region Cuttings

        /// <summary>
        /// Digs a column down to a level: every corner above it is lowered to it and the column's water is removed
        /// (the cutting of a track piece). Rebuilds if anything changed.
        /// </summary>
        public bool CutColumnTo(int x, int z, int level)
        {
            if (!InBounds(x, z)) return false;
            int[] lowered = CopyCorners(x, z);
            bool changed = LowerTo(lowered, level);
            for (int c = 0; c < 4; c++) SetCorner(x, z, c, lowered[c]);
            if (GetWater(x, z) > 0)
            {
                SetWater(x, z, 0);
                changed = true;
            }
            if (changed) RebuildAround(x, z);
            return changed;
        }

        #endregion

        #region Selection outline

        /// <summary>
        /// World-space points outlining the selection: 2 points for a selected edge (a single segment),
        /// otherwise 4 points forming a closed loop around the face. Returns the point count.
        /// </summary>
        public int GetSelectionOutline(VoxelHit hit, Vector3[] points)
        {
            int x = hit.column.x, z = hit.column.y;

            if (hit.isGround)
            {
                points[0] = GridToWorld(new Vector3(x, 0, z));
                points[1] = GridToWorld(new Vector3(x, 0, z + 1));
                points[2] = GridToWorld(new Vector3(x + 1, 0, z + 1));
                points[3] = GridToWorld(new Vector3(x + 1, 0, z));
                return 4;
            }

            if (hit.isTop)
            {
                if (hit.IsEdge)
                {
                    points[0] = CornerWorld(x, z, hit.edge);
                    points[1] = CornerWorld(x, z, (hit.edge + 1) % 4);
                    return 2;
                }
                for (int c = 0; c < 4; c++) points[c] = CornerWorld(x, z, c);
                return 4;
            }

            // Wall quad: use its mesh vertices.
            int v = hit.quad * 4;
            if (hit.quad < 0 || v + 3 >= vertices.Count) return 0;
            for (int i = 0; i < 4; i++) points[i] = transform.TransformPoint(vertices[v + i]);
            return 4;
        }

        #endregion

        #region Raycast

        /// <summary>
        /// Casts a world-space ray against the terrain surface (no physics needed). Walks the grid columns
        /// the ray passes over and tests each column's quads. On a top face, picks an edge when the hit is
        /// within <see cref="EdgeSelectWidth"/> of the border, otherwise the whole face.
        /// </summary>
        public bool Raycast(Ray worldRay, out VoxelHit hit) => Raycast(worldRay, edgeSelectWidth, out hit);

        public bool Raycast(Ray worldRay, float edgeWidth, out VoxelHit hit)
        {
            hit = default;
            if (corners == null || columnQuadStart == null || columnQuadStart.Length != sizeX * sizeZ) return false;

            // Local-space ray. Using TransformPoint for both ends keeps t in world units even when scaled.
            Vector3 o = transform.InverseTransformPoint(worldRay.origin);
            Vector3 d = transform.InverseTransformPoint(worldRay.origin + worldRay.direction) - o;
            float s = voxelSize;

            // Clip to the grid's bounding box.
            Vector3 boxMin = new Vector3(0, -0.01f, 0);
            Vector3 boxMax = new Vector3(sizeX * s, maxHeight * s + 0.01f, sizeZ * s);
            float tEnter = 0f, tExit = float.PositiveInfinity;
            for (int a = 0; a < 3; a++)
            {
                if (Mathf.Abs(d[a]) < 1e-12f)
                {
                    if (o[a] < boxMin[a] || o[a] > boxMax[a]) return false;
                    continue;
                }
                float t1 = (boxMin[a] - o[a]) / d[a];
                float t2 = (boxMax[a] - o[a]) / d[a];
                if (t1 > t2) (t1, t2) = (t2, t1);
                tEnter = Mathf.Max(tEnter, t1);
                tExit = Mathf.Min(tExit, t2);
            }
            if (tEnter > tExit) return false;

            // 2D DDA over columns in the XZ plane (grid units).
            Vector3 p = (o + d * tEnter) / s;
            int cx = Mathf.Clamp(Mathf.FloorToInt(p.x), 0, sizeX - 1);
            int cz = Mathf.Clamp(Mathf.FloorToInt(p.z), 0, sizeZ - 1);
            float dgx = d.x / s, dgz = d.z / s;
            Vector3 og = o / s;

            int stepX = dgx > 0 ? 1 : -1, stepZ = dgz > 0 ? 1 : -1;
            float tMaxX = Mathf.Abs(dgx) < 1e-12f ? float.PositiveInfinity : ((stepX > 0 ? cx + 1 : cx) - og.x) / dgx;
            float tMaxZ = Mathf.Abs(dgz) < 1e-12f ? float.PositiveInfinity : ((stepZ > 0 ? cz + 1 : cz) - og.z) / dgz;
            float tDeltaX = Mathf.Abs(dgx) < 1e-12f ? float.PositiveInfinity : Mathf.Abs(1f / dgx);
            float tDeltaZ = Mathf.Abs(dgz) < 1e-12f ? float.PositiveInfinity : Mathf.Abs(1f / dgz);
            float tCellStart = tEnter;

            for (int guard = 0; guard < sizeX + sizeZ + 2; guard++)
            {
                float tCellEnd = Mathf.Min(Mathf.Min(tMaxX, tMaxZ), tExit);
                int col = cx + cz * sizeX;

                // Nearest quad of this column.
                int bestQuad = -1;
                float bestT = float.PositiveInfinity;
                int start = columnQuadStart[col], end = start + columnQuadCount[col];
                for (int q = start; q < end; q++)
                {
                    for (int tri = 0; tri < 2; tri++)
                    {
                        int ti = q * 6 + tri * 3;
                        if (RayTriangle(o, d, vertices[triangles[ti]], vertices[triangles[ti + 1]],
                                vertices[triangles[ti + 2]], out float t) && t < bestT)
                        {
                            bestT = t;
                            bestQuad = q;
                        }
                    }
                }

                // A water surface in front of the column's faces wins: the hit is the column under the water.
                if (HasWater(cx, cz) && d.y < 0f)
                {
                    float tw = (WaterSurfaceY(cx, cz) * s - o.y) / d.y;
                    if (tw >= 0f && tw < bestT && tw >= tCellStart - 1e-4f && tw <= tCellEnd + 1e-4f)
                    {
                        hit = MakeWaterHit(cx, cz, o, d, tw, edgeWidth);
                        return true;
                    }
                }

                if (bestQuad >= 0)
                {
                    hit = MakeHit(cx, cz, bestQuad, o, d, bestT, edgeWidth);
                    return true;
                }

                // Empty column: the ray may hit the grid floor.
                if (GetHeight(cx, cz) == 0 && d.y < 0f)
                {
                    float tg = -o.y / d.y;
                    if (tg >= 0f && tg >= tCellStart - 1e-4f && tg <= tCellEnd + 1e-4f)
                    {
                        hit = new VoxelHit
                        {
                            column = new Vector2Int(cx, cz),
                            normal = Vector3Int.up,
                            isGround = true,
                            edge = -1,
                            quad = -1,
                            point = transform.TransformPoint(o + d * tg),
                            distance = tg,
                        };
                        return true;
                    }
                }

                if (tCellEnd >= tExit) return false;
                if (tMaxX < tMaxZ) { cx += stepX; tCellStart = tMaxX; tMaxX += tDeltaX; }
                else { cz += stepZ; tCellStart = tMaxZ; tMaxZ += tDeltaZ; }
                if (!InBounds(cx, cz)) return false;
            }
            return false;
        }

        private VoxelHit MakeWaterHit(int x, int z, Vector3 o, Vector3 d, float t, float edgeWidth)
        {
            int col = x + z * sizeX;
            bool hasTop = GetHeight(x, z) > 0 && columnQuadCount[col] > 0; // the top quad is a column's first quad
            var hit = hasTop
                ? MakeHit(x, z, columnQuadStart[col], o, d, t, edgeWidth)
                : new VoxelHit
                {
                    column = new Vector2Int(x, z),
                    normal = Vector3Int.up,
                    isGround = true,
                    edge = -1,
                    quad = -1,
                    point = transform.TransformPoint(o + d * t),
                    distance = t,
                };
            hit.isWater = true;
            return hit;
        }

        private VoxelHit MakeHit(int x, int z, int quad, Vector3 o, Vector3 d, float t, float edgeWidth)
        {
            QuadInfo info = quadInfo[quad];
            Vector3 local = o + d * t;
            var hit = new VoxelHit
            {
                column = new Vector2Int(x, z),
                isTop = info.isTop,
                normal = info.isTop ? Vector3Int.up : EdgeNormal[info.edge],
                layer = info.layer,
                edge = -1,
                quad = quad,
                point = transform.TransformPoint(local),
                distance = t,
            };

            if (info.isTop && edgeWidth > 0f)
            {
                // Position inside the cell (0..1) decides between whole face and nearest edge.
                float fx = Mathf.Clamp01(local.x / voxelSize - x);
                float fz = Mathf.Clamp01(local.z / voxelSize - z);
                float best = fz; int edge = 0;          // -Z
                if (1f - fx < best) { best = 1f - fx; edge = 1; } // +X
                if (1f - fz < best) { best = 1f - fz; edge = 2; } // +Z
                if (fx < best) { best = fx; edge = 3; }           // -X
                if (best < edgeWidth) hit.edge = edge;
            }
            return hit;
        }

        /// <summary>Möller–Trumbore, front faces only (Unity's clockwise winding).</summary>
        private static bool RayTriangle(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0f;
            Vector3 e1 = b - a, e2 = c - a;
            Vector3 n = Vector3.Cross(e1, e2);
            if (Vector3.Dot(n, d) >= 0f) return false; // back face or parallel

            Vector3 pv = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, pv);
            if (Mathf.Abs(det) < 1e-12f) return false; // degenerate triangle
            float inv = 1f / det;
            Vector3 tv = o - a;
            float u = Vector3.Dot(tv, pv) * inv;
            if (u < 0f || u > 1f) return false;
            Vector3 qv = Vector3.Cross(tv, e1);
            float v = Vector3.Dot(d, qv) * inv;
            if (v < 0f || u + v > 1f) return false;
            t = Vector3.Dot(e2, qv) * inv;
            return t >= 0f;
        }

        #endregion

        #region Mesh generation

        /// <summary>A block was rebuilt: its ground or water may have changed.</summary>
        public static event System.Action<VoxelTerrain> Rebuilt;

        /// <summary>Regenerates the mesh immediately. API edits also rebuild automatically on the next Update.</summary>
        public void Rebuild()
        {
            dirty = false;
            EnsureData();
            PrunePlacedObjects();
            RecordDataChange();
            EnsureMesh();
            BuildMesh();

            GetComponent<MeshFilter>().sharedMesh = mesh;
            bool hasWaterMesh = waterTriangles.Count > 0;
            ApplyMaterials(hasWaterMesh);

            if (world != null ? world.GenerateColliders : generateCollider)
            {
                // Water is visual only: when there is any, the collider gets a terrain-only copy of the mesh.
                Mesh physicsMesh = mesh;
                if (hasWaterMesh)
                {
                    if (colliderMesh == null)
                        colliderMesh = new Mesh { name = "VoxelTerrainCollider", hideFlags = HideFlags.DontSave };
                    colliderMesh.Clear();
                    colliderMesh.indexFormat = mesh.indexFormat;
                    colliderMesh.SetVertices(vertices);
                    colliderMesh.SetTriangles(triangles, 0);
                    colliderMesh.RecalculateBounds();
                    physicsMesh = colliderMesh;
                }
                var col = GetComponent<MeshCollider>();
                if (col == null) col = gameObject.AddComponent<MeshCollider>();
                col.sharedMesh = null; // force the collider to pick up the new geometry
                col.sharedMesh = physicsMesh;
            }

            UpdatePlacedObjects();
            MarkDecorationsDirty(); // objects follow terrain edits, so the merged mesh must too
            Rebuilt?.Invoke(this);
        }

        /// <summary>
        /// Editor only. Data changed from code is invisible to Unity's change tracking unless reported.
        /// On a prefab instance that is fatal: entering Play mode (or reloading the scene) rebuilds the
        /// instance from the prefab asset plus its *recorded* overrides, so unrecorded voxel edits revert.
        /// This marks the object dirty and records the corner data as prefab overrides.
        /// </summary>
        private void RecordDataChange()
        {
            if (!dataChanged) return;
            dataChanged = false;
#if UNITY_EDITOR
            if (Application.isPlaying) return; // Play-mode edits are temporary by design
            if (IsTransient) return;            // not saved, so nothing to record
            UnityEditor.EditorUtility.SetDirty(this);
            if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(this))
                UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(this);
#endif
        }

        private void EnsureMesh()
        {
            if (mesh != null) return;
            mesh = new Mesh { name = "VoxelTerrain", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
        }

        private void EnsureData()
        {
            sizeX = Mathf.Max(1, sizeX);
            sizeZ = Mathf.Max(1, sizeZ);
            maxHeight = Mathf.Max(1, maxHeight);
            height = Mathf.Clamp(height, 0, maxHeight);

            // Upgrade old one-height-per-column data.
            if ((corners == null || corners.Length == 0) && heights != null && heights.Length > 0
                && heights.Length == storedSizeX * storedSizeZ)
            {
                corners = new int[heights.Length * 4];
                for (int i = 0; i < heights.Length; i++)
                    for (int c = 0; c < 4; c++) corners[i * 4 + c] = heights[i];
                heights = null;
                dataChanged = true;
            }

            bool sizeChanged = corners == null || storedSizeX != sizeX || storedSizeZ != sizeZ
                               || corners.Length != sizeX * sizeZ * 4;
            if (sizeChanged)
            {
                var resized = new int[sizeX * sizeZ * 4];
                for (int z = 0; z < sizeZ; z++)
                for (int x = 0; x < sizeX; x++)
                {
                    int oldIndex = (x + z * storedSizeX) * 4;
                    bool hadOld = corners != null && x < storedSizeX && z < storedSizeZ && oldIndex + 3 < corners.Length;
                    for (int c = 0; c < 4; c++)
                        resized[(x + z * sizeX) * 4 + c] = hadOld ? corners[oldIndex + c] : height;
                }
                var resizedWater = new int[sizeX * sizeZ];
                for (int z = 0; z < sizeZ; z++)
                for (int x = 0; x < sizeX; x++)
                {
                    int oldIndex = x + z * storedSizeX;
                    bool hadOld = water != null && x < storedSizeX && z < storedSizeZ && oldIndex < water.Length;
                    resizedWater[x + z * sizeX] = hadOld ? water[oldIndex] : 0;
                }
                corners = resized;
                water = resizedWater;
                storedSizeX = sizeX;
                storedSizeZ = sizeZ;
                dataChanged = true;
            }

            // Height field changed: shift the whole terrain up or down, keeping relative edits.
            if (storedHeight < 0) { storedHeight = height; dataChanged = true; }
            int delta = height - storedHeight;
            if (delta != 0) dataChanged = true;
            storedHeight = height;

            for (int i = 0; i < corners.Length; i++)
            {
                int v = Mathf.Clamp(corners[i] + delta, 0, maxHeight);
                if (v != corners[i]) { corners[i] = v; dataChanged = true; }
            }

            if (water == null || water.Length != sizeX * sizeZ) { water = new int[sizeX * sizeZ]; dataChanged = true; }
            for (int i = 0; i < water.Length; i++)
            {
                // Water moves with the terrain; dry columns stay dry.
                int v = water[i] > 0 ? Mathf.Clamp(water[i] + delta, 0, maxHeight) : 0;
                if (v != water[i]) { water[i] = v; dataChanged = true; }
            }
        }

        private void BuildMesh()
        {
            vertices.Clear();
            normals.Clear();
            uvs.Clear();
            triangles.Clear();
            quadInfo.Clear();
            waterVertices.Clear();
            waterNormals.Clear();
            waterUVs.Clear();
            waterTriangles.Clear();

            int columns = sizeX * sizeZ;
            if (columnQuadStart == null || columnQuadStart.Length != columns)
            {
                columnQuadStart = new int[columns];
                columnQuadCount = new int[columns];
            }

            float s = voxelSize;
            // A block spawned by a world uses the world's texture settings, so they're set in one place.
            bool fromWorld = world != null;
            Vector2Int grid = ResolveAtlasGrid();
            Rect topUV = TileRect(fromWorld ? world.TopTile : topTile, grid);
            Rect sideUV = TileRect(fromWorld ? world.SideTile : sideTile, grid);
            Rect snowUV = TileRect(fromWorld ? world.SnowTile : snowTile, grid);
            Rect rockUV = TileRect(fromWorld ? world.RockTile : rockTile, grid);
            int snowLine = fromWorld ? world.SnowHeight : snowHeight;
            Rect bedUV = TileRect(fromWorld ? world.BedTile : bedTile, grid);
            float surfaceOffset = WaterSurfaceOffset;

            for (int z = 0; z < sizeZ; z++)
            for (int x = 0; x < sizeX; x++)
            {
                int col = x + z * sizeX;
                columnQuadStart[col] = quadInfo.Count;

                int top = GetHeight(x, z);
                if (top > 0)
                {
                    // Height-based texturing is just a UV choice: snowy tops point at the snow tile.
                    bool snowy = snowLine > 0 && top >= snowLine;
                    bool underwater = GetWater(x, z) >= top && HasWater(x, z);
                    AddTop(x, z, s, underwater ? bedUV : snowy ? snowUV : topUV);
                    for (int e = 0; e < 4; e++)
                        AddWalls(x, z, e, s, sideUV, rockUV, snowLine);
                }

                columnQuadCount[col] = quadInfo.Count - columnQuadStart[col];

                if (HasWater(x, z)) AddWater(x, z, s, surfaceOffset);
            }

            // Water vertices go after all terrain vertices; the water triangles index into the combined list.
            int waterBase = vertices.Count;
            int totalVertices = waterBase + waterVertices.Count;
            var allVertices = waterVertices.Count > 0 ? new List<Vector3>(vertices) : vertices;
            var allNormals = waterVertices.Count > 0 ? new List<Vector3>(normals) : normals;
            var allUVs = waterVertices.Count > 0 ? new List<Vector2>(uvs) : uvs;
            if (waterVertices.Count > 0)
            {
                allVertices.AddRange(waterVertices);
                allNormals.AddRange(waterNormals);
                allUVs.AddRange(waterUVs);
                for (int i = 0; i < waterTriangles.Count; i++) waterTriangles[i] += waterBase;
            }

            mesh.Clear();
            mesh.indexFormat = totalVertices > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(allVertices);
            mesh.SetNormals(allNormals);
            mesh.SetUVs(0, allUVs);
            mesh.subMeshCount = waterTriangles.Count > 0 ? 2 : 1;
            mesh.SetTriangles(triangles, 0);
            if (waterTriangles.Count > 0) mesh.SetTriangles(waterTriangles, 1);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
        }

        /// <summary>Top face: one quad through the 4 corner heights (flat, or a slope).</summary>
        private void AddTop(int x, int z, float s, Rect uv)
        {
            int h0 = GetCorner(x, z, 0), h1 = GetCorner(x, z, 1), h2 = GetCorner(x, z, 2), h3 = GetCorner(x, z, 3);
            Vector3 p0 = new Vector3(x * s, h0 * s, z * s);
            Vector3 p1 = new Vector3((x + 1) * s, h1 * s, z * s);
            Vector3 p2 = new Vector3((x + 1) * s, h2 * s, (z + 1) * s);
            Vector3 p3 = new Vector3(x * s, h3 * s, (z + 1) * s);

            // Split along the diagonal whose ends are level, so a 3-up/1-down top
            // becomes one flat triangle plus one sloped triangle instead of a twisted fold.
            bool altDiagonal = h0 != h2 && h1 == h3;

            // As seen from above: bottom-left = corner 0, top-left = 3, top-right = 2, bottom-right = 1.
            AddQuad(p0, p3, p2, p1,
                new Vector2(uv.xMin, uv.yMin), new Vector2(uv.xMin, uv.yMax),
                new Vector2(uv.xMax, uv.yMax), new Vector2(uv.xMax, uv.yMin),
                altDiagonal);
            quadInfo.Add(new QuadInfo { isTop = true, edge = -1, layer = Mathf.Max(Mathf.Max(h0, h1), Mathf.Max(h2, h3)) - 1 });
        }

        /// <summary>
        /// Wall on one side of a column, from the neighbour's surface up to this column's surface,
        /// split into one quad per voxel layer. Under a slope the top quad becomes a triangle
        /// (still 4 vertices, two of them at the same spot). Voxels reaching the snow line get the rock
        /// tile instead of dirt, so snowy peaks have rocky cliffs.
        /// </summary>
        private void AddWalls(int x, int z, int edge, float s, Rect dirtUV, Rect rockUV, int snowLine)
        {
            Vector3Int n = EdgeNormal[edge];
            int left = edge, right = (edge + 1) % 4; // as seen from outside the wall

            int aL = GetCorner(x, z, left), aR = GetCorner(x, z, right);
            // Matching corners of the neighbouring column across this edge (0 outside the grid).
            // At a block border this reads the next block, so no hidden walls are built between blocks.
            int bL = GetCornerAcrossBlocks(x + n.x, z + n.z, (edge + 3) % 4);
            int bR = GetCornerAcrossBlocks(x + n.x, z + n.z, (edge + 2) % 4);
            if (aL <= bL && aR <= bR) return;

            Vector2Int oL = CornerOffset[left], oR = CornerOffset[right];
            float lx = (x + oL.x) * s, lz = (z + oL.y) * s;
            float rx = (x + oR.x) * s, rz = (z + oR.y) * s;

            int yStart = Mathf.Min(bL, bR);
            int yEnd = Mathf.Max(aL, aR);
            for (int y = yStart; y < yEnd; y++)
            {
                float tl = Mathf.Clamp(aL, y, y + 1), tr = Mathf.Clamp(aR, y, y + 1);
                float bl = Mathf.Min(Mathf.Clamp(bL, y, y + 1), tl);
                float br = Mathf.Min(Mathf.Clamp(bR, y, y + 1), tr);
                if (tl <= bl && tr <= br) continue;

                // Same rule as snowy tops: the voxel in layer y reaches height y + 1.
                Rect uv = snowLine > 0 && y + 1 >= snowLine ? rockUV : dirtUV;
                float vl0 = uv.yMin + (bl - y) * uv.height, vl1 = uv.yMin + (tl - y) * uv.height;
                float vr0 = uv.yMin + (br - y) * uv.height, vr1 = uv.yMin + (tr - y) * uv.height;

                AddQuad(new Vector3(lx, bl * s, lz), new Vector3(lx, tl * s, lz),
                        new Vector3(rx, tr * s, rz), new Vector3(rx, br * s, rz),
                        new Vector2(uv.xMin, vl0), new Vector2(uv.xMin, vl1),
                        new Vector2(uv.xMax, vr1), new Vector2(uv.xMax, vr0),
                        false);
                quadInfo.Add(new QuadInfo { isTop = false, edge = edge, layer = y });
            }
        }

        /// <summary>
        /// Atlas columns/rows. With <see cref="atlasGridFromTexture"/>, columns come from the material's
        /// main texture (e.g. a 48x16 image with 1 row of square tiles = 3 columns).
        /// </summary>
        private Vector2Int ResolveAtlasGrid()
        {
            Vector2Int g = world != null ? world.AtlasGrid : atlasGrid;
            var grid = new Vector2Int(Mathf.Max(1, g.x), Mathf.Max(1, g.y));
            if (!(world != null ? world.AtlasGridFromTexture : atlasGridFromTexture)) return grid;

            var rend = GetComponent<MeshRenderer>();
            Material mat = rend != null ? rend.sharedMaterial : null;
            Texture tex = mat != null && mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap")
                        : mat != null ? mat.mainTexture : null;
            if (tex == null || tex.height <= 0) return grid;

            float tilePixels = (float)tex.height / grid.y;
            grid.x = Mathf.Max(1, Mathf.RoundToInt(tex.width / tilePixels));
            return grid;
        }

        /// <summary>
        /// UV rectangle (0..1) of one atlas tile. Rows are counted from the top of the image,
        /// while Unity's UV origin (0,0) is the bottom-left, hence the flip.
        /// </summary>
        private static Rect TileRect(Vector2Int tile, Vector2Int grid)
        {
            int cols = Mathf.Max(1, grid.x);
            int rows = Mathf.Max(1, grid.y);
            float w = 1f / cols;
            float h = 1f / rows;
            int cx = Mathf.Clamp(tile.x, 0, cols - 1);
            int cy = Mathf.Clamp(tile.y, 0, rows - 1);
            return new Rect(cx * w, 1f - (cy + 1) * h, w, h);
        }

        /// <summary>
        /// Adds one quad: 4 vertices, 2 triangles. a = bottom-left, b = top-left, c = top-right, d = bottom-right
        /// as seen from the front, which gives Unity's clockwise front-face winding.
        /// <paramref name="altDiagonal"/> splits along b-d instead of a-c.
        /// </summary>
        private void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                             Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD, bool altDiagonal)
        {
            int i = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);

            // One flat normal per quad (cross of the diagonals also works for slightly non-planar quads).
            Vector3 normal = Vector3.Cross(c - a, d - b).normalized;
            normals.Add(normal); normals.Add(normal); normals.Add(normal); normals.Add(normal);

            uvs.Add(uvA); uvs.Add(uvB); uvs.Add(uvC); uvs.Add(uvD);

            if (altDiagonal)
            {
                triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 3);
                triangles.Add(i + 1); triangles.Add(i + 2); triangles.Add(i + 3);
            }
            else
            {
                triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
                triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 3);
            }
        }

        #endregion
    }
}
