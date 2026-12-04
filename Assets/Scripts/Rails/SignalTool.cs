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
    /// The Signals tool (docs/RailNetwork.md section 6.3), on the VoxelWorld. Its toolbar button (I) opens a row with
    /// Signal (1) and One-way signal (2). A see-through signal snaps to the track tile under the mouse, in the side edge
    /// slot nearest the mouse, turned to govern the trains that have it on their right; R turns it to govern the other
    /// way. An arrow on the track shows the governed direction. Left click places, right click removes the signal under
    /// the mouse. Refused, in red: "Needs track", "Not on a switch", "Slot taken".
    /// </summary>
    [DisallowMultipleComponent]
    public class SignalTool : MonoBehaviour, IRTSTool
    {
        public const string SignalIconPath = "Assets/Textures/Icons/Icon_Signal.png";
        public const string OneWayIconPath = "Assets/Textures/Icons/Icon_SignalOneWay.png";
        private const string SignalButtonId = "signal_plain";
        private const string OneWayButtonId = "signal_oneway";
        private const float RemoveRadius = 1f; // tiles from the mouse to a signal

        [SerializeField] private VoxelWorld world;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private VoxelPlaceable signalPrefab;
        [SerializeField] private VoxelPlaceable oneWayPrefab;

        [Header("Toggle")]
        [SerializeField] private bool toolActive;
#if ENABLE_INPUT_SYSTEM
        [SerializeField] private Key toggleKey = Key.I;
        [SerializeField] private Key rotateKey = Key.R;
#else
        [SerializeField] private KeyCode toggleKey = KeyCode.I;
        [SerializeField] private KeyCode rotateKey = KeyCode.R;
#endif

        [Header("Toolbar")]
        [SerializeField] private RTSToolbar toolbar;
        [SerializeField] private string toolbarButtonId = "signal";
        [SerializeField] private string toolbarTooltip = "Signals (I)";
        [SerializeField] private Sprite signalIcon;
        [SerializeField] private Sprite oneWayIcon;

        [Header("Look")]
        [SerializeField] private Shader overlayShader;
        [SerializeField] private Color validColor = new Color(0.3f, 1f, 0.4f, 1f);
        [SerializeField] private Color invalidColor = new Color(1f, 0.3f, 0.25f, 1f);
        [SerializeField, Range(0.05f, 1f)] private float previewAlpha = 0.5f;
        [SerializeField, Range(0f, 1f)] private float previewTint = 0.55f;
        [SerializeField] private bool blockedByUI = true;

        /// <summary>Where the signal would go.</summary>
        public struct Preview
        {
            public bool shown, valid;
            public string reason;
            public VoxelTerrain block;
            public int x, z, rotation;
            public VoxelSlot slot;
            public Pose pose;
            /// <summary>The governed direction on the track, when there is track.</summary>
            public TrackPosition governs;
        }

        private RailNetwork network;
        private bool oneWay;
        private bool flipped;
        private Preview preview;
        private TrackOverlay overlay;

        private GameObject ghost;
        private VoxelPlaceable ghostSource;
        private bool ghostValid = true;
        private readonly List<Color> ghostColors = new List<Color>();
        private readonly List<Material> ghostMaterials = new List<Material>();
        private Material ghostFallbackMaterial;

        bool IRTSTool.ToolActive { get => toolActive; set => Active = value; }

        public bool Active
        {
            get => toolActive;
            set
            {
                toolActive = value;
                if (value) RTSTools.Activate(this);
                else HideGhost();
                if (toolbar != null) toolbar.SetToggled(toolbarButtonId, value);
                UpdateRow();
            }
        }

        /// <summary>Whether the one-way signal is picked.</summary>
        public bool OneWay
        {
            get => oneWay;
            set
            {
                oneWay = value;
                SyncRow();
            }
        }

        /// <summary>Whether the preview governs the trains that have it on their left (R).</summary>
        public bool Flipped { get => flipped; set => flipped = value; }
        public Preview Current => preview;
        public VoxelPlaceable Selected => oneWay && oneWayPrefab != null ? oneWayPrefab : signalPrefab;

        private RailNetwork Network
        {
            get
            {
                if (network == null && world != null && !world.TryGetComponent(out network))
                    network = world.gameObject.AddComponent<RailNetwork>();
                return network;
            }
        }

#if UNITY_EDITOR
        private void Reset() => FindDefaults();
        private void OnValidate() => FindDefaults();

        private void FindDefaults()
        {
            if (signalIcon == null) signalIcon = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(SignalIconPath);
            if (oneWayIcon == null) oneWayIcon = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(OneWayIconPath);
        }
#endif

        private void Awake()
        {
            if (world == null) world = GetComponent<VoxelWorld>();
            if (world == null) world = FindAnyObjectByType<VoxelWorld>();
        }

        private void OnEnable()
        {
            RTSTools.Register(this);
            overlay = new TrackOverlay(overlayShader);
        }

        private void OnDisable()
        {
            RTSTools.Unregister(this);
            DestroyGhost();
            DestroySafe(ghostFallbackMaterial);
            overlay?.Dispose();
            overlay = null;
        }

        private void Start()
        {
            if (toolbar == null) toolbar = FindAnyObjectByType<RTSToolbar>();
            if (toolbar != null)
            {
                EnsureToolbarButton();
                toolbar.IconClicked += OnToolbarClicked;
                toolbar.SubIconClicked += OnSubIconClicked;
            }
            Active = toolActive;
        }

        private void OnDestroy()
        {
            if (toolbar == null) return;
            toolbar.IconClicked -= OnToolbarClicked;
            toolbar.SubIconClicked -= OnSubIconClicked;
        }

        #region Toolbar

        private void EnsureToolbarButton()
        {
            RTSToolbarIcon item = toolbar.Get(toolbarButtonId);
            if (item == null) item = toolbar.AddIcon(toolbarButtonId, signalIcon, toolbarTooltip);
            else if (item.icon != null && item.toggle) return; // set up by hand: leave it alone
            if (item.icon == null) item.icon = signalIcon;
            if (string.IsNullOrEmpty(item.tooltip)) item.tooltip = toolbarTooltip;
            item.toggle = true;
            item.interactable = true;
            toolbar.Rebuild();
        }

        private void UpdateRow()
        {
            if (toolbar == null) return;
            if (!toolActive)
            {
                if (toolbar.SubBarOwner == toolbarButtonId) toolbar.HideSubBar();
                return;
            }
            toolbar.ShowSubBar(toolbarButtonId, new List<RTSToolbarIcon>
            {
                new RTSToolbarIcon { id = SignalButtonId, icon = signalIcon, tooltip = "Signal (1), R turns it", toggle = true, isOn = !oneWay },
                new RTSToolbarIcon { id = OneWayButtonId, icon = oneWayIcon != null ? oneWayIcon : signalIcon, tooltip = "One-way signal (2), R turns it", toggle = true, isOn = oneWay },
            });
        }

        private void SyncRow()
        {
            if (toolbar == null || toolbar.SubBarOwner != toolbarButtonId) return;
            toolbar.SetSubToggled(SignalButtonId, !oneWay);
            toolbar.SetSubToggled(OneWayButtonId, oneWay);
            DestroyGhost();
        }

        private void OnToolbarClicked(int index, RTSToolbarIcon item)
        {
            if (item.id == toolbarButtonId) Active = item.isOn;
        }

        private void OnSubIconClicked(string ownerId, RTSToolbarIcon item)
        {
            if (ownerId != toolbarButtonId) return;
            if (item.id == SignalButtonId) OneWay = false;
            else if (item.id == OneWayButtonId) OneWay = true;
            SyncRow();
        }

        #endregion

        private void Update()
        {
            if (KeyPressed(toggleKey) && !RTSTools.TypingInUI) Active = !toolActive;
            if (!toolActive) return;
            if (!RTSTools.TypingInUI)
            {
                if (DigitPressed(1)) OneWay = false;
                if (DigitPressed(2)) OneWay = true;
                if (KeyPressed(rotateKey)) flipped = !flipped;
            }

            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null || world == null || Selected == null) { HideGhost(); return; }
            if (!TryGetPointer(out Vector2 pointer, out bool left, out bool right)) { HideGhost(); return; }
            if (blockedByUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) { HideGhost(); return; }
            UpdatePointer(cam.ScreenPointToRay(pointer), left, right);
            Draw(cam);
        }

        /// <summary>Works out the preview for a mouse ray; left places, right removes.</summary>
        public void UpdatePointer(Ray ray, bool leftPressed, bool rightPressed)
        {
            preview = default;
            if (!world.Raycast(ray, out VoxelHit hit, out VoxelTerrain block) || block == null) return;
            if (rightPressed && RemoveNear(hit.point)) return;
            preview = Evaluate(block, hit.column.x, hit.column.y, hit.point, Selected, flipped);
            if (leftPressed && preview.valid) Place();
        }

        /// <summary>
        /// The preview for tile (x, z) of a block: the side slot nearest <paramref name="mouse"/> (world), turned to
        /// govern the right-hand direction (or the other with <paramref name="flip"/>), and whether it may go there.
        /// </summary>
        public Preview Evaluate(VoxelTerrain block, int x, int z, Vector3 mouse, VoxelPlaceable prefab, bool flip)
        {
            var p = new Preview { shown = true, block = block, x = x, z = z };
            float v = world.VoxelSize;
            Vector3 centre = block.transform.TransformPoint(new Vector3(x + 0.5f, block.GetHeight(x, z), z + 0.5f) * v);
            bool track = Network.TryGetNearest(centre, 0.75f, out TrackPosition on);

            // The side edges are the ones across the track; without track, the two along the mouse's nearer axis.
            Vector3 localMouse = block.transform.InverseTransformPoint(mouse) / v - new Vector3(x + 0.5f, 0f, z + 0.5f);
            bool alongZ;
            if (track)
            {
                Vector3 f = block.transform.InverseTransformDirection(on.Forward);
                alongZ = Mathf.Abs(f.z) >= Mathf.Abs(f.x);
            }
            else alongZ = Mathf.Abs(localMouse.x) >= Mathf.Abs(localMouse.z);
            int edge = alongZ ? (localMouse.x >= 0f ? 1 : 3) : (localMouse.z >= 0f ? 2 : 0);
            p.slot = VoxelTerrain.EdgeSlot(edge);
            p.rotation = flip ? 3 : 1;
            p.pose = block.GetSlotPose(x, z, p.slot, p.rotation, prefab);

            if (!block.CanPlace(prefab, x, z, p.slot, p.rotation, out string reason))
                p.reason = reason;
            else if (Network.HasSwitchAt(centre))
                p.reason = "Not on a switch";
            p.valid = p.reason == null;
            if (track) Network.TryGetNearest(p.pose.position, 0.75f, out p.governs, -(p.pose.rotation * Vector3.forward));
            return p;
        }

        private void Place()
        {
            GameObject go = preview.block.PlaceObject(Selected, preview.x, preview.z, preview.slot, preview.rotation);
            if (go != null) Network.EnsureBuilt();
            if (go != null) Placed?.Invoke(go);
        }

        /// <summary>A signal was placed (instance). Used by the sound system.</summary>
        public event System.Action<GameObject> Placed;
        /// <summary>A signal was removed (its world position). Used by the sound system.</summary>
        public event System.Action<Vector3> Removed;

        /// <summary>Removes the signal nearest a world point, within a tile.</summary>
        public bool RemoveNear(Vector3 point)
        {
            TrackSignal best = null;
            float bestDistance = RemoveRadius * world.VoxelSize;
            foreach (TrackSignal signal in TrackSignal.All)
            {
                if (signal == null || signal.GetComponentInParent<VoxelWorld>() != world) continue;
                Vector3 d = signal.transform.position - point;
                d.y = 0f;
                if (d.magnitude >= bestDistance) continue;
                bestDistance = d.magnitude;
                best = signal;
            }
            if (best == null) return false;
            VoxelTerrain block = best.GetComponentInParent<VoxelTerrain>();
            Vector3 at = best.transform.position;
            bool removed = block != null && block.RemoveObject(best.gameObject) != null;
            if (removed) Removed?.Invoke(at);
            return removed;
        }

        #region Drawing

        private void Draw(Camera cam)
        {
            if (!preview.shown) { HideGhost(); return; }
            ShowGhost(preview.pose, preview.valid);
            if (overlay == null || !preview.governs.IsValid) return;
            overlay.Begin(cam);
            float v = world.VoxelSize;
            Vector3 up = world.transform.up;
            Vector3 at = preview.governs.Position + up * (0.25f * v);
            Vector3 f = preview.governs.Forward * v, side = Vector3.Cross(up, f).normalized * v;
            Color color = preview.valid ? validColor : invalidColor;
            overlay.Quad(at - f * 0.35f - side * 0.06f, at - f * 0.35f + side * 0.06f, at + f * 0.1f + side * 0.06f,
                         at + f * 0.1f - side * 0.06f, color);
            overlay.Triangle(at + f * 0.4f, at + f * 0.05f - side * 0.2f, at + f * 0.05f + side * 0.2f, color);
            overlay.Render();
        }

        private void OnGUI()
        {
            if (!toolActive || !preview.shown || preview.valid || preview.reason == null) return;
            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;
            TrainTool.DrawLabel(cam, preview.pose.position + Vector3.up * (1.9f * world.VoxelSize), preview.reason, invalidColor);
        }

        private void ShowGhost(Pose pose, bool valid)
        {
            if (ghost == null || ghostSource != Selected) CreateGhost();
            if (ghost == null) return;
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

        private void CreateGhost()
        {
            DestroyGhost();
            VoxelPlaceable source = Selected;
            if (source == null) return;
            var holder = new GameObject("GhostHolder");
            holder.SetActive(false);
            ghost = Instantiate(source.gameObject, holder.transform);
            ghost.name = source.name + " (preview)";
            foreach (MonoBehaviour mb in ghost.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(mb);
            foreach (Collider col in ghost.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);
            foreach (Renderer r in ghost.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                Material[] materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material copy = VoxelObjectPlacer.MakeSeeThrough(materials[i], ref ghostFallbackMaterial);
                    ghostColors.Add(VoxelObjectPlacer.BaseColor(materials[i]));
                    ghostMaterials.Add(copy);
                    materials[i] = copy;
                }
                r.sharedMaterials = materials;
            }
            ghostSource = source;
            ghostValid = !ghostValid;
            TintGhost(!ghostValid);
            ghost.SetActive(false);
            ghost.transform.SetParent(null, false);
            DestroySafe(holder);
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
            ghostSource = null;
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
