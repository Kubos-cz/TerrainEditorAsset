using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Water: purely visual, no physics. Every column stores a water level (in voxels). Where the level is above
    /// the column's lowest corner, a flat water surface is drawn at that level, plus water "walls" where the water
    /// would otherwise end in mid-air (at the edge of the world, or next to lower dry ground).
    ///
    /// Water quads go into the mesh's second submesh, so the renderer draws them with a second material
    /// (a transparent water material) while the terrain keeps the atlas material. The collider and
    /// the brush raycast ignore the water geometry.
    /// </summary>
    public partial class VoxelTerrain
    {
        /// <summary>Most columns one <see cref="FloodWater"/> call may fill. Stops a click from flooding the whole map.</summary>
        public const int DefaultMaxFloodColumns = 4096;

        #region Water data

        /// <summary>Water level of a column in voxels (0 = none). 0 outside the grid.</summary>
        public int GetWater(int x, int z) =>
            InBounds(x, z) && water != null && water.Length == sizeX * sizeZ ? water[x + z * sizeX] : 0;

        public void SetWater(int x, int z, int level)
        {
            if (!InBounds(x, z)) return;
            if (water == null || water.Length != sizeX * sizeZ) water = new int[sizeX * sizeZ];
            level = Mathf.Clamp(level, 0, maxHeight);
            int i = x + z * sizeX;
            if (water[i] == level) return;
            water[i] = level;
            dirty = true;
            dataChanged = true;
        }

        /// <summary>True when the column is (at least partly) under water: its water level is above its lowest corner.</summary>
        public bool HasWater(int x, int z) => GetWater(x, z) > GetMinHeight(x, z);

        /// <summary>Height of the visible water surface in grid units (voxels), slightly below the water level.</summary>
        public float WaterSurfaceY(int x, int z) => GetWater(x, z) - WaterSurfaceOffset;

        /// <summary>World-space height of the water surface of a column.</summary>
        public float WaterSurfaceWorldY(int x, int z) => GridToWorld(new Vector3(x + 0.5f, WaterSurfaceY(x, z), z + 0.5f)).y;

        /// <summary>Removes all water from this terrain.</summary>
        public void ClearWater()
        {
            if (water == null) return;
            for (int i = 0; i < water.Length; i++) water[i] = 0;
            dirty = true;
            dataChanged = true;
        }

        private bool HasWaterAcrossBlocks(int x, int z, out int level)
        {
            VoxelTerrain owner = Owner(x, z, out int lx, out int lz);
            level = owner != null ? owner.GetWater(lx, lz) : 0;
            return owner != null && owner.HasWater(lx, lz);
        }

        #endregion

        #region Water voxels (brush editing)

        /// <summary>
        /// Water brush, left click: adds one "water voxel", the same way the ground brush adds a cube.
        /// - water surface: the water there rises one voxel.
        /// - top face: water one voxel deep on top of it (a slope is filled up to its top first).
        /// - wall: water in the neighbouring column, up to the clicked layer.
        /// - empty ground: one voxel of water.
        /// Water doesn't flow: it stays exactly where it is put. Returns true and rebuilds if anything changed.
        /// </summary>
        public bool TryAddWater(VoxelHit hit)
        {
            LastEditRefusal = null;
            int x = hit.column.x, z = hit.column.y;
            VoxelTerrain target = this;
            int tx = x, tz = z, level;

            if (hit.isWater) level = GetWater(x, z) + 1;
            else if (hit.isGround) level = 1;
            else if (hit.isTop) level = IsFlat(x, z) ? GetHeight(x, z) + 1 : GetHeight(x, z);
            else
            {
                target = Owner(x + hit.normal.x, z + hit.normal.z, out tx, out tz);
                if (target == null) return false;
                level = hit.layer + 1;
            }

            if (level > target.maxHeight || target.GetMinHeight(tx, tz) >= level) return false;
            if (target.HasWater(tx, tz) && target.GetWater(tx, tz) >= level) return false;
            if (!target.Commit(tx, tz, target.CopyCorners(tx, tz), level)) return false;
            target.RebuildAround(tx, tz);
            return true;
        }

        /// <summary>
        /// Water brush, right click: the water under the cursor drops one voxel; the last voxel removes it
        /// completely. Only acts when the cursor is on water. Returns true and rebuilds if anything changed.
        /// </summary>
        public bool TryRemoveWater(VoxelHit hit)
        {
            LastEditRefusal = null;
            if (!hit.isWater) return false;
            int x = hit.column.x, z = hit.column.y;
            int level = GetWater(x, z) - 1;
            if (!Commit(x, z, CopyCorners(x, z), level > GetMinHeight(x, z) ? level : 0)) return false;
            RebuildAround(x, z);
            return true;
        }

        /// <summary>
        /// Outline for the water brush: the water surface square when the hit is on water, otherwise the whole
        /// face that was hit (water brushes never select edges). Returns the point count (4, or 0).
        /// </summary>
        public int GetWaterOutline(VoxelHit hit, Vector3[] points)
        {
            if (!hit.isWater)
            {
                hit.edge = -1;
                return GetSelectionOutline(hit, points);
            }
            int x = hit.column.x, z = hit.column.y;
            float y = WaterSurfaceY(x, z);
            points[0] = GridToWorld(new Vector3(x, y, z));
            points[1] = GridToWorld(new Vector3(x + 1, y, z));
            points[2] = GridToWorld(new Vector3(x + 1, y, z + 1));
            points[3] = GridToWorld(new Vector3(x, y, z + 1));
            return 4;
        }

        #endregion

        #region Flood / drain (brush helpers, work across block borders)

        private struct Cell
        {
            public VoxelTerrain t;
            public int x, z;
            public Cell(VoxelTerrain t, int x, int z) { this.t = t; this.x = x; this.z = z; }
        }

        private static readonly Vector2Int[] Dir4 =
            { new Vector2Int(0, -1), new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(-1, 0) };

        /// <summary>
        /// Fills the basin around column (x, z) with water up to <paramref name="level"/>: every connected column
        /// whose lowest corner is below that level gets water (across block borders too). If more than
        /// <paramref name="maxColumns"/> columns would be filled, the water would "leak" over the map, so
        /// nothing changes and false is returned. Changed blocks are rebuilt.
        /// </summary>
        public bool FloodWater(int x, int z, int level, int maxColumns = DefaultMaxFloodColumns)
        {
            LastEditRefusal = null;
            level = Mathf.Clamp(level, 0, maxHeight);
            if (!InBounds(x, z) || GetMinHeight(x, z) >= level || GetWater(x, z) >= level) return false;

            var cells = new List<Cell>();
            var visited = new HashSet<(VoxelTerrain, int)>();
            var queue = new Queue<Cell>();
            queue.Enqueue(new Cell(this, x, z));
            visited.Add((this, x + z * sizeX));

            while (queue.Count > 0)
            {
                Cell c = queue.Dequeue();
                cells.Add(c);
                if (cells.Count > maxColumns) return false;

                foreach (Vector2Int dir in Dir4)
                {
                    VoxelTerrain n = c.t.Owner(c.x + dir.x, c.z + dir.y, out int nx, out int nz);
                    if (n == null || !visited.Add((n, nx + nz * n.sizeX))) continue;
                    if (n.GetMinHeight(nx, nz) >= level) continue; // shore: dry land holds the water in
                    queue.Enqueue(new Cell(n, nx, nz));
                }
            }

            // All or nothing: one refused column refuses the flood.
            foreach (Cell c in cells)
                if (c.t.GetWater(c.x, c.z) < level && !c.t.EditAllowed(c.x, c.z, c.t.CopyCorners(c.x, c.z), level))
                    return false;

            var changed = new HashSet<VoxelTerrain>();
            foreach (Cell c in cells)
            {
                if (c.t.GetWater(c.x, c.z) >= level) continue;
                c.t.SetWater(c.x, c.z, level);
                changed.Add(c.t);
            }
            RebuildWithNeighbours(changed);
            return changed.Count > 0;
        }

        /// <summary>Removes the connected body of water that column (x, z) belongs to. Changed blocks are rebuilt.</summary>
        public bool DrainWater(int x, int z)
        {
            LastEditRefusal = null;
            if (!InBounds(x, z) || GetWater(x, z) <= 0) return false;

            var visited = new HashSet<(VoxelTerrain, int)>();
            var queue = new Queue<Cell>();
            var changed = new HashSet<VoxelTerrain>();
            queue.Enqueue(new Cell(this, x, z));
            visited.Add((this, x + z * sizeX));

            while (queue.Count > 0)
            {
                Cell c = queue.Dequeue();
                c.t.SetWater(c.x, c.z, 0);
                changed.Add(c.t);

                foreach (Vector2Int dir in Dir4)
                {
                    VoxelTerrain n = c.t.Owner(c.x + dir.x, c.z + dir.y, out int nx, out int nz);
                    if (n == null || n.GetWater(nx, nz) <= 0 || !visited.Add((n, nx + nz * n.sizeX))) continue;
                    queue.Enqueue(new Cell(n, nx, nz));
                }
            }
            RebuildWithNeighbours(changed);
            return true;
        }

        /// <summary>Rebuilds the given blocks and their neighbours (water walls on a border depend on the next block).</summary>
        private static void RebuildWithNeighbours(HashSet<VoxelTerrain> blocks)
        {
            var all = new HashSet<VoxelTerrain>();
            foreach (VoxelTerrain b in blocks)
                foreach (VoxelTerrain n in b.GetSelfAndNeighbours()) all.Add(n);
            foreach (VoxelTerrain b in all) b.Rebuild();
        }

        #endregion

        #region Water mesh

        /// <summary>Water surface and side quads of one column, into the water lists (second submesh).</summary>
        private void AddWater(int x, int z, float s, float surfaceOffset)
        {
            int level = GetWater(x, z);
            float top = level - surfaceOffset;

            Vector3 p0 = new Vector3(x * s, top * s, z * s);
            Vector3 p1 = new Vector3((x + 1) * s, top * s, z * s);
            Vector3 p2 = new Vector3((x + 1) * s, top * s, (z + 1) * s);
            Vector3 p3 = new Vector3(x * s, top * s, (z + 1) * s);
            // UVs in grid units, so a water texture tiles once per voxel and lines up across columns and blocks.
            AddWaterQuad(p0, p3, p2, p1,
                new Vector2(x, z), new Vector2(x, z + 1), new Vector2(x + 1, z + 1), new Vector2(x + 1, z));

            for (int edge = 0; edge < 4; edge++)
            {
                Vector3Int n = EdgeNormal[edge];
                int nx = x + n.x, nz = z + n.z;
                // Neighbour under water at the same level or higher: the water continues, no side needed.
                if (HasWaterAcrossBlocks(nx, nz, out int nLevel) && nLevel >= level) continue;

                int left = edge, right = (edge + 1) % 4;
                // The water side starts on whatever is in front of it: the neighbour's ground along this edge,
                // or a lower body of water.
                int bL = GetCornerAcrossBlocks(nx, nz, (edge + 3) % 4);
                int bR = GetCornerAcrossBlocks(nx, nz, (edge + 2) % 4);
                float bottom = Mathf.Min(bL, bR);
                if (HasWaterAcrossBlocks(nx, nz, out int lower)) bottom = Mathf.Max(bottom, lower - surfaceOffset);
                // ... but never below this column's own ground at that edge.
                bottom = Mathf.Max(bottom, Mathf.Min(GetCorner(x, z, left), GetCorner(x, z, right)));
                if (bottom >= top) continue;

                Vector2Int oL = CornerOffset[left], oR = CornerOffset[right];
                float lx = (x + oL.x) * s, lz = (z + oL.y) * s;
                float rx = (x + oR.x) * s, rz = (z + oR.y) * s;
                AddWaterQuad(new Vector3(lx, bottom * s, lz), new Vector3(lx, top * s, lz),
                             new Vector3(rx, top * s, rz), new Vector3(rx, bottom * s, rz),
                             new Vector2(0, bottom), new Vector2(0, top), new Vector2(1, top), new Vector2(1, bottom));
            }
        }

        /// <summary>Like AddQuad, for the water submesh. a = bottom-left, b = top-left, c = top-right, d = bottom-right.</summary>
        private void AddWaterQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                                  Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD)
        {
            int i = waterVertices.Count; // made absolute (offset by the terrain vertex count) in BuildMesh
            waterVertices.Add(a); waterVertices.Add(b); waterVertices.Add(c); waterVertices.Add(d);
            Vector3 normal = Vector3.Cross(c - a, d - b).normalized;
            waterNormals.Add(normal); waterNormals.Add(normal); waterNormals.Add(normal); waterNormals.Add(normal);
            waterUVs.Add(uvA); waterUVs.Add(uvB); waterUVs.Add(uvC); waterUVs.Add(uvD);
            waterTriangles.Add(i); waterTriangles.Add(i + 1); waterTriangles.Add(i + 2);
            waterTriangles.Add(i); waterTriangles.Add(i + 2); waterTriangles.Add(i + 3);
        }

        /// <summary>
        /// Gives the renderer one material per submesh: the terrain material, plus the water material when there
        /// is water. Only assigns when something changed, so the scene isn't dirtied on every rebuild.
        /// </summary>
        private void ApplyMaterials(bool hasWaterMesh)
        {
            var rend = GetComponent<MeshRenderer>();
            if (rend == null) return;
            Material[] current = rend.sharedMaterials;
            Material terrainMat = current.Length > 0 ? current[0] : null;

            if (!hasWaterMesh)
            {
                if (current.Length > 1) rend.sharedMaterials = new[] { terrainMat };
                return;
            }

            Material waterMat = WaterMaterial != null ? WaterMaterial : GetDefaultWaterMaterial();
            if (current.Length == 2 && current[1] == waterMat) return;
            rend.sharedMaterials = new[] { terrainMat, waterMat };
        }

        /// <summary>A plain transparent blue URP/Lit material, used when no water material is assigned.</summary>
        private static Material GetDefaultWaterMaterial()
        {
            if (defaultWaterMaterial != null) return defaultWaterMaterial;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) return null;

            var m = new Material(shader) { name = "VoxelWater (default)", hideFlags = HideFlags.DontSave };
            var color = new Color(0.15f, 0.45f, 0.85f, 0.6f);
            m.SetColor("_BaseColor", color);
            m.SetColor("_Color", color);
            m.SetFloat("_Smoothness", 0.85f);
            // URP/Lit transparent setup (what the material inspector does when Surface Type = Transparent).
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetShaderPassEnabled("DepthOnly", false);
            m.SetShaderPassEnabled("ShadowCaster", false);
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            defaultWaterMaterial = m;
            return m;
        }

        #endregion
    }
}
