using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TerrainEditor
{
    /// <summary>The Trains list: every active train, with Open and Delete buttons.</summary>
    [AddComponentMenu("")]
    public class TrainListWindow : RTSWindow
    {
        private const float HeaderHeight = 20f;
        private const float NameX = 8f, LineX = 92f, StateX = 268f, CarsX = 400f, OpenX = 446f, DeleteX = 522f;

        private sealed class Row
        {
            public TrainController train;
            public Text lineName, state, cars;
            public Image swatch;
        }

        private RailScreens screens;
        private RailLines lines;
        private RectTransform list;
        private Text empty;
        private readonly List<Row> rows = new List<Row>();

        internal void Init(RailScreens owner, RailLines worldLines)
        {
            screens = owner;
            lines = worldLines;
        }

        protected override void OnBuild()
        {
            foreach (var (text, x) in new[] { ("Name", NameX), ("Line", LineX), ("State", StateX), ("Cars", CarsX) })
            {
                Text header = Skin.Label(Content, text, 13, FontStyle.Bold, RTSUISkin.HighlightColor);
                RTSUISkin.TopLeft(header.rectTransform, x, 0f, 80f, HeaderHeight);
            }

            RectTransform area = RTSUISkin.NewRect("List", Content);
            RTSUISkin.TopLeft(area, 0f, HeaderHeight + 2f, ContentSize.x, ContentSize.y - HeaderHeight - 2f);
            list = ScrollList(area);

            empty = Skin.Label(Content, "No trains. Place one with the Engines tool (Y).", 15, FontStyle.Normal, Color.white);
            RTSUISkin.Stretch(empty.rectTransform);
            empty.alignment = TextAnchor.MiddleCenter;
        }

        protected override void Refresh()
        {
            if (!SameTrains()) Rebuild();
            Title = $"Trains ({rows.Count})";
            empty.enabled = rows.Count == 0;
            foreach (Row row in rows)
            {
                TrainController train = row.train;
                TrainLine line = train.Line;
                row.swatch.transform.parent.gameObject.SetActive(line != null);
                if (line != null) row.swatch.color = line.Color;
                row.lineName.text = line != null ? line.Name : "No line";
                row.lineName.rectTransform.anchoredPosition = new Vector2(line != null ? LineX + 20f : LineX, 0f);
                row.state.text = RailScreens.StateText(train);
                row.state.color = train.HasWarning ? RailScreens.WarningColor : Color.white;
                row.cars.text = train.CarCount.ToString();
            }
        }

        private bool SameTrains()
        {
            if (rows.Count != TrainController.All.Count) return false;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].train == null || rows[i].train != TrainController.All[i]) return false;
            return true;
        }

        // TrainController.All is in the order the trains were made.
        private void Rebuild()
        {
            Clear(list);
            rows.Clear();
            foreach (TrainController train in TrainController.All)
            {
                RectTransform rect = NewRow(list, rows.Count);
                var row = new Row { train = train };
                TextCell(rect, train.TrainName, NameX, 80f, Color.white, FontStyle.Bold);
                row.swatch = Skin.ColourSwatch(rect, Color.white, 14f);
                Cell(row.swatch.transform.parent, LineX, 14f, 14f);
                row.lineName = TextCell(rect, "", LineX + 20f, 140f, Color.white);
                row.state = TextCell(rect, "", StateX, 125f, Color.white);
                row.cars = TextCell(rect, "", CarsX, 36f, Color.white);

                Button open = Skin.TextButton(rect, "Open", 68f, 26f);
                Cell(open, OpenX, 68f, 26f);
                open.onClick.AddListener(() => screens.OpenTrain(train, true));
                Button delete = ConfirmButton(rect, "Delete", 68f, 26f, () =>
                {
                    if (lines != null) lines.DeleteTrain(train);
                    RefreshNow();
                });
                Cell(delete, DeleteX, 68f, 26f);
                rows.Add(row);
            }
        }
    }
}
