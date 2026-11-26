using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Scene view brush shared by the <see cref="VoxelTerrain"/> (single block) and <see cref="VoxelWorld"/> inspectors.
    /// Three modes:
    /// - Ground: hover selects a whole face or a single top edge; left click adds/raises, right click removes/lowers.
    ///   A cube built in water replaces that column's water.
    /// - Water: left click adds a water voxel, right click removes one voxel of water.
    ///   Shift + left click floods the whole basin one voxel higher, Shift + right click drains that body of water.
    /// - Objects: left click places the chosen <see cref="VoxelPlaceable"/> prefab in the nearest slot it fits,
    ///   right click removes the object in the nearest taken slot, R turns the next placement.
    /// </summary>
    public static class VoxelSceneBrush
    {
        public delegate bool RaycastFn(Ray ray, out VoxelHit hit, out VoxelTerrain block);

        public enum Mode { Terrain, Water, Objects }

        private const string BrushPrefKey = "TerrainEditor.VoxelBrushEnabled";
        private const string ModePrefKey = "TerrainEditor.VoxelBrushMode";
        private const string PrefabPrefKey = "TerrainEditor.VoxelBrushPrefab";
        private const string RotationPrefKey = "TerrainEditor.VoxelBrushRotation";

        private static readonly Color WaterColor = new Color(0.2f, 0.6f, 1f, 1f);
        private static readonly Color SlotColor = new Color(1f, 1f, 1f, 0.8f);
        private static readonly Color SlotValidColor = new Color(0.3f, 1f, 0.4f, 1f);
        private static readonly Color SlotInvalidColor = new Color(1f, 0.25f, 0.2f, 1f);

        private static readonly Color HighlightColor = new Color(1f, 0.1f, 0.1f, 1f);
        private const float FaceLineWidth = 4f;      // pixels
        private const float EdgeLineWidth = 7f;      // a selected edge is drawn thicker
        private const float OwnerFaceLineWidth = 2f;
        private const float TickLength = 0.6f;       // fraction of the way from the edge's midpoint to the face centre

        private static readonly int ControlHint = "VoxelTerrainBrush".GetHashCode();

        private static bool hasHover;
        private static VoxelHit hover;
        private static VoxelTerrain hoverBlock;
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
                CurrentMode = newMode;
                SceneView.RepaintAll();
            }

            if (newMode == Mode.Water)
            {
                EditorGUILayout.HelpBox(
                    "Left click: add a water voxel (on a face, against a wall, or on top of water).\n" +
                    "Right click: remove one voxel of the water under the cursor.\n" +
                    "Shift + left click: flood the whole basin one voxel higher (refused if it would spill over the map).\n" +
                    "Shift + right click: drain the whole body of water.\n" +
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
                "Hover the middle of a top face to select the whole face (red outline),\n" +
                "or near its border to select one edge (thick red line; the faint outline and\n" +
                "the tick pointing inward show which voxel's edge it is).\n\n" +
                "Face  - Left: add a cube (or fill a slope).  Right: remove a cube (or a slope).\n" +
                "Edge  - Left: raise that edge (slope up).  Right: lower that edge (slope down).\n" +
                "Side faces always act on whole cubes.\n\n" +
                "Edge selection size: 'Edge Select Width'. Alt + drag still orbits the camera.",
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
                case EventType.MouseDrag:
                    UpdateHover(raycast, e.mousePosition);
                    HandleUtility.Repaint();
                    break;

                case EventType.MouseDown:
                    if (e.alt || HandleUtility.nearestControl != controlId) break;
                    if (e.button != 0 && e.button != 1) break;

                    UpdateHover(raycast, e.mousePosition);
                    if (hasHover)
                    {
                        switch (CurrentMode)
                        {
                            case Mode.Terrain: TerrainClick(e.button == 0); break;
                            case Mode.Water: WaterClick(e.button == 0, e.shift); break;
                            case Mode.Objects: ObjectClick(e.button == 0); break;
                        }
                        UpdateHover(raycast, e.mousePosition);
                    }
                    GUIUtility.hotControl = controlId;
                    e.Use();
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlId)
                    {
                        GUIUtility.hotControl = 0;
                        e.Use();
                    }
                    break;

                case EventType.KeyDown:
                    if (CurrentMode == Mode.Objects && e.keyCode == KeyCode.R && !e.control && !e.command && !e.alt)
                    {
                        Rotation++;
                        e.Use();
                        HandleUtility.Repaint();
                    }
                    break;

                case EventType.ContextClick:
                    // Suppress the Scene view's right-click context menu while the brush is on.
                    if (!e.alt) e.Use();
                    break;

                case EventType.Repaint:
                    UpdateHover(raycast, e.mousePosition); // keeps the highlight right while the camera moves
                    if (hasHover)
                    {
                        if (CurrentMode == Mode.Objects) DrawSlots();
                        else if (CurrentMode == Mode.Water) DrawWaterHighlight();
                        else DrawHighlight(HighlightColor);
                    }
                    break;
            }
        }

        private static void UpdateHover(RaycastFn raycast, Vector2 mousePosition)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(mousePosition);
            hasHover = raycast(ray, out hover, out hoverBlock) && hoverBlock != null;
        }

        private static void TerrainClick(bool add)
        {
            // One edit can change the block's neighbours too (border walls, cubes placed across a border).
            Undo.RecordObjects(hoverBlock.GetSelfAndNeighbours(), add ? "Add Voxel" : "Remove Voxel");
            if (add) hoverBlock.TryAddVoxel(hover);
            else hoverBlock.TryRemoveVoxel(hover);
        }

        /// <summary>Every block a flood can reach: the whole world, or just the standalone terrain.</summary>
        private static Object[] FloodScope(VoxelTerrain block)
        {
            if (block.World == null) return new Object[] { block };
            var list = new List<Object>();
            foreach (VoxelTerrain b in block.World.Blocks)
                if (b != null) list.Add(b);
            return list.ToArray();
        }

        private static void WaterClick(bool add, bool wholeBody)
        {
            int x = hover.column.x, z = hover.column.y;
            if (!wholeBody)
            {
                // One water voxel; a wall click puts it in the neighbouring column, maybe in the next block.
                Undo.RecordObjects(hoverBlock.GetSelfAndNeighbours(), add ? "Add Water" : "Remove Water");
                if (add) hoverBlock.TryAddWater(hover);
                else hoverBlock.TryRemoveWater(hover);
                return;
            }

            Undo.RecordObjects(FloodScope(hoverBlock), add ? "Flood Water" : "Drain Water");
            if (!add)
            {
                hoverBlock.DrainWater(x, z);
                return;
            }

            // On water: raise that lake by one. On land: water one voxel above the clicked ground.
            int level = hoverBlock.HasWater(x, z) ? hoverBlock.GetWater(x, z) + 1 : hoverBlock.GetMinHeight(x, z) + 1;
            if (!hoverBlock.FloodWater(x, z, level))
                Debug.Log($"Voxel water: no basin to fill at level {level} here, or it would spill over more than " +
                          $"{VoxelTerrain.DefaultMaxFloodColumns} columns.");
        }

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
                if (!hoverBlock.CanPlace(prefab, x, z, slot, out string reason))
                {
                    Debug.Log($"Voxel brush: can't place {prefab.DisplayName} here: {reason}.");
                    return;
                }
                Undo.RecordObject(hoverBlock, "Place Object");
                GameObject go = hoverBlock.PlaceObject(prefab, x, z, slot, Rotation);
                if (go != null) Undo.RegisterCreatedObjectUndo(go, "Place Object");
            }
            else if (hoverBlock.FindOccupiedSlot(hover, out VoxelSlot slot))
            {
                Undo.RecordObject(hoverBlock, "Remove Object");
                GameObject go = hoverBlock.RemoveObject(x, z, slot, false);
                if (go != null) Undo.DestroyObjectImmediate(go);
            }
        }

        /// <summary>Objects mode: the 5 slot dots of the hovered face, the target slot coloured, with an arrow for its facing.</summary>
        private static void DrawSlots()
        {
            if (!hover.isTop || hover.isGround) return;
            int x = hover.column.x, z = hover.column.y;
            VoxelPlaceable prefab = Prefab;
            bool onWater = prefab != null && prefab.Water != VoxelWaterRule.LandOnly;
            bool hasTarget = prefab != null && hoverBlock.FindSlot(hover, prefab, out _);
            hoverBlock.FindSlot(hover, prefab, out VoxelSlot target);
            bool valid = hasTarget && hoverBlock.CanPlace(prefab, x, z, target);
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
                    valid ? $"{prefab.DisplayName} ({Rotation * 90}°)" : (hoverBlock.CanPlace(prefab, x, z, target, out string why) ? "" : why));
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
