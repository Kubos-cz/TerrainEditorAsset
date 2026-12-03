using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainEditor
{
    /// <summary>Triangles being collected for one material: quads, pixel boxes and shapes swept along track.</summary>
    public sealed class TrackMeshData
    {
        public readonly List<Vector3> Vertices = new List<Vector3>();
        public readonly List<Vector3> Normals = new List<Vector3>();
        public readonly List<Vector2> UVs = new List<Vector2>();
        public readonly List<int> Triangles = new List<int>();

        public bool IsEmpty => Vertices.Count == 0;

        public void Clear()
        {
            Vertices.Clear();
            Normals.Clear();
            UVs.Clear();
            Triangles.Clear();
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd,
                         Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            int s = Vertices.Count;
            Vertices.Add(a); Vertices.Add(b); Vertices.Add(c); Vertices.Add(d);
            Normals.Add(na); Normals.Add(nb); Normals.Add(nc); Normals.Add(nd);
            UVs.Add(ua); UVs.Add(ub); UVs.Add(uc); UVs.Add(ud);
            // Unity front faces: cross(b - a, c - a) points along the normal.
            bool flip = Vector3.Dot(Vector3.Cross(b - a, c - a), na + nb + nc + nd) < 0f;
            if (!flip)
            {
                Triangles.Add(s); Triangles.Add(s + 1); Triangles.Add(s + 2);
                Triangles.Add(s); Triangles.Add(s + 2); Triangles.Add(s + 3);
            }
            else
            {
                Triangles.Add(s); Triangles.Add(s + 2); Triangles.Add(s + 1);
                Triangles.Add(s); Triangles.Add(s + 3); Triangles.Add(s + 2);
            }
        }

        /// <summary>
        /// A box like the decorations' pixel boxes: UVs in voxels from each face corner, V up on the sides. With
        /// <paramref name="alignedUVs"/> the UVs come from the position instead, so boxes put together show one
        /// unbroken texture.
        /// </summary>
        public void Box(Vector3 centre, Quaternion rotation, Vector3 size, bool alignedUVs = false)
        {
            Vector3 h = size * 0.5f;
            var faces = new (Vector3 n, Vector3 u, Vector3 v)[]
            {
                (Vector3.right,   Vector3.back,    Vector3.up),
                (Vector3.left,    Vector3.forward, Vector3.up),
                (Vector3.forward, Vector3.right,   Vector3.up),
                (Vector3.back,    Vector3.left,    Vector3.up),
                (Vector3.up,      Vector3.right,   Vector3.forward),
                (Vector3.down,    Vector3.right,   Vector3.back),
            };
            foreach (var (n, u, v) in faces)
            {
                float hu = Mathf.Abs(Vector3.Dot(h, u)), hv = Mathf.Abs(Vector3.Dot(h, v));
                Vector3 c = Vector3.Scale(n, h);
                var p = new Vector3[4];
                var t = new Vector2[4];
                for (int i = 0; i < 4; i++)
                {
                    float su = i == 0 || i == 1 ? -1f : 1f;
                    float sv = i == 0 || i == 3 ? -1f : 1f;
                    Vector3 local = c + u * (su * hu) + v * (sv * hv);
                    p[i] = centre + rotation * local;
                    t[i] = alignedUVs
                        ? new Vector2(Vector3.Dot(centre + local, u), Vector3.Dot(centre + local, v))
                        : new Vector2((su + 1f) * hu, (sv + 1f) * hv);
                }
                Vector3 wn = rotation * n;
                Quad(p[0], p[1], p[2], p[3], wn, wn, wn, wn, t[0], t[1], t[2], t[3]);
            }
        }

        /// <summary>An axis-aligned box from its corners, with position-aligned UVs.</summary>
        public void Block(Vector3 min, Vector3 max) =>
            Box((min + max) * 0.5f, Quaternion.identity, max - min, true);
    }

    /// <summary>
    /// The mesh helpers of the track: shapes swept along an <see cref="ITrackPath"/>, used by the sample pieces menu
    /// and, in Play mode, by <see cref="TrackStructures"/>. Units are voxels; 1 UV = 16 texels.
    /// </summary>
    public static class TrackMeshBuilder
    {
        /// <summary>Straight sideways (to the right) of a path direction, level even where the path climbs.</summary>
        public static Vector3 Right(Vector3 forward) => Vector3.Cross(Vector3.up, forward).normalized;

        /// <summary>
        /// Sweep steps for a whole path: 4 per tile on straights and ramps, 32 or 44 on the quarter curves, and about
        /// as fine as the small curve (8 per tile) on S-curves.
        /// </summary>
        public static int Segments(TrackPathKind kind, float size, float length)
        {
            switch (kind)
            {
                case TrackPathKind.CurveRight:
                case TrackPathKind.CurveLeft:
                    return size <= 3f ? 32 : 44;
                case TrackPathKind.SCurve:
                    return Mathf.Max(1, Mathf.RoundToInt(length * 8f));
                default:
                    return Mathf.Max(1, Mathf.RoundToInt(length * 4f));
            }
        }

        /// <summary>
        /// Extrudes a rectangle (across a0..a1 from the centreline, height y0..y1) along the path: top, both
        /// sides and both end caps. Top UVs: U along the track, V across (from <paramref name="topV"/>); side UVs:
        /// U along, V up. On a curve U follows each edge's own length, so texels stay square-ish. Heights are
        /// vertical, so on a ramp the top and underside follow the slope and the ends stay upright.
        /// </summary>
        public static void Sweep(TrackMeshData m, ITrackPath path, int segments, float a0, float a1, float y0, float y1,
                                 float topV)
        {
            Vector3 up = Vector3.up;
            float h = y1 - y0, w = a1 - a0;
            for (int i = 0; i < segments; i++)
            {
                float s0 = path.Length * i / segments, s1 = path.Length * (i + 1) / segments;
                path.Sample(s0, out Vector3 p0, out Vector3 f0);
                path.Sample(s1, out Vector3 p1, out Vector3 f1);
                Vector3 r0 = Right(f0), r1 = Right(f1);
                Vector3 n0 = Vector3.Cross(f0, r0).normalized, n1 = Vector3.Cross(f1, r1).normalized;
                float u00 = s0 * path.LengthScale(a0), u01 = s1 * path.LengthScale(a0);
                float u10 = s0 * path.LengthScale(a1), u11 = s1 * path.LengthScale(a1);

                // top
                m.Quad(p0 + r0 * a0 + up * y1, p0 + r0 * a1 + up * y1, p1 + r1 * a1 + up * y1, p1 + r1 * a0 + up * y1,
                       n0, n0, n1, n1,
                       new Vector2(u00, topV), new Vector2(u10, topV + w), new Vector2(u11, topV + w), new Vector2(u01, topV));
                // left side (a0) and right side (a1)
                m.Quad(p0 + r0 * a0 + up * y0, p1 + r1 * a0 + up * y0, p1 + r1 * a0 + up * y1, p0 + r0 * a0 + up * y1,
                       -r0, -r1, -r1, -r0,
                       new Vector2(u00, 0), new Vector2(u01, 0), new Vector2(u01, h), new Vector2(u00, h));
                m.Quad(p0 + r0 * a1 + up * y0, p1 + r1 * a1 + up * y0, p1 + r1 * a1 + up * y1, p0 + r0 * a1 + up * y1,
                       r0, r1, r1, r0,
                       new Vector2(u10, 0), new Vector2(u11, 0), new Vector2(u11, h), new Vector2(u10, h));
            }

            // end caps
            for (int end = 0; end < 2; end++)
            {
                path.Sample(end == 0 ? 0f : path.Length, out Vector3 p, out Vector3 f);
                Vector3 r = Right(f), flat = new Vector3(f.x, 0f, f.z).normalized, n = end == 0 ? -flat : flat;
                m.Quad(p + r * a0 + up * y0, p + r * a1 + up * y0, p + r * a1 + up * y1, p + r * a0 + up * y1,
                       n, n, n, n,
                       new Vector2(0, 0), new Vector2(w, 0), new Vector2(w, h), new Vector2(0, h));
            }
        }

        /// <summary>
        /// One step of a four-sided shape along a path from <paramref name="s0"/> to <paramref name="s1"/>, with its
        /// underside too. The cross-sections give (across, height above the path) in the order bottom left, bottom
        /// right, top right, top left; they may differ at the two ends. The ends are closed on request.
        /// </summary>
        public static void Prism(TrackMeshData m, ITrackPath path, float s0, float s1, Vector2[] section0,
                                 Vector2[] section1, bool capStart, bool capEnd)
        {
            path.Sample(s0, out Vector3 p0, out Vector3 f0);
            path.Sample(s1, out Vector3 p1, out Vector3 f1);
            Vector3 r0 = Right(f0), r1 = Right(f1);
            Vector3 At(Vector3 p, Vector3 r, Vector2 c) => p + r * c.x + Vector3.up * c.y;

            Vector2 middle = Vector2.zero;
            for (int i = 0; i < 4; i++) middle += (section0[i] + section1[i]) * 0.125f;
            Vector3 centre = (At(p0, r0, middle) + At(p1, r1, middle)) * 0.5f;

            float v = 0f;
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                Vector3 a = At(p0, r0, section0[i]), b = At(p0, r0, section0[j]);
                Vector3 c = At(p1, r1, section1[j]), d = At(p1, r1, section1[i]);
                Vector3 normal = Vector3.Cross(c - a, d - b);
                if (normal.sqrMagnitude < 1e-12f) continue;
                normal.Normalize();
                if (Vector3.Dot(normal, (a + b + c + d) * 0.25f - centre) < 0f) normal = -normal;

                // Sides keep V upright (v = height), tops and undersides run V across.
                Vector2 edge = section0[j] - section0[i];
                bool side = Mathf.Abs(edge.y) > Mathf.Abs(edge.x);
                float width = edge.magnitude;
                // Side V is measured from the path, so the pixel rows follow a ramp.
                float va0 = side ? section0[i].y : v, vb0 = side ? section0[j].y : v + width;
                float va1 = side ? section1[i].y : v, vb1 = side ? section1[j].y : v + width;
                m.Quad(a, b, c, d, normal, normal, normal, normal,
                       new Vector2(s0, va0), new Vector2(s0, vb0), new Vector2(s1, vb1), new Vector2(s1, va1));
                v += width;
            }

            if (capStart) Cap(m, p0, r0, -new Vector3(f0.x, 0f, f0.z).normalized, section0);
            if (capEnd) Cap(m, p1, r1, new Vector3(f1.x, 0f, f1.z).normalized, section1);
        }

        private static void Cap(TrackMeshData m, Vector3 p, Vector3 r, Vector3 normal, Vector2[] section)
        {
            var points = new Vector3[4];
            var uv = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                points[i] = p + r * section[i].x + Vector3.up * section[i].y;
                uv[i] = new Vector2(section[i].x, points[i].y);
            }
            m.Quad(points[0], points[1], points[2], points[3], normal, normal, normal, normal, uv[0], uv[1], uv[2], uv[3]);
        }

        /// <summary>Fills a mesh with one submesh per non-empty part, in order.</summary>
        public static void Fill(Mesh mesh, params TrackMeshData[] parts)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var submeshes = new List<List<int>>();
            foreach (TrackMeshData part in parts)
            {
                if (part == null || part.IsEmpty) continue;
                int offset = vertices.Count;
                vertices.AddRange(part.Vertices);
                normals.AddRange(part.Normals);
                uvs.AddRange(part.UVs);
                var triangles = new List<int>(part.Triangles.Count);
                foreach (int t in part.Triangles) triangles.Add(t + offset);
                submeshes.Add(triangles);
            }
            mesh.Clear();
            mesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = Mathf.Max(1, submeshes.Count);
            for (int i = 0; i < submeshes.Count; i++) mesh.SetTriangles(submeshes[i], i);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
        }
    }
}
