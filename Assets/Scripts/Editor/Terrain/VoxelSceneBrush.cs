using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Scene view brush shared by the <see cref="VoxelTerrain"/> (single block) and <see cref="VoxelWorld"/> inspectors.
    /// Three modes (docs/TerrainBrush.md):
    /// - Ground / Water: press the left button on the terrain and drag up to raise, down to lower; release commits
    ///   as one undo step. The area is a square of 1 to 9 columns ([ and ]) or a Shift + drag rectangle. Ctrl at the
    ///   press flattens (Level). Right click or Esc cancels. In Water mode F floods the basin one voxel higher and
    ///   G drains the body of water under the cursor.
    /// - Objects: left click places the chosen <see cref="VoxelPlaceable"/> prefab in the nearest slot it fits,
    ///   removing (with Undo) what it clears by its tag rules; right click removes the object in the nearest taken
    ///   slot, or a multi-tile object covering the face. R turns the next placement.
    /// </summary>
    public static class VoxelSceneBrush
    {
        public delegate bool RaycastFn(Ray ray, out VoxelHit hit, out VoxelTerrain block);

        public enum Mode { Terrain, Water, Objects }

        private const string BrushPrefKey = "TerrainEditor.VoxelBrushEnabled";
        private const string ModePrefKey = "TerrainEditor.VoxelBrushMode";
        private const string PrefabPrefKey = "TerrainEditor.VoxelBrushPrefab";
        private const string RotationPrefKey = "TerrainEditor.VoxelBrushRotation";
        private const string SizePrefKey = "TerrainEditor.VoxelBrushSize";

        private static readonly Color WaterColor = new Color(0.2f, 0.6f, 1f, 1f);
        private static readonly Color SlotColor = new Color(1f, 1f, 1f, 0.8f);
        private static readonly Color SlotValidColor = new Color(0.3f, 1f, 0.4f, 1f);
        private static readonly Color SlotInvalidColor = new Color(1f, 0.25f, 0.2f, 1f);

        private static readonly Color HighlightColor = new Color(1f, 0.1f, 0.1f, 1f);
        private static readonly Color SelectionColor = new Color(1f, 0.85f, 0.1f, 1f);
        private const float FaceLineWidth = 4f;      // pixels
        private const float EdgeLineWidth = 7f;      // a selected edge is drawn thicker
        private const float OwnerFaceLineWidth = 2f;
        private const float TickLength = 0.6f;       // fraction of the way from the edge's midpoint to the face centre

        private static readonly int ControlHint = "VoxelTerrainBrush".GetHashCode();

        private static string refusal;       // why the last click did nothing
        private static Vector2Int refusalColumn;
        private static bool hasHover;
        private static VoxelHit hover;
        private static VoxelTerrain hoverBlock;
        private static VoxelHit lastHover;   // the last hover that hit the terrain (for the Flood / Drain buttons)
        private static VoxelTerrain lastBlock;

        private static VoxelBrushStroke stroke;
        private static Vector2 pressOffset;
        private static bool selecting, hasSelection;
        private static Vector2Int selectA, selectB;
        private static readonly List<(Vector3 a, Vector3 b)> outerLines = new List<(Vector3 a, Vector3 b)>();
        private static readonly List<(Vector3 a, Vector3 b)> innerLines = new List<(Vector3 a, Vector3 b)>();

        /// <summary>Area size, 1 to 9, odd (remembered between sessions).</summary>
        public static int BrushSize
        {
            get => Mathf.Clamp(EditorPrefs.GetInt(SizePrefKey, 1), 1, 9);
            set
            {
                int v = Mathf.Clamp(value, 1, 9);
                if (v % 2 == 0) v++;
                EditorPrefs.SetInt(SizePrefKey, Mathf.Min(v, 9));
            }
        }
        private static readonly Vector3[] Outline = new Vector3[4];
        private static readonly Vector3[] LinePoints = new Vector3[5];

        public static bool Enabled
        {
            get => EditorPrefs.GetBool(BrushPrefKey, true);
            set => EditorPrefs.SetBool(BrushPrefKey, value);
        }

        public static Mode CurrentMode
        {
            get => (Mode)EditorPrefs.GetInt(ModePrefKey, 0);
            set => EditorPrefs.SetInt(ModePrefKey, (int)value);
        }

        /// <summary>Prefab placed in Objects mode (remembered between sessions).</summary>
        public static VoxelPlaceable Prefab
        {
            get
            {
                string path = AssetDatabase.GUIDToAssetPath(EditorPrefs.GetString(PrefabPrefKey, ""));
                return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<VoxelPlaceable>(path);
            }
            set
            {
                string path = value != null ? AssetDatabase.GetAssetPath(value) : "";
                EditorPrefs.SetString(PrefabPrefKey, string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path));
            }
        }

        public static int Rotation
        {
            get => EditorPrefs.GetInt(RotationPrefKey, 0);
            set => EditorPrefs.SetInt(RotationPrefKey, ((value % 4) + 4) % 4);
        }

        /// <summary>Brush on/off toggle plus the controls help, for an inspector.</summary>
        public static void DrawInspectorControls()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Brush", EditorStyles.boldLabel);

            bool enabled = Enabled;
            bool newEnabled = GUILayout.Toggle(enabled, enabled ? "Brush: ON" : "Brush: OFF", "Button", GUILayout.Height(24));
            if (newEnabled != enabled)
            {
                Enabled = newEnabled;
                SceneView.RepaintAll();
            }

            Mode mode = CurrentMode;
            Mode newMode = (Mode)GUILayout.Toolbar((int)mode, new[] { "Ground", "Water", "Objects" });
            if (newMode != mode)
            {
                CancelStroke();
                CurrentMode = newMode;
                SceneView.RepaintAll();
            }

            if (newMode != Mode.Objects)
            {
                int size = EditorGUILayout.IntSlider("Size", BrushSize, 1, 9);
                if (size != BrushSize) BrushSize = size;
            }

            if (newMode == Mode.Water)
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Flood (F)")) FloodDrain(true, lastHover, lastBlock);
                if (GUILayout.Button("Drain (G)")) FloodDrain(false, lastHover, lastBlock);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.HelpBox(
                    "Press on the terrain and drag up to raise the water, down to lower it; release to finish.\n" +
                    "Ctrl at the press: every column gets the water level of the pressed one (Level).\n" +
                    "Shift + drag: select a rectangle (up to 64 x 64); press inside it to work on all of it. Esc clears it.\n" +
                    "[ and ]: brush size. Right click or Esc during a drag: cancel.\n" +
                    "F: flood the basin one voxel higher (refused if it would spill over the map). G: drain the body of water.\n" +
                    "Building ground (Ground mode) in water replaces that column's water for good.",
                    MessageType.Info);
                return;
            }

            if (newMode == Mode.Objects)
            {
                var prefab = (VoxelPlaceable)EditorGUILayout.ObjectField("Prefab", Prefab, typeof(VoxelPlaceable), false);
                if (prefab != Prefab) Prefab = prefab;

                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Rotation", $"{Rotation * 90}°");
                if (GUILayout.Button("Turn (R)", GUILayout.Width(80))) Rotation++;
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.HelpBox(
                    "Each top face has 5 slots: the centre and one near each edge (white dots).\n" +
                    "Left click: place the prefab in the nearest slot it fits (green = OK, red = not allowed).\n" +
                    "Right click: remove the object in the nearest taken slot. R: turn the next placement.\n" +
                    "A prefab needs a VoxelPlaceable component, which sets the slots, slopes and water it allows.",
                    MessageType.Info);
                return;
            }

            EditorGUILayout.HelpBox(
                "Press on the terrain and drag the mouse up to raise it, down to lower it; release to finish.\n" +
                "The area is a square of 'Size' columns ([ and ] change it). A plain click does nothing.\n" +
                "Ctrl at the press: flatten the area to the pressed height (Level) instead of keeping its bumps.\n" +
                "Shift + drag: select a rectangle (up to 64 x 64); press inside it to work on all of it. Esc clears it.\n" +
                "Size 1 on a top edge raises or lowers just that edge (slopes). Pressing a wall grabs its column.\n" +
                "Right click or Esc during a drag: cancel. One drag is one undo step.\n" +
                "Alt + drag still orbits the camera.",
                MessageType.Info);
        }

        /// <summary>Handles hover, clicks and drawing. Call from an editor's OnSceneGUI.</summary>
        public static void OnSceneGUI(RaycastFn raycast)
        {
            Tools.hidden = Enabled; // hide the move/rotate gizmo so it doesn't steal clicks
            if (!Enabled)
            {
                hasHover = false;
                return;
            }

            Event e = Event.current;
            int controlId = GUIUtility.GetControlID(ControlHint, FocusType.Passive);

            switch (e.GetTypeForControl(controlId))
            {
                case EventType.Layout:
                    // Claim the Scene view so clicks don't deselect the terrain.
                    if (!e.alt) HandleUtility.AddDefaultControl(controlId);
                    break;

                case EventType.MouseMove:
                    UpdateHover(raycast, e.mousePosition);
                    HandleUtility.Repaint();
                    break;

                case EventType.MouseDrag:
                    if (stroke != null) DragStroke(e);
                    else if (selecting)
                    {
                        UpdateHover(raycast, e.mousePosition);
                        if (hasHover) selectB = CentreColumn();
                        e.Use();
                    }
                    else UpdateHover(raycast, e.mousePosition);
                    HandleUtility.Repaint();
                    break;

                case EventType.MouseDown:
                    if (stroke != null && e.button == 1)
                    {
                        CancelStroke();
                        e.Use();
                        break;
                    }
                    if (e.alt || HandleUtility.nearestControl != controlId) break;
                    if (e.button != 0 && e.button != 1) break;

                    UpdateHover(raycast, e.mousePosition);
                    if (hasHover)
                    {
                        refusal = null;
                        refusalColumn = hover.column;
                        if (CurrentMode == Mode.Objects) ObjectClick(e.button == 0);
                        else if (e.button == 0) PressTerrain(e);
                    }
                    GUIUtility.hotControl = controlId;
                    e.Use();
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlId)
                    {
                        if (e.button == 0)
                        {
                            if (stroke != null)
                            {
                                VoxelBrushStroke done = stroke;
                                stroke = null;
                                CommitWithUndo(done);
                            }
                            else if (selecting)
                            {
                                selecting = false;
                                hasSelection = true;
                            }
                        }
                        GUIUtility.hotControl = 0;
                        e.Use();
                        HandleUtility.Repaint();
                    }
                    break;

                case EventType.KeyDown:
                    if (CurrentMode == Mode.Objects && e.keyCode == KeyCode.R && !e.control && !e.command && !e.alt)
                    {
                        Rotation++;
                        e.Use();
                        HandleUtility.Repaint();
                    }
                    else if (CurrentMode != Mode.Objects && e.keyCode == KeyCode.Escape && (stroke != null || selecting || hasSelection))
                    {
                        CancelStroke();
                        selecting = hasSelection = false;
                        e.Use();
                        HandleUtility.Repaint();
                    }
                    else if (CurrentMode != Mode.Objects && stroke == null && !e.control && !e.command && !e.alt
                             && (e.keyCode == KeyCode.LeftBracket || e.keyCode == KeyCode.RightBracket))
                    {
                        BrushSize += e.keyCode == KeyCode.LeftBracket ? -2 : 2;
                        e.Use();
                        HandleUtility.Repaint();
                    }
                    else if (CurrentMode == Mode.Water && stroke == null && !e.control && !e.command && !e.alt
                             && (e.keyCode == KeyCode.F || e.keyCode == KeyCode.G))
                    {
                        FloodDrain(e.keyCode == KeyCode.F, lastHover, lastBlock);
                        e.Use();
                        HandleUtility.Repaint();
                    }
                    break;

                case EventType.ContextClick:
                    // Suppress the Scene view's right-click context menu while the brush is on.
                    if (!e.alt) e.Use();
                    break;

                case EventType.Repaint:
                    if (stroke == null) UpdateHover(raycast, e.mousePosition); // keeps the highlight right while the camera moves
                    if (CurrentMode == Mode.Objects)
                    {
                        if (hasHover) DrawSlots();
                    }
                    else DrawTerrainBrush();
                    break;
            }
        }

        private static void UpdateHover(RaycastFn raycast, Vector2 mousePosition)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(mousePosition);
            hasHover = raycast(ray, out hover, out hoverBlock) && hoverBlock != null;
            if (hasHover)
            {
                lastHover = hover;
                lastBlock = hoverBlock;
            }
        }

        #region Strokes

        private static VoxelWorld WorldOf(VoxelTerrain block) => block != null ? block.World : null;

        /// <summary>The world column the brush is centred on (Water mode targets the column in front of a wall).</summary>
        private static Vector2Int CentreColumn()
        {
            Vector2Int col = hoverBlock.ColumnOrigin + hover.column;
            if (CurrentMode == Mode.Water && !hover.isTop && !hover.isGround && !hover.isWater)
                col += new Vector2Int(hover.normal.x, hover.normal.z);
            return col;
        }

        private static VoxelBrushStroke.Kind KindNow => CurrentMode == Mode.Water ? VoxelBrushStroke.Kind.Water : VoxelBrushStroke.Kind.Ground;

        private static List<Vector2Int> SelectionColumns() =>
            VoxelBrushFootprint.Rect(WorldOf(lastBlock), lastBlock != null && lastBlock.World == null ? lastBlock : null, selectA, selectB);

        private static void PressTerrain(Event e)
        {
            VoxelWorld world = WorldOf(hoverBlock);
            VoxelTerrain single = world == null ? hoverBlock : null;
            Vector2Int centre = CentreColumn();
            if (e.shift)
            {
                selecting = true;
                hasSelection = false;
                selectA = selectB = centre;
                return;
            }

            List<Vector2Int> footprint;
            if (hasSelection && VoxelBrushFootprint.Contains(SelectionColumns(), centre)) footprint = SelectionColumns();
            else
            {
                hasSelection = false;
                footprint = VoxelBrushFootprint.Square(world, single, centre, BrushSize);
            }
            if (footprint.Count == 0) return;

            stroke = VoxelBrushStroke.Begin(world, single, hover, hoverBlock, centre, footprint, KindNow,
                e.control || e.command ? VoxelBrushStroke.Shape.Level : VoxelBrushStroke.Shape.Relative);
            pressOffset = e.mousePosition - HandleUtility.WorldToGUIPoint(stroke.AnchorWorld);
        }

        private static void DragStroke(Event e)
        {
            float vs = stroke.AnchorBlock != null ? stroke.AnchorBlock.VoxelSize : 1f;
            Vector2 anchor = HandleUtility.WorldToGUIPoint(stroke.AnchorWorld);
            Vector2 anchorUp = HandleUtility.WorldToGUIPoint(stroke.AnchorWorld + Vector3.up * vs);
            int n = VoxelBrushStroke.StepsFromPointer(e.mousePosition, pressOffset, anchor, anchorUp, stroke.Steps,
                fallbackDir: Vector2.down);
            if (n != stroke.Steps) stroke.SetSteps(n);
            e.Use();
        }

        private static void CancelStroke()
        {
            stroke?.Cancel();
            stroke = null;
        }

        /// <summary>
        /// Commits a stroke as ONE undo step. The live edits of the drag are not what Undo records: the columns are
        /// put back to the press state, the blocks are recorded, and the final state is written again.
        /// </summary>
        internal static void CommitWithUndo(VoxelBrushStroke s)
        {
            VoxelBrushRecord record = s.Commit();
            if (record == null) return;

            for (int i = 0; i < record.blocks.Count; i++)
                record.blocks[i].ApplyColumn(record.before[i], false);

            var objects = new HashSet<Object>();
            foreach (VoxelTerrain b in record.blocks)
                foreach (VoxelTerrain n in b.GetSelfAndNeighbours()) objects.Add(n);
            var array = new Object[objects.Count];
            objects.CopyTo(array);

            string name;
            if (s.StrokeKind == VoxelBrushStroke.Kind.Water) name = s.Steps >= 0 ? "Add Water" : "Remove Water";
            else if (s.StrokeShape == VoxelBrushStroke.Shape.Level) name = "Level Terrain";
            else name = s.Steps >= 0 ? "Raise Terrain" : "Lower Terrain";
            Undo.RecordObjects(array, name);

            var rebuild = new HashSet<VoxelTerrain>();
            for (int i = 0; i < record.blocks.Count; i++)
            {
                record.blocks[i].ApplyColumn(record.after[i], false);
                record.blocks[i].AddRebuildSet(record.after[i].x, record.after[i].z, rebuild);
            }
            VoxelTerrain.RebuildAll(rebuild);
        }

        #endregion

        #region Flood / drain

        /// <summary>Every block a flood can reach: the whole world, or just the standalone terrain.</summary>
        private static Object[] FloodScope(VoxelTerrain block)
        {
            if (block.World == null) return new Object[] { block };
            var list = new List<Object>();
            foreach (VoxelTerrain b in block.World.Blocks)
                if (b != null) list.Add(b);
            return list.ToArray();
        }

        /// <summary>F / G in Water mode (and the inspector buttons): flood the basin one voxel higher, or drain its water.</summary>
        private static void FloodDrain(bool flood, VoxelHit h, VoxelTerrain block)
        {
            if (block == null) return;
            int x = h.column.x, z = h.column.y;
            Undo.RecordObjects(FloodScope(block), flood ? "Flood Water" : "Drain Water");
            if (!flood)
            {
                block.DrainWater(x, z);
                return;
            }

            // On water: raise that lake by one. On land: water one voxel above the clicked ground.
            int level = block.HasWater(x, z) ? block.GetWater(x, z) + 1 : block.GetMinHeight(x, z) + 1;
            if (block.FloodWater(x, z, level)) return;
            refusal = VoxelTerrain.LastEditRefusal;
            Debug.Log(refusal != null
                ? $"Voxel water: {refusal}."
                : $"Voxel water: no basin to fill at level {level} here, or it would spill over more than " +
                  $"{VoxelTerrain.DefaultMaxFloodColumns} columns.");
        }

        #endregion

        private static readonly List<VoxelObjectRef> clears = new List<VoxelObjectRef>();

        private static void ObjectClick(bool place)
        {
            int x = hover.column.x, z = hover.column.y;
            if (place)
            {
                VoxelPlaceable prefab = Prefab;
                if (prefab == null)
                {
                    Debug.Log("Voxel brush: pick a prefab (with a VoxelPlaceable component) in the inspector first.");
                    return;
                }
                if (!hoverBlock.FindSlot(hover, prefab, out VoxelSlot slot)) return;
                if (!hoverBlock.CanPlace(prefab, x, z, slot, Rotation, out string reason))
                {
                    Debug.Log($"Voxel brush: can't place {prefab.DisplayName} here: {reason}.");
                    return;
                }
                int group = Undo.GetCurrentGroup();
                // Objects the new one clears (e.g. trees under a track) are removed here first, so Undo brings them back.
                hoverBlock.CollectClears(prefab, x, z, slot, Rotation, clears);
                foreach (VoxelObjectRef c in clears)
                {
                    Undo.RecordObject(c.terrain, "Place Object");
                    GameObject old = c.terrain.RemoveObject(c.instance, false);
                    if (old != null) Undo.DestroyObjectImmediate(old);
                }
                clears.Clear();
                Undo.RecordObject(hoverBlock, "Place Object");
                if (VoxelTerrain.IsTrack(prefab)) Undo.RecordObjects(CuttingBlocks(hoverBlock, prefab, x, z), "Place Object");
                GameObject go = hoverBlock.PlaceObject(prefab, x, z, slot, Rotation);
                if (go != null) Undo.RegisterCreatedObjectUndo(go, "Place Object");
                Undo.CollapseUndoOperations(group);
            }
            else if (hoverBlock.FindObjectToRemove(hover, out VoxelObjectRef target))
            {
                // The nearest object of the face, or a multi-tile object (e.g. a long track) that covers it.
                Undo.RecordObject(target.terrain, "Remove Object");
                GameObject go = target.terrain.RemoveObject(target.instance, false);
                if (go != null) Undo.DestroyObjectImmediate(go);
            }
        }

        /// <summary>The blocks a track piece's cuttings can change (laying it digs into them).</summary>
        private static Object[] CuttingBlocks(VoxelTerrain block, VoxelPlaceable prefab, int x, int z)
        {
            var result = new HashSet<Object>();
            var columns = new List<Vector2Int>();
            block.GetFootprintColumns(prefab, x, z, VoxelSlot.Center, Rotation, columns);
            foreach (Vector2Int column in columns)
            {
                VoxelTerrain owner = block.ResolveColumn(column, out _, out _);
                if (owner == null) continue;
                foreach (VoxelTerrain b in owner.GetSelfAndNeighbours()) result.Add(b);
            }
            var array = new Object[result.Count];
            result.CopyTo(array);
            return array;
        }

        #region Terrain brush drawing

        private static void DrawTerrainBrush()
        {
            bool water = CurrentMode == Mode.Water;
            Color color = water ? WaterColor : HighlightColor;
            var prevZTest = Handles.zTest;
            var prevColor = Handles.color;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;

            if (hasHover || stroke != null)
                EditorGUIUtility.AddCursorRect(new Rect(0f, 0f, 10000f, 10000f), MouseCursor.ResizeVertical);

            if (stroke != null) DrawStroke(color, water);
            else if (selecting)
            {
                var rect = SelectionColumns();
                DrawArea(rect, SelectionColor, false);
                if (hasHover) Handles.Label(hover.point, Mathf.Min(Mathf.Abs(selectB.x - selectA.x) + 1, 64) + "\u00d7" + Mathf.Min(Mathf.Abs(selectB.y - selectA.y) + 1, 64));
            }
            else
            {
                List<Vector2Int> selection = hasSelection ? SelectionColumns() : null;
                if (selection != null) DrawArea(selection, SelectionColor, false);
                if (hasHover)
                {
                    Vector2Int centre = CentreColumn();
                    bool inside = selection != null && VoxelBrushFootprint.Contains(selection, centre);
                    if (!inside)
                    {
                        if (BrushSize > 1)
                        {
                            VoxelTerrain single = hoverBlock.World == null ? hoverBlock : null;
                            DrawArea(VoxelBrushFootprint.Square(hoverBlock.World, single, centre, BrushSize), color, true);
                        }
                        else if (water) DrawWaterHighlight();
                        else DrawHighlight(HighlightColor);
                    }
                    if (refusal != null && hover.column == refusalColumn)
                    {
                        var style = new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = SlotInvalidColor } };
                        Handles.Label(hover.point + Vector3.up * hoverBlock.VoxelSize * 0.4f, refusal, style);
                    }
                }
            }

            Handles.color = prevColor;
            Handles.zTest = prevZTest;
        }

        private static void DrawArea(IReadOnlyList<Vector2Int> columns, Color color, bool grid)
        {
            VoxelTerrain block = lastBlock != null ? lastBlock : hoverBlock;
            if (block == null || columns.Count == 0) return;
            VoxelWorld world = block.World;
            VoxelTerrain single = world == null ? block : null;
            VoxelBrushFootprint.Outline(world, single, columns, outerLines, innerLines);
            float nudge = block.VoxelSize * 0.01f;
            Camera cam = Camera.current;
            Handles.color = color;
            foreach ((Vector3 a, Vector3 b) in outerLines)
                Handles.DrawAAPolyLine(FaceLineWidth, Nudge(a, cam, nudge), Nudge(b, cam, nudge));
            if (!grid) return;
            Color faint = color;
            faint.a *= 0.25f;
            Handles.color = faint;
            foreach ((Vector3 a, Vector3 b) in innerLines)
                Handles.DrawAAPolyLine(OwnerFaceLineWidth, Nudge(a, cam, nudge), Nudge(b, cam, nudge));
        }

        private static Vector3 Nudge(Vector3 p, Camera cam, float amount) =>
            cam != null ? p + (cam.transform.position - p).normalized * amount : p;

        private static void DrawStroke(Color color, bool water)
        {
            VoxelTerrain anchorBlock = stroke.AnchorBlock;
            if (anchorBlock == null) return;
            float vs = anchorBlock.VoxelSize;
            VoxelWorld world = anchorBlock.World;
            VoxelTerrain single = world == null ? anchorBlock : null;

            if (stroke.Columns.Count == 1)
            {
                // The live corners of the column, so the outline follows the surface (not the stale wall quad of the press).
                VoxelTerrain block = VoxelColumns.Resolve(world, single, stroke.AnchorColumn, out int lx, out int lz);
                if (block != null)
                {
                    hoverBlock = block;
                    hover = new VoxelHit
                    {
                        column = new Vector2Int(lx, lz), isTop = true,
                        edge = stroke.EdgeMode ? stroke.Edge : -1,
                        isWater = water && block.HasWater(lx, lz),
                        quad = -1,
                    };
                    if (water) DrawWaterHighlight(); else DrawHighlight(HighlightColor);
                }
            }
            else DrawArea(stroke.Columns, color, true);

            Handles.color = HighlightColor;
            for (int i = 0; i < stroke.Columns.Count; i++)
            {
                if (!stroke.IsRefused(i)) continue;
                VoxelTerrain b = VoxelColumns.Resolve(world, single, stroke.Columns[i], out int lx, out int lz);
                if (b == null) continue;
                Handles.DrawAAPolyLine(FaceLineWidth, b.CornerWorld(lx, lz, 0), b.CornerWorld(lx, lz, 2));
                Handles.DrawAAPolyLine(FaceLineWidth, b.CornerWorld(lx, lz, 1), b.CornerWorld(lx, lz, 3));
            }

            Handles.color = color;
            Vector3 top = stroke.AnchorWorld + Vector3.up * (stroke.Steps * vs);
            Handles.DrawAAPolyLine(OwnerFaceLineWidth, stroke.AnchorWorld, top);

            string text;
            if (stroke.StrokeShape == VoxelBrushStroke.Shape.Level) text = "Level " + (stroke.AnchorHeight + stroke.Steps);
            else if (stroke.Steps > 0) text = (water ? "Water +" : "+") + stroke.Steps;
            else if (stroke.Steps < 0) text = (water ? "Water \u2212" : "\u2212") + (-stroke.Steps);
            else text = "Drag up to raise, down to lower";
            if (stroke.RefusedCount > 0) text += "\n" + stroke.RefusalReason + " (" + stroke.RefusedCount + ")";
            Handles.Label(top + Vector3.up * vs * 0.3f, text);
        }

        #endregion

        /// <summary>Objects mode: the 5 slot dots of the hovered face, the target slot coloured, with an arrow for its facing.</summary>
        private static void DrawSlots()
        {
            if (!hover.isTop || hover.isGround) return;
            int x = hover.column.x, z = hover.column.y;
            VoxelPlaceable prefab = Prefab;
            bool onWater = prefab != null && prefab.Water != VoxelWaterRule.LandOnly;
            bool hasTarget = prefab != null && hoverBlock.FindSlot(hover, prefab, out _);
            hoverBlock.FindSlot(hover, prefab, out VoxelSlot target);
            bool valid = hasTarget && hoverBlock.CanPlace(prefab, x, z, target, Rotation, out _);
            float size = hoverBlock.VoxelSize;

            var prevZTest = Handles.zTest;
            var prevColor = Handles.color;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;

            DrawHighlight(new Color(1f, 1f, 1f, 0.5f), false);
            for (int i = 0; i < VoxelTerrain.SlotsPerFace; i++)
            {
                var slot = (VoxelSlot)i;
                Pose p = hoverBlock.GetSlotPose(x, z, slot, 0, true, onWater);
                Vector3 up = p.rotation * Vector3.up;
                bool taken = hoverBlock.GetObject(x, z, slot) != null;
                bool isTarget = hasTarget && slot == target;
                Handles.color = isTarget ? (valid ? SlotValidColor : SlotInvalidColor) : taken ? new Color(1f, 0.8f, 0.2f, 0.9f) : SlotColor;
                Handles.DrawSolidDisc(p.position + up * size * 0.01f, up, size * (isTarget ? 0.08f : 0.05f));
            }

            if (hasTarget)
            {
                Pose p = hoverBlock.GetSlotPose(x, z, target, Rotation, prefab);
                Handles.color = valid ? SlotValidColor : SlotInvalidColor;
                Vector3 fwd = p.rotation * Vector3.forward;
                Handles.DrawAAPolyLine(4f, p.position, p.position + fwd * size * 0.35f);
                Handles.Label(p.position + p.rotation * Vector3.up * size * 0.3f,
                    valid ? $"{prefab.DisplayName} ({Rotation * 90}°)" : (hoverBlock.CanPlace(prefab, x, z, target, Rotation, out string why) ? "" : why));
            }

            Handles.color = prevColor;
            Handles.zTest = prevZTest;
        }

        private static void DrawWaterHighlight()
        {
            if (hoverBlock.GetWaterOutline(hover, Outline) < 4) return;
            var prevZTest = Handles.zTest;
            var prevColor = Handles.color;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;
            for (int i = 0; i < 4; i++) LinePoints[i] = Outline[i] + Vector3.up * hoverBlock.VoxelSize * 0.01f;
            LinePoints[4] = LinePoints[0];
            Handles.color = WaterColor;
            Handles.DrawAAPolyLine(FaceLineWidth, 5, LinePoints);
            Handles.color = prevColor;
            Handles.zTest = prevZTest;
        }

        private static void DrawHighlight(Color color, bool allowEdge = true)
        {
            Color ownerColor = color;
            ownerColor.a *= 0.4f;
            // Always fetch the whole face: for an edge selection it shows which voxel the edge belongs to,
            // since the same edge is shared with the neighbouring voxel. Top-face corners come back in
            // corner order, so edge e runs from Outline[e] to Outline[(e + 1) % 4].
            VoxelHit faceHit = hover;
            faceHit.edge = -1;
            if (hoverBlock.GetSelectionOutline(faceHit, Outline) < 4) return;

            Camera cam = Camera.current;
            float nudge = hoverBlock.VoxelSize * 0.01f;
            for (int i = 0; i < 4; i++)
                if (cam != null) Outline[i] += (cam.transform.position - Outline[i]).normalized * nudge;

            var prevZTest = Handles.zTest;
            var prevColor = Handles.color;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;

            for (int i = 0; i < 4; i++) LinePoints[i] = Outline[i];
            LinePoints[4] = Outline[0]; // close the loop

            if (!hover.IsEdge || !allowEdge || CurrentMode != Mode.Terrain)
            {
                Handles.color = color;
                Handles.DrawAAPolyLine(FaceLineWidth, 5, LinePoints);
            }
            else
            {
                int a = hover.edge, b = (hover.edge + 1) % 4;

                // 1. Faint outline of the owning face.
                Handles.color = ownerColor;
                Handles.DrawAAPolyLine(OwnerFaceLineWidth, 5, LinePoints);

                // 2. Short tick from the edge's midpoint pointing into the owning face.
                Vector3 mid = (Outline[a] + Outline[b]) * 0.5f;
                Vector3 centre = (Outline[0] + Outline[1] + Outline[2] + Outline[3]) * 0.25f;
                Handles.color = color;
                Handles.DrawAAPolyLine(FaceLineWidth, mid, Vector3.Lerp(mid, centre, TickLength));

                // 3. The selected edge itself, thick.
                Handles.DrawAAPolyLine(EdgeLineWidth, Outline[a], Outline[b]);
            }

            Handles.color = prevColor;
            Handles.zTest = prevZTest;
        }
    }
}
