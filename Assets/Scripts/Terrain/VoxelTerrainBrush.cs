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
    /// In-game (Play mode / build) brush for <see cref="VoxelTerrain"/>, a push-pull tool (docs/TerrainBrush.md).
    /// Two modes, picked on the toolbar's second row (opened by the brush button) or with keys 1 / 2:
    /// - Ground: outlines the area in red. Press the left button on the terrain and move the mouse up to raise
    ///   or down to lower; release commits. Right click or Esc cancels. Ctrl at the press flattens (Level).
    /// - Water: outlines in blue. The same drag moves the water level of the area.
    /// The area is a square of 1 to 9 columns (minus / plus on the toolbar, or [ and ]), or a rectangle drawn with
    /// Shift + left drag. Ctrl+Z / Ctrl+Y undo and redo strokes.
    /// Put it on the VoxelWorld (edits every block) or on a standalone terrain object.
    /// The brush is a toggle: press the toggle key (B by default) or its button on the RTS toolbar.
    /// </summary>
    [DisallowMultipleComponent]
    public class VoxelTerrainBrush : MonoBehaviour, IRTSTool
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

        [Header("Area")]
        [SerializeField, Range(1, 9)] private int brushSize = 1;
        [SerializeField] private Color selectionColor = new Color(1f, 0.85f, 0.1f, 1f);
        [Tooltip("Mouse cursor over the terrain. If empty, loaded from UpDownCursorPath in the editor.")]
        [SerializeField] private Texture2D upDownCursor;
        [SerializeField] private Sprite minusIcon, plusIcon;
        public const string UpDownCursorPath = "Assets/Textures/Cursors/Cursor_UpDown.png";
        public const string MinusIconPath = "Assets/Textures/Icons/Icon_Minus.png";
        public const string PlusIconPath = "Assets/Textures/Icons/Icon_Plus.png";
        private const string SizeMinusId = "brush_size_minus", SizePlusId = "brush_size_plus";
        private const string SizePrefsKey = "VoxelTerrainBrush.Size";

        private Mesh lineMesh;
        private Material runtimeMaterial;
        private MaterialPropertyBlock propertyBlock;
        private readonly Vector3[] outline = new Vector3[4];
        private readonly List<Vector3> lineVerts = new List<Vector3>();
        private readonly List<Color> lineColors = new List<Color>();
        private readonly List<int> lineTris = new List<int>();
        private readonly List<(Vector3 a, Vector3 b)> outerLines = new List<(Vector3 a, Vector3 b)>();
        private readonly List<(Vector3 a, Vector3 b)> innerLines = new List<(Vector3 a, Vector3 b)>();
        private Vector3 drawCamPos;
        private bool hasHover;
        private VoxelHit hover;

        private VoxelBrushStroke stroke;     // non-null while a stroke runs
        private Vector2 pressOffset;
        private bool selecting, hasSelection;
        private Vector2Int selectA, selectB;
        private readonly VoxelBrushHistory history = new VoxelBrushHistory();

        private string messageText;          // short note beside the cursor (size, hint, undo refusal)
        private float messageUntil;
        private string labelMain, labelRefusal;
        private bool labelRed;
        private Vector2 pointerPosition;
        private static GUIStyle labelStyle;

        public bool HasHover => hasHover;
        public bool StrokeActive => stroke != null;
        /// <summary>Steps of the running stroke (+ up, - down; 0 when none). Read by the sound system.</summary>
        public int StrokeSteps => stroke != null ? stroke.Steps : 0;
        /// <summary>Where the running stroke is anchored in the world. Read by the sound system.</summary>
        public Vector3 StrokeCentre => stroke != null ? stroke.AnchorWorld : Vector3.zero;
        public bool Selecting => selecting;
        /// <summary>True from a cancelling right press until the right button is released (the camera must not pan then).</summary>
        public bool SuppressRightDrag { get; private set; }
        public VoxelBrushHistory History => history;

        /// <summary>Area size, 1 to 9, odd. Saved in PlayerPrefs; refreshes the toolbar row.</summary>
        public int BrushSize
        {
            get => brushSize;
            set
            {
                int v = Mathf.Clamp(value, 1, 9);
                if (v % 2 == 0) v++;
                v = Mathf.Min(v, 9);
                bool changed = v != brushSize;
                brushSize = v;
                PlayerPrefs.SetInt(SizePrefsKey, v);
                if (changed) ShowMessage(v + "\u00d7" + v, 1f);
                UpdateModeBar();
            }
        }

        private void ShowMessage(string text, float seconds)
        {
            messageText = text;
            messageUntil = Time.unscaledTime + seconds;
        }

        /// <summary>True while the brush is switched on. Turning it off clears the hover.</summary>
        public bool BrushActive
        {
            get => brushActive;
            set
            {
                brushActive = value;
                if (!value)
                {
                    CancelStroke();
                    hasSelection = selecting = false;
                    hasHover = false;
                    RTSCursors.Clear(this);
                }
                else RTSTools.Activate(this); // one tool at a time
                if (toolbar != null) toolbar.SetToggled(toolbarButtonId, value);
                UpdateModeBar();
            }
        }

        bool IRTSTool.ToolActive { get => brushActive; set => BrushActive = value; }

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
                new RTSToolbarIcon { id = SizeMinusId, icon = minusIcon, tooltip = $"Smaller brush, {brushSize}\u00d7{brushSize} ([)", separatorBefore = true, interactable = brushSize > 1 },
                new RTSToolbarIcon { id = SizePlusId, icon = plusIcon, tooltip = $"Bigger brush, {brushSize}\u00d7{brushSize} (])", interactable = brushSize < 9 },
            });
        }

        private void OnSubIconClicked(string ownerId, RTSToolbarIcon item)
        {
            if (ownerId != toolbarButtonId) return;
            if (item.id == groundButtonId) Mode = BrushMode.Ground;
            else if (item.id == waterButtonId) Mode = BrushMode.Water;
            else if (item.id == SizeMinusId) { BrushSize -= 2; return; }
            else if (item.id == SizePlusId) { BrushSize += 2; return; }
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
            if (minusIcon == null) minusIcon = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(MinusIconPath);
            if (plusIcon == null) plusIcon = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(PlusIconPath);
            if (upDownCursor == null) upDownCursor = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(UpDownCursorPath);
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
            brushSize = Mathf.Clamp(PlayerPrefs.GetInt(SizePrefsKey, brushSize), 1, 9) | 1;
            brushSize = Mathf.Min(brushSize, 9);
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
            RTSTools.Register(this);
            lineMesh = new Mesh { name = "VoxelBrushOutline", hideFlags = HideFlags.DontSave };
            lineMesh.MarkDynamic();
            lineMesh.indexFormat = IndexFormat.UInt32;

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
            RTSTools.Unregister(this);
            CancelStroke();
            RTSCursors.Clear(this);
            hasHover = false;
            DestroySafe(lineMesh);
            DestroySafe(runtimeMaterial);
        }

        private struct Pad
        {
            public Vector2 pointer;
            public bool leftDown, leftUp, leftHeld, rightDown, rightHeld;
            public bool ctrl, shift, undo, redo, sizeDown, sizeUp;
        }

        private static bool ReadPad(out Pad p)
        {
            p = default;
#if ENABLE_INPUT_SYSTEM
            Mouse m = Mouse.current;
            if (m == null) return false;
            Keyboard kb = Keyboard.current;
            p.pointer = m.position.ReadValue();
            p.leftDown = m.leftButton.wasPressedThisFrame;
            p.leftUp = m.leftButton.wasReleasedThisFrame;
            p.leftHeld = m.leftButton.isPressed;
            p.rightDown = m.rightButton.wasPressedThisFrame;
            p.rightHeld = m.rightButton.isPressed;
            if (kb != null)
            {
                p.ctrl = kb.ctrlKey.isPressed;
                p.shift = kb.shiftKey.isPressed;
                bool typing = RTSTools.TypingInUI;
                p.undo = !typing && p.ctrl && kb.zKey.wasPressedThisFrame;
                p.redo = !typing && p.ctrl && kb.yKey.wasPressedThisFrame;
                p.sizeDown = !typing && kb.leftBracketKey.wasPressedThisFrame;
                p.sizeUp = !typing && kb.rightBracketKey.wasPressedThisFrame;
            }
#else
            p.pointer = Input.mousePosition;
            p.leftDown = Input.GetMouseButtonDown(0);
            p.leftUp = Input.GetMouseButtonUp(0);
            p.leftHeld = Input.GetMouseButton(0);
            p.rightDown = Input.GetMouseButtonDown(1);
            p.rightHeld = Input.GetMouseButton(1);
            p.ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            p.shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            p.undo = p.ctrl && Input.GetKeyDown(KeyCode.Z);
            p.redo = p.ctrl && Input.GetKeyDown(KeyCode.Y);
            p.sizeDown = Input.GetKeyDown(KeyCode.LeftBracket);
            p.sizeUp = Input.GetKeyDown(KeyCode.RightBracket);
#endif
            return true;
        }

        private void Update()
        {
            hasHover = false;
            ClearLines();
            labelMain = labelRefusal = null;
            if (TogglePressed()) BrushActive = !brushActive;
            if (!brushActive) return;
            if (world == null && terrain == null) return;
            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;
            if (!ReadPad(out Pad pad)) return;

            pointerPosition = pad.pointer;
            drawCamPos = cam.transform.position;
            if (SuppressRightDrag && !pad.rightHeld) SuppressRightDrag = false;

            if (stroke == null)
            {
                if (DigitPressed(1)) Mode = BrushMode.Ground;
                if (DigitPressed(2)) Mode = BrushMode.Water;
                if (pad.sizeDown) BrushSize -= 2;
                if (pad.sizeUp) BrushSize += 2;
            }

            if (stroke != null) UpdateStroke(cam, pad);
            else UpdateIdle(cam, pad);
            RenderLines();
        }

        private VoxelBrushStroke.Kind StrokeKind => mode == BrushMode.Water ? VoxelBrushStroke.Kind.Water : VoxelBrushStroke.Kind.Ground;
        private Color ModeColor => mode == BrushMode.Water ? waterHighlightColor : highlightColor;

        /// <summary>The world column the brush is centred on (water mode targets the column in front of a wall).</summary>
        private Vector2Int CentreColumn()
        {
            Vector2Int col = hoverBlock.ColumnOrigin + hover.column;
            if (mode == BrushMode.Water && !hover.isTop && !hover.isGround && !hover.isWater)
                col += new Vector2Int(hover.normal.x, hover.normal.z);
            return col;
        }

        private List<Vector2Int> SelectionColumns() => VoxelBrushFootprint.Rect(world, terrain, selectA, selectB);

        private void UpdateStroke(Camera cam, Pad pad)
        {
            bool esc = RTSTools.EscapePressed;
            if (pad.rightDown || esc)
            {
                CancelStroke();
                SuppressRightDrag = pad.rightHeld;
                if (esc) RTSTools.UseEscape();
                return;
            }
            if (pad.leftUp || !pad.leftHeld)
            {
                bool flat = stroke.Steps == 0 && stroke.StrokeShape == VoxelBrushStroke.Shape.Relative;
                VoxelBrushRecord record = stroke.Commit();
                history.Push(record);
                stroke = null;
                if (flat && record == null) ShowMessage("Drag up to raise, down to lower", 1f);
                return;
            }

            float vs = stroke.AnchorBlock != null ? stroke.AnchorBlock.VoxelSize : 1f;
            Vector2 anchor = cam.WorldToScreenPoint(stroke.AnchorWorld);
            Vector2 anchorUp = cam.WorldToScreenPoint(stroke.AnchorWorld + Vector3.up * vs);
            int n = VoxelBrushStroke.StepsFromPointer(pad.pointer, pressOffset, anchor, anchorUp, stroke.Steps);
            if (n != stroke.Steps) stroke.SetSteps(n);

            RTSCursors.Set(this, upDownCursor, CursorHotspot());
            DrawStroke(cam, vs);
            hasHover = true;

            bool water = stroke.StrokeKind == VoxelBrushStroke.Kind.Water;
            if (stroke.StrokeShape == VoxelBrushStroke.Shape.Level) labelMain = "Level " + Mathf.Clamp(stroke.AnchorHeight + stroke.Steps, 0, 99);
            else if (stroke.Steps > 0) labelMain = (water ? "Water +" : "+") + stroke.Steps;
            else if (stroke.Steps < 0) labelMain = (water ? "Water −" : "−") + (-stroke.Steps);
            else labelMain = "Drag up to raise, down to lower";
            if (stroke.RefusedCount > 0) labelRefusal = stroke.RefusalReason + " (" + stroke.RefusedCount + ")";
        }

        private Vector2 CursorHotspot() => upDownCursor != null ? new Vector2(upDownCursor.width * 0.5f, upDownCursor.height * 0.5f) : Vector2.zero;

        private void UpdateIdle(Camera cam, Pad pad)
        {
            if (pad.undo && history.Undo(out string r1)) { if (r1 != null) ShowMessage(r1, 2f); }
            else if (pad.redo && history.Redo(out string r2)) { if (r2 != null) ShowMessage(r2, 2f); }

            if (RTSTools.EscapePressed && (selecting || hasSelection))
            {
                selecting = hasSelection = false;
                RTSTools.UseEscape();
            }

            bool overUI = blockedByUI && !selecting && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            bool onTerrain = !overUI && RaycastTarget(cam.ScreenPointToRay(pad.pointer), out hover, out hoverBlock);

            if (selecting)
            {
                if (onTerrain) selectB = CentreColumn();
                if (pad.leftUp || !pad.leftHeld)
                {
                    selecting = false;
                    hasSelection = true;
                }
                RTSCursors.Clear(this);
                List<Vector2Int> sel = SelectionColumns();
                DrawFootprint(sel, selectionColor, false);
                labelMain = RectWidth() + "×" + RectDepth();
                hasHover = true;
                return;
            }

            if (!onTerrain)
            {
                RTSCursors.Clear(this);
                if (hasSelection) DrawFootprint(SelectionColumns(), selectionColor, false);
                return;
            }

            hasHover = true;
            RTSCursors.Set(this, upDownCursor, CursorHotspot());
            Vector2Int centre = CentreColumn();
            List<Vector2Int> selection = hasSelection ? SelectionColumns() : null;
            bool inside = selection != null && VoxelBrushFootprint.Contains(selection, centre);

            if (pad.leftDown)
            {
                if (pad.shift)
                {
                    selecting = true;
                    hasSelection = false;
                    selectA = selectB = centre;
                    return;
                }
                List<Vector2Int> footprint;
                if (inside) footprint = selection;
                else
                {
                    hasSelection = false;
                    footprint = VoxelBrushFootprint.Square(world, terrain, centre, brushSize);
                }
                if (footprint.Count > 0)
                {
                    stroke = VoxelBrushStroke.Begin(world, terrain, hover, hoverBlock, centre, footprint, StrokeKind,
                        pad.ctrl ? VoxelBrushStroke.Shape.Level : VoxelBrushStroke.Shape.Relative);
                    Vector2 anchor = cam.WorldToScreenPoint(stroke.AnchorWorld);
                    pressOffset = pad.pointer - anchor;
                    return;
                }
            }

            if (hasSelection && selection != null) DrawFootprint(selection, selectionColor, false);
            if (inside) return;
            if (brushSize > 1)
                DrawFootprint(VoxelBrushFootprint.Square(world, terrain, centre, brushSize), ModeColor, true);
            else
                DrawSingle(cam, hoverBlock, hover, mode == BrushMode.Water, ModeColor);
        }

        private int RectWidth() => Mathf.Min(Mathf.Abs(selectB.x - selectA.x) + 1, 64);
        private int RectDepth() => Mathf.Min(Mathf.Abs(selectB.y - selectA.y) + 1, 64);

        private void CancelStroke()
        {
            stroke?.Cancel();
            stroke = null;
        }

        private void OnApplicationFocus(bool focus)
        {
            if (!focus) CancelStroke();
        }

        private void OnGUI()
        {
            bool msg = messageText != null && Time.unscaledTime < messageUntil;
            if (!brushActive || (!hasHover && !msg)) return;
            if (labelStyle == null)
                labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            float y = Screen.height - pointerPosition.y + 10f;
            if (labelMain != null) { DrawLabel(labelMain, y, new Color(1f, 1f, 1f)); y += 20f; }
            else if (msg) { DrawLabel(messageText, y, new Color(1f, 1f, 1f)); y += 20f; }
            if (labelRefusal != null) DrawLabel(labelRefusal, y, new Color(1f, 0.45f, 0.4f));
            else if (labelMain != null && msg) DrawLabel(messageText, y, new Color(1f, 1f, 1f));
        }

        private void DrawLabel(string text, float y, Color color)
        {
            Vector2 size = labelStyle.CalcSize(new GUIContent(text));
            var rect = new Rect(pointerPosition.x + 18f, y, size.x + 4f, size.y + 4f);
            labelStyle.normal.textColor = labelStyle.hover.textColor = Color.black;
            GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), text, labelStyle);
            labelStyle.normal.textColor = labelStyle.hover.textColor = color;
            GUI.Label(rect, text, labelStyle);
        }

        #region Drawing

        private void ClearLines()
        {
            lineVerts.Clear();
            lineColors.Clear();
            lineTris.Clear();
        }

        /// <summary>
        /// Draws one face or edge as thin quads turned toward the camera.
        /// Face: its 4 edges. Edge: the edge thick, plus a faint outline of the face it belongs to and a
        /// short tick pointing into that face, because the same edge is shared with the neighbouring voxel.
        /// </summary>
        private void DrawSingle(Camera cam, VoxelTerrain block, VoxelHit h, bool water, Color color)
        {
            VoxelHit faceHit = h;
            faceHit.edge = -1;
            int count = water ? block.GetWaterOutline(h, outline) : block.GetSelectionOutline(faceHit, outline);
            if (count < 4) return;

            Vector3 camPos = cam.transform.position;
            float nudge = block.VoxelSize * 0.01f;
            for (int i = 0; i < 4; i++)
                outline[i] += (camPos - outline[i]).normalized * nudge; // keep lines out of the faces they border

            float baseWidth = block.VoxelSize * lineWidth;
            Color faint = color;
            faint.a *= ownerFaceAlpha;

            if (!h.IsEdge || water)
            {
                for (int i = 0; i < 4; i++)
                    AddSegment(outline[i], outline[(i + 1) % 4], baseWidth, color, camPos);
            }
            else
            {
                int a = h.edge, b = (h.edge + 1) % 4;
                for (int i = 0; i < 4; i++)
                    if (i != a)
                        AddSegment(outline[i], outline[(i + 1) % 4], baseWidth * 0.5f, faint, camPos);

                Vector3 mid = (outline[a] + outline[b]) * 0.5f;
                Vector3 centre = (outline[0] + outline[1] + outline[2] + outline[3]) * 0.25f;
                AddSegment(mid, Vector3.Lerp(mid, centre, 0.6f), baseWidth, color, camPos);
                AddSegment(outline[a], outline[b], baseWidth * edgeWidthMultiplier, color, camPos);
            }
        }

        /// <summary>Draws the border of an area in the colour, and the grid lines inside it faintly.</summary>
        private void DrawFootprint(IReadOnlyList<Vector2Int> columns, Color color, bool grid)
        {
            if (columns.Count == 0) return;
            VoxelBrushFootprint.Outline(world, terrain, columns, outerLines, innerLines);
            VoxelTerrain any = VoxelColumns.Resolve(world, terrain, columns[0], out _, out _);
            float vs = any != null ? any.VoxelSize : 1f;
            Vector3 camPos = drawCamPos;
            float nudge = vs * 0.01f;
            Color faint = color;
            faint.a *= 0.25f;
            foreach ((Vector3 a, Vector3 b) in outerLines)
                AddSegment(a + (camPos - a).normalized * nudge, b + (camPos - b).normalized * nudge, vs * lineWidth, color, camPos);
            if (!grid) return;
            foreach ((Vector3 a, Vector3 b) in innerLines)
                AddSegment(a + (camPos - a).normalized * nudge, b + (camPos - b).normalized * nudge, vs * lineWidth * 0.5f, faint, camPos);
        }

        private void DrawStroke(Camera cam, float vs)
        {
            bool water = stroke.StrokeKind == VoxelBrushStroke.Kind.Water;
            Color color = ModeColor;
            if (stroke.Columns.Count == 1)
            {
                VoxelTerrain block = VoxelColumns.Resolve(world, terrain, stroke.AnchorColumn, out int lx, out int lz);
                if (block != null)
                {
                    var h = new VoxelHit
                    {
                        column = new Vector2Int(lx, lz), isTop = true,
                        edge = stroke.EdgeMode ? stroke.Edge : -1,
                        isWater = water && block.HasWater(lx, lz),
                    };
                    DrawSingle(cam, block, h, water, color);
                }
            }
            else DrawFootprint(stroke.Columns, color, true);

            // Refused columns get a red cross.
            for (int i = 0; i < stroke.Columns.Count; i++)
            {
                if (!stroke.IsRefused(i)) continue;
                VoxelTerrain b = VoxelColumns.Resolve(world, terrain, stroke.Columns[i], out int lx, out int lz);
                if (b == null) continue;
                AddSegment(b.CornerWorld(lx, lz, 0), b.CornerWorld(lx, lz, 2), vs * lineWidth, highlightColor, drawCamPos);
                AddSegment(b.CornerWorld(lx, lz, 1), b.CornerWorld(lx, lz, 3), vs * lineWidth, highlightColor, drawCamPos);
            }

            // Guide: a line from the anchor up (or down) the dragged distance, with a tick every voxel.
            Vector3 top = stroke.AnchorWorld + Vector3.up * (stroke.Steps * vs);
            AddSegment(stroke.AnchorWorld, top, vs * lineWidth * 0.5f, color, drawCamPos);
            int sign = stroke.Steps >= 0 ? 1 : -1;
            Vector3 right = cam.transform.right * (vs * 0.15f);
            for (int k = 1; k <= Mathf.Abs(stroke.Steps); k++)
            {
                Vector3 p = stroke.AnchorWorld + Vector3.up * (sign * k * vs);
                AddSegment(p - right, p + right, vs * lineWidth * 0.5f, color, drawCamPos);
            }
        }

        private void AddSegment(Vector3 p0, Vector3 p1, float width, Color color, Vector3 camPos)
        {
            Vector3 toCam = camPos - (p0 + p1) * 0.5f;
            Vector3 side = Vector3.Cross(p1 - p0, toCam).normalized * (width * 0.5f);
            // Extend each end by half the width so the corners of a loop join cleanly.
            Vector3 along = (p1 - p0).normalized * (width * 0.5f);

            int v = lineVerts.Count;
            lineVerts.Add(p0 - along - side);
            lineVerts.Add(p0 - along + side);
            lineVerts.Add(p1 + along + side);
            lineVerts.Add(p1 + along - side);
            for (int i = 0; i < 4; i++) lineColors.Add(color);
            lineTris.Add(v); lineTris.Add(v + 1); lineTris.Add(v + 2);
            lineTris.Add(v); lineTris.Add(v + 2); lineTris.Add(v + 3);
        }

        private void RenderLines()
        {
            if (lineTris.Count == 0 || lineMesh == null) return;
            lineMesh.Clear();
            lineMesh.SetVertices(lineVerts);
            lineMesh.SetColors(lineColors);
            lineMesh.SetTriangles(lineTris, 0);
            lineMesh.RecalculateBounds();

            Material mat = highlightMaterial != null ? highlightMaterial : runtimeMaterial;
            if (mat == null) return;

            // Colours are baked into vertex colours (Sprites/Default multiplies them by _Color).
            // A custom material that ignores vertex colours gets the plain highlight colour via _BaseColor.
            propertyBlock ??= new MaterialPropertyBlock();
            propertyBlock.SetColor("_Color", Color.white);
            propertyBlock.SetColor("_BaseColor", ModeColor);

            var rp = new RenderParams(mat)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                matProps = propertyBlock,
                worldBounds = lineMesh.bounds,
            };
            Graphics.RenderMesh(rp, lineMesh, 0, Matrix4x4.identity);
        }

        #endregion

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
            if (RTSTools.TypingInUI) return false; // typing in a UI field: the keys are text
            return kb != null && toggleKey != Key.None && kb[toggleKey].wasPressedThisFrame;
#else
            return Input.GetKeyDown(toggleKey);
#endif
        }

        private static bool DigitPressed(int digit)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (RTSTools.TypingInUI) return false; // typing in a UI field: the keys are text
            return kb != null && kb[Key.Digit1 + (digit - 1)].wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Alpha1 + (digit - 1));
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
