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
    /// In-game Engines tool, on the VoxelWorld. Its toolbar button (or Y) switches it on and opens a row with one
    /// button per engine of the world's <see cref="RollingStockCatalog"/> (keys 1..n). A see-through engine follows the
    /// track under the mouse. An electric one shows red and can't be placed unless both its bogies are under wires. It
    /// keeps its heading as it slides along the track, whatever the camera does, and R turns it round. Left click
    /// places a train there, right click removes the train under the mouse. (Lines are made in the Line window,
    /// docs/RailNetwork.md section 8; the old Line mode is gone.)
    ///
    /// Only one tool is on at a time (<see cref="RTSTools"/>).
    /// </summary>
    [DisallowMultipleComponent]
    public class TrainTool : MonoBehaviour, IRTSTool
    {
        public enum ToolMode { Engine }

        public const string TrainIconPath = "Assets/Textures/Icons/Icon_Train.png";
        /// <summary>The Lines side button's icon (the tool itself no longer uses it).</summary>
        public const string LineIconPath = "Assets/Textures/Icons/Icon_Line.png";

        private const string EngineButtonId = "train_engine"; // followed by the engine's index
        private const string NeedsWiresText = "Needs electric track";
        private const string OccupiedText = "Track occupied";
        private const float EngineSnapDistance = 0.6f; // tiles

        [Tooltip("World to put trains on. If empty, uses the VoxelWorld on this object or in the scene.")]
        [SerializeField] private VoxelWorld world;
        [Tooltip("Camera to cast from. If empty, uses Camera.main.")]
        [SerializeField] private Camera targetCamera;
        [Tooltip("The engine placed in Engine mode: the one picked in the row. The row lists the catalog's engines.")]
        [SerializeField] private TrainController enginePrefab;

        [Header("Toggle")]
        [SerializeField] private bool toolActive;
        [SerializeField] private ToolMode mode = ToolMode.Engine;
#if ENABLE_INPUT_SYSTEM
        [SerializeField] private Key toggleKey = Key.Y;
        [Tooltip("Turns the engine being placed round.")]
        [SerializeField] private Key rotateKey = Key.R;
#else
        [SerializeField] private KeyCode toggleKey = KeyCode.Y;
        [Tooltip("Turns the engine being placed round.")]
        [SerializeField] private KeyCode rotateKey = KeyCode.R;
#endif

        [Header("Toolbar")]
        [Tooltip("Toolbar for the tool's button and its mode row. If empty, the first RTSToolbar in the scene is used.")]
        [SerializeField] private RTSToolbar toolbar;
        [SerializeField] private string toolbarButtonId = "train";
        [SerializeField] private string toolbarTooltip = "Engines (Y)";
        [Tooltip("Icon of the toolbar button and of the Engine mode.")]
        [SerializeField] private Sprite trainIcon;

        [Header("Look")]
        [SerializeField] private Color validColor = new Color(0.3f, 1f, 0.4f, 1f);
        [SerializeField] private Color invalidColor = new Color(1f, 0.3f, 0.25f, 1f);
        [Tooltip("Opacity of the see-through preview.")]
        [SerializeField, Range(0.05f, 1f)] private float previewAlpha = 0.5f;
        [Tooltip("How strongly the preview is tinted green (0 = the engine's own colours).")]
        [SerializeField, Range(0f, 1f)] private float previewTint = 0.55f;
        [Tooltip("Ignore clicks while the pointer is over UI.")]
        [SerializeField] private bool blockedByUI = true;

        private RailNetwork network;
        private RailLines lines;
        private Transform trainRoot;
        // The way the engine being placed faces: follows the track under it, and the rotate key reverses it.
        private Vector3 heading = Vector3.forward;

        private readonly List<TrainController> engines = new List<TrainController>();
        // Where the "needs electric track" label goes this frame, if the engine can't be placed there.
        private Vector3? refusedAt;
        private string refusedText;

        private GameObject ghost;
        private bool ghostValid = true;
        private readonly List<Color> ghostColors = new List<Color>();
        private readonly List<Material> ghostMaterials = new List<Material>();
        private Material ghostFallbackMaterial;

        private static GUIStyle labelStyle;

        bool IRTSTool.ToolActive { get => toolActive; set => Active = value; }

        /// <summary>Whether the tool is on. Switching it on switches the other tools off.</summary>
        public bool Active
        {
            get => toolActive;
            set
            {
                toolActive = value;
                if (value) RTSTools.Activate(this);
                else HideGhost();
                if (toolbar != null) toolbar.SetToggled(toolbarButtonId, value);
                UpdateModeBar();
            }
        }

        public ToolMode Mode
        {
            get => mode;
            set
            {
                mode = value;
                if (mode != ToolMode.Engine) HideGhost();
                SyncModeBar();
            }
        }

        /// <summary>The engine Engine mode places.</summary>
        public TrainController EnginePrefab
        {
            get => enginePrefab;
            set
            {
                if (enginePrefab == value) return;
                enginePrefab = value;
                DestroyGhost();
                SyncModeBar();
            }
        }

        /// <summary>The engines on offer: the catalog's, or just <see cref="EnginePrefab"/> without any.</summary>
        public IReadOnlyList<TrainController> Engines
        {
            get
            {
                engines.Clear();
                if (world != null && world.TryGetComponent(out RollingStockCatalog catalog))
                    foreach (TrainController engine in catalog.Engines)
                        if (engine != null) engines.Add(engine);
                if (engines.Count == 0 && enginePrefab != null) engines.Add(enginePrefab);
                return engines;
            }
        }

        /// <summary>Picks an engine of <see cref="Engines"/> and switches to Engine mode.</summary>
        public void SelectEngine(int index)
        {
            IReadOnlyList<TrainController> list = Engines;
            if (index < 0 || index >= list.Count) return;
            EnginePrefab = list[index];
            Mode = ToolMode.Engine;
        }

#if UNITY_EDITOR
        private void Reset() => FindDefaultIcons();
        private void OnValidate() => FindDefaultIcons();

        private void FindDefaultIcons()
        {
            if (trainIcon == null) trainIcon = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(TrainIconPath);
        }
#endif

        private void Awake()
        {
            if (world == null) world = GetComponent<VoxelWorld>();
            if (world == null) world = FindAnyObjectByType<VoxelWorld>();
            if (world == null) return;
            if (!world.TryGetComponent(out network)) network = world.gameObject.AddComponent<RailNetwork>();
            if (!world.TryGetComponent(out lines)) lines = world.gameObject.AddComponent<RailLines>();
        }

        private void Start()
        {
            IReadOnlyList<TrainController> offered = Engines;
            if (enginePrefab == null && offered.Count > 0) enginePrefab = offered[0];
            if (toolbar == null) toolbar = FindAnyObjectByType<RTSToolbar>();
            if (toolbar != null)
            {
                EnsureToolbarButton();
                toolbar.IconClicked += OnToolbarClicked;
                toolbar.SubIconClicked += OnSubIconClicked;
            }
            Active = toolActive;
        }

        private void OnEnable() => RTSTools.Register(this);

        private void OnDisable()
        {
            RTSTools.Unregister(this);
            DestroyGhost();
            DestroySafe(ghostFallbackMaterial);
        }

        private void OnDestroy()
        {
            if (toolbar == null) return;
            toolbar.IconClicked -= OnToolbarClicked;
            toolbar.SubIconClicked -= OnSubIconClicked;
        }

        #region Toolbar

        /// <summary>Gives the toolbar a trains button if it has none: on the first blank placeholder after the brush,
        /// else at the end.</summary>
        private void EnsureToolbarButton()
        {
            RTSToolbarIcon item = toolbar.Get(toolbarButtonId);
            if (item == null)
            {
                List<RTSToolbarIcon> icons = toolbar.Icons;
                for (int i = toolbar.IndexOf("brush") + 1; i < icons.Count && item == null; i++)
                    if (icons[i].icon == null && icons[i].id != null && icons[i].id.StartsWith("empty")) item = icons[i];
                if (item != null)
                {
                    item.id = toolbarButtonId;
                    item.tooltip = toolbarTooltip;
                }
                else
                {
                    item = toolbar.AddIcon(toolbarButtonId, trainIcon, toolbarTooltip);
                }
            }
            else if (item.icon != null && item.toggle)
            {
                return; // set up by hand: leave it alone
            }

            if (item.icon == null) item.icon = trainIcon;
            if (string.IsNullOrEmpty(item.tooltip)) item.tooltip = toolbarTooltip;
            item.toggle = true;
            item.interactable = true;
            toolbar.Rebuild();
        }

        /// <summary>Shows the row of engines and Line above the trains button while the tool is on.</summary>
        private void UpdateModeBar()
        {
            if (toolbar == null) return;
            if (!toolActive)
            {
                if (toolbar.SubBarOwner == toolbarButtonId) toolbar.HideSubBar();
                return;
            }
            IReadOnlyList<TrainController> list = Engines;
            var items = new List<RTSToolbarIcon>(list.Count + 1);
            for (int i = 0; i < list.Count; i++)
            {
                RollingStock stock = list[i].GetComponent<RollingStock>();
                string wires = stock.traction == TractionKind.Electric ? ", needs wires" : "";
                items.Add(new RTSToolbarIcon
                {
                    id = EngineButtonId + i,
                    icon = stock.icon != null ? stock.icon : trainIcon,
                    tooltip = $"{stock.displayName} ({i + 1}){wires}, R turns it",
                    toggle = true,
                    isOn = mode == ToolMode.Engine && list[i] == enginePrefab,
                });
            }
            toolbar.ShowSubBar(toolbarButtonId, items);
        }

        /// <summary>Presses the current mode's button and releases the other (radio buttons).</summary>
        private void SyncModeBar()
        {
            if (toolbar == null || toolbar.SubBarOwner != toolbarButtonId) return;
            IReadOnlyList<TrainController> list = Engines;
            for (int i = 0; i < list.Count; i++)
                toolbar.SetSubToggled(EngineButtonId + i, mode == ToolMode.Engine && list[i] == enginePrefab);
        }

        private void OnToolbarClicked(int index, RTSToolbarIcon item)
        {
            if (item.id == toolbarButtonId) Active = item.isOn;
        }

        private void OnSubIconClicked(string ownerId, RTSToolbarIcon item)
        {
            if (ownerId != toolbarButtonId) return;
            if (item.id != null && item.id.StartsWith(EngineButtonId) &&
                     int.TryParse(item.id.Substring(EngineButtonId.Length), out int index)) SelectEngine(index);
            SyncModeBar(); // clicking the active mode keeps it pressed
        }

        #endregion

        private void Update()
        {
            refusedAt = null;
            if (KeyPressed(toggleKey)) Active = !toolActive;
            if (!toolActive) return;

            int engineCount = Engines.Count;
            for (int digit = 1; digit <= Mathf.Min(9, engineCount); digit++)
                if (DigitPressed(digit)) SelectEngine(digit - 1);
            if (KeyPressed(rotateKey)) Rotate();

            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null || world == null || network == null) { HideGhost(); return; }
            if (!TryGetPointer(out Vector2 pointer, out bool leftPressed, out bool rightPressed)) { HideGhost(); return; }
            if (blockedByUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) { HideGhost(); return; }
            Ray ray = cam.ScreenPointToRay(pointer);
            bool onTerrain = world.Raycast(ray, out VoxelHit hit, out _);

            // The track under the mouse first, so bridges and tunnels can be pointed at; else the ground.
            if (network.PickSegment(ray, out Segment segment, out float s))
            {
                segment.Sample(s, out Vector3 onTrack, out _);
                UpdateEngine(cam, onTrack, pointer, leftPressed, rightPressed);
            }
            else if (onTerrain) UpdateEngine(cam, hit.point, pointer, leftPressed, rightPressed);
            else HideGhost();
        }

        #region Engine mode

        /// <summary>Turns the engine being placed round.</summary>
        public void Rotate() => heading = -heading;

        private void UpdateEngine(Camera cam, Vector3 point, Vector2 pointer, bool leftPressed, bool rightPressed)
        {
            if (rightPressed) RemoveTrain(TrainController.Pick(cam, pointer, world));

            if (!TryGetPlacement(point, out TrackPosition front))
            {
                HideGhost();
                return;
            }

            RollingStock stock = enginePrefab.GetComponent<RollingStock>();
            bool allowed = CanPlace(front);
            if (allowed && leftPressed) PlaceTrain(front);
            Pose pose = TrainController.ModelPose(network, front, stock);
            if (!allowed)
            {
                refusedAt = pose.position;
                refusedText = HasWiresFor(network, front, stock) ? OccupiedText : NeedsWiresText;
            }
            ShowGhost(pose, allowed);
        }

        /// <summary>Whether the picked engine may stand with its front bogie at <paramref name="front"/>: an electric
        /// one needs wires over both bogies and, with accidents on, it mustn't stand on another train.</summary>
        public bool CanPlace(TrackPosition front)
        {
            if (enginePrefab == null || !front.IsValid || network == null) return false;
            RollingStock stock = enginePrefab.GetComponent<RollingStock>();
            return HasWiresFor(network, front, stock) &&
                   (!network.Accidents || !TrainController.WouldOverlap(network, front, stock));
        }

        public static bool HasWiresFor(RailNetwork network, TrackPosition front, RollingStock engine)
        {
            if (engine.traction != TractionKind.Electric) return true;
            if (!front.Segment.Electrified) return false;
            return TrainController.BogiePosition(network, front, engine.bogieSpacing, out _).Segment.Electrified;
        }

        /// <summary>Where an engine centred on the track point under <paramref name="point"/> would have its front
        /// bogie, facing the current heading. Centred, so that rotating turns it on the spot.</summary>
        private bool TryGetPlacement(Vector3 point, out TrackPosition front)
        {
            front = default;
            if (enginePrefab == null || !network.TryGetNearest(point, EngineSnapDistance, out front, heading)) return false;
            heading = front.Forward;
            network.Advance(ref front, enginePrefab.GetComponent<RollingStock>().bogieSpacing * 0.5f);
            return true;
        }

        /// <summary>Puts a new train on the track with its front bogie at <paramref name="front"/>.</summary>
        public TrainController PlaceTrain(TrackPosition front)
        {
            if (!CanPlace(front)) return null;
            if (trainRoot == null)
            {
                trainRoot = world.transform.Find("Trains");
                if (trainRoot == null)
                {
                    trainRoot = new GameObject("Trains").transform;
                    trainRoot.SetParent(world.transform, false);
                }
            }
            TrainController train = Instantiate(enginePrefab, trainRoot);
            train.name = train.TrainName;
            train.Init(network, front);
            return train;
        }

        private void RemoveTrain(TrainController train)
        {
            if (lines != null) lines.DeleteTrain(train);
        }

        #endregion

        #region Labels

        private void OnGUI()
        {
            if (!toolActive || refusedAt == null) return;
            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;
            DrawLabel(cam, refusedAt.Value + Vector3.up * 1.3f, refusedText, invalidColor);
        }

        /// <summary>A world label: the text on a coloured plate (IMGUI, call from OnGUI). Shared by the rail tools.</summary>
        internal static void DrawLabel(Camera cam, Vector3 worldPoint, string text, Color background)
        {
            if (labelStyle == null)
                labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            Vector3 p = cam.WorldToScreenPoint(worldPoint);
            if (p.z <= 0f || RTSWindow.CoversScreenPoint(p)) return;
            Vector2 size = labelStyle.CalcSize(new GUIContent(text));
            var rect = new Rect(p.x - size.x * 0.5f - 5f, Screen.height - p.y - size.y * 0.5f, size.x + 10f, size.y);

            Color previous = GUI.color;
            GUI.color = background;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
            labelStyle.normal.textColor = background.grayscale > 0.55f ? Color.black : Color.white;
            labelStyle.hover.textColor = labelStyle.normal.textColor;
            GUI.Label(rect, text, labelStyle);
        }

        #endregion

        #region Ghost preview

        private void ShowGhost(Pose pose, bool valid)
        {
            if (ghost == null) CreateGhost();
            if (valid != ghostValid) TintGhost(valid);
            ghost.transform.SetPositionAndRotation(pose.position, pose.rotation);
            if (!ghost.activeSelf) ghost.SetActive(true);
        }

        private void TintGhost(bool valid)
        {
            ghostValid = valid;
            for (int i = 0; i < ghostMaterials.Count; i++)
            {
                Color color = Color.Lerp(ghostColors[i], valid ? validColor : invalidColor, previewTint);
                color.a = previewAlpha;
                ghostMaterials[i].SetColor("_BaseColor", color);
                ghostMaterials[i].SetColor("_Color", color);
            }
        }

        /// <summary>A see-through, green-tinted copy of the engine without its scripts and colliders.</summary>
        private void CreateGhost()
        {
            // Instantiate under an inactive holder so the copy's scripts never wake up.
            var holder = new GameObject("GhostHolder");
            holder.SetActive(false);
            ghost = Instantiate(enginePrefab.gameObject, holder.transform);
            ghost.name = enginePrefab.name + " (preview)";
            // The controller first: it requires the RollingStock, which can't be removed while it is there.
            foreach (TrainController tc in ghost.GetComponentsInChildren<TrainController>(true)) DestroyImmediate(tc);
            foreach (MonoBehaviour mb in ghost.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(mb);
            foreach (Collider col in ghost.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);

            foreach (Renderer r in ghost.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                Material[] materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material source = materials[i];
                    Material copy = VoxelObjectPlacer.MakeSeeThrough(source, ref ghostFallbackMaterial);
                    ghostColors.Add(VoxelObjectPlacer.BaseColor(source));
                    ghostMaterials.Add(copy);
                    materials[i] = copy;
                }
                r.sharedMaterials = materials;
            }

            TintGhost(true);
            ghost.SetActive(false);
            ghost.transform.SetParent(null, false);
            Destroy(holder);
            ghost.hideFlags = HideFlags.DontSave;
        }

        private void HideGhost()
        {
            if (ghost != null && ghost.activeSelf) ghost.SetActive(false);
        }

        private void DestroyGhost()
        {
            DestroySafe(ghost);
            ghost = null;
            foreach (Material m in ghostMaterials) DestroySafe(m);
            ghostMaterials.Clear();
            ghostColors.Clear();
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

        private static bool DigitPressed(int digit) => KeyPressed(Key.Digit1 + (digit - 1));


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
