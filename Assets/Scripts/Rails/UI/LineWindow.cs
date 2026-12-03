using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace TerrainEditor
{
    /// <summary>
    /// One line (docs/RailNetwork.md section 8.2): its name, colour and service, the stops in order (dwell time, pass,
    /// move up and down, remove; the leg to the next stop between rows, "No route" in red), "Add stops" (the stop
    /// picker), the trains on it (open, unassign, assign another), the round trip and Delete line. Opened from the
    /// Lines list, a train window or a click on a line ribbon.
    /// </summary>
    [AddComponentMenu("")]
    public class LineWindow : RTSWindow
    {
        protected override Vector2 Size => new Vector2(720f, 510f);

        private const float StopsWidth = 420f, TrainsX = 434f;
        private const float ListTop = 92f;
        private const float LegRowHeight = 18f;

        private RailScreens screens;
        private RailLines lines;
        private RailNetwork network;
        private TrainLine line;
        private System.Action back;

        private InputField nameField;
        private readonly List<Button> swatches = new List<Button>();
        private Button loopButton, backForthButton;
        private RectTransform stopList, trainList, assignList;
        private RectTransform trainArea, assignArea;
        private Text trainsHeading, footer, emptyStops;
        private Button assignButton, cancelAssign;
        private bool assigning;

        private sealed class StopRow
        {
            public InputField dwell;
            public Button pass;
            public Text leg;
        }

        private sealed class TrainRow
        {
            public TrainController train;
            public Text state;
        }

        private readonly List<StopRow> stopRows = new List<StopRow>();
        private readonly List<TrainRow> trainRows = new List<TrainRow>();
        private int builtVersion = -1, builtNetwork = -1;
        private readonly List<TrainController> builtTrains = new List<TrainController>();

        public void Init(RailScreens owner, RailLines worldLines, RailNetwork worldNetwork)
        {
            screens = owner;
            lines = worldLines;
            network = worldNetwork;
        }

        public TrainLine Line => line;
        /// <summary>Whether the trains column lists trains to assign.</summary>
        public bool Assigning => assigning;

        /// <summary>Chooses the line to show, and where Back goes (null: no Back button).</summary>
        public void SetLine(TrainLine shown, System.Action backTo)
        {
            line = shown;
            back = backTo;
            assigning = false;
            builtVersion = -1;
            SetBack(back);
            if (IsOpen) RefreshNow();
        }

        #region Build

        protected override void OnBuild()
        {
            float width = ContentSize.x;
            Label("Name", 0f, 3f, 50f);
            nameField = Skin.InputField(Content, "", 240f, 26f, 15);
            RTSUISkin.TopLeft((RectTransform)nameField.transform, 52f, 0f, 240f, 26f);
            nameField.onEndEdit.AddListener(Rename);

            Label("Colour", 310f, 3f, 60f);
            for (int i = 0; i < RailLines.Palette.Length; i++)
            {
                int index = i;
                Button b = Skin.TextButton(Content, "", 22f, 22f);
                RTSUISkin.TopLeft((RectTransform)b.transform, 368f + i * 27f, 2f, 22f, 22f);
                Image swatch = Skin.ColourSwatch(b.transform, RailLines.Palette[i], 14f);
                RectTransform s = (RectTransform)swatch.transform.parent;
                s.anchorMin = s.anchorMax = s.pivot = new Vector2(0.5f, 0.5f);
                s.anchoredPosition = Vector2.zero;
                b.onClick.AddListener(() => SetColour(index));
                swatches.Add(b);
            }

            Label("Service", 0f, 37f, 60f);
            loopButton = Skin.TextButton(Content, "Loop", 70f, 26f);
            RTSUISkin.TopLeft((RectTransform)loopButton.transform, 62f, 34f, 70f, 26f);
            loopButton.onClick.AddListener(() => SetKind(LineKind.Loop));
            backForthButton = Skin.TextButton(Content, "Back and forth", 130f, 26f);
            RTSUISkin.TopLeft((RectTransform)backForthButton.transform, 136f, 34f, 130f, 26f);
            backForthButton.onClick.AddListener(() => SetKind(LineKind.BackAndForth));

            Heading("STOPS", 0f, 70f);
            RectTransform stopArea = RTSUISkin.NewRect("Stops", Content);
            RTSUISkin.TopLeft(stopArea, 0f, ListTop, StopsWidth, 286f);
            stopList = ScrollList(stopArea);
            emptyStops = Skin.Label(stopArea, "No stops yet: Add stops, then click them in the world.", 14, FontStyle.Normal, Color.white);
            RTSUISkin.Stretch(emptyStops.rectTransform);
            emptyStops.alignment = TextAnchor.MiddleCenter;
            Button add = Skin.TextButton(Content, "Add stops", 110f, 28f);
            RTSUISkin.TopLeft((RectTransform)add.transform, 0f, ListTop + 292f, 110f, 28f);
            add.onClick.AddListener(PickStops);

            trainsHeading = Heading("TRAINS", TrainsX, 70f);
            trainArea = RTSUISkin.NewRect("Trains", Content);
            RTSUISkin.TopLeft(trainArea, TrainsX, ListTop, width - TrainsX, 252f);
            trainList = ScrollList(trainArea);
            assignArea = RTSUISkin.NewRect("Assign", Content);
            RTSUISkin.TopLeft(assignArea, TrainsX, ListTop, width - TrainsX, 252f);
            assignList = ScrollList(assignArea);
            assignArea.gameObject.SetActive(false);
            assignButton = Skin.TextButton(Content, "Assign train", 120f, 28f);
            RTSUISkin.TopLeft((RectTransform)assignButton.transform, TrainsX, ListTop + 258f, 120f, 28f);
            assignButton.onClick.AddListener(() => ShowAssign(true));
            cancelAssign = Skin.TextButton(Content, "Cancel", 90f, 28f);
            RTSUISkin.TopLeft((RectTransform)cancelAssign.transform, TrainsX, ListTop + 258f, 90f, 28f);
            cancelAssign.onClick.AddListener(() => ShowAssign(false));
            cancelAssign.gameObject.SetActive(false);

            footer = Skin.Label(Content, "", 14, FontStyle.Normal, Color.white);
            RTSUISkin.TopLeft(footer.rectTransform, 0f, ContentSize.y - 26f, width - 130f, 22f);
            Button delete = ConfirmButton(Content, "Delete line", 116f, 30f, DeleteLine);
            RTSUISkin.TopLeft((RectTransform)delete.transform, width - 116f, ContentSize.y - 30f, 116f, 30f);
        }

        private Text Label(string text, float x, float y, float width)
        {
            Text label = Skin.Label(Content, text, 14, FontStyle.Bold, Color.white);
            RTSUISkin.TopLeft(label.rectTransform, x, y, width, 20f);
            return label;
        }

        private Text Heading(string text, float x, float y)
        {
            Text label = Skin.Label(Content, text, 15, FontStyle.Bold, RTSUISkin.HighlightColor);
            RTSUISkin.TopLeft(label.rectTransform, x, y, 260f, 20f);
            return label;
        }

        #endregion

        #region Actions (public for the self-test, which drives them as the buttons do)

        public void Rename(string text)
        {
            if (line != null && !string.IsNullOrWhiteSpace(text)) lines.Rename(line, text);
            RefreshNow();
        }

        public void SetColour(int index)
        {
            if (line == null) return;
            lines.SetColor(line, RailLines.Palette[Mathf.Clamp(index, 0, RailLines.Palette.Length - 1)]);
            RefreshNow();
        }

        public void SetKind(LineKind kind)
        {
            lines.SetKind(line, kind);
            RefreshNow();
        }

        public void MoveStop(int from, int to)
        {
            lines.MoveStop(line, from, to);
            RefreshNow();
        }

        public void RemoveStop(int index)
        {
            lines.RemoveStopAt(line, index);
            RefreshNow();
        }

        public void TogglePass(int index)
        {
            if (line == null || index < 0 || index >= line.Stops.Count) return;
            lines.SetPass(line, index, !line.Stops[index].Pass);
            RefreshNow();
        }

        /// <summary>Seconds typed into a dwell field; empty (or not a number) is the stop's own.</summary>
        public void SetDwellText(int index, string text)
        {
            bool parsed = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds);
            lines.SetDwell(line, index, parsed && seconds >= 0f ? seconds : -1f);
            RefreshNow();
        }

        public void Assign(TrainController train)
        {
            lines.Assign(train, line);
            ShowAssign(false);
        }

        public void Unassign(TrainController train)
        {
            if (train != null && train.Line == line) lines.Assign(train, null);
            RefreshNow();
        }

        public void ShowAssign(bool show)
        {
            assigning = show;
            builtVersion = -1;
            RefreshNow();
        }

        private void PickStops() => screens.PickStops(line);

        public void DeleteLine()
        {
            lines.Remove(line);
            line = null;
            screens.OpenLineList();
        }

        #endregion

        #region Refresh

        protected override void Refresh()
        {
            if (line == null || !Contains(lines.Lines, line))
            {
                if (IsOpen) screens.OpenLineList(); // deleted meanwhile
                return;
            }
            Title = line.Name;
            if (!nameField.isFocused) nameField.text = line.Name;
            for (int i = 0; i < swatches.Count; i++) Skin.SetPushed(swatches[i], RailLines.Palette[i] == line.Color);
            Skin.SetPushed(loopButton, line.Kind == LineKind.Loop);
            Skin.SetPushed(backForthButton, line.Kind == LineKind.BackAndForth);

            List<TrainController> trains = lines.Trains(line);
            network.EnsureBuilt();
            if (builtVersion != line.Version || builtNetwork != network.Version || !SameTrains(trains)) Rebuild(trains);

            trainsHeading.text = assigning ? "ASSIGN A TRAIN" : $"TRAINS ({trains.Count})";
            foreach (TrainRow row in trainRows)
                if (row.train != null)
                {
                    row.state.text = RailScreens.StateText(row.train);
                    row.state.color = row.train.HasWarning ? RailScreens.WarningColor : Color.white;
                }
            UpdateFooter(trains);
        }

        private static bool Contains(IReadOnlyList<TrainLine> list, TrainLine l)
        {
            foreach (TrainLine x in list) if (x == l) return true;
            return false;
        }

        private bool SameTrains(List<TrainController> trains)
        {
            if (trains.Count != builtTrains.Count) return false;
            for (int i = 0; i < trains.Count; i++) if (trains[i] != builtTrains[i]) return false;
            return true;
        }

        private void Rebuild(List<TrainController> trains)
        {
            builtVersion = line.Version;
            builtNetwork = network.Version;
            builtTrains.Clear();
            builtTrains.AddRange(trains);
            BuildStops();
            BuildTrains(trains);
        }

        private void BuildStops()
        {
            Clear(stopList);
            stopRows.Clear();
            IReadOnlyList<LineLeg> legs = lines.GetLegs(line, network);
            emptyStops.enabled = line.Stops.Count == 0;
            for (int i = 0; i < line.Stops.Count; i++)
            {
                int index = i;
                LineStop entry = line.Stops[i];
                RectTransform rect = NewRow(stopList, i);
                var row = new StopRow();
                TextCell(rect, (i + 1).ToString(), 4f, 22f, RTSUISkin.HighlightColor, FontStyle.Bold);
                Image swatch = Skin.ColourSwatch(rect, line.Color, 12f);
                Cell(swatch.transform.parent, 28f, 12f, 12f);
                Text name = TextCell(rect, entry.Name, 46f, 146f, RailLines.IsUsable(entry) ? Color.white : RailScreens.WarningColor);
                name.horizontalOverflow = HorizontalWrapMode.Wrap;

                row.dwell = Skin.InputField(rect, entry.Dwell >= 0f ? entry.Dwell.ToString("0.#", CultureInfo.InvariantCulture) : "",
                                            40f, 24f, 13, entry.Stop != null ? entry.Stop.DwellSeconds.ToString("0", CultureInfo.InvariantCulture) : "");
                Cell(row.dwell, 196f, 40f, 24f);
                row.dwell.onEndEdit.AddListener(text => SetDwellText(index, text));
                TextCell(rect, "s", 239f, 10f, Color.white);

                row.pass = Skin.TextButton(rect, "pass", 46f, 24f);
                Cell(row.pass, 252f, 46f, 24f);
                Skin.SetPushed(row.pass, entry.Pass);
                RTSUISkin.SetEnabled(row.pass, i > 0); // the first stop can't be passed
                row.pass.onClick.AddListener(() => TogglePass(index));

                Button up = Skin.TextButton(rect, "▲", 26f, 24f);
                Cell(up, 302f, 26f, 24f);
                up.onClick.AddListener(() => MoveStop(index, index - 1));
                RTSUISkin.SetEnabled(up, i > 0);
                Button down = Skin.TextButton(rect, "▼", 26f, 24f);
                Cell(down, 330f, 26f, 24f);
                down.onClick.AddListener(() => MoveStop(index, index + 1));
                RTSUISkin.SetEnabled(down, i < line.Stops.Count - 1);
                Button remove = Skin.TextButton(rect, "×", 26f, 24f);
                Cell(remove, 360f, 26f, 24f);
                remove.onClick.AddListener(() => RemoveStop(index));

                // The leg from this stop to the next in service order, as a thin row under it.
                LineLeg leg = null;
                foreach (LineLeg l in legs)
                    if (l.From == i) { leg = l; break; }
                if (leg != null && (line.Kind == LineKind.Loop || i < line.Stops.Count - 1))
                {
                    RectTransform legRow = RTSUISkin.NewRect("Leg", stopList);
                    legRow.sizeDelta = new Vector2(0f, LegRowHeight);
                    string text = leg.NoRoute ? "│  No route" : $"│  {leg.Length.ToString("0.0", CultureInfo.InvariantCulture)} tiles";
                    row.leg = TextCell(legRow, text, 30f, 300f, leg.NoRoute ? RailScreens.WarningColor : new Color(1f, 1f, 1f, 0.7f));
                    row.leg.fontSize = 12;
                }
                stopRows.Add(row);
            }
        }

        private void BuildTrains(List<TrainController> trains)
        {
            trainArea.gameObject.SetActive(!assigning);
            assignArea.gameObject.SetActive(assigning);
            assignButton.gameObject.SetActive(!assigning);
            cancelAssign.gameObject.SetActive(assigning);

            Clear(trainList);
            trainRows.Clear();
            Clear(assignList);
            if (assigning)
            {
                int n = 0;
                foreach (TrainController train in TrainController.All)
                {
                    if (train == null || train.Line == line) continue;
                    TrainController t = train;
                    RectTransform rect = NewRow(assignList, n++);
                    string current = t.Line != null ? $" ({t.Line.Name})" : " (no line)";
                    Button pick = Skin.TextButton(rect, t.TrainName + current, 230f, 26f);
                    Cell(pick, 4f, 230f, 26f);
                    pick.onClick.AddListener(() => Assign(t));
                }
                if (n == 0)
                {
                    RectTransform rect = NewRow(assignList, 0);
                    TextCell(rect, "Every train is on this line.", 6f, 230f, Color.white);
                }
                return;
            }

            for (int i = 0; i < trains.Count; i++)
            {
                TrainController train = trains[i];
                RectTransform rect = NewRow(trainList, i);
                var row = new TrainRow { train = train };
                TextCell(rect, train.TrainName, 4f, 70f, Color.white, FontStyle.Bold);
                row.state = TextCell(rect, "", 76f, 100f, Color.white);
                Button open = Skin.TextButton(rect, "Open", 46f, 24f);
                Cell(open, 178f, 46f, 24f);
                open.onClick.AddListener(() => screens.OpenTrain(train, () => screens.OpenLine(line, back)));
                Button remove = Skin.TextButton(rect, "×", 24f, 24f);
                Cell(remove, 228f, 24f, 24f);
                remove.onClick.AddListener(() => Unassign(train));
                trainRows.Add(row);
            }
        }

        private void UpdateFooter(List<TrainController> trains)
        {
            if (footer == null) return;
            IReadOnlyList<LineLeg> legs = lines.GetLegs(line, network);
            if (legs.Count == 0)
            {
                footer.text = line.Stops.Count < 2 ? "Add at least two stops." : "";
                return;
            }
            float total = 0f;
            bool missing = false;
            foreach (LineLeg leg in legs)
            {
                if (leg.NoRoute) missing = true;
                else total += leg.Length;
            }
            string text = $"Round trip {total.ToString("0.0", CultureInfo.InvariantCulture)} tiles";
            float speed = float.PositiveInfinity;
            foreach (TrainController t in trains) speed = Mathf.Min(speed, t.MaxSpeed);
            if (!float.IsPositiveInfinity(speed) && speed > 0f)
            {
                float seconds = 0f;
                foreach (LineLeg leg in legs) if (!leg.NoRoute) seconds += leg.TimeAt(speed);
                text += $", about {seconds.ToString("0", CultureInfo.InvariantCulture)} s driving at {speed.ToString("0.#", CultureInfo.InvariantCulture)} tiles/s";
            }
            if (missing) text += " (a leg has no route)";
            footer.text = text;
            footer.color = missing ? RailScreens.WarningColor : Color.white;
        }

        #endregion
    }
}
