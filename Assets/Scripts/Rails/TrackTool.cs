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
    /// In-game track laying, on the VoxelWorld (docs/TrackBuilding.md section 6). Its toolbar button (T) opens a row
    /// with the pieces (1-9; F flips the hand of switches). A see-through preview follows the mouse, centred on it: its level is the hovered face's
    /// top, lowered or raised with Z / X, and R turns it in place. With snapping on (G, or the Snap button) it jumps
    /// onto the nearest open track end, turned and levelled to join it, and R picks the other ways it can join.
    /// Left click lays it, right click removes the track piece under the mouse, tunnels included. With Electric on
    /// (V, or its button) new pieces get overhead wires; Shift + left / right click adds or takes down the wires of
    /// a placed piece. Only one tool is on at a time (<see cref="RTSTools"/>).
    /// </summary>
    [DisallowMultipleComponent]
    public class TrackTool : MonoBehaviour, IRTSTool
    {
        public const string RailIconPath = "Assets/Textures/Icons/Icon_Rail.png";
        private const string ItemPrefix = "track_item_";
        private const string SnapButtonId = "rail_snap";
        private const string SnapPref = "TrackTool.Snap";
        private const string ElectricButtonId = "rail_electric";
        private const string ElectricPref = "TrackTool.Electric";
        private const string LeftHandPref = "TrackTool.LeftHand";
        private static readonly Color WireColor = new Color(1f, 0.85f, 0.2f, 1f);
        private const float MarkerRange = 24f; // tiles round the mouse

        [Tooltip("World to lay track on. If empty, uses the VoxelWorld on this object or in the scene.")]
        [SerializeField] private VoxelWorld world;
        [Tooltip("Camera to cast from. If empty, uses Camera.main.")]
        [SerializeField] private Camera targetCamera;
        [Tooltip("The track pieces offered, in row order (keys 1-9).")]
        [SerializeField] private List<VoxelPlaceable> pieces = new List<VoxelPlaceable>();
        [Tooltip("The left-hand piece of each family in the row (same length as Pieces), or empty where a family " +
                 "has no hands. F flips between them.")]
        [SerializeField] private List<VoxelPlaceable> leftPieces = new List<VoxelPlaceable>();
        [SerializeField] private int selected;
        [Tooltip("Dig ground that is only a little too high flat when a piece is placed (a cutting).")]
        [SerializeField] private bool autoCut = true;

        [Header("Toggle")]
        [SerializeField] private bool toolActive;
#if ENABLE_INPUT_SYSTEM
        [SerializeField] private Key toggleKey = Key.T;
        [SerializeField] private Key rotateKey = Key.R;
        [SerializeField] private Key lowerKey = Key.Z;
        [SerializeField] private Key raiseKey = Key.X;
#else
        [SerializeField] private KeyCode toggleKey = KeyCode.T;
        [SerializeField] private KeyCode rotateKey = KeyCode.R;
        [SerializeField] private KeyCode lowerKey = KeyCode.Z;
        [SerializeField] private KeyCode raiseKey = KeyCode.X;
#endif
#if ENABLE_INPUT_SYSTEM
        [SerializeField] private Key snapKey = Key.G;
        [SerializeField] private Key electricKey = Key.V;
        [SerializeField] private Key handKey = Key.F;
        private const Key digitZero = Key.Digit0;
#else
        [SerializeField] private KeyCode snapKey = KeyCode.G;
        [SerializeField] private KeyCode electricKey = KeyCode.V;
        [SerializeField] private KeyCode handKey = KeyCode.F;
        private const KeyCode digitZero = KeyCode.Alpha0;
#endif

        [Header("Toolbar")]
        [Tooltip("Toolbar for the tool's button and its piece row. If empty, the first RTSToolbar in the scene is used.")]
        [SerializeField] private RTSToolbar toolbar;
        [SerializeField] private string toolbarButtonId = "rail";
        [SerializeField] private string toolbarTooltip = "Railroad (T)";
        [SerializeField] private Sprite toolbarIcon;
        [SerializeField] private Sprite snapIcon;
        [SerializeField] private Sprite electricIcon;

        [Header("Look")]
        [SerializeField] private Shader overlayShader;
        [SerializeField] private Color validColor = new Color(0.3f, 1f, 0.4f, 1f);
        [SerializeField] private Color invalidColor = new Color(1f, 0.25f, 0.2f, 1f);
        [Tooltip("Opacity of the see-through preview.")]
        [SerializeField, Range(0.05f, 1f)] private float previewAlpha = 0.45f;
        [Tooltip("How strongly the preview is tinted green / red.")]
        [SerializeField, Range(0f, 1f)] private float previewTint = 0.45f;
        [Tooltip("Ignore clicks while the pointer is over UI.")]
        [SerializeField] private bool blockedByUI = true;

        /// <summary>Where the piece would go this frame.</summary>
        public struct Preview
        {
            public bool shown;
            public VoxelTerrain block;
            /// <summary>Pivot tile in the block's columns.</summary>
            public int x, z;
            public int rotation;
            public int level;
            public bool valid;
            public string reason;
            /// <summary>Snapped onto an open end (<see cref="joint"/>), maybe closing onto a second one.</summary>
            public bool snapped;
            public Vector3Int joint;
            public Vector3 jointPosition;
            public bool closesLoop;
            public Vector3 loopPosition;
        }

        private int rotation;
        private int levelOffset;
        private bool snap = true;
        private bool electric;
        private bool leftHand;
        private bool wiring; // Shift held: the clicks change the wires of the piece under the mouse
        // R while snapped holds a candidate until the snap moves to another open end.
        private bool held;
        private Vector3Int heldJoint;
        private int heldIndex;
        private int snapIndex, snapCount;
        private bool hasMouse;
        private Vector2 mouseGrid; // where the mouse points, for the open-end markers
        private readonly List<TrackSnap.Candidate> candidates = new List<TrackSnap.Candidate>();
        private readonly List<TrackSnap.Candidate> bestCandidates = new List<TrackSnap.Candidate>();
        private Preview preview;
        private RailNetwork network;
        private TrackOverlay overlay;
        private readonly List<Vector2Int> cellBuffer = new List<Vector2Int>();
        private readonly List<TrackTile> previewTiles = new List<TrackTile>();
        private Segment hovered;
        // This frame's terrain hit under the mouse.
        private bool terrainHit;
        private VoxelHit mouseHit;
        private VoxelTerrain mouseBlock;

        private GameObject ghost;
        private VoxelPlaceable ghostSource;
        private readonly List<Material> ghostMaterials = new List<Material>();
        private readonly List<Color> ghostBaseColors = new List<Color>();
        private int ghostTintState = -1;
        private Material ghostFallbackMaterial;
        private static GUIStyle labelStyle;
        private Vector2 pointerPosition;

        /// <summary>A piece was laid (instance, block, column).</summary>
        public event System.Action<GameObject, VoxelTerrain, Vector2Int> Placed;
        /// <summary>A piece was removed (block, column).</summary>
        public event System.Action<VoxelTerrain, Vector2Int> Removed;

        public bool ToolActive
        {
            get => toolActive;
            set
            {
                toolActive = value;
                if (value) RTSTools.Activate(this);
                else HidePreview();
                if (toolbar != null) toolbar.SetToggled(toolbarButtonId, value);
                UpdatePieceBar();
            }
        }

        public IReadOnlyList<VoxelPlaceable> Pieces => pieces;
        public VoxelPlaceable Selected => PieceAt(selected);

        /// <summary>The row's piece at an index in the current hand (the right-hand one where a family has none).</summary>
        public VoxelPlaceable PieceAt(int index)
        {
            if (index < 0 || index >= pieces.Count) return null;
            if (leftHand && index < leftPieces.Count && leftPieces[index] != null) return leftPieces[index];
            return pieces[index];
        }

        /// <summary>Whether switches and the other handed pieces are laid left-handed (F; remembered).</summary>
        public bool LeftHand
        {
            get => leftHand;
            set
            {
                if (leftHand == value) return;
                leftHand = value;
                held = false;
                PlayerPrefs.SetInt(LeftHandPref, value ? 1 : 0);
                UpdatePieceBar(); // the family icons follow the hand
            }
        }
        public int Rotation { get => rotation; set => rotation = ((value % 4) + 4) % 4; }
        /// <summary>Voxels the free placement level is raised above the hovered face (Z / X).</summary>
        public int LevelOffset { get => levelOffset; set => levelOffset = value; }
        public bool AutoCut { get => autoCut; set => autoCut = value; }
        public Preview Current => preview;
        /// <summary>The classes of the previewed piece's tiles.</summary>
        public IReadOnlyList<TrackTile> PreviewTiles => previewTiles;

        /// <summary>Whether pieces snap onto open track ends (remembered between sessions).</summary>
        public bool Snap
        {
            get => snap;
            set
            {
                snap = value;
                held = false;
                PlayerPrefs.SetInt(SnapPref, value ? 1 : 0);
                SyncPieceBar();
            }
        }

        /// <summary>Whether new pieces are laid electrified (remembered between sessions).</summary>
        public bool Electric
        {
            get => electric;
            set
            {
                electric = value;
                PlayerPrefs.SetInt(ElectricPref, value ? 1 : 0);
                SyncPieceBar();
            }
        }

        /// <summary>The track piece under the mouse (tunnels included), or null.</summary>
        public Segment Hovered => hovered != null && hovered.IsValid ? hovered : null;

        /// <summary>What Shift + click would do to the piece under the mouse, or null.</summary>
        public string WireHint =>
            !wiring || Hovered == null ? null : Hovered.Electrified ? "Remove wires" : "Electrify";

        public void Select(int index)
        {
            if (index < 0 || index >= pieces.Count || pieces[index] == null) return;
            if (index != selected) held = false;
            selected = index;
            SyncPieceBar();
        }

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
        private void Reset() => FindDefaultIcon();
        private void OnValidate() => FindDefaultIcon();

        private void FindDefaultIcon()
        {
            if (toolbarIcon == null) toolbarIcon = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(RailIconPath);
        }
#endif

        private void Awake()
        {
            if (world == null) world = GetComponent<VoxelWorld>();
            if (world == null) world = FindAnyObjectByType<VoxelWorld>();
            snap = PlayerPrefs.GetInt(SnapPref, 1) != 0;
            electric = PlayerPrefs.GetInt(ElectricPref, 0) != 0;
            leftHand = PlayerPrefs.GetInt(LeftHandPref, 0) != 0;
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
            ToolActive = toolActive;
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
            if (item == null) item = toolbar.AddIcon(toolbarButtonId, toolbarIcon, toolbarTooltip);
            else if (item.icon != null && item.toggle) return; // set up by hand: leave it alone
            if (item.icon == null) item.icon = toolbarIcon;
            if (string.IsNullOrEmpty(item.tooltip)) item.tooltip = toolbarTooltip;
            item.toggle = true;
            item.interactable = true;
            toolbar.Rebuild();
        }

        private void UpdatePieceBar()
        {
            if (toolbar == null) return;
            if (!toolActive)
            {
                if (toolbar.SubBarOwner == toolbarButtonId) toolbar.HideSubBar();
                return;
            }
            var buttons = new List<RTSToolbarIcon>();
            for (int i = 0; i < pieces.Count; i++)
            {
                VoxelPlaceable p = PieceAt(i);
                if (p == null) continue;
                buttons.Add(new RTSToolbarIcon
                {
                    id = ItemPrefix + i,
                    icon = p.Icon,
                    tooltip = i < 9 ? $"{p.DisplayName} ({i + 1})" : i == 9 ? $"{p.DisplayName} (0)" : p.DisplayName,
                    toggle = true,
                    isOn = i == selected,
                });
            }
            buttons.Add(new RTSToolbarIcon
            {
                id = SnapButtonId,
                icon = snapIcon != null ? snapIcon : toolbarIcon,
                tooltip = "Snap to track ends (G)",
                separatorBefore = true,
                toggle = true,
                isOn = snap,
            });
            buttons.Add(new RTSToolbarIcon
            {
                id = ElectricButtonId,
                icon = electricIcon != null ? electricIcon : toolbarIcon,
                tooltip = "Electrified track (V)",
                toggle = true,
                isOn = electric,
            });
            toolbar.ShowSubBar(toolbarButtonId, buttons);
        }

        private void SyncPieceBar()
        {
            if (toolbar == null || toolbar.SubBarOwner != toolbarButtonId) return;
            for (int i = 0; i < pieces.Count; i++) toolbar.SetSubToggled(ItemPrefix + i, i == selected);
            toolbar.SetSubToggled(SnapButtonId, snap);
            toolbar.SetSubToggled(ElectricButtonId, electric);
        }

        private void OnToolbarClicked(int index, RTSToolbarIcon item)
        {
            if (item.id == toolbarButtonId) ToolActive = item.isOn;
        }

        private void OnSubIconClicked(string ownerId, RTSToolbarIcon item)
        {
            if (ownerId != toolbarButtonId || item.id == null) return;
            if (item.id == SnapButtonId) Snap = !snap;
            else if (item.id == ElectricButtonId) Electric = !electric;
            else if (item.id.StartsWith(ItemPrefix) && int.TryParse(item.id.Substring(ItemPrefix.Length), out int index))
                Select(index);
            SyncPieceBar(); // clicking the selected piece keeps it pressed
        }

        #endregion

        private void Update()
        {
            if (KeyPressed(toggleKey)) ToolActive = !toolActive;
            if (!toolActive) return;

            for (int n = 0; n < 9 && n < pieces.Count; n++)
                if (DigitPressed(n + 1)) Select(n);
            if (pieces.Count > 9 && KeyPressed(digitZero)) Select(9); // the tenth piece on 0
            if (KeyPressed(rotateKey)) Turn();
            if (KeyPressed(lowerKey)) levelOffset--;
            if (KeyPressed(raiseKey)) levelOffset++;
            if (KeyPressed(snapKey)) Snap = !snap;
            if (KeyPressed(electricKey)) Electric = !electric;
            if (KeyPressed(handKey)) LeftHand = !leftHand;

            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null || world == null) { HidePreview(); return; }
            if (!TryGetPointer(out Vector2 pointer, out bool leftPressed, out bool rightPressed)) { HidePreview(); return; }
            if (blockedByUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) { HidePreview(); return; }
            pointerPosition = pointer;
            UpdatePointer(cam.ScreenPointToRay(pointer), leftPressed, rightPressed, ShiftHeld());
            Draw(cam);
        }

        /// <summary>
        /// The rotate key: while snapped, the next way of joining the same open end (a curve's other direction);
        /// otherwise a quarter turn.
        /// </summary>
        public void Turn()
        {
            bool handed = selected >= 0 && selected < leftPieces.Count && leftPieces[selected] != null;
            if (!preview.shown || !preview.snapped)
            {
                // A piece that is itself turned half round (a crossover) has only two distinct turns; the other
                // two are the other hand, so R reaches both diagonals.
                int turns = handed && IsHalfTurnSymmetric(Selected) ? 2 : 4;
                if (handed && (rotation + 1) % turns == 0)
                {
                    LeftHand = !leftHand;
                    Rotation = 0;
                    return;
                }
                Rotation = rotation + 1;
                return;
            }
            Vector3Int joint = preview.joint;
            if (handed && snapIndex + 1 >= snapCount)
            {
                // Every way of joining with this hand tried: the other hand's next (both diagonals of a crossover,
                // both sides of a switch or junction).
                LeftHand = !leftHand;
                held = true;
                heldJoint = joint;
                heldIndex = 0;
                return;
            }
            held = true;
            heldJoint = joint;
            heldIndex = (snapIndex + 1) % Mathf.Max(1, snapCount);
        }

        /// <summary>Whether a piece looks the same turned half round (its 180° turn covers the same ends).</summary>
        private static bool IsHalfTurnSymmetric(VoxelPlaceable prefab)
        {
            if (prefab == null || !prefab.TryGetComponent(out TrackPiece piece) || piece.Ends.Count == 0) return false;
            // Turned 180° about the piece's centre: every end lands on an end.
            Vector2 centre = Vector2.zero;
            foreach (TrackEnd e in piece.Ends) centre += e.point;
            centre /= piece.Ends.Count;
            foreach (TrackEnd e in piece.Ends)
            {
                Vector2 turned = 2f * centre - e.point;
                bool found = false;
                foreach (TrackEnd o in piece.Ends) found |= (o.point - turned).sqrMagnitude < 1e-4f && o.outward == -e.outward;
                if (!found) return false;
            }
            return true;
        }

        /// <summary>
        /// What the mouse does along a ray: right click removes the track under it, then the preview is worked out
        /// and left click lays it. With <paramref name="shift"/> the clicks add or remove the wires of the piece
        /// under the mouse instead.
        /// </summary>
        public void UpdatePointer(Ray ray, bool leftPressed, bool rightPressed, bool shift = false)
        {
            wiring = shift;
            if (shift)
            {
                UpdateWiring(ray, leftPressed, rightPressed);
                return;
            }
            if (rightPressed) RemoveAt(ray);
            UpdatePreview(ray);
            if (!leftPressed || !preview.shown || !preview.valid) return;
            Lay();
            UpdatePreview(ray);
        }

        private void UpdateWiring(Ray ray, bool leftPressed, bool rightPressed)
        {
            preview = default;
            previewTiles.Clear();
            UpdateMouse(ray);
            Segment under = Hovered;
            if (under == null || !leftPressed && !rightPressed) return;
            int flags = under.Block.GetTrackFlags(under.Instance);
            flags = leftPressed ? flags | VoxelTerrain.ElectrifiedFlag : flags & ~VoxelTerrain.ElectrifiedFlag;
            under.Block.SetTrackFlags(under.Instance, flags);
        }

        /// <summary>The track under the mouse, and where on the ground the mouse points.</summary>
        private void UpdateMouse(Ray ray)
        {
            terrainHit = world.Raycast(ray, out mouseHit, out mouseBlock);
            hovered = Network != null && Network.PickSegment(ray, terrainHit ? mouseHit.distance : -1f,
                                                             out Segment under, out _) ? under : null;
            hasMouse = terrainHit;
            if (!hasMouse) return;
            Vector3 local = world.transform.InverseTransformPoint(mouseHit.point) / world.VoxelSize;
            mouseGrid = new Vector2(local.x, local.z);
        }

        private void UpdatePreview(Ray ray)
        {
            preview = default;
            previewTiles.Clear();
            UpdateMouse(ray);
            VoxelPlaceable prefab = Selected;
            if (prefab == null) return;
            if (!(snap && TrySnap(ray, prefab, out preview)) && !TryFreePlacement(ray, prefab, out preview)) return;
            if (preview.snapped) { hasMouse = true; mouseGrid = new Vector2(preview.joint.x, preview.joint.y) * 0.5f; }
            TrackPlacement.Evaluate(preview.block, prefab, preview.x, preview.z, preview.rotation, preview.level,
                                    autoCut, previewTiles, out _);
            preview.valid = preview.block.CanPlaceTrack(prefab, preview.x, preview.z, preview.rotation, preview.level,
                                                        autoCut, out preview.reason);
        }

        /// <summary>
        /// Snapped placement (docs/TrackBuilding.md section 4.3): each open end near the mouse is measured on the
        /// flat plane at its own level, so a bridge over a valley or a tunnel into a hill is aimed at the track's
        /// height, and the candidate whose centreline is nearest wins.
        /// </summary>
        private bool TrySnap(Ray ray, VoxelPlaceable prefab, out Preview result)
        {
            result = default;
            if (Network == null) return false;
            IReadOnlyList<OpenEnd> ends = Network.OpenEnds;
            float best = float.PositiveInfinity;
            int bestEnd = -1, bestIndex = -1, bestOther = -1;
            for (int i = 0; i < ends.Count; i++)
            {
                if (!TryIntersectLevel(ray, ends[i].level, out Vector2 at) ||
                    (at - ends[i].point).sqrMagnitude > TrackSnap.EndRange * TrackSnap.EndRange) continue;
                TrackSnap.Candidates(prefab, ends[i], candidates);
                for (int c = 0; c < candidates.Count; c++)
                {
                    if (world.BlockAtColumn(candidates[c].pivot, out _, out _) == null) continue;
                    float distance = TrackSnap.Distance(prefab, candidates[c], at);
                    int other = TrackSnap.ClosesOnto(prefab, candidates[c], ends, i);
                    if (other >= 0) distance -= TrackSnap.LoopBonus;
                    if (distance > TrackSnap.SnapRange || distance >= best) continue;
                    best = distance;
                    bestEnd = i;
                    bestIndex = c;
                    bestOther = other;
                    bestCandidates.Clear();
                    bestCandidates.AddRange(candidates);
                }
            }
            if (bestEnd < 0) return false;

            OpenEnd open = ends[bestEnd];
            if (held && heldJoint != open.joint.Key) held = false;
            if (held && heldIndex < bestCandidates.Count &&
                world.BlockAtColumn(bestCandidates[heldIndex].pivot, out _, out _) != null)
            {
                bestIndex = heldIndex;
                bestOther = TrackSnap.ClosesOnto(prefab, bestCandidates[bestIndex], ends, bestEnd);
            }
            snapIndex = bestIndex;
            snapCount = bestCandidates.Count;

            TrackSnap.Candidate chosen = bestCandidates[bestIndex];
            VoxelTerrain block = world.BlockAtColumn(chosen.pivot, out int x, out int z);
            result = new Preview
            {
                shown = true, block = block, x = x, z = z, rotation = chosen.rotation, level = chosen.level,
                snapped = true, joint = open.joint.Key, jointPosition = open.worldPosition,
                closesLoop = bestOther >= 0,
                loopPosition = bestOther >= 0 ? ends[bestOther].worldPosition : default,
            };
            return true;
        }

        /// <summary>
        /// Free placement: the middle of the piece (the centre of its tile bounding box) goes to the point under the
        /// mouse on the flat plane at the free level, which is the hovered face's top (the water surface over water)
        /// plus the offset. The pivot tile is the nearest one that fits.
        /// </summary>
        private bool TryFreePlacement(Ray ray, VoxelPlaceable prefab, out Preview result)
        {
            result = default;
            if (!terrainHit) return false;
            int top = mouseBlock.GetHeight(mouseHit.column.x, mouseHit.column.y);
            if (mouseHit.isWater) top = mouseBlock.GetWater(mouseHit.column.x, mouseHit.column.y);
            int level = top + levelOffset;

            if (!TryIntersectLevel(ray, level, out Vector2 grid)) return false;
            Vector2 pivot = grid - FootprintCentre(prefab, rotation);
            var column = new Vector2Int(Mathf.FloorToInt(pivot.x), Mathf.FloorToInt(pivot.y));
            VoxelTerrain block = world.BlockAtColumn(column, out int x, out int z);
            if (block == null) return false;
            result = new Preview { shown = true, block = block, x = x, z = z, rotation = rotation, level = level };
            return true;
        }

        /// <summary>The centre of a piece's tile bounding box, in tiles from the pivot tile's centre.</summary>
        public Vector2 FootprintCentre(VoxelPlaceable prefab, int quarterTurns)
        {
            prefab.GetFootprintCells(quarterTurns, cellBuffer);
            Vector2Int min = cellBuffer[0], max = cellBuffer[0];
            foreach (Vector2Int c in cellBuffer)
            {
                min = Vector2Int.Min(min, c);
                max = Vector2Int.Max(max, c);
            }
            return (Vector2)(min + max) * 0.5f;
        }

        /// <summary>
        /// Where a ray meets the flat plane at a level (voxels), as world grid coordinates (tiles; column c spans
        /// c .. c + 1). False when the ray doesn't reach it.
        /// </summary>
        private bool TryIntersectLevel(Ray ray, int level, out Vector2 grid)
        {
            grid = default;
            Transform t = world.transform;
            Vector3 origin = t.InverseTransformPoint(ray.origin) / world.VoxelSize;
            Vector3 direction = t.InverseTransformDirection(ray.direction);
            if (Mathf.Abs(direction.y) < 1e-5f) return false;
            float distance = (level - origin.y) / direction.y;
            if (distance <= 0f) return false;
            Vector3 p = origin + direction * distance;
            grid = new Vector2(p.x, p.z);
            return true;
        }

        private void Lay()
        {
            VoxelPlaceable prefab = Selected;
            GameObject go = preview.block.PlaceTrack(prefab, preview.x, preview.z, preview.rotation, preview.level,
                                                     autoCut);
            if (go == null) return;
            if (electric) preview.block.SetTrackFlags(go, VoxelTerrain.ElectrifiedFlag);
            Placed?.Invoke(go, preview.block, new Vector2Int(preview.x, preview.z));
        }

        private void RemoveAt(Ray ray)
        {
            if (Network == null || !Network.PickSegment(ray, out Segment segment)) return;
            GameObject instance = segment.Instance;
            VoxelTerrain block = instance.GetComponentInParent<VoxelTerrain>();
            if (block == null) return;
            Vector3 local = block.transform.InverseTransformPoint(instance.transform.position) / block.VoxelSize;
            block.RemoveObject(instance);
            Removed?.Invoke(block, new Vector2Int(Mathf.FloorToInt(local.x), Mathf.FloorToInt(local.z)));
        }

        #region Drawing

        private void Draw(Camera cam)
        {
            VoxelPlaceable prefab = Selected;
            if (!preview.shown) HideGhost();
            else ShowGhost(prefab, preview.block.GetTrackPose(preview.x, preview.z, preview.rotation, preview.level), preview.valid);

            if (overlay == null) return;
            overlay.Begin(cam);
            DrawTunnels();
            if (wiring) DrawWireTarget();
            else DrawOpenEnds();
            if (preview.shown) DrawPreview(prefab);
            overlay.Render();
        }

        /// <summary>A small arrow on the bed of every open end near the mouse, pointing out of the track.</summary>
        private void DrawOpenEnds()
        {
            if (Network == null || !hasMouse) return;
            float v = world.VoxelSize;
            foreach (OpenEnd end in Network.OpenEnds)
            {
                if ((end.point - mouseGrid).sqrMagnitude > MarkerRange * MarkerRange) continue;
                bool snappedHere = preview.shown && preview.snapped && preview.joint == end.joint.Key;
                Color color = snappedHere ? new Color(1f, 0.95f, 0.3f, 1f) : new Color(1f, 1f, 1f, 0.45f);
                Vector3 forward = world.transform.TransformDirection(new Vector3(end.dir.x, 0f, end.dir.y)) * v;
                Vector3 side = Vector3.Cross(world.transform.up, forward);
                Vector3 at = end.worldPosition + world.transform.up * (0.22f * v);
                overlay.Triangle(at + forward * 0.45f, at - side * 0.2f + forward * 0.1f, at + side * 0.2f + forward * 0.1f, color);
            }
        }

        private void DrawRing(Vector3 centre, Color color)
        {
            const int sides = 16;
            float v = world.VoxelSize, radius = 0.4f * v;
            Vector3 at = centre + world.transform.up * (0.22f * v);
            Vector3 last = at + world.transform.right * radius;
            for (int i = 1; i <= sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                Vector3 next = at + (world.transform.right * Mathf.Cos(a) + world.transform.forward * Mathf.Sin(a)) * radius;
                overlay.Line(last, next, 0.05f * v, color);
                last = next;
            }
        }

        private void DrawPreview(VoxelPlaceable prefab)
        {
            if (preview.snapped)
            {
                DrawRing(preview.jointPosition, validColor);
                if (preview.closesLoop) DrawRing(preview.loopPosition, validColor);
            }
            foreach (TrackTile tile in previewTiles) OutlineTile(tile.column, tile.low, ClassColor(tile.type));

            // The centreline too, so the preview can be followed inside a hill.
            Pose pose = preview.block.GetTrackPose(preview.x, preview.z, preview.rotation, preview.level);
            var piece = prefab.GetComponent<TrackPiece>();
            for (int route = 0; route < piece.Routes.Count; route++)
            {
                DrawPath(piece.CreatePath(route), pose, 0.2f, 0.05f, preview.valid ? validColor : invalidColor);
                if (electric) DrawPath(piece.CreatePath(route), pose, 20.5f / 16f, 0.04f, WireColor); // the contact wire
            }
        }

        /// <summary>While Shift is held, the piece under the mouse is outlined yellow.</summary>
        private void DrawWireTarget()
        {
            Segment under = Hovered;
            if (under == null) return;
            Transform t = under.Instance.transform;
            var pose = new Pose(t.position, t.rotation);
            DrawPath(under.Path, pose, 0.22f, 0.07f, WireColor);
            VoxelTerrain.PlacedObject p = under.Placed;
            TrackPlacement.Evaluate(under.Block, p.prefab, p.x, p.z, p.rotation, p.level, false, previewTiles, out _);
            foreach (TrackTile tile in previewTiles) OutlineTile(tile.column, tile.low, WireColor);
            previewTiles.Clear();
        }

        public static Color ClassColor(TrackTileClass type)
        {
            switch (type)
            {
                case TrackTileClass.Raised: return new Color(0.3f, 0.6f, 1f);
                case TrackTileClass.Tunnel: return new Color(0.75f, 0.4f, 1f);
                case TrackTileClass.Cut: return new Color(1f, 0.6f, 0.15f);
                case TrackTileClass.Blocked: return new Color(1f, 0.2f, 0.15f);
                default: return Color.white;
            }
        }

        /// <summary>A piece's path drawn on top, <paramref name="height"/> voxels above its pose.</summary>
        private void DrawPath(ITrackPath path, Pose pose, float height, float width, Color color)
        {
            float v = world.VoxelSize;
            int steps = Mathf.Max(1, Mathf.CeilToInt(path.Length * 4f));
            Vector3 last = default;
            for (int i = 0; i <= steps; i++)
            {
                path.Sample(path.Length * i / steps, out Vector3 p, out _);
                Vector3 at = pose.position + pose.rotation * (p + Vector3.up * height);
                if (i > 0) overlay.Line(last, at, width * v, color);
                last = at;
            }
        }

        /// <summary>
        /// A faint purple centreline for every tunnel piece near the mouse, brighter for the one under it, so tunnels
        /// can be seen and extended through a mountain.
        /// </summary>
        private void DrawTunnels()
        {
            if (Network == null || !hasMouse) return;
            foreach (Segment segment in Network.Segments)
            {
                if (!segment.IsValid) continue;
                Transform t = segment.Instance.transform;
                Vector3 local = world.transform.InverseTransformPoint(t.position) / world.VoxelSize;
                if ((new Vector2(local.x, local.z) - mouseGrid).sqrMagnitude > MarkerRange * MarkerRange) continue;
                if (!Network.IsTunnel(segment)) continue;
                bool under = segment == hovered;
                DrawPath(segment.Path, new Pose(t.position, t.rotation), 0.2f, under ? 0.09f : 0.05f,
                         new Color(0.75f, 0.4f, 1f, under ? 1f : 0.45f));
            }
        }

        /// <summary>A tile outline on the flat plane at a level.</summary>
        private void OutlineTile(Vector2Int column, float level, Color color)
        {
            const float inset = 0.06f;
            overlay.Loop(0.04f * world.VoxelSize, color,
                         GridPoint(column.x + inset, level, column.y + inset),
                         GridPoint(column.x + 1 - inset, level, column.y + inset),
                         GridPoint(column.x + 1 - inset, level, column.y + 1 - inset),
                         GridPoint(column.x + inset, level, column.y + 1 - inset));
        }

        private Vector3 GridPoint(float x, float y, float z) =>
            world.transform.TransformPoint(new Vector3(x, y, z) * world.VoxelSize);

        private void OnGUI()
        {
            if (!toolActive) return;
            if (wiring)
            {
                if (WireHint != null) DrawPointerLabel(WireHint, new Color(1f, 0.9f, 0.4f));
                return;
            }
            if (!preview.shown) return;
            string text = preview.valid ? "" : preview.reason;
            if (!preview.snapped && levelOffset != 0) text = $"Level {levelOffset:+0;-0}" + (string.IsNullOrEmpty(text) ? "" : "\n" + text);
            if (string.IsNullOrEmpty(text)) return;
            DrawPointerLabel(text, preview.valid ? Color.white : new Color(1f, 0.55f, 0.5f));
        }

        private void DrawPointerLabel(string text, Color color)
        {
            if (labelStyle == null)
                labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            Vector2 size = labelStyle.CalcSize(new GUIContent(text));
            var rect = new Rect(pointerPosition.x + 18f, Screen.height - pointerPosition.y + 10f, size.x + 4f, size.y + 4f);
            labelStyle.normal.textColor = Color.black;
            labelStyle.hover.textColor = Color.black;
            GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), text, labelStyle);
            labelStyle.normal.textColor = color;
            labelStyle.hover.textColor = color;
            GUI.Label(rect, text, labelStyle);
        }

        #endregion

        #region Ghost preview

        private void ShowGhost(VoxelPlaceable prefab, Pose pose, bool valid)
        {
            if (ghost == null || ghostSource != prefab)
            {
                DestroyGhost();
                CreateGhost(prefab);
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

        private void CreateGhost(VoxelPlaceable prefab)
        {
            // Instantiate under an inactive holder so the copy's scripts never wake up.
            var holder = new GameObject("GhostHolder");
            holder.SetActive(false);
            ghost = Instantiate(prefab.gameObject, holder.transform);
            ghostSource = prefab;
            ghost.name = prefab.DisplayName + " (preview)";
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
                    ghostMaterials.Add(copy);
                    ghostBaseColors.Add(VoxelObjectPlacer.BaseColor(source));
                    materials[i] = copy;
                }
                r.sharedMaterials = materials;
            }
            ghostTintState = -1;

            ghost.SetActive(false);
            ghost.transform.SetParent(null, false);
            Destroy(holder);
            ghost.hideFlags = HideFlags.DontSave;
        }

        private void HidePreview()
        {
            preview = default;
            previewTiles.Clear();
            HideGhost();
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

        #region Input

#if ENABLE_INPUT_SYSTEM
        private static bool KeyPressed(Key key)
        {
            Keyboard kb = Keyboard.current;
            if (RTSTools.TypingInUI) return false; // typing in a UI field: the keys are text
            return kb != null && key != Key.None && kb[key].wasPressedThisFrame;
        }

        private static bool DigitPressed(int digit) => KeyPressed(Key.Digit1 + (digit - 1));

        private static bool ShiftHeld() => Keyboard.current != null && Keyboard.current.shiftKey.isPressed;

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

        private static bool ShiftHeld() => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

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
