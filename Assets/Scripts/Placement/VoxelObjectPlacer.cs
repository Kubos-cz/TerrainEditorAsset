using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace TerrainEditor
{
    /// <summary>
    /// In-game (Play mode / build) placement of <see cref="VoxelPlaceable"/> objects into face slots.
    ///
    /// It adds a box button to the <see cref="RTSToolbar"/>. Clicking it (or P) switches placing on and opens a
    /// second toolbar row with one button per palette object of the chosen <see cref="Category"/> (decorations by
    /// default: trees, bushes, rocks). Pick one there or with the number keys 1-9. Hovering a top face shows its
    /// 5 slots as small markers and a see-through preview of the object snapped to the nearest slot it fits:
    /// tinted green when it can go there, red when it can't. Left click places, right click removes the object in
    /// the nearest occupied slot (or a multi-tile object, e.g. a long track, covering the face), R turns the next
    /// placement by 90 degrees. Validity comes from VoxelTerrain.CanPlace with the current rotation, so footprints and
    /// tag rules show in the preview (red with "Track in the way").
    ///
    /// Put it on the VoxelWorld (or a standalone terrain). There can be one placer per category, each with its own
    /// toolbar button, row and toggle key (e.g. the decorations' box button and the stops' button). Track is laid
    /// with the <see cref="TrackTool"/> instead. Only one tool is on at a time (<see cref="RTSTools"/>).
    /// </summary>
    public class VoxelObjectPlacer : MonoBehaviour, IRTSTool
    {
        /// <summary>Default icon of the placer's toolbar button.</summary>
        public const string BoxIconPath = "Assets/Textures/Icons/Icon_Box.png";

        [Tooltip("World to place on. If empty, uses the VoxelWorld on this object or in the scene.")]
        [SerializeField] private VoxelWorld world;
        [Tooltip("Single terrain to place on when there's no world.")]
        [SerializeField] private VoxelTerrain terrain;
        [Tooltip("Camera to cast from. If empty, uses Camera.main.")]
        [SerializeField] private Camera targetCamera;

        [Header("Palette")]
        [Tooltip("Objects the player can place. Only the ones of the Category below are offered.")]
        [SerializeField] private List<VoxelPlaceable> palette = new List<VoxelPlaceable>();
        [Tooltip("Which palette objects this placer offers (toolbar row and number keys).")]
        [SerializeField] private VoxelPlaceableCategory category = VoxelPlaceableCategory.Decoration;
        [SerializeField] private int selected;

        [Header("Toggle")]
        [SerializeField] private bool placerActive;
#if ENABLE_INPUT_SYSTEM
        [SerializeField] private Key toggleKey = Key.P;
        [SerializeField] private Key rotateKey = Key.R;
#else
        [SerializeField] private KeyCode toggleKey = KeyCode.P;
        [SerializeField] private KeyCode rotateKey = KeyCode.R;
#endif

        [Header("Toolbar")]
        [Tooltip("Toolbar for the placer's button and its object row. If empty, the first RTSToolbar in the scene is used.")]
        [SerializeField] private RTSToolbar toolbar;
        [SerializeField] private string toolbarButtonId = "place";
        [Tooltip("If the toolbar has no button with the id above, one is made: it takes the first blank placeholder " +
                 "after the brush button, or is inserted after the brush.")]
        [SerializeField] private bool addToolbarButton = true;
        [SerializeField] private Sprite toolbarIcon;
        [SerializeField] private string toolbarTooltip = "Decorations (P)";

        [Header("Look")]
        [SerializeField] private Color validColor = new Color(0.3f, 1f, 0.4f, 1f);
        [SerializeField] private Color invalidColor = new Color(1f, 0.25f, 0.2f, 1f);
        [SerializeField] private Color slotColor = new Color(1f, 1f, 1f, 0.6f);
        [Tooltip("Opacity of the see-through preview.")]
        [SerializeField, Range(0.05f, 1f)] private float previewAlpha = 0.45f;
        [Tooltip("How strongly the preview is tinted green / red (0 = the object's own colours).")]
        [SerializeField, Range(0f, 1f)] private float previewTint = 0.45f;
        [Tooltip("Size of the slot markers as a fraction of the voxel size.")]
        [SerializeField, Range(0.02f, 0.3f)] private float slotMarkerSize = 0.09f;
        [Tooltip("Ignore clicks while the pointer is over UI.")]
        [SerializeField] private bool blockedByUI = true;

        private const string SubIdPrefix = "place_item_";

        private int rotation;
        private bool hasHover;
        private VoxelHit hover;
        private VoxelTerrain hoverBlock;
        private VoxelSlot hoverSlot;
        private bool hoverValid;
        private string hoverReason;

        private GameObject ghost;
        private VoxelPlaceable ghostSource;
        private readonly List<Material> ghostMaterials = new List<Material>();
        private readonly List<Color> ghostBaseColors = new List<Color>();
        private int ghostTintState = -1; // -1 = not tinted yet, 0 = invalid, 1 = valid
        private Material ghostFallbackMaterial;

        private Mesh markerMesh;
        private Material markerMaterial;
        private readonly List<Vector3> markerVerts = new List<Vector3>();
        private readonly List<Color> markerColors = new List<Color>();
        private readonly List<int> markerTris = new List<int>();
        private readonly List<int> offered = new List<int>(); // palette indices of the offered category

        /// <summary>Fires when an object was placed (instance, block, column, slot).</summary>
        public event System.Action<GameObject, VoxelTerrain, Vector2Int, VoxelSlot> Placed;
        /// <summary>Fires when an object was removed (block, column, slot).</summary>
        public event System.Action<VoxelTerrain, Vector2Int, VoxelSlot> Removed;

        public bool PlacerActive
        {
            get => placerActive;
            set
            {
                placerActive = value;
                if (value) RTSTools.Activate(this); // one tool at a time
                if (!value) { hasHover = false; HideGhost(); }
                if (toolbar != null) toolbar.SetToggled(toolbarButtonId, value);
                UpdateObjectBar();
            }
        }

        bool IRTSTool.ToolActive { get => placerActive; set => PlacerActive = value; }

        public IReadOnlyList<VoxelPlaceable> Palette => palette;

        /// <summary>The kind of object offered. Changing it refreshes the toolbar row.</summary>
        public VoxelPlaceableCategory Category
        {
            get => category;
            set { category = value; UpdateObjectBar(); }
        }

        /// <summary>The object that will be placed: the selected palette entry, if it is of the offered category.</summary>
        public VoxelPlaceable Selected => IsOffered(selected) ? palette[selected] : null;
        public int Rotation { get => rotation; set => rotation = ((value % 4) + 4) % 4; }
        public bool HasHover => hasHover;
        /// <summary>Why the hovered slot can't take the selected object (null when it can).</summary>
        public string HoverReason => hoverReason;

        /// <summary>Selects a palette entry (and switches the placer on).</summary>
        public void Select(int index)
        {
            if (index < 0 || index >= palette.Count || palette[index] == null) return;
            selected = index;
            if (!IsOffered(index)) category = palette[index].Category;
            PlacerActive = true;
        }

        /// <summary>Selects a placeable, adding it to the palette if needed.</summary>
        public void Select(VoxelPlaceable placeable)
        {
            if (placeable == null) return;
            AddToPalette(placeable);
            Select(palette.IndexOf(placeable));
        }

        /// <summary>Adds a placeable to the palette if it isn't in it yet.</summary>
        public void AddToPalette(VoxelPlaceable placeable)
        {
            if (placeable == null || palette.Contains(placeable)) return;
            palette.Add(placeable);
            if (placerActive) UpdateObjectBar();
        }

        private bool IsOffered(int index) =>
            index >= 0 && index < palette.Count && palette[index] != null && palette[index].Category == category;

        /// <summary>Palette indices of the offered category, in palette order.</summary>
        private List<int> Offered()
        {
            offered.Clear();
            for (int i = 0; i < palette.Count; i++)
                if (IsOffered(i)) offered.Add(i);
            return offered;
        }

#if UNITY_EDITOR
        private void Reset() => FindDefaultIcon();
        private void OnValidate() => FindDefaultIcon();

        private void FindDefaultIcon()
        {
            if (toolbarIcon == null) toolbarIcon = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(BoxIconPath);
        }
#endif

        private void Awake()
        {
            if (world == null) world = GetComponent<VoxelWorld>();
            if (world == null && terrain == null) terrain = GetComponent<VoxelTerrain>();
            if (world == null && terrain != null) world = terrain.World;
            if (world == null && terrain == null) world = FindAnyObjectByType<VoxelWorld>();
            if (world == null && terrain == null) terrain = FindAnyObjectByType<VoxelTerrain>();
        }

        private void Start()
        {
            if (toolbar == null) toolbar = FindAnyObjectByType<RTSToolbar>();
            if (toolbar == null) return;
            EnsureToolbarButton();
            toolbar.IconClicked += OnToolbarClicked;
            toolbar.SubIconClicked += OnSubIconClicked;
            toolbar.SetToggled(toolbarButtonId, placerActive);
            UpdateObjectBar();
        }

        private void OnEnable()
        {
            RTSTools.Register(this);
            markerMesh = new Mesh { name = "VoxelSlotMarkers", hideFlags = HideFlags.DontSave };
            markerMesh.MarkDynamic();
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null) markerMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
        }

        private void OnDisable()
        {
            RTSTools.Unregister(this);
            hasHover = false;
            DestroyGhost();
            DestroySafe(markerMesh);
            DestroySafe(markerMaterial);
            DestroySafe(ghostFallbackMaterial);
        }

        private void OnDestroy()
        {
            if (toolbar == null) return;
            toolbar.IconClicked -= OnToolbarClicked;
            toolbar.SubIconClicked -= OnSubIconClicked;
        }

        #region Toolbar

        /// <summary>Gives the toolbar a box button for the placer if it has none.</summary>
        private void EnsureToolbarButton()
        {
            RTSToolbarIcon item = toolbar.Get(toolbarButtonId);
            if (item == null)
            {
                if (!addToolbarButton) return;
                List<RTSToolbarIcon> icons = toolbar.Icons;
                int brushIndex = toolbar.IndexOf("brush");
                int slot = -1;
                for (int i = brushIndex + 1; i < icons.Count && slot < 0; i++)
                    if (IsPlaceholder(icons[i])) slot = i;
                if (slot >= 0)
                {
                    item = icons[slot];
                    item.id = toolbarButtonId;
                }
                else
                {
                    item = new RTSToolbarIcon { id = toolbarButtonId };
                    icons.Insert(brushIndex >= 0 ? brushIndex + 1 : icons.Count, item);
                }
                item.tooltip = toolbarTooltip;
            }
            else if (item.icon != null && item.toggle)
            {
                return; // set up by hand: leave it alone
            }

            if (item.icon == null) item.icon = toolbarIcon;
            if (string.IsNullOrEmpty(item.tooltip)) item.tooltip = toolbarTooltip;
            item.toggle = true;
            item.interactable = true;
            toolbar.Rebuild();
        }

        private static bool IsPlaceholder(RTSToolbarIcon icon) =>
            icon.icon == null && icon.id != null && icon.id.StartsWith("empty");

        /// <summary>Shows the row of offered objects above the placer's button while the placer is on.</summary>
        private void UpdateObjectBar()
        {
            if (toolbar == null) return;
            if (!placerActive)
            {
                if (toolbar.SubBarOwner == toolbarButtonId) toolbar.HideSubBar();
                return;
            }

            List<int> items = Offered();
            if (items.Count == 0)
            {
                if (toolbar.SubBarOwner == toolbarButtonId) toolbar.HideSubBar();
                return;
            }
            if (!IsOffered(selected)) selected = items[0];

            var buttons = new RTSToolbarIcon[items.Count];
            for (int n = 0; n < items.Count; n++)
            {
                VoxelPlaceable p = palette[items[n]];
                buttons[n] = new RTSToolbarIcon
                {
                    id = SubIdPrefix + items[n],
                    icon = p.Icon,
                    tooltip = n < 9 ? $"{p.DisplayName} ({n + 1})" : p.DisplayName,
                    toggle = true,
                    isOn = items[n] == selected,
                };
            }
            toolbar.ShowSubBar(toolbarButtonId, buttons);
        }

        /// <summary>Presses the selected object's button in the row and releases the others (radio buttons).</summary>
        private void SyncObjectBar()
        {
            if (toolbar == null || toolbar.SubBarOwner != toolbarButtonId) return;
            foreach (int i in Offered())
                toolbar.SetSubToggled(SubIdPrefix + i, i == selected);
        }

        private void OnToolbarClicked(int index, RTSToolbarIcon item)
        {
            if (item.id == toolbarButtonId) PlacerActive = item.isOn;
        }

        private void OnSubIconClicked(string ownerId, RTSToolbarIcon item)
        {
            if (ownerId != toolbarButtonId || item.id == null || !item.id.StartsWith(SubIdPrefix)) return;
            if (int.TryParse(item.id.Substring(SubIdPrefix.Length), out int index) && IsOffered(index))
                selected = index;
            SyncObjectBar(); // clicking the selected object keeps it pressed
        }

        #endregion

        private void Update()
        {
            hasHover = false;
            hoverReason = null;
            if (KeyPressed(toggleKey)) PlacerActive = !placerActive;
            if (!placerActive) { HideGhost(); return; }

            List<int> items = Offered();
            if (!IsOffered(selected) && items.Count > 0) { selected = items[0]; SyncObjectBar(); }
            for (int n = 0; n < 9 && n < items.Count; n++)
                if (DigitPressed(n + 1)) { selected = items[n]; SyncObjectBar(); }
            if (KeyPressed(rotateKey)) Rotation = rotation + 1;

            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null || (world == null && terrain == null)) { HideGhost(); return; }
            if (!TryGetPointer(out Vector2 pointer, out bool placePressed, out bool removePressed)) { HideGhost(); return; }
            if (blockedByUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) { HideGhost(); return; }

            Ray ray = cam.ScreenPointToRay(pointer);
            if (!Raycast(ray, out hover, out hoverBlock) || !hover.isTop || hover.isGround) { HideGhost(); return; }

            int x = hover.column.x, z = hover.column.y;
            VoxelPlaceable prefab = Selected;

            // Removes the nearest object of the face, or a multi-tile object (e.g. a long track) covering it.
            if (removePressed && hoverBlock.FindObjectToRemove(hover, out VoxelObjectRef target))
            {
                target.terrain.RemoveObject(target.column.x, target.column.y, target.slot);
                Removed?.Invoke(target.terrain, target.column, target.slot);
            }

            hasHover = true;
            bool slotFound = hoverBlock.FindSlot(hover, prefab, out hoverSlot);
            hoverValid = slotFound && hoverBlock.CanPlace(prefab, x, z, hoverSlot, rotation, out hoverReason);
            if (!slotFound) hoverReason = prefab == null ? "Nothing selected" : "No slot it fits";

            if (placePressed && hoverValid)
            {
                GameObject go = hoverBlock.PlaceObject(prefab, x, z, hoverSlot, rotation);
                if (go != null) Placed?.Invoke(go, hoverBlock, hover.column, hoverSlot);
                hoverValid = hoverBlock.CanPlace(prefab, x, z, hoverSlot, rotation, out hoverReason);
            }

            DrawSlotMarkers(cam);
            if (prefab != null && slotFound) ShowGhost(prefab, hoverBlock.GetSlotPose(x, z, hoverSlot, rotation, prefab), hoverValid);
            else HideGhost();
        }

        private bool Raycast(Ray ray, out VoxelHit hit, out VoxelTerrain block)
        {
            if (world != null) return world.Raycast(ray, out hit, out block);
            block = terrain;
            hit = default;
            return terrain != null && terrain.Raycast(ray, out hit);
        }

        #region Ghost preview

        private void ShowGhost(VoxelPlaceable prefab, Pose pose, bool valid)
        {
            if (ghost == null || ghostSource != prefab)
            {
                DestroyGhost();
                ghost = CreateGhost(prefab);
                ghostSource = prefab;
            }
            ghost.transform.SetPositionAndRotation(pose.position, pose.rotation);
            if (!ghost.activeSelf) ghost.SetActive(true);

            int state = valid ? 1 : 0;
            if (state == ghostTintState) return;
            ghostTintState = state;
            Color tint = valid ? validColor : invalidColor;
            for (int i = 0; i < ghostMaterials.Count; i++)
            {
                Color c = Color.Lerp(ghostBaseColors[i], tint, previewTint);
                c.a = previewAlpha;
                ghostMaterials[i].SetColor("_BaseColor", c);
                ghostMaterials[i].SetColor("_Color", c);
            }
        }

        /// <summary>
        /// A see-through copy of the prefab with only its visuals: scripts and colliders are removed so it can't
        /// interfere, and every material is swapped for a transparent copy that keeps the original colour.
        /// </summary>
        private GameObject CreateGhost(VoxelPlaceable prefab)
        {
            // Instantiate under an inactive holder so none of the copy's scripts wake up before they're removed.
            var holder = new GameObject("GhostHolder");
            holder.SetActive(false);
            GameObject g = Instantiate(prefab.gameObject, holder.transform);
            g.name = prefab.DisplayName + " (preview)";
            foreach (MonoBehaviour mb in g.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(mb);
            foreach (Collider col in g.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);

            var copies = new Dictionary<Material, Material>();
            foreach (Renderer r in g.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material src = mats[i];
                    if (src == null || !copies.TryGetValue(src, out Material copy))
                    {
                        copy = MakeSeeThrough(src, ref ghostFallbackMaterial);
                        if (src != null) copies[src] = copy;
                        ghostMaterials.Add(copy);
                        ghostBaseColors.Add(BaseColor(src));
                    }
                    mats[i] = copy;
                }
                r.sharedMaterials = mats;
            }
            ghostTintState = -1;

            g.SetActive(false);
            g.transform.SetParent(null, false);
            Destroy(holder);
            g.hideFlags = HideFlags.DontSave;
            return g;
        }

        /// <summary>
        /// Transparent copy of a URP Lit / Simple Lit / Unlit material (same shader, switched to the Transparent
        /// surface type). Other shaders get an unlit transparent material instead, made from
        /// <paramref name="ghostFallbackMaterial"/> (created on first use; the caller destroys it).
        /// </summary>
        internal static Material MakeSeeThrough(Material src, ref Material ghostFallbackMaterial)
        {
            Material m;
            if (src != null && src.HasProperty("_Surface") && src.HasProperty("_BaseColor"))
            {
                m = new Material(src);
                m.SetFloat("_Surface", 1f); // Transparent
                m.SetFloat("_Blend", 0f);   // Alpha
                m.SetFloat("_AlphaClip", 0f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.DisableKeyword("_ALPHATEST_ON");
                m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                m.SetShaderPassEnabled("DepthOnly", false);
                m.SetShaderPassEnabled("DepthNormals", false);
                m.SetShaderPassEnabled("ShadowCaster", false);
                m.renderQueue = (int)RenderQueue.Transparent;
            }
            else
            {
                if (ghostFallbackMaterial == null)
                {
                    Shader shader = Shader.Find("Sprites/Default");
                    ghostFallbackMaterial = shader != null ? new Material(shader) { hideFlags = HideFlags.DontSave } : null;
                }
                if (ghostFallbackMaterial != null) m = new Material(ghostFallbackMaterial);
                else if (src != null) m = new Material(src);
                else m = new Material(Shader.Find("Hidden/InternalErrorShader"));
            }
            m.name = (src != null ? src.name : "Material") + " (preview)";
            m.hideFlags = HideFlags.DontSave;
            return m;
        }

        internal static Color BaseColor(Material m)
        {
            if (m == null) return Color.white;
            if (m.HasProperty("_BaseColor")) return m.GetColor("_BaseColor");
            if (m.HasProperty("_Color")) return m.GetColor("_Color");
            return Color.white;
        }

        private void HideGhost()
        {
            if (ghost != null && ghost.activeSelf) ghost.SetActive(false);
        }

        private void DestroyGhost()
        {
            DestroySafe(ghost);
            ghost = null;
            ghostSource = null;
            foreach (Material m in ghostMaterials) DestroySafe(m);
            ghostMaterials.Clear();
            ghostBaseColors.Clear();
            ghostTintState = -1;
        }

        #endregion

        #region Slot markers

        /// <summary>Small diamonds on the hovered face's 5 slots: filled = slot taken, highlighted = target slot.</summary>
        private void DrawSlotMarkers(Camera cam)
        {
            if (markerMesh == null || markerMaterial == null) return;
            markerVerts.Clear();
            markerColors.Clear();
            markerTris.Clear();

            int x = hover.column.x, z = hover.column.y;
            VoxelPlaceable prefab = Selected;
            bool onWater = prefab != null && prefab.Water != VoxelWaterRule.LandOnly;
            float size = hoverBlock.VoxelSize * slotMarkerSize;
            for (int i = 0; i < VoxelTerrain.SlotsPerFace; i++)
            {
                var slot = (VoxelSlot)i;
                Pose p = hoverBlock.GetSlotPose(x, z, slot, 0, true, onWater);
                bool target = slot == hoverSlot && prefab != null;
                bool taken = hoverBlock.GetObject(x, z, slot) != null;
                Color c = target ? (hoverValid ? validColor : invalidColor) : slotColor;
                if (taken && !target) c.a *= 0.35f;
                AddDiamond(p, target ? size * 1.5f : size, c, hoverBlock.VoxelSize * 0.02f);
            }

            markerMesh.Clear();
            markerMesh.SetVertices(markerVerts);
            markerMesh.SetColors(markerColors);
            markerMesh.SetTriangles(markerTris, 0);
            markerMesh.RecalculateBounds();

            var rp = new RenderParams(markerMaterial)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                worldBounds = markerMesh.bounds,
                camera = cam,
            };
            Graphics.RenderMesh(rp, markerMesh, 0, Matrix4x4.identity);
        }

        private void AddDiamond(Pose p, float size, Color c, float lift)
        {
            Vector3 up = p.rotation * Vector3.up, fwd = p.rotation * Vector3.forward, right = p.rotation * Vector3.right;
            Vector3 centre = p.position + up * lift;
            int v = markerVerts.Count;
            markerVerts.Add(centre - fwd * size);
            markerVerts.Add(centre - right * size);
            markerVerts.Add(centre + fwd * size);
            markerVerts.Add(centre + right * size);
            for (int i = 0; i < 4; i++) markerColors.Add(c);
            // Both windings, so the marker shows from any side (Sprites/Default culls nothing anyway).
            markerTris.Add(v); markerTris.Add(v + 1); markerTris.Add(v + 2);
            markerTris.Add(v); markerTris.Add(v + 2); markerTris.Add(v + 3);
        }

        #endregion

        #region Input

#if ENABLE_INPUT_SYSTEM
        private static bool KeyPressed(Key key)
        {
            Keyboard kb = Keyboard.current;
            if (RTSTools.TypingInUI) return false; // typing in a UI field: the keys are text
            return kb != null && key != Key.None && kb[key].wasPressedThisFrame;
        }

        private static bool DigitPressed(int digit)
        {
            Keyboard kb = Keyboard.current;
            if (RTSTools.TypingInUI) return false; // typing in a UI field: the keys are text
            return kb != null && kb[Key.Digit1 + (digit - 1)].wasPressedThisFrame;
        }

        private static bool TryGetPointer(out Vector2 position, out bool leftPressed, out bool rightPressed)
        {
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
        }
#else
        private static bool KeyPressed(KeyCode key) => Input.GetKeyDown(key);

        private static bool DigitPressed(int digit) => Input.GetKeyDown(KeyCode.Alpha1 + (digit - 1));

        private static bool TryGetPointer(out Vector2 position, out bool leftPressed, out bool rightPressed)
        {
            position = Input.mousePosition;
            leftPressed = Input.GetMouseButtonDown(0);
            rightPressed = Input.GetMouseButtonDown(1);
            return true;
        }
#endif

        #endregion

        private static void DestroySafe(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
