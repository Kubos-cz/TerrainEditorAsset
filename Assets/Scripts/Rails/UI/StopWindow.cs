using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace TerrainEditor
{
    /// <summary>
    /// One stop (docs/RailNetwork.md section 10): its name, dwell time and the station it is a platform of; "Join
    /// station..." picks another stop in the world to group with it, "Leave station" takes it out. Opened by clicking a
    /// stop sign with no tool on.
    /// </summary>
    [AddComponentMenu("")]
    public class StopWindow : RTSWindow
    {
        protected override Vector2 Size => new Vector2(420f, 260f);

        private RailScreens screens;
        private RailLines lines;
        private TrackStop stop;
        private InputField nameField, dwellField, stationField;
        private Text stationText;
        private Button leaveButton;

        public TrackStop Stop => stop;

        public void Init(RailScreens owner, RailLines worldLines)
        {
            screens = owner;
            lines = worldLines;
        }

        public void SetStop(TrackStop shown)
        {
            stop = shown;
            if (IsOpen) RefreshNow();
        }

        protected override void OnBuild()
        {
            Row("Name", 0f);
            nameField = Skin.InputField(Content, "", 240f, 26f, 15);
            RTSUISkin.TopLeft((RectTransform)nameField.transform, 110f, 0f, 240f, 26f);
            nameField.onEndEdit.AddListener(text => { if (stop != null) stop.Rename(text); RefreshNow(); });

            Row("Dwell (s)", 36f);
            dwellField = Skin.InputField(Content, "", 60f, 26f, 15);
            RTSUISkin.TopLeft((RectTransform)dwellField.transform, 110f, 36f, 60f, 26f);
            dwellField.onEndEdit.AddListener(text =>
            {
                if (stop != null && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float s)) stop.SetDwell(s);
                RefreshNow();
            });

            Row("Station", 72f);
            stationText = Skin.Label(Content, "", 14, FontStyle.Normal, Color.white);
            RTSUISkin.TopLeft(stationText.rectTransform, 110f, 75f, 280f, 20f);
            stationField = Skin.InputField(Content, "", 240f, 26f, 15);
            RTSUISkin.TopLeft((RectTransform)stationField.transform, 110f, 72f, 240f, 26f);
            stationField.onEndEdit.AddListener(text => { if (stop?.Station != null) lines.RenameStation(stop.Station, text); RefreshNow(); });

            Button join = Skin.TextButton(Content, "Join station...", 140f, 28f);
            RTSUISkin.TopLeft((RectTransform)join.transform, 0f, ContentSize.y - 28f, 140f, 28f);
            join.onClick.AddListener(() => { if (stop != null) screens.PickStationPartner(stop); });
            leaveButton = Skin.TextButton(Content, "Leave station", 130f, 28f);
            RTSUISkin.TopLeft((RectTransform)leaveButton.transform, 150f, ContentSize.y - 28f, 130f, 28f);
            leaveButton.onClick.AddListener(() => { lines.Leave(stop); RefreshNow(); });
        }

        private void Row(string text, float y)
        {
            Text label = Skin.Label(Content, text, 14, FontStyle.Bold, Color.white);
            RTSUISkin.TopLeft(label.rectTransform, 0f, y + 3f, 100f, 20f);
        }

        protected override void Refresh()
        {
            if (stop == null) { Close(); return; }
            Title = stop.Name;
            if (!nameField.isFocused) nameField.text = stop.Name;
            if (!dwellField.isFocused) dwellField.text = stop.DwellSeconds.ToString("0.#", CultureInfo.InvariantCulture);
            TrackStation station = stop.Station;
            stationField.gameObject.SetActive(station != null);
            stationText.gameObject.SetActive(station == null);
            stationText.text = "None";
            if (station != null && !stationField.isFocused) stationField.text = station.Name;
            RTSUISkin.SetEnabled(leaveButton, station != null);
        }
    }
}
