using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>The column lists the brush works on, and their outlines (docs/TerrainBrush.md section 5.3). All columns are world columns.</summary>
    public static class VoxelBrushFootprint
    {
        /// <summary>All columns centre ± size/2 that resolve, row-major from (minX, minZ).</summary>
        public static List<Vector2Int> Square(VoxelWorld w, VoxelTerrain t, Vector2Int centre, int size)
        {
            int half = size / 2;
            var list = new List<Vector2Int>(size * size);
            for (int z = centre.y - half; z <= centre.y + half; z++)
                for (int x = centre.x - half; x <= centre.x + half; x++)
                {
                    var c = new Vector2Int(x, z);
                    if (VoxelColumns.Resolve(w, t, c, out _, out _) != null) list.Add(c);
                }
            return list;
        }

        /// <summary>The box between a and b; each side is clamped to maxSide (extending from a toward b). Resolved columns only.</summary>
        public static List<Vector2Int> Rect(VoxelWorld w, VoxelTerrain t, Vector2Int a, Vector2Int b, int maxSide = 64)
        {
            int width = Mathf.Min(Mathf.Abs(b.x - a.x) + 1, maxSide);
            int depth = Mathf.Min(Mathf.Abs(b.y - a.y) + 1, maxSide);
            int minX = b.x >= a.x ? a.x : a.x - (width - 1);
            int minZ = b.y >= a.y ? a.y : a.y - (depth - 1);
            var list = new List<Vector2Int>(width * depth);
            for (int z = minZ; z < minZ + depth; z++)
                for (int x = minX; x < minX + width; x++)
                {
                    var c = new Vector2Int(x, z);
                    if (VoxelColumns.Resolve(w, t, c, out _, out _) != null) list.Add(c);
                }
            return list;
        }

        /// <summary>Whether a world column is in the list.</summary>
        public static bool Contains(IReadOnlyList<Vector2Int> columns, Vector2Int c)
        {
            for (int i = 0; i < columns.Count; i++)
                if (columns[i] == c) return true;
            return false;
        }

        private static readonly Vector2Int[] NeighbourOffset =
            { new Vector2Int(0, -1), new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(-1, 0) };

        /// <summary>
        /// Outline of an area, following the live terrain. outer = the border (plus vertical joins where the border
        /// steps up or down), inner = the grid lines between columns (each drawn once).
        /// </summary>
        public static void Outline(VoxelWorld w, VoxelTerrain t, IReadOnlyList<Vector2Int> columns,
            List<(Vector3 a, Vector3 b)> outer, List<(Vector3 a, Vector3 b)> inner)
        {
            outer.Clear();
            inner.Clear();
            var set = new HashSet<Vector2Int>(columns);
            var heights = new Dictionary<Vector2Int, Vector2>(); // key: rounded XZ, value: (min y, max y) of border endpoints

            for (int i = 0; i < columns.Count; i++)
            {
                VoxelTerrain block = VoxelColumns.Resolve(w, t, columns[i], out int lx, out int lz);
                if (block == null) continue;
                for (int e = 0; e < 4; e++)
                {
                    Vector3 p0 = block.CornerWorld(lx, lz, e);
                    Vector3 p1 = block.CornerWorld(lx, lz, (e + 1) % 4);
                    if (!set.Contains(columns[i] + NeighbourOffset[e]))
                    {
                        outer.Add((p0, p1));
                        Track(heights, p0);
                        Track(heights, p1);
                    }
                    else if (e == 1 || e == 2) inner.Add((p0, p1));
                }
            }

            foreach (KeyValuePair<Vector2Int, Vector2> kv in heights)
            {
                if (kv.Value.y - kv.Value.x < 1e-4f) continue;
                var xz = new Vector3(kv.Key.x * 0.001f, 0f, kv.Key.y * 0.001f);
                outer.Add((new Vector3(xz.x, kv.Value.x, xz.z), new Vector3(xz.x, kv.Value.y, xz.z)));
            }
        }

        private static void Track(Dictionary<Vector2Int, Vector2> map, Vector3 p)
        {
            var key = new Vector2Int(Mathf.RoundToInt(p.x * 1000f), Mathf.RoundToInt(p.z * 1000f));
            if (map.TryGetValue(key, out Vector2 v)) map[key] = new Vector2(Mathf.Min(v.x, p.y), Mathf.Max(v.y, p.y));
            else map[key] = new Vector2(p.y, p.y);
        }
    }
}
