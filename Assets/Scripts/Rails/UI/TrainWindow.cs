using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace TerrainEditor
{
    /// <summary>
    /// One train: its status, a side view built from the vehicles' pre-rendered images, buttons that add cars from the
    /// <see cref="RollingStockCatalog"/> and remove them, its figures, and a button that starts and stops its engine.
    /// </summary>
    [AddComponentMenu("")]
    public class TrainWindow : RTSWindow
    {
        private const float PixelsPerTile = 64f;  // the side images' scale at 1x
        private const float ImageHeight = 96f;
        private const float StripHeight = 120f;
        private const float StripInset = 6f;
        private const float RailHeight = 2f;
        private const float MessageSeconds = 3f;
        // The add list: this many wagons side by side; two rows show, more scroll.
        private const int AddColumns = 3;
        private const float AddRowHeight = 48f;

        protected override Vector2 Size => new Vector2(720f, 510f);

        private sealed class AddEntry
        {
            public RollingStock prefab;
            public Button button;
            public string reason;
        }

        private RailScreens screens;
        private RailLines lines;
        private RollingStockCatalog catalog;
        private TrainController train;
        private System.Action back;
        private Button lineButton, linePickButton;
        private Text lineButtonText;
        private RectTransform linePicker, linePickerList;
        private RollingStock selected;

        // Status row.
        private Image lineSwatch;
        private Text lineText, stateText, speedText, warningText;

        // Side view.
        private ScrollRect stripScroll;
        private RectTransform stripContent;
        private readonly List<RollingStock> shown = new List<RollingStock>();
        private readonly List<GameObject> outlines = new List<GameObject>();

        // Add row and message.
        private RectTransform addRows;
        private readonly List<AddEntry> addEntries = new List<AddEntry>();
        private Button removeButton;
        private Text messageText, tooltipText;
        private AddEntry hovered;
        private float messageUntil;

        private Text engineHeading, engineValues, trainValues;
        private Button engineButton;

        internal void Init(RailScreens owner, RailLines worldLines, RollingStockCatalog worldCatalog)
        {
            screens = owner;
            lines = worldLines;
            catalog = worldCatalog;
        }

        public TrainController Train => train;
        /// <summary>The selected car, or null.</summary>
        public RollingStock SelectedCar => selected;

        /// <summary>Chooses the train to show; call <see cref="RTSWindow.Open"/> after.</summary>
        internal void SetTrain(TrainController newTrain, System.Action backTo)
        {
            if (newTrain != train)
            {
                selected = null;
                shown.Clear();
                if (stripScroll != null) stripScroll.horizontalNormalizedPosition = 0f;
                ShowMessage("");
            }
            train = newTrain;
            back = backTo;
            SetBack(back);
            ShowLinePicker(false);
            BuildAddEntries();
            if (IsOpen) RefreshNow();
        }

        #region Build

        protected override void OnBuild()
        {
            float width = ContentSize.x;

            // The line: a button that opens the Line window, or "No line"; "Line..." picks another.
            lineText = StatusLabel(0f);
            lineButton = Skin.TextButton(Content, "", 128f, 22f);
            RTSUISkin.TopLeft((RectTransform)lineButton.transform, 0f, 0f, 128f, 22f);
            lineSwatch = Skin.ColourSwatch(lineButton.transform, Color.white, 12f);
            RTSUISkin.TopLeft((RectTransform)lineSwatch.transform.parent, 6f, 5f, 12f, 12f);
            lineButtonText = lineButton.GetComponentInChildren<Text>();
            lineButtonText.alignment = TextAnchor.MiddleLeft;
            lineButtonText.rectTransform.offsetMin = new Vector2(22f, 0f);
            lineButton.onClick.AddListener(() =>
            {
                if (train != null && train.Line != null)
                    screens.OpenLine(train.Line, () => screens.OpenTrain(train, back));
            });
            linePickButton = Skin.TextButton(Content, "Line...", 58f, 22f);
            RTSUISkin.TopLeft((RectTransform)linePickButton.transform, 132f, 0f, 58f, 22f);
            linePickButton.onClick.AddListener(() => ShowLinePicker(linePicker == null || !linePicker.gameObject.activeSelf));
            stateText = StatusLabel(196f);
            speedText = StatusLabel(330f);
            warningText = StatusLabel(480f);
            warningText.color = RailScreens.WarningColor;
            warningText.fontStyle = FontStyle.Bold;

            BuildStrip(26f, width);

            Text add = Skin.Label(Content, "Add:", 14, FontStyle.Bold, Color.white);
            RTSUISkin.TopLeft(add.rectTransform, 0f, 154f + (AddRowHeight - 20f) * 0.5f, 40f, 20f);
            RectTransform addArea = RTSUISkin.NewRect("Add", Content);
            RTSUISkin.TopLeft(addArea, 44f, 154f, width - 44f, AddRowHeight * 2f + 2f);
            addRows = ScrollList(addArea);

            messageText = Skin.Label(Content, "", 14, FontStyle.Bold, RailScreens.WarningColor);
            RTSUISkin.TopLeft(messageText.rectTransform, 0f, 260f, width, 20f);

            float top = 288f;
            engineHeading = Heading("ENGINE", 0f, top);
            Column("Max speed\nAccel\nBraking\nPower", 12f, top + 24f, 90f);
            engineValues = Column("", 108f, top + 24f, 150f);
            Heading("TRAIN", 330f, top);
            Column("Cars\nLength\nMass\nCapacity\nPower/mass", 342f, top + 24f, 100f);
            trainValues = Column("", 446f, top + 24f, width - 446f);

            engineButton = Skin.TextButton(Content, "Start engine", 140f, 30f);
            RTSUISkin.TopLeft((RectTransform)engineButton.transform, 0f, ContentSize.y - 30f, 140f, 30f);
            engineButton.onClick.AddListener(EngineClicked);

            removeButton = Skin.TextButton(Content, "Remove car", 120f, 30f);
            RTSUISkin.TopLeft((RectTransform)removeButton.transform, 156f, ContentSize.y - 30f, 120f, 30f);
            removeButton.onClick.AddListener(RemoveClicked);

            Button delete = ConfirmButton(Content, "Delete train", 120f, 30f, DeleteClicked);
            RTSUISkin.TopLeft((RectTransform)delete.transform, width - 120f, ContentSize.y - 30f, 120f, 30f);

            // The line picker: over the content under the status row, "No line" then every line.
            linePicker = RTSUISkin.NewRect("Line picker", Content);
            RTSUISkin.TopLeft(linePicker, 0f, 26f, 300f, 240f);
            Skin.Frame(linePicker);
            RectTransform pickArea = RTSUISkin.NewRect("Lines", linePicker);
            RTSUISkin.Stretch(pickArea, 10f);
            linePickerList = ScrollList(pickArea);
            linePicker.gameObject.SetActive(false);

            // The tooltip of a disabled + button: why it is disabled. Last, so it draws on top.
            tooltipText = Skin.Label(Content, "", 14, FontStyle.Bold, RTSUISkin.HighlightColor);
            tooltipText.enabled = false;
        }

        private Text StatusLabel(float x)
        {
            Text label = Skin.Label(Content, "", 14, FontStyle.Normal, Color.white);
            RTSUISkin.TopLeft(label.rectTransform, x, 1f, 140f, 20f);
            return label;
        }

        private Text Heading(string text, float x, float y)
        {
            Text label = Skin.Label(Content, text, 15, FontStyle.Bold, RTSUISkin.HighlightColor);
            RTSUISkin.TopLeft(label.rectTransform, x, y, 300f, 20f);
            return label;
        }

        private Text Column(string text, float x, float y, float width)
        {
            Text label = Skin.Label(Content, text, 14, FontStyle.Normal, Color.white);
            RTSUISkin.TopLeft(label.rectTransform, x, y, width, 110f);
            label.alignment = TextAnchor.UpperLeft;
            label.lineSpacing = 1.15f;
            return label;
        }

        private void BuildStrip(float y, float width)
        {
            RectTransform strip = RTSUISkin.NewRect("Side View", Content);
            RTSUISkin.TopLeft(strip, 0f, y, width, StripHeight);
            Skin.Well(strip);
            stripScroll = strip.gameObject.AddComponent<ScrollRect>();

            RectTransform viewport = RTSUISkin.NewRect("Viewport", strip);
            RTSUISkin.Stretch(viewport, StripInset);
            viewport.gameObject.AddComponent<RectMask2D>();

            stripContent = RTSUISkin.NewRect("Vehicles", viewport);
            stripContent.anchorMin = Vector2.zero;
            stripContent.anchorMax = new Vector2(0f, 1f);
            stripContent.pivot = new Vector2(0f, 0.5f);
            stripContent.offsetMin = stripContent.offsetMax = Vector2.zero;

            RectTransform bar = RTSUISkin.NewRect("Scrollbar", strip);
            bar.anchorMin = Vector2.zero;
            bar.anchorMax = new Vector2(1f, 0f);
            bar.pivot = new Vector2(0.5f, 0f);
            bar.offsetMin = new Vector2(StripInset, StripInset);
            bar.offsetMax = new Vector2(-StripInset, StripInset + 6f);
            stripScroll.horizontalScrollbar = Scrollbar(bar, UnityEngine.UI.Scrollbar.Direction.LeftToRight);
            stripScroll.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            stripScroll.viewport = viewport;
            stripScroll.content = stripContent;
            stripScroll.vertical = false;
            stripScroll.movementType = ScrollRect.MovementType.Clamped;
            stripScroll.scrollSensitivity = 32f;
        }

        /// <summary>The vehicles in consist order, engine first, sitting on a rail.</summary>
        private void RebuildStrip()
        {
            Clear(stripContent);
            outlines.Clear();
            shown.Clear();
            shown.AddRange(train.Vehicles);

            float viewWidth = ContentSize.x - StripInset * 2f;
            float scale = train.Length * PixelsPerTile <= viewWidth ? 1f : 0.5f;
            float total = train.Length * PixelsPerTile * scale;
            stripContent.sizeDelta = new Vector2(Mathf.Max(total, viewWidth), 0f);

            RectTransform rail = RTSUISkin.NewRect("Rail", stripContent);
            rail.anchorMin = Vector2.zero;
            rail.anchorMax = new Vector2(1f, 0f);
            rail.pivot = new Vector2(0.5f, 0f);
            float bottom = 10f + (1f - scale) * ImageHeight * 0.5f; // half-size images sit nearer the middle
            rail.offsetMin = new Vector2(0f, bottom - RailHeight);
            rail.offsetMax = new Vector2(0f, bottom);
            Image railImage = rail.gameObject.AddComponent<Image>();
            railImage.color = new Color(0.08f, 0.08f, 0.1f, 1f);
            railImage.raycastTarget = false;

            float x = 0f;
            for (int i = 0; i < shown.Count; i++)
            {
                RollingStock vehicle = shown[i];
                float width = vehicle.length * PixelsPerTile * scale;
                RectTransform item = RTSUISkin.NewRect("Vehicle " + i, stripContent);
                item.anchorMin = item.anchorMax = item.pivot = Vector2.zero;
                item.anchoredPosition = new Vector2(x, bottom);
                item.sizeDelta = new Vector2(width, ImageHeight * scale);
                x += width;

                Image hit = item.gameObject.AddComponent<Image>();
                hit.color = Color.clear;
                DrawVehicle(item, vehicle, scale);
                GameObject outline = Outline(item);
                outlines.Add(outline);
                outline.SetActive(vehicle == selected);

                if (i == 0) continue; // the engine can't be selected
                var button = item.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(() => Select(vehicle));
            }
        }

        /// <summary>The vehicle's side image filling <paramref name="parent"/>, or a grey box with its name.</summary>
        private void DrawVehicle(RectTransform parent, RollingStock vehicle, float scale)
        {
            RectTransform picture = RTSUISkin.NewRect("Picture", parent);
            if (vehicle.sideImage != null)
            {
                RTSUISkin.Stretch(picture);
                Image image = picture.gameObject.AddComponent<Image>();
                image.sprite = vehicle.sideImage;
                image.raycastTarget = false;
                return;
            }
            picture.anchorMin = Vector2.zero;
            picture.anchorMax = new Vector2(1f, 0f);
            picture.pivot = new Vector2(0.5f, 0f);
            picture.offsetMin = new Vector2(1f, 0f);
            picture.offsetMax = new Vector2(-1f, ImageHeight * scale * 0.5f);
            Image box = picture.gameObject.AddComponent<Image>();
            box.color = new Color(0.45f, 0.45f, 0.47f);
            box.raycastTarget = false;
            Text name = Skin.Label(picture, vehicle.displayName, scale < 1f ? 11 : 14, FontStyle.Bold, Color.white);
            RTSUISkin.Stretch(name.rectTransform);
            name.alignment = TextAnchor.MiddleCenter;
        }

        /// <summary>A yellow frame round a rect.</summary>
        private static GameObject Outline(RectTransform parent)
        {
            RectTransform outline = RTSUISkin.NewRect("Selection", parent);
            RTSUISkin.Stretch(outline);
            for (int side = 0; side < 4; side++)
            {
                RectTransform edge = RTSUISkin.NewRect("Edge", outline);
                bool horizontal = side < 2;
                float at = side % 2;
                edge.anchorMin = horizontal ? new Vector2(0f, at) : new Vector2(at, 0f);
                edge.anchorMax = horizontal ? new Vector2(1f, at) : new Vector2(at, 1f);
                edge.pivot = new Vector2(0.5f, 0.5f);
                if (horizontal) edge.pivot = new Vector2(0.5f, at);
                else edge.pivot = new Vector2(at, 0.5f);
                edge.sizeDelta = horizontal ? new Vector2(0f, 2f) : new Vector2(2f, 0f);
                edge.anchoredPosition = Vector2.zero;
                Image image = edge.gameObject.AddComponent<Image>();
                image.color = new Color(1f, 0.9f, 0.2f);
                image.raycastTarget = false;
            }
            return outline.gameObject;
        }

        /// <summary>One entry per wagon of the catalog: its picture at half size, its name and a + button.</summary>
        private void BuildAddEntries()
        {
            Clear(addRows);
            addEntries.Clear();
            hovered = null;
            if (catalog == null) return;

            RectTransform addRow = null;
            float columnWidth = (ContentSize.x - 44f - 12f) / AddColumns; // 12: the scrollbar and its gap
            foreach (RollingStock prefab in catalog.Wagons)
            {
                if (prefab == null) continue;
                int column = addEntries.Count % AddColumns;
                if (column == 0)
                {
                    addRow = RTSUISkin.NewRect("Row", addRows);
                    addRow.sizeDelta = new Vector2(0f, AddRowHeight);
                }
                float x = column * columnWidth;
                RectTransform picture = RTSUISkin.NewRect("Picture " + prefab.name, addRow);
                float width = prefab.length * PixelsPerTile * 0.5f;
                Cell(picture, x, width, ImageHeight * 0.5f);
                DrawVehicle(picture, prefab, 0.5f);
                x += width + 6f;

                Text name = Skin.Label(addRow, prefab.displayName, 14, FontStyle.Normal, Color.white);
                float nameWidth = Mathf.Ceil(name.preferredWidth);
                Cell(name, x, nameWidth, 20f);
                x += nameWidth + 8f;

                var entry = new AddEntry { prefab = prefab, button = Skin.TextButton(addRow, "+", 32f, 32f) };
                Cell(entry.button, x, 32f, 32f);
                entry.button.onClick.AddListener(() => AddClicked(entry));
                var hover = entry.button.gameObject.AddComponent<RTSHover>();
                hover.Entered = () => { hovered = entry; UpdateTooltip(); };
                hover.Exited = () => { if (hovered == entry) { hovered = null; UpdateTooltip(); } };
                addEntries.Add(entry);
            }
        }

        #endregion

        #region Actions

        private void Select(RollingStock car)
        {
            selected = selected == car ? null : car;
            for (int i = 0; i < outlines.Count && i < shown.Count; i++)
                outlines[i].SetActive(shown[i] == selected);
        }

        private void AddClicked(AddEntry entry)
        {
            if (train == null) return;
            if (!train.CanAddCar(entry.prefab, out string reason)) ShowMessage(reason);
            else
            {
                train.AddCar(entry.prefab);
                GameSound.Play(SoundIds.TrainCouple, train.Engine.transform.position);
            }
            RefreshNow();
        }

        private void RemoveClicked()
        {
            if (train == null) return;
            int index = train.Vehicles.Count - 1; // the selected car, or the last one
            for (int i = 1; i < train.Vehicles.Count; i++)
                if (train.Vehicles[i] == selected) index = i;
            if (!train.CanRemoveCar(index, out string reason)) ShowMessage(reason);
            else
            {
                train.RemoveCar(index);
                GameSound.Play(SoundIds.TrainUncouple, train.Engine.transform.position);
                selected = null;
            }
            RefreshNow();
        }

        private void EngineClicked()
        {
            if (train == null) return;
            if (train.EngineRunning) train.StopEngine();
            else train.StartEngine();
            RefreshNow();
        }

        private void DeleteClicked()
        {
            if (lines != null && train != null) lines.DeleteTrain(train);
            train = null;
            Leave();
        }

        /// <summary>The train is gone: back to the list if it was opened from there, else closed.</summary>
        private void Leave()
        {
            train = null;
            if (back != null) back();
            else Close();
        }

        /// <summary>Shows or hides the line picker: "No line", then every line; a click assigns it.</summary>
        public void ShowLinePicker(bool show)
        {
            if (linePicker == null) return;
            linePicker.gameObject.SetActive(show);
            if (!show) return;
            Clear(linePickerList);
            AddPick("No line", null, 0);
            int i = 1;
            if (lines != null)
                foreach (TrainLine l in lines.Lines) AddPick(l.Name, l, i++);
        }

        private void AddPick(string text, TrainLine l, int index)
        {
            RectTransform row = NewRow(linePickerList, index);
            Button pick = Skin.TextButton(row, text, 260f, 26f);
            Cell(pick, 2f, 260f, 26f);
            if (l != null)
            {
                Image swatch = Skin.ColourSwatch(pick.transform, l.Color, 12f);
                RTSUISkin.TopLeft((RectTransform)swatch.transform.parent, 6f, 7f, 12f, 12f);
            }
            pick.onClick.AddListener(() =>
            {
                if (train != null && lines != null) lines.Assign(train, l);
                ShowLinePicker(false);
                RefreshNow();
            });
        }

        private void ShowMessage(string message)
        {
            if (messageText == null) return;
            // Every non-empty message here is a refusal (adding or removing a car).
            if (!string.IsNullOrEmpty(message)) GameSound.PlayUI(SoundIds.UIRefuse);
            messageText.text = message;
            messageUntil = Time.unscaledTime + MessageSeconds;
        }

        #endregion

        #region Refresh

        private bool TrainGone => train == null || !train.gameObject.activeInHierarchy;

        protected override void Update()
        {
            if (!IsOpen) return;
            if (TrainGone) // e.g. removed with the Engines tool
            {
                Leave();
                return;
            }
            if (messageText.text.Length > 0 && Time.unscaledTime >= messageUntil) messageText.text = "";
            if (!SameVehicles()) RebuildStrip();
            base.Update();
        }

        private bool SameVehicles()
        {
            if (shown.Count != train.Vehicles.Count) return false;
            for (int i = 0; i < shown.Count; i++)
                if (shown[i] != train.Vehicles[i]) return false;
            return true;
        }

        protected override void OnClosed() => hovered = null;

        protected override void Refresh()
        {
            if (TrainGone) return; // Update takes care of it
            Title = train.TrainName;
            if (!SameVehicles()) RebuildStrip();

            TrainLine line = train.Line;
            lineButton.gameObject.SetActive(line != null);
            lineText.gameObject.SetActive(line == null);
            if (line != null)
            {
                lineSwatch.color = line.Color;
                lineButtonText.text = line.Name + "  ▸";
            }
            lineText.text = "No line";
            stateText.text = "State: " + RailScreens.StateText(train);
            stateText.color = train.HasWarning ? RailScreens.WarningColor : Color.white;
            engineButton.GetComponentInChildren<Text>().text = train.EngineRunning ? "Stop engine" : "Start engine";
            speedText.text = $"Speed: {Number(train.Speed, 1)} tiles/s";
            warningText.text = !train.HasWarning ? ""
                : train.State == TrainState.Crashed || train.State == TrainState.Crashing ? "Delete to clear it"
                : train.State == TrainState.Derailed ? "Off the track"
                : train.State == TrainState.NoRoute ? "Can't reach next stop"
                : train.State == TrainState.NoPower ? "No wires over the engine"
                : train.State == TrainState.WaitingAtSignal ? RailScreens.StateText(train)
                : "No stop on this line has track";

            foreach (AddEntry entry in addEntries)
            {
                bool can = train.CanAddCar(entry.prefab, out string reason);
                entry.reason = reason;
                RTSUISkin.SetEnabled(entry.button, can);
            }
            bool crashed = train.State == TrainState.Crashed || train.State == TrainState.Crashing; // it can only be deleted
            RTSUISkin.SetEnabled(engineButton, !crashed);
            RTSUISkin.SetEnabled(removeButton, train.CarCount > 0 && !crashed);
            UpdateTooltip();

            TrainStats stats = train.GetStats();
            engineHeading.text = "ENGINE  " + train.Engine.displayName;
            engineValues.text = $"{Number(stats.MaxSpeed, 1)} tiles/s\n{Number(stats.Acceleration, 1)} tiles/s²\n" +
                                $"{Number(stats.Braking, 1)} tiles/s²\n{Number(stats.Power, 0)} kW";
            string types = "";
            if (stats.CarTypes.Count > 0)
                types = " (" + string.Join(", ", stats.CarTypes.ConvertAll(t => $"{t.name} x{t.count}")) + ")";
            trainValues.text = $"{stats.Cars}{types}\n{Number(stats.Length, 2)} tiles\n" +
                               $"{Number(stats.TotalMass, 0)} t (cargo {Number(stats.CargoMass, 0)} t)\n" +
                               $"{stats.CapacityText}\n{Number(stats.PowerPerTonne, 1)} kW/t";
        }

        private void UpdateTooltip()
        {
            if (tooltipText == null) return;
            bool show = hovered != null && hovered.button != null && !hovered.button.interactable &&
                        !string.IsNullOrEmpty(hovered.reason);
            tooltipText.enabled = show;
            if (!show) return;
            tooltipText.text = hovered.reason;
            // Just above the button.
            var button = (RectTransform)hovered.button.transform;
            Vector3 top = Content.InverseTransformPoint(button.TransformPoint(new Vector3(button.rect.xMin, button.rect.yMax)));
            RectTransform tip = tooltipText.rectTransform;
            tip.anchorMin = tip.anchorMax = new Vector2(0.5f, 0.5f);
            tip.pivot = Vector2.zero;
            tip.sizeDelta = new Vector2(260f, 18f);
            tip.localPosition = new Vector3(top.x, top.y + 2f, 0f);
        }

        private static string Number(float value, int decimals) =>
            value.ToString("F" + decimals, CultureInfo.InvariantCulture);

        #endregion
    }
}
