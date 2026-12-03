using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Turns a grid of small voxels into a mesh with a palette texture: one quad per exposed face (no merging, so every
    /// face keeps its own colour), UVs a small square inside the colour's palette pixel. The editor's vehicle menus and
    /// the crash damage share it, so a damaged vehicle is drawn exactly like an undamaged one.
    /// </summary>
    public static class VoxelMesher
    {
        /// <summary>Tiles per small voxel (16 to a tile).</summary>
        public const float Texel = 1f / 16f;
        /// <summary>Colours per row of the palette texture.</summary>
        public const int PaletteWidth = 16;

        private static readonly (Vector3Int n, Vector3Int u, Vector3Int v)[] Faces =
        {
            (Vector3Int.right,   Vector3Int.forward, Vector3Int.up),
            (Vector3Int.left,    Vector3Int.back,    Vector3Int.up),
            (Vector3Int.up,      Vector3Int.right,   Vector3Int.forward),
            (Vector3Int.down,    Vector3Int.right,   Vector3Int.back),
            (Vector3Int.forward, Vector3Int.left,    Vector3Int.up),
            (Vector3Int.back,    Vector3Int.right,   Vector3Int.up),
        };

        private static readonly List<Vector3> vertexBuffer = new List<Vector3>(16384), normalBuffer = new List<Vector3>(16384);
        private static readonly List<Vector2> uvBuffer = new List<Vector2>(16384);
        private static readonly List<int> triangleBuffer = new List<int>(24576);

        /// <summary>Fills <paramref name="mesh"/> (cleared first) from the cells, each a palette index.</summary>
        public static void Build(IReadOnlyDictionary<Vector3Int, int> cells, int paletteCount, Mesh mesh)
        {
            int height = Mathf.Max(1, (paletteCount + PaletteWidth - 1) / PaletteWidth);
            // Reused between calls: a damaged vehicle is redrawn often, and these lists hold a few thousand quads.
            List<Vector3> verts = vertexBuffer, normals = normalBuffer;
            List<Vector2> uvs = uvBuffer;
            List<int> tris = triangleBuffer;
            verts.Clear(); normals.Clear(); uvs.Clear(); tris.Clear();
            foreach (KeyValuePair<Vector3Int, int> voxel in cells)
            {
                int k = voxel.Value;
                var uv = new Vector2((k % PaletteWidth + 0.5f) / PaletteWidth, (k / PaletteWidth + 0.5f) / height);
                Vector2 du = new Vector2(0.25f / PaletteWidth, 0f), dv = new Vector2(0f, 0.25f / height);
                Vector3 centre = (voxel.Key + new Vector3(0.5f, 0.5f, 0.5f)) * Texel;
                foreach (var (n, u, v) in Faces)
                {
                    if (cells.ContainsKey(voxel.Key + n)) continue;
                    Vector3 c = centre + (Vector3)n * (0.5f * Texel);
                    Vector3 hu = (Vector3)u * (0.5f * Texel), hv = (Vector3)v * (0.5f * Texel);
                    int start = verts.Count;
                    verts.Add(c - hu - hv); verts.Add(c - hu + hv); verts.Add(c + hu + hv); verts.Add(c + hu - hv);
                    for (int i = 0; i < 4; i++) normals.Add(n);
                    uvs.Add(uv - du - dv); uvs.Add(uv - du + dv); uvs.Add(uv + du + dv); uvs.Add(uv + du - dv);
                    bool flip = Vector3.Dot(Vector3.Cross(verts[start + 1] - verts[start], verts[start + 2] - verts[start]), n) < 0f;
                    if (!flip) { tris.Add(start); tris.Add(start + 1); tris.Add(start + 2); tris.Add(start); tris.Add(start + 2); tris.Add(start + 3); }
                    else { tris.Add(start); tris.Add(start + 2); tris.Add(start + 1); tris.Add(start); tris.Add(start + 3); tris.Add(start + 2); }
                }
            }

            mesh.Clear();
            mesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }
    }
}
