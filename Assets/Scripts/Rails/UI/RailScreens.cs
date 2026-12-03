using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace TerrainEditor
{
    /// <summary>
    /// The rail screens of a world, on the VoxelWorld: the Trains, Lines and Map buttons of the <see cref="RTSSideBar"/>,
    /// the Trains list, Lines list, train and line windows (one open at a time), the line stop picker, and left-clicking
    /// in the world while no tool is on: a train opens its window, else a line ribbon (map on) its line, else a switch
    /// flips. Windows and tools exclude each other: opening a window switches the tools off, and switching a tool on
    /// closes the window.
    /// </summary>
    [DisallowMultipleComponent]
    public class RailScreens : MonoBehaviour
    {
        private const string TrainsId = "trains";
        private const string LinesId = "lines";
        private const string MapId = "map";

        [Tooltip("World the trains are on. If empty, uses the VoxelWorld on this object or in the scene.")]
        [SerializeField] private VoxelWorld world;
        [Tooltip("Camera to cast from. If empty, uses Camera.main.")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Sprite trainsIcon;
        [SerializeField] private Sprite linesIcon;
        [SerializeField] private Sprite mapIcon;
#if ENABLE_INPUT_SYSTEM
        [SerializeField] private Key mapKey = Key.M;
#else
        [SerializeField] private KeyCode mapKey = KeyCode.M;
#endif

        private RTSSideBar sideBar;
        private RTSUISkin skin;
        private GameObject windowRoot;
        private TrainListWindow trainList;
        private LineListWindow lineList;
        private TrainWindow trainWindow;
        private LineWindow lineWindow;
        private StopWindow stopWindow;
        private TrackStop joining; // "Join station...": the next stop clicked joins this one
        private LineStopPicker picker;
        private RailLines lines;
        private RailNetwork network;
        private LineOverlay overlay;
        private Button trainsButton, linesButton, mapButton;

        public TrainListWindow TrainList => trainList;
        public LineListWindow LineList => lineList;
        public TrainWindow TrainWindow => trainWindow;
        public LineWindow LineWindow => lineWindow;
        public StopWindow StopWindow => stopWindow;
        /// <summary>The stop waiting for a partner to join its station, or null.</summary>
        public TrackStop Joining => joining;
        public LineStopPicker Picker => picker;

        /// <summary>Whether the line map is shown (M, or the Map side button).</summary>
        public bool MapOn
        {
            get => overlay != null && overlay.MapOn;
            set
            {
                if (overlay != null) overlay.MapOn = value;
                SyncButtons();
            }
        }

        private void Start()
        {
            if (world == null) world = GetComponent<VoxelWorld>();
            if (world == null) world = FindAnyObjectByType<VoxelWorld>();
            RollingStockCatalog catalog = null;
            if (world != null)
            {
                if (!world.TryGetComponent(out lines)) lines = world.gameObject.AddComponent<RailLines>();
                if (!world.TryGetComponent(out network)) network = world.gameObject.AddComponent<RailNetwork>();
                if (!world.TryGetComponent(out overlay)) overlay = world.gameObject.AddComponent<LineOverlay>();
                world.TryGetComponent(out catalog);
                picker = world.gameObject.AddComponent<LineStopPicker>();
                picker.Init(this, lines, world);
            }

            sideBar = FindAnyObjectByType<RTSSideBar>();
            if (sideBar == null) sideBar = new GameObject("RTS Side Bar").AddComponent<RTSSideBar>();
            trainsButton = sideBar.AddButton(TrainsId, trainsIcon, "Trains", true);
            linesButton = sideBar.AddButton(LinesId, linesIcon, "Lines", true);
            mapButton = sideBar.AddButton(MapId, mapIcon, "Map (M)", true);
            sideBar.Clicked += OnSideBarClicked;

            skin = new RTSUISkin();
            windowRoot = new GameObject("Rail Windows");
            trainList = Make<TrainListWindow>("Trains List");
            lineList = Make<LineListWindow>("Lines List");
            trainWindow = Make<TrainWindow>("Train Window");
            lineWindow = Make<LineWindow>("Line Window");
            stopWindow = Make<StopWindow>("Stop Window");
            stopWindow.Init(this, lines);
            trainList.Init(this, lines);
            lineList.Init(this, lines, network);
            trainWindow.Init(this, lines, catalog);
            lineWindow.Init(this, lines, network);
            if (overlay != null) overlay.Init(this, lines, network);
        }

        private T Make<T>(string name) where T : RTSWindow
        {
            var go = new GameObject(name);
            go.transform.SetParent(windowRoot.transform, false);
            T window = go.AddComponent<T>();
            window.Build(skin);
            window.Closed += _ => SyncButtons();
            return window;
        }

        private void OnEnable() => RTSTools.AddEscapeCloser(CloseMapOnEscape);

        private void OnDisable() => RTSTools.RemoveEscapeCloser(CloseMapOnEscape);

        private bool CloseMapOnEscape()
        {
            if (!MapOn) return false;
            MapOn = false;
            return true;
        }

        private void OnDestroy()
        {
            if (sideBar != null) sideBar.Clicked -= OnSideBarClicked;
            if (windowRoot != null) Destroy(windowRoot);
            skin?.Dispose();
        }

        private void OnSideBarClicked(string id)
        {
            if (id == MapId)
            {
                MapOn = !MapOn;
                return;
            }
            RTSWindow window = id == TrainsId ? trainList : id == LinesId ? (RTSWindow)lineList : null;
            if (window == null) return;
            if (window.IsOpen) window.Close();
            else Show(window);
        }

        /// <summary>Opens one window, closes the others and switches every tool off.</summary>
        private void Show(RTSWindow window)
        {
            RTSTools.DeactivateAll();
            foreach (RTSWindow other in new RTSWindow[] { trainList, lineList, trainWindow, lineWindow, stopWindow })
                if (other != window) other.Close();
            window.Open();
            SyncButtons();
        }

        /// <summary>A side button stays pushed in while its window is open (or the map is on).</summary>
        private void SyncButtons()
        {
            if (sideBar == null || trainsButton == null || linesButton == null) return;
            sideBar.SetToggled(TrainsId, trainList != null && trainList.IsOpen);
            sideBar.SetToggled(LinesId, lineList != null && (lineList.IsOpen || lineWindow.IsOpen));
            sideBar.SetToggled(MapId, MapOn);
        }

        public void OpenTrainList() => Show(trainList);

        public void OpenLineList() => Show(lineList);

        /// <summary>Opens the train window. Opened from the Trains list, it has a Back button to the list.</summary>
        public void OpenTrain(TrainController train, bool fromList = false) =>
            OpenTrain(train, fromList ? OpenTrainList : (System.Action)null);

        /// <summary>Opens the train window with Back doing <paramref name="back"/> (null: no Back).</summary>
        public void OpenTrain(TrainController train, System.Action back)
        {
            if (train == null || trainWindow == null) return;
            trainWindow.SetTrain(train, back);
            Show(trainWindow);
        }

        /// <summary>Opens a line's window (docs/RailNetwork.md section 8.4); Back does <paramref name="back"/>.</summary>
        public void OpenLine(TrainLine line, System.Action back = null)
        {
            if (line == null || lineWindow == null) return;
            lineWindow.SetLine(line, back);
            Show(lineWindow);
        }

        /// <summary>Closes the windows and lets the player click stops for a line (the Line window's "Add stops").</summary>
        public void PickStops(TrainLine line)
        {
            if (line == null || picker == null) return;
            CloseWindows();
            picker.Begin(line);
        }

        /// <summary>Makes a new line and starts picking its stops at once (the Lines list's "New line").</summary>
        public TrainLine NewLine()
        {
            TrainLine line = lines.Create();
            PickStops(line);
            return line;
        }

        private void CloseWindows()
        {
            trainList.Close();
            lineList.Close();
            trainWindow.Close();
            lineWindow.Close();
            stopWindow.Close();
        }

        private bool AnyWindowOpen =>
            trainList != null && (trainList.IsOpen || lineList.IsOpen || trainWindow.IsOpen || lineWindow.IsOpen || stopWindow.IsOpen);

        /// <summary>Opens a stop's window (docs/RailNetwork.md section 10).</summary>
        public void OpenStop(TrackStop stop)
        {
            if (stop == null || stopWindow == null) return;
            stopWindow.SetStop(stop);
            Show(stopWindow);
        }

        /// <summary>"Join station...": the windows close and the next stop clicked joins <paramref name="stop"/>'s station.</summary>
        public void PickStationPartner(TrackStop stop)
        {
            CloseWindows();
            RTSTools.DeactivateAll();
            joining = stop;
        }

        /// <summary>Joins the stop being joined with <paramref name="other"/> and reopens its window.</summary>
        public void JoinWith(TrackStop other)
        {
            TrackStop stop = joining;
            joining = null;
            if (stop == null) return;
            if (other != null && other != stop) lines.Join(stop, other);
            OpenStop(stop);
        }

        private TrackStop StopNear(Vector3 point)
        {
            TrackStop best = null;
            float bestDistance = 0.6f * (world != null ? world.VoxelSize : 1f);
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

        private void Update()
        {
            // A tool switched on (by its button or key) while a window is open takes over.
            if (AnyWindowOpen && RTSTools.AnyActive) CloseWindows();
            if (MapKeyPressed()) MapOn = !MapOn;
            if (joining != null && RTSTools.AnyActive) joining = null;
            if (joining != null && EscapePressed())
            {
                RTSTools.UseEscape();
                JoinWith(null);
            }

            if (!LeftPressed(out Vector2 pointer)) return;
            if (world == null || RTSTools.AnyActive) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            TrainController train = TrainController.Pick(cam, pointer, world);
            if (train != null)
            {
                OpenTrain(train);
                return;
            }
            if (cam == null) return;
            Ray ray = cam.ScreenPointToRay(pointer);
            TrackStop clicked = world.Raycast(ray, out VoxelHit hit, out _) ? StopNear(hit.point) : null;
            if (joining != null)
            {
                if (clicked != null) JoinWith(clicked);
                return;
            }
            if (MapOn && overlay != null && overlay.PickLine(ray, out TrainLine line))
            {
                OpenLine(line);
                return;
            }
            if (clicked != null)
            {
                OpenStop(clicked);
                return;
            }
            ClickSwitch(ray);
        }

        private const float RefusalSeconds = 2f;
        private string refusal;
        private Vector3 refusalAt;
        private float refusalUntil;

        /// <summary>A click on a piece with points flips them (docs/RailNetwork.md section 4.2), unless a train holds it.</summary>
        private bool ClickSwitch(Ray ray)
        {
            if (network == null) return false;
            if (!network.PickSegment(ray, out Segment segment, out float s) || !segment.Piece.HasPoints) return false;
            if (!network.TryFlipPoints(segment.Instance, out string reason))
            {
                refusal = reason;
                segment.Sample(s, out refusalAt, out _);
                refusalUntil = Time.unscaledTime + RefusalSeconds;
            }
            return true;
        }

        private void OnGUI()
        {
            if (joining != null)
            {
                Camera c = targetCamera != null ? targetCamera : Camera.main;
                if (c != null)
                    TrainTool.DrawLabel(c, joining.transform.position + Vector3.up * (1.2f * world.VoxelSize),
                                        "Click a stop to join this station (Esc cancels)", new Color(1f, 0.85f, 0.3f));
            }
            if (refusal == null || Time.unscaledTime > refusalUntil) return;
            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;
            TrainTool.DrawLabel(cam, refusalAt + Vector3.up * (1.2f * (world != null ? world.VoxelSize : 1f)), refusal,
                                new Color(0.9f, 0.25f, 0.2f));
        }

        private bool MapKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb == null || RTSTools.TypingInUI || mapKey == Key.None) return false;
            return kb[mapKey].wasPressedThisFrame;
#else
            return !RTSTools.TypingInUI && Input.GetKeyDown(mapKey);
#endif
        }

        private static bool EscapePressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && kb.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }

        private static bool LeftPressed(out Vector2 position)
        {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            position = mouse != null ? mouse.position.ReadValue() : default;
            return mouse != null && mouse.leftButton.wasPressedThisFrame;
#else
            position = Input.mousePosition;
            return Input.GetMouseButtonDown(0);
#endif
        }

        /// <summary>What a train is doing, in words.</summary>
        public static string StateText(TrainController train)
        {
            TrainState state = train.State;
            if (state == TrainState.NoPower) return "No power";
            if (state == TrainState.Crashed) return "Crashed";
            if (state == TrainState.Crashing) return "Crashing";
            if (!train.EngineRunning && state != TrainState.Derailed) return train.Speed > 0f ? "Stopping" : "Stopped";
            switch (state)
            {
                case TrainState.Dwelling: return "At stop";
                case TrainState.WaitingAtEnd: return "Waiting at end";
                case TrainState.NoRoute: return "No route";
                case TrainState.WaitingAtSignal:
                    return train.SignalWarning && train.BlockedBy != null ? $"Waiting for {train.BlockedBy.TrainName}" : "At signal";
                default: return state.ToString();
            }
        }

        internal static readonly Color WarningColor = new Color(1f, 0.45f, 0.38f);
    }
}
