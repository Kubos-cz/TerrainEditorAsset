using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TerrainEditor
{
    /// <summary>
    /// The Lines list (docs/RailNetwork.md section 8.1): every line with its colour, name (a red "!" when a leg has no
    /// route), type, stops and trains, Open and Delete; New line above the list makes "Line N" and starts picking its
    /// stops.
    /// </summary>
    [AddComponentMenu("")]
    public class LineListWindow : RTSWindow
    {
        private const float HeaderTop = 34f, HeaderHeight = 20f;
        private const float SwatchX = 8f, NameX = 30f, TypeX = 220f, StopsX = 340f, TrainsX = 396f, OpenX = 452f, DeleteX = 516f;

        private sealed class Row
        {
            public TrainLine line;
            public Text name, type, stops, trains;
            public Image swatch;
        }

        private RailScreens screens;
        private RailLines lines;
        private RailNetwork network;
        private RectTransform list;
        private Text empty;
        private readonly List<Row> rows = new List<Row>();

        internal void Init(RailScreens owner, RailLines worldLines, RailNetwork worldNetwork)
        {
            screens = owner;
            lines = worldLines;
            network = worldNetwork;
        }

        protected override void OnBuild()
        {
            Button create = Skin.TextButton(Content, "New line", 110f, 28f);
            RTSUISkin.TopLeft((RectTransform)create.transform, 0f, 0f, 110f, 28f);
            create.onClick.AddListener(() => screens.NewLine());

            foreach (var (text, x) in new[] { ("Name", NameX), ("Type", TypeX), ("Stops", StopsX), ("Trains", TrainsX) })
            {
                Text header = Skin.Label(Content, text, 13, FontStyle.Bold, RTSUISkin.HighlightColor);
                RTSUISkin.TopLeft(header.rectTransform, x, HeaderTop, 80f, HeaderHeight);
            }

            RectTransform area = RTSUISkin.NewRect("List", Content);
            float top = HeaderTop + HeaderHeight + 2f;
            RTSUISkin.TopLeft(area, 0f, top, ContentSize.x, ContentSize.y - top);
            list = ScrollList(area);

            empty = Skin.Label(area, "No lines yet. Make one with New line.", 15, FontStyle.Normal, Color.white);
            RTSUISkin.Stretch(empty.rectTransform);
            empty.alignment = TextAnchor.MiddleCenter;
        }

        protected override void Refresh()
        {
            if (!SameLines()) Rebuild();
            Title = $"Lines ({rows.Count})";
            empty.enabled = rows.Count == 0;
            foreach (Row row in rows)
            {
                bool broken = false;
                if (network != null)
                    foreach (LineLeg leg in lines.GetLegs(row.line, network)) broken |= leg.NoRoute;
                row.name.text = broken ? row.line.Name + "  <color=#ff7361>!</color>" : row.line.Name;
                row.swatch.color = row.line.Color;
                row.type.text = row.line.Kind == LineKind.Loop ? "Loop" : "Back and forth";
                row.stops.text = (row.line.Stops?.Count ?? 0).ToString();
                row.trains.text = lines.TrainCount(row.line).ToString();
            }
        }

        private bool SameLines()
        {
            int count = lines != null ? lines.Lines.Count : 0;
            if (rows.Count != count) return false;
            for (int i = 0; i < count; i++)
                if (rows[i].line != lines.Lines[i]) return false;
            return true;
        }

        private void Rebuild()
        {
            Clear(list);
            rows.Clear();
            if (lines == null) return;
            foreach (TrainLine line in lines.Lines)
            {
                RectTransform rect = NewRow(list, rows.Count);
                var row = new Row { line = line };
                row.swatch = Skin.ColourSwatch(rect, line.Color, 16f);
                Cell(row.swatch.transform.parent, SwatchX, 16f, 16f);
                row.name = TextCell(rect, line.Name, NameX, 185f, Color.white, FontStyle.Bold);
                row.name.supportRichText = true;
                row.type = TextCell(rect, "", TypeX, 115f, Color.white);
                row.stops = TextCell(rect, "", StopsX, 50f, Color.white);
                row.trains = TextCell(rect, "", TrainsX, 50f, Color.white);
                Button open = Skin.TextButton(rect, "Open", 58f, 26f);
                Cell(open, OpenX, 58f, 26f);
                open.onClick.AddListener(() => screens.OpenLine(line, screens.OpenLineList));
                Button delete = ConfirmButton(rect, "Delete", 68f, 26f, () =>
                {
                    lines.Remove(line); // its trains go back to shuttling
                    RefreshNow();
                });
                Cell(delete, DeleteX, 68f, 26f);
                rows.Add(row);
            }
        }
    }
}
