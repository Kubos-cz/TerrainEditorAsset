using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace TerrainEditor
{
    /// <summary>
    /// Picking stops for a line in the world (docs/RailNetwork.md section 8.2), started by the Line window's "Add
    /// stops": a small tool without a toolbar button. Left click adds the stop within a tile of the clicked ground,
    /// right click takes the last one added back, Enter or Esc ends it and reopens the Line window. A banner says so,
    /// and numbered labels in the line's colour mark its stops.
    /// </summary>
    [AddComponentMenu("")]
    public class LineStopPicker : MonoBehaviour, IRTSTool
    {
        private const float PickRadius = 1f; // tiles

        private RailScreens screens;
        private RailLines lines;
        private VoxelWorld world;
        private TrainLine line;
        private bool active;
        private int added; // stops added in this pick, which right click may take back
        private static GUIStyle bannerStyle;

        public TrainLine Line => line;
        public bool ToolActive
        {
            get => active;
            set
            {
                if (active == value) return;
                active = value;
                if (value) RTSTools.Activate(this);
            }
        }

        internal void Init(RailScreens owner, RailLines worldLines, VoxelWorld worldObject)
        {
            screens = owner;
            lines = worldLines;
            world = worldObject;
        }

        private void OnEnable() => RTSTools.Register(this);
        private void OnDisable() => RTSTools.Unregister(this);

        /// <summary>Starts picking stops for a line.</summary>
        public void Begin(TrainLine target)
        {
            line = target;
            added = 0;
            ToolActive = true;
        }

        /// <summary>Ends picking and reopens the Line window.</summary>
        public void Finish()
        {
            if (!active) return;
            ToolActive = false;
            if (line != null) screens.OpenLine(line, screens.OpenLineList);
        }

        /// <summary>Adds the stop nearest a world point (within a tile); false if there is none.</summary>
        public bool PickAt(Vector3 point)
        {
            TrackStop stop = NearestStop(point);
            if (stop == null || line == null) return false;
            if (stop.Station != null)
            {
                // A platform of a station: the line serves the station (a free platform each time).
                if (line.Stops.Count > 0 && line.Stops[line.Stops.Count - 1].Station == stop.Station) return false;
                lines.AddStation(line, stop.Station);
            }
            else
            {
                if (line.Stops.Count > 0 && line.Stops[line.Stops.Count - 1].Stop == stop) return false; // the same twice
                lines.AddStop(line, stop);
            }
            added++;
            return true;
        }

        /// <summary>Takes back the last stop added in this pick.</summary>
        public void TakeBack()
        {
            if (added <= 0 || line == null || line.Stops.Count == 0) return;
            lines.RemoveStopAt(line, line.Stops.Count - 1);
            added--;
        }

        private void Update()
        {
            if (!active) return;
            if (line == null || lines == null || !ContainsLine()) { ToolActive = false; return; }
            if (FinishPressed())
            {
                RTSTools.UseEscape();
                Finish();
                return;
            }
            if (!TryGetPointer(out Vector2 pointer, out bool left, out bool right)) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            if (right) TakeBack();
            if (!left) return;
            Camera cam = Camera.main;
            if (cam == null || world == null) return;
            if (world.Raycast(cam.ScreenPointToRay(pointer), out VoxelHit hit, out _)) PickAt(hit.point);
        }

        private bool ContainsLine()
        {
            foreach (TrainLine l in lines.Lines) if (l == line) return true;
            return false;
        }

        private TrackStop NearestStop(Vector3 point)
        {
            TrackStop best = null;
            float bestDistance = PickRadius * (world != null ? world.VoxelSize : 1f);
            foreach (TrackStop stop in TrackStop.All)
            {
                if (stop == null) continue;
                Vector3 d = stop.transform.position - point;
                float distance = new Vector2(d.x, d.z).magnitude;
                if (distance > bestDistance) continue;
                bestDistance = distance;
                best = stop;
            }
            return best;
        }

        private void OnGUI()
        {
            if (!active || line == null) return;
            if (bannerStyle == null)
                bannerStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            string text = $"{line.Name}: click stops to add them. Right click takes the last back. Enter or Esc when done.";
            Vector2 size = bannerStyle.CalcSize(new GUIContent(text));
            var rect = new Rect((Screen.width - size.x) * 0.5f - 12f, 12f, size.x + 24f, size.y + 10f);
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
            bannerStyle.normal.textColor = line.Color.grayscale < 0.3f ? Color.white : line.Color;
            GUI.Label(rect, text, bannerStyle);

            Camera cam = Camera.main;
            if (cam == null) return;
            // A stop on the line more than once shows all its numbers, e.g. "1, 3".
            var shown = new HashSet<TrackStop>();
            for (int i = 0; i < line.Stops.Count; i++)
            {
                TrackStop stop = line.Stops[i].Stop;
                if (stop == null || !shown.Add(stop)) continue;
                string numbers = (i + 1).ToString();
                for (int j = i + 1; j < line.Stops.Count; j++)
                    if (line.Stops[j].Stop == stop) numbers += $", {j + 1}";
                TrainTool.DrawLabel(cam, stop.transform.position + Vector3.up * 1.1f, numbers, line.Color);
            }
        }

#if ENABLE_INPUT_SYSTEM
        private static bool FinishPressed()
        {
            Keyboard kb = Keyboard.current;
            return kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame ||
                                  kb.escapeKey.wasPressedThisFrame);
        }

        private static bool TryGetPointer(out Vector2 position, out bool left, out bool right)
        {
            Mouse mouse = Mouse.current;
            position = mouse != null ? mouse.position.ReadValue() : default;
            left = mouse != null && mouse.leftButton.wasPressedThisFrame;
            right = mouse != null && mouse.rightButton.wasPressedThisFrame;
            return mouse != null;
        }
#else
        private static bool FinishPressed() =>
            Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Escape);

        private static bool TryGetPointer(out Vector2 position, out bool left, out bool right)
        {
            position = Input.mousePosition;
            left = Input.GetMouseButtonDown(0);
            right = Input.GetMouseButtonDown(1);
            return true;
        }
#endif
    }
}
