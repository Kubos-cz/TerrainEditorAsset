using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainEditor
{
    /// <summary>
    /// Lines and flat quads drawn on top of everything for one frame (docs/TrackBuilding.md section 6.3):
    /// <see cref="Begin"/>, add shapes in world space, <see cref="Render"/>. Lines are quads turned to the camera.
    /// </summary>
    public sealed class TrackOverlay : System.IDisposable
    {
        public const string ShaderName = "Hidden/TerrainEditor/TrackOverlay";

        private readonly List<Vector3> verts = new List<Vector3>();
        private readonly List<Color> colors = new List<Color>();
        private readonly List<int> tris = new List<int>();
        private Mesh mesh;
        private Material material;
        private Camera camera;

        /// <summary>Number of vertices added since <see cref="Begin"/> (for tests).</summary>
        public int VertexCount => verts.Count;

        public TrackOverlay(Shader shader)
        {
            if (shader == null) shader = Shader.Find(ShaderName);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader != null) material = new Material(shader) { hideFlags = HideFlags.DontSave };
            mesh = new Mesh { name = "TrackOverlay", hideFlags = HideFlags.DontSave, indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
        }

        public void Begin(Camera cam)
        {
            camera = cam;
            verts.Clear();
            colors.Clear();
            tris.Clear();
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            int v = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            for (int i = 0; i < 4; i++) colors.Add(color);
            tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
            tris.Add(v); tris.Add(v + 2); tris.Add(v + 3);
        }

        public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color color) => Quad(a, b, c, c, color);

        /// <summary>A line <paramref name="width"/> world units wide, turned to face the camera.</summary>
        public void Line(Vector3 a, Vector3 b, float width, Color color)
        {
            if (camera == null) return;
            Vector3 along = b - a;
            if (along.sqrMagnitude < 1e-10f) return;
            Vector3 toCamera = camera.transform.position - (a + b) * 0.5f;
            Vector3 side = Vector3.Cross(along, toCamera).normalized * (width * 0.5f);
            Quad(a - side, a + side, b + side, b - side, color);
        }

        /// <summary>A closed outline through the points.</summary>
        public void Loop(float width, Color color, params Vector3[] points)
        {
            for (int i = 0; i < points.Length; i++) Line(points[i], points[(i + 1) % points.Length], width, color);
        }

        public void Render()
        {
            if (material == null || mesh == null || verts.Count == 0) return;
            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            var parameters = new RenderParams(material)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                worldBounds = mesh.bounds,
                camera = camera,
            };
            Graphics.RenderMesh(parameters, mesh, 0, Matrix4x4.identity);
        }

        public void Dispose()
        {
            Destroy(mesh);
            Destroy(material);
            mesh = null;
            material = null;
        }

        private static void Destroy(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o);
            else Object.DestroyImmediate(o);
        }
    }
}
