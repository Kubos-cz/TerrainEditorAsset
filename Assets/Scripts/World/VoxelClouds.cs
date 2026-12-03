using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainEditor
{
    /// <summary>
    /// Blocky voxel clouds drifting above the world.
    ///
    /// A handful of cloud shapes are built once from seeded noise (flat, 1 to 3 layers of big cubes, hidden
    /// faces skipped) and shared by all clouds. Each cloud is one renderer that moves with the wind and wraps
    /// around the cloud area, so the sky never runs empty. Clouds fade out near the edges of the area (no
    /// popping when they wrap) and when the camera gets close (zooming through them).
    ///
    /// Colours come from <c>VoxelCloud.png</c>, a 4 x 1 shade ramp (top, upper side, lower side, bottom) taken
    /// from the snow ramp of the world atlas; the lit material adds the sun's shading per face.
    ///
    /// Two materials: an opaque one for whole clouds (depth-sorted, batched, and used for the shadow) and a
    /// transparent copy only while a cloud fades. URP turns the shadow pass off on transparent materials, so
    /// each cloud also has a shadow-only child with the opaque material; its shadow stays while the camera
    /// fades the cloud.
    ///
    /// Nothing is saved: the cloud objects are rebuilt from the seed when the component is enabled.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class VoxelClouds : MonoBehaviour
    {
        [Header("Look")]
        [Tooltip("Opaque lit material with the VoxelCloud.png ramp as its Base Map (whole clouds and shadows).")]
        [SerializeField] private Material material;
        [Tooltip("Transparent copy of the material, used only while a cloud fades in or out.")]
        [SerializeField] private Material fadeMaterial;
        [Tooltip("Seed for the shapes and the starting layout. The same seed always gives the same sky.")]
        [SerializeField] private int seed = 1234;
        [Tooltip("Number of different cloud shapes. Clouds reuse them, turned by 90 degree steps.")]
        [SerializeField, Range(1, 16)] private int shapeCount = 8;
        [Tooltip("Width of one cloud cube, in world units.")]
        [SerializeField, Min(0.1f)] private float cellSize = 4f;
        [Tooltip("Height of one cloud layer, in world units.")]
        [SerializeField, Min(0.1f)] private float layerHeight = 3f;
        [Tooltip("Size of a cloud's bounding box in cubes (smallest and largest side).")]
        [SerializeField] private Vector2Int cellRange = new Vector2Int(8, 22);
        [Tooltip("Most layers a cloud's thick middle can have (1 = flat sheets).")]
        [SerializeField, Range(1, 4)] private int maxLayers = 2;

        [Header("Layout")]
        [Tooltip("Number of clouds in the area.")]
        [SerializeField, Range(0, 200)] private int cloudCount = 70;
        [Tooltip("Centre of the cloud area (world X, Z). Clouds wrap around inside it.")]
        [SerializeField] private Vector2 areaCenter = new Vector2(320f, 320f);
        [Tooltip("Size of the cloud area (world X, Z). Make it larger than the world so the edges stay covered.")]
        [SerializeField] private Vector2 areaSize = new Vector2(1100f, 1100f);
        [Tooltip("Height of the cloud bases above the world origin (lowest and highest).")]
        [SerializeField] private Vector2 heightRange = new Vector2(80f, 100f);

        [Header("Wind")]
        [Tooltip("Direction the clouds drift towards, in degrees (0 = +Z, 90 = +X).")]
        [SerializeField] private float windDirection = 60f;
        [Tooltip("Drift speed in world units per second.")]
        [SerializeField, Min(0f)] private float windSpeed = 2f;
        [Tooltip("Also drift in edit mode (otherwise clouds only move in Play mode).")]
        [SerializeField] private bool animateInEditMode = false;

        [Header("Fading")]
        [Tooltip("Clouds fade out over this distance from the area edges, so wrapping around never pops.")]
        [SerializeField, Min(0f)] private float edgeFade = 120f;
        [Tooltip("Closer than this to the camera, a cloud starts to fade.")]
        [SerializeField, Min(0f)] private float cameraFadeStart = 70f;
        [Tooltip("Closer than this to the camera, a cloud is fully gone.")]
        [SerializeField, Min(0f)] private float cameraFadeEnd = 25f;
        [Tooltip("Opacity of a fully visible cloud. Below 1 every cloud uses the fade material (not depth-sorted).")]
        [SerializeField, Range(0f, 1f)] private float opacity = 1f;

        [Header("Shadows")]
        [Tooltip("Clouds cast shadows on the world (within the URP shadow distance).")]
        [SerializeField] private bool castShadows = true;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private readonly List<Mesh> shapes = new List<Mesh>();
        private readonly List<Cloud> clouds = new List<Cloud>();
        private MaterialPropertyBlock block;
        private Vector2 offset;           // wind drift since the layout was made
        private Color baseColor = Color.white;

        private class Cloud
        {
            public Transform transform;
            public MeshRenderer renderer;
            public MeshRenderer shadow;   // shadow-only copy (opaque), or null
            public Vector2 start;         // position in the area when offset = 0
            public float height;
            public float alpha = -1f;     // last alpha sent to the renderer
        }

        public int CloudCount => clouds.Count;

        #region Unity callbacks

        private void OnEnable() => Build();

        private void OnDisable() => Clear();

        private void OnValidate()
        {
            cellRange.x = Mathf.Max(2, cellRange.x);
            cellRange.y = Mathf.Max(cellRange.x, cellRange.y);
            heightRange.y = Mathf.Max(heightRange.x, heightRange.y);
            cameraFadeStart = Mathf.Max(cameraFadeStart, cameraFadeEnd);
            areaSize = Vector2.Max(areaSize, Vector2.one);
#if UNITY_EDITOR
            // Rebuilding destroys objects, which Unity doesn't allow inside OnValidate.
            UnityEditor.EditorApplication.delayCall += () => { if (this != null && isActiveAndEnabled) Build(); };
#endif
        }

        private void Update()
        {
            if (clouds.Count == 0) return;

            if (Application.isPlaying || animateInEditMode)
            {
                float rad = windDirection * Mathf.Deg2Rad;
                offset += new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * (windSpeed * Time.deltaTime);
                // Keep the offset small so float precision never runs out on long sessions.
                offset.x = Mathf.Repeat(offset.x, areaSize.x);
                offset.y = Mathf.Repeat(offset.y, areaSize.y);
            }

            Place();
        }

        #endregion

        #region Building

        /// <summary>Destroys and rebuilds the shapes and clouds from the seed.</summary>
        public void Build()
        {
            Clear();
            if (material == null || cloudCount == 0) return;

            var fade = fadeMaterial != null ? fadeMaterial : material;
            if (fade.HasProperty(BaseColorId)) baseColor = fade.GetColor(BaseColorId);
            block ??= new MaterialPropertyBlock();
            var rng = new System.Random(seed);

            for (int i = 0; i < shapeCount; i++)
                shapes.Add(BuildShape(rng, i));

            for (int i = 0; i < cloudCount; i++)
            {
                var go = new GameObject("Cloud_" + i);
                go.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
                go.layer = gameObject.layer;
                go.transform.SetParent(transform, false);
                go.transform.localRotation = Quaternion.Euler(0f, 90f * rng.Next(4), 0f);
                var mesh = shapes[rng.Next(shapes.Count)];
                var mr = AddRenderer(go, mesh, material, ShadowCastingMode.Off);

                MeshRenderer shadow = null;
                if (castShadows)
                {
                    var sgo = new GameObject("Shadow");
                    sgo.hideFlags = go.hideFlags;
                    sgo.layer = go.layer;
                    sgo.transform.SetParent(go.transform, false);
                    shadow = AddRenderer(sgo, mesh, material, ShadowCastingMode.ShadowsOnly);
                }

                clouds.Add(new Cloud
                {
                    transform = go.transform,
                    renderer = mr,
                    shadow = shadow,
                    start = new Vector2((float)rng.NextDouble() * areaSize.x, (float)rng.NextDouble() * areaSize.y),
                    height = Mathf.Lerp(heightRange.x, heightRange.y, (float)rng.NextDouble()),
                });
            }

            Place();
        }

        private static MeshRenderer AddRenderer(GameObject go, Mesh mesh, Material mat, ShadowCastingMode shadows)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = shadows;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            return mr;
        }

        private void Clear()
        {
            clouds.Clear();
            foreach (var mesh in shapes) DestroySafe(mesh);
            shapes.Clear();

            // Also catches clouds left over from before a domain reload (the list is not serialized).
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i);
                if ((child.hideFlags & HideFlags.DontSave) != 0) DestroySafe(child.gameObject);
            }
        }

        private static void DestroySafe(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        /// <summary>
        /// One cloud shape: a noisy ellipse of cells, thicker in the middle. Only outside faces are built, and
        /// side faces are split per layer so each layer can take its own shade from the ramp.
        /// </summary>
        private Mesh BuildShape(System.Random rng, int index)
        {
            int w = rng.Next(cellRange.x, cellRange.y + 1);
            int d = Mathf.Max(2, Mathf.RoundToInt(w * Mathf.Lerp(0.45f, 0.9f, (float)rng.NextDouble())));
            float nx = (float)rng.NextDouble() * 1000f, nz = (float)rng.NextDouble() * 1000f;

            var layers = new int[w, d];
            float cx = (w - 1) * 0.5f, cz = (d - 1) * 0.5f;
            for (int x = 0; x < w; x++)
            for (int z = 0; z < d; z++)
            {
                float ex = (x - cx) / (w * 0.5f), ez = (z - cz) / (d * 0.5f);
                float e = ex * ex + ez * ez;                                 // 0 centre, 1 rim
                float n = Mathf.PerlinNoise(nx + x * 0.32f, nz + z * 0.32f); // 0..1 lumps
                float v = 1f - e + (n - 0.5f) * 0.9f;
                if (v < 0.18f) continue;
                int l = 1 + Mathf.FloorToInt(Mathf.Clamp01((v - 0.45f) / 0.55f) * maxLayers);
                layers[x, z] = Mathf.Clamp(l, 1, maxLayers);
            }

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            var origin = new Vector3(-w * 0.5f * cellSize, 0f, -d * 0.5f * cellSize);

            int H(int x, int z) => x < 0 || z < 0 || x >= w || z >= d ? 0 : layers[x, z];

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 e, Vector3 normal, int ramp)
            {
                int i0 = verts.Count;
                verts.Add(origin + a); verts.Add(origin + b); verts.Add(origin + c); verts.Add(origin + e);
                var uv = new Vector2((ramp + 0.5f) / 4f, 0.5f);
                for (int k = 0; k < 4; k++) { uvs.Add(uv); normals.Add(normal); }
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
                tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 3);
            }

            float s = cellSize, lh = layerHeight;
            for (int x = 0; x < w; x++)
            for (int z = 0; z < d; z++)
            {
                int h = layers[x, z];
                if (h == 0) continue;
                float x0 = x * s, x1 = x0 + s, z0 = z * s, z1 = z0 + s, top = h * lh;

                // Top and bottom (clockwise seen from outside).
                Quad(new Vector3(x0, top, z0), new Vector3(x0, top, z1), new Vector3(x1, top, z1), new Vector3(x1, top, z0), Vector3.up, 0);
                Quad(new Vector3(x0, 0, z0), new Vector3(x1, 0, z0), new Vector3(x1, 0, z1), new Vector3(x0, 0, z1), Vector3.down, 3);

                // Sides: one quad per layer that sticks out above the neighbour.
                for (int y = 0; y < h; y++)
                {
                    float y0 = y * lh, y1 = y0 + lh;
                    int ramp = y == h - 1 ? 1 : 2;   // top layer lighter, layers under it darker
                    if (H(x, z - 1) <= y) Quad(new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0), Vector3.back, ramp);
                    if (H(x, z + 1) <= y) Quad(new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), new Vector3(x0, y0, z1), Vector3.forward, ramp);
                    if (H(x - 1, z) <= y) Quad(new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x0, y0, z0), Vector3.left, ramp);
                    if (H(x + 1, z) <= y) Quad(new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1), Vector3.right, ramp);
                }
            }

            var mesh = new Mesh { name = "VoxelCloud_" + index, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        #endregion

        #region Moving and fading

        private void Place()
        {
            var cam = Camera.main;
#if UNITY_EDITOR
            if (!Application.isPlaying && UnityEditor.SceneView.lastActiveSceneView != null)
                cam = UnityEditor.SceneView.lastActiveSceneView.camera;
#endif
            Vector3 camPos = cam != null ? cam.transform.position : new Vector3(float.MaxValue, 0f, 0f);
            Vector2 min = areaCenter - areaSize * 0.5f;
            float fadeRange = Mathf.Max(0.01f, cameraFadeStart - cameraFadeEnd);

            foreach (var c in clouds)
            {
                float px = Mathf.Repeat(c.start.x + offset.x, areaSize.x);
                float pz = Mathf.Repeat(c.start.y + offset.y, areaSize.y);
                c.transform.position = transform.position + new Vector3(min.x + px, c.height, min.y + pz);

                // Fade near the area edges, where the cloud is about to wrap to the other side.
                float edge = Mathf.Min(Mathf.Min(px, areaSize.x - px), Mathf.Min(pz, areaSize.y - pz));
                float alpha = edgeFade > 0f ? Mathf.Clamp01(edge / edgeFade) : 1f;

                // Fade when the camera gets close (or goes inside).
                float dist = Mathf.Sqrt(c.renderer.bounds.SqrDistance(camPos));
                alpha *= Mathf.Clamp01((dist - cameraFadeEnd) / fadeRange);
                alpha = Mathf.SmoothStep(0f, 1f, alpha) * opacity;
                if (alpha > 0.995f) alpha = 1f;   // snap, so a nearly whole cloud goes back to the opaque material

                // The shadow stays while the camera fades the cloud (it is still there), only the area edge hides it.
                if (c.shadow != null)
                {
                    bool inArea = edgeFade <= 0f || edge > 0.5f * edgeFade;
                    if (c.shadow.enabled != inArea) c.shadow.enabled = inArea;
                }

                bool visible = alpha > 0.01f;
                if (c.renderer.enabled != visible) c.renderer.enabled = visible;
                if (!visible || Mathf.Abs(alpha - c.alpha) < 0.004f) continue;

                c.alpha = alpha;
                if (alpha >= 1f || fadeMaterial == null)
                {
                    // Whole cloud: opaque material, no property block (keeps it SRP-batcher friendly).
                    c.renderer.sharedMaterial = material;
                    c.renderer.SetPropertyBlock(null);
                }
                else
                {
                    var color = baseColor;
                    color.a *= alpha;
                    block.SetColor(BaseColorId, color);
                    c.renderer.sharedMaterial = fadeMaterial;
                    c.renderer.SetPropertyBlock(block);
                }
            }
        }

        #endregion
    }
}
