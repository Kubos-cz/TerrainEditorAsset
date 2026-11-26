using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace TerrainEditor
{
    /// <summary>
    /// In-game (Play mode / build) brush for <see cref="VoxelTerrain"/>.
    /// Two modes, picked on the toolbar's second row (opened by the brush button) or with keys 1 / 2:
    /// - Ground: outlines the selection in red (the hovered face, or a single top edge near a face's border).
    ///   Left click adds/raises, right click removes/lowers. A cube built in water replaces that column's water.
    /// - Water: outlines in blue. Left click adds a water voxel (on a face, against a wall, or on top of
    ///   existing water), right click removes one voxel of the water under the cursor.
    /// Put it on the VoxelWorld (edits every block) or on a standalone terrain object.
    /// The brush is a toggle: press the toggle key (B by default) or its button on the RTS toolbar.
    /// </summary>
    [DisallowMultipleComponent]
    public class VoxelTerrainBrush : MonoBehaviour
    {
        public enum BrushMode { Ground, Water }

        public const string GroundIconPath = "Assets/Textures/Icons/Icon_Ground.png";
        public const string WaterIconPath = "Assets/Textures/Icons/Icon_Water.png";

        [Tooltip("World to edit (all its blocks). If empty, uses the VoxelWorld on this object or in the scene.")]
        [SerializeField] private VoxelWorld world;

        [Tooltip("Single terrain to edit when there's no world. If empty, uses the VoxelTerrain on this object or in the scene.")]
        [SerializeField] private VoxelTerrain terrain;

        [Tooltip("Camera to cast from. If empty, uses Camera.main.")]
        [SerializeField] private Camera targetCamera;

        [SerializeField] private Color highlightColor = new Color(1f, 0.1f, 0.1f, 1f);

        [Tooltip("Outline thickness as a fraction of the voxel size.")]
        [SerializeField, Range(0.005f, 0.2f)] private float lineWidth = 0.04f;

        [Tooltip("A selected edge is drawn this many times thicker than a face outline.")]
        [SerializeField, Range(1f, 4f)] private float edgeWidthMultiplier = 2f;

        [Tooltip("Optional material for the outline. If empty, an unlit one is created.")]
        [SerializeField] private Material highlightMaterial;

        [Tooltip("Ignore clicks while the pointer is over UI.")]
        [SerializeField] private bool blockedByUI = true;

        [Header("Toggle")]
        [Tooltip("Whether the brush starts switched on.")]
        [SerializeField] private bool brushActive;
#if ENABLE_INPUT_SYSTEM
        [Tooltip("Key that switches the brush on and off.")]
        [SerializeField] private Key toggleKey = Key.B;
#else
        [Tooltip("Key that switches the brush on and off.")]
        [SerializeField] private KeyCode toggleKey = KeyCode.B;
#endif
        [Tooltip("Toolbar whose button switches the brush. If empty, the first RTSToolbar in the scene is used.")]
        [SerializeField] private RTSToolbar toolbar;
        [Tooltip("Id of the brush button on the toolbar.")]
        [SerializeField] private string toolbarButtonId = "brush";

        [Header("Modes")]
        [SerializeField] private BrushMode mode = BrushMode.Ground;
        [Tooltip("Icon of the Ground mode button on the toolbar's second row.")]
        [SerializeField] private Sprite groundIcon;
        [Tooltip("Icon of the Water mode button on the toolbar's second row.")]
        [SerializeField] private Sprite waterIcon;
        [SerializeField] private Color waterHighlightColor = new Color(0.2f, 0.6f, 1f, 1f);
        [SerializeField] private string groundButtonId = "brush_ground";
        [SerializeField] private string waterButtonId = "brush_water";

        [Tooltip("Opacity of the faint outline showing which voxel a selected edge belongs to.")]
        [SerializeField, Range(0f, 1f)] private float ownerFaceAlpha = 0.4f;

        private const int MaxSegments = 6;

        private Mesh lineMesh;
        private Material runtimeMaterial;
        private MaterialPropertyBlock propertyBlock;
        private readonly Vector3[] outline = new Vector3[4];
        private readonly Vector3[] lineVerts = new Vector3[MaxSegments * 4];
        private readonly Color[] lineColors = new Color[MaxSegments * 4];
        private int segmentCount;
        private bool hasHover;
        private VoxelHit hover;

        public bool HasHover => hasHover;

        /// <summary>True while the brush is switched on. Turning it off clears the hover.</summary>
        public bool BrushActive
        {
            get => brushActive;
            set
            {
                brushActive = value;
                if (!value) hasHover = false;
                if (toolbar != null) toolbar.SetToggled(toolbarButtonId, value);
                UpdateModeBar();
            }
        }

        /// <summary>Ground (sculpt the terrain) or Water (add/remove water voxels).</summary>
        public BrushMode Mode
        {
            get => mode;
            set
            {
                mode = value;
                if (toolbar == null) return;
                toolbar.SetSubToggled(groundButtonId, mode == BrushMode.Ground);
                toolbar.SetSubToggled(waterButtonId, mode == BrushMode.Water);
            }
        }

        /// <summary>Shows the Ground / Water row above the brush button while the brush is on.</summary>
        private void UpdateModeBar()
        {
            if (toolbar == null) return;
            if (!brushActive)
            {
                if (toolbar.SubBarOwner == toolbarButtonId) toolbar.HideSubBar();
                return;
            }
            toolbar.ShowSubBar(toolbarButtonId, new[]
            {
                new RTSToolbarIcon { id = groundButtonId, icon = groundIcon, tooltip = "Ground (1)", toggle = true, isOn = mode == BrushMode.Ground },
                new RTSToolbarIcon { id = waterButtonId, icon = waterIcon, tooltip = "Water (2)", toggle = true, isOn = mode == BrushMode.Water },
            });
        }

        private void OnSubIconClicked(string ownerId, RTSToolbarIcon item)
        {
            if (ownerId != toolbarButtonId) return;
            if (item.id == groundButtonId) Mode = BrushMode.Ground;
            else if (item.id == waterButtonId) Mode = BrushMode.Water;
            else return;
            Mode = mode; // re-apply, so clicking the active mode keeps it pressed (radio buttons)
        }

#if UNITY_EDITOR
        private void Reset() => FindDefaultIcons();
        private void OnValidate() => FindDefaultIcons();

        private void FindDefaultIcons()
        {
            if (groundIcon == null) groundIcon = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(GroundIconPath);
            if (waterIcon == null) waterIcon = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(WaterIconPath);
        }
#endif
        public VoxelHit Hover => hover;

        private VoxelTerrain hoverBlock; // the block the current hover belongs to

        private void Awake()
        {
            if (world == null) world = GetComponent<VoxelWorld>();
            if (world == null && terrain == null) terrain = GetComponent<VoxelTerrain>();
            if (world == null && terrain != null) world = terrain.World; // a block of a world edits the whole world
            if (world == null && terrain == null) world = FindAnyObjectByType<VoxelWorld>();
            if (world == null && terrain == null) terrain = FindAnyObjectByType<VoxelTerrain>();
        }

        private bool RaycastTarget(Ray ray, out VoxelHit hit, out VoxelTerrain block)
        {
            if (world != null) return world.Raycast(ray, out hit, out block);
            block = terrain;
            hit = default;
            return terrain != null && terrain.Raycast(ray, out hit);
        }

        private void OnEnable()
        {
            lineMesh = new Mesh { name = "VoxelBrushOutline", hideFlags = HideFlags.DontSave };
            lineMesh.MarkDynamic();

            if (highlightMaterial == null)
            {
                // Sprites/Default is unlit, double-sided and works with URP and built-in.
                Shader shader = Shader.Find("Sprites/Default");
                if (shader != null)
                    runtimeMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
                else
                    Debug.LogWarning("VoxelTerrainBrush: 'Sprites/Default' shader not found, assign a Highlight Material.", this);
            }
        }

        private void OnDisable()
        {
            hasHover = false;
            DestroySafe(lineMesh);
            DestroySafe(runtimeMaterial);
        }

        private void Update()
        {
            hasHover = false;
            if (TogglePressed()) BrushActive = !brushActive;
            if (!brushActive) return;
            if (DigitPressed(1)) Mode = BrushMode.Ground;
            if (DigitPressed(2)) Mode = BrushMode.Water;
            if (world == null && terrain == null) return;

            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;

            if (!TryGetPointer(out Vector2 pointer, out bool addPressed, out bool removePressed)) return;
            if (blockedByUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;

            Ray ray = cam.ScreenPointToRay(pointer);
            if (!RaycastTarget(ray, out hover, out hoverBlock)) return;

            if (mode == BrushMode.Water)
            {
                if (addPressed) hoverBlock.TryAddWater(hover);
                else if (removePressed) hoverBlock.TryRemoveWater(hover);
            }
            else if (addPressed) hoverBlock.TryAddVoxel(hover);
            else if (removePressed) hoverBlock.TryRemoveVoxel(hover);

            // Re-cast after an edit so the outline follows the new surface this frame.
            if ((addPressed || removePressed) && !RaycastTarget(ray, out hover, out hoverBlock)) return;

            hasHover = true;
            DrawOutline(cam);
        }

        /// <summary>
        /// Draws the selection as thin quads turned toward the camera.
        /// Face: its 4 edges. Edge: the edge thick, plus a faint outline of the face it belongs to and a
        /// short tick pointing into that face, because the same edge is shared with the neighbouring voxel.
        /// </summary>
        private void DrawOutline(Camera cam)
        {
            // Top-face corners come back in corner order, so edge e runs from outline[e] to outline[(e + 1) % 4].
            VoxelHit faceHit = hover;
            faceHit.edge = -1;
            bool water = mode == BrushMode.Water;
            int count = water ? hoverBlock.GetWaterOutline(hover, outline) : hoverBlock.GetSelectionOutline(faceHit, outline);
            if (count < 4) return;
            Color color = water ? waterHighlightColor : highlightColor;

            Vector3 camPos = cam.transform.position;
            float nudge = hoverBlock.VoxelSize * 0.01f;
            for (int i = 0; i < 4; i++)
                outline[i] += (camPos - outline[i]).normalized * nudge; // keep lines out of the faces they border

            float baseWidth = hoverBlock.VoxelSize * lineWidth;
            Color faint = color;
            faint.a *= ownerFaceAlpha;
            segmentCount = 0;

            if (!hover.IsEdge || water)
            {
                for (int i = 0; i < 4; i++)
                    AddSegment(outline[i], outline[(i + 1) % 4], baseWidth, color, camPos);
            }
            else
            {
                int a = hover.edge, b = (hover.edge + 1) % 4;
                for (int i = 0; i < 4; i++)
                    if (i != a)
                        AddSegment(outline[i], outline[(i + 1) % 4], baseWidth * 0.5f, faint, camPos);

                Vector3 mid = (outline[a] + outline[b]) * 0.5f;
                Vector3 centre = (outline[0] + outline[1] + outline[2] + outline[3]) * 0.25f;
                AddSegment(mid, Vector3.Lerp(mid, centre, 0.6f), baseWidth, color, camPos);
                AddSegment(outline[a], outline[b], baseWidth * edgeWidthMultiplier, color, camPos);
            }

            int vertCount = segmentCount * 4;
            var tris = new int[segmentCount * 6];
            for (int s = 0; s < segmentCount; s++)
            {
                int v = s * 4, t = s * 6;
                tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }

            lineMesh.Clear();
            lineMesh.SetVertices(lineVerts, 0, vertCount);
            lineMesh.SetColors(lineColors, 0, vertCount);
            lineMesh.SetTriangles(tris, 0);
            lineMesh.RecalculateBounds();

            Material mat = highlightMaterial != null ? highlightMaterial : runtimeMaterial;
            if (mat == null) return;

            // Colours are baked into vertex colours (Sprites/Default multiplies them by _Color).
            // A custom material that ignores vertex colours gets the plain highlight colour via _BaseColor.
            propertyBlock ??= new MaterialPropertyBlock();
            propertyBlock.SetColor("_Color", Color.white);
            propertyBlock.SetColor("_BaseColor", color);

            var rp = new RenderParams(mat)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                matProps = propertyBlock,
                worldBounds = lineMesh.bounds,
            };
            Graphics.RenderMesh(rp, lineMesh, 0, Matrix4x4.identity);
        }

        private void AddSegment(Vector3 p0, Vector3 p1, float width, Color color, Vector3 camPos)
        {
            if (segmentCount >= MaxSegments) return;

            Vector3 toCam = camPos - (p0 + p1) * 0.5f;
            Vector3 side = Vector3.Cross(p1 - p0, toCam).normalized * (width * 0.5f);
            // Extend each end by half the width so the corners of a loop join cleanly.
            Vector3 along = (p1 - p0).normalized * (width * 0.5f);

            int v = segmentCount * 4;
            lineVerts[v] = p0 - along - side;
            lineVerts[v + 1] = p0 - along + side;
            lineVerts[v + 2] = p1 + along + side;
            lineVerts[v + 3] = p1 + along - side;
            for (int i = 0; i < 4; i++) lineColors[v + i] = color;
            segmentCount++;
        }

        private void Start()
        {
            if (toolbar == null) toolbar = FindAnyObjectByType<RTSToolbar>();
            if (toolbar == null) return;
            toolbar.IconClicked += OnToolbarClicked;
            toolbar.SubIconClicked += OnSubIconClicked;
            toolbar.SetToggled(toolbarButtonId, brushActive);
            UpdateModeBar();
        }

        private void OnDestroy()
        {
            if (toolbar == null) return;
            toolbar.IconClicked -= OnToolbarClicked;
            toolbar.SubIconClicked -= OnSubIconClicked;
        }

        private void OnToolbarClicked(int index, RTSToolbarIcon item)
        {
            if (item.id == toolbarButtonId) BrushActive = item.isOn;
        }

        private bool TogglePressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && toggleKey != Key.None && kb[toggleKey].wasPressedThisFrame;
#else
            return Input.GetKeyDown(toggleKey);
#endif
        }

        private static bool DigitPressed(int digit)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && kb[Key.Digit1 + (digit - 1)].wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Alpha1 + (digit - 1));
#endif
        }

        private static bool TryGetPointer(out Vector2 position, out bool leftPressed, out bool rightPressed)
        {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                position = default;
                leftPressed = rightPressed = false;
                return false;
            }
            position = mouse.position.ReadValue();
            leftPressed = mouse.leftButton.wasPressedThisFrame;
            rightPressed = mouse.rightButton.wasPressedThisFrame;
            return true;
#else
            position = Input.mousePosition;
            leftPressed = Input.GetMouseButtonDown(0);
            rightPressed = Input.GetMouseButtonDown(1);
            return true;
#endif
        }

        private static void DestroySafe(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
