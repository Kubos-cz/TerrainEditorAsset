using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TerrainEditor
{
    /// <summary>
    /// A vertical bar of square icon buttons in the top left corner of the screen, in the toolbar's
    /// style. It is its own component rather than a second <see cref="RTSToolbar"/>: the tools find "the" toolbar by
    /// type. Add buttons with <see cref="AddButton"/>; clicks fire <see cref="Clicked"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public class RTSSideBar : MonoBehaviour
    {
        [Tooltip("Gap between the bar and the screen edges, in reference pixels.")]
        [SerializeField, Min(0)] private float screenMargin = 6f;
        [SerializeField, Min(16)] private float buttonSize = 44f;
        // The same sizes as the RTSToolbar's defaults, so the two bars match.
        [SerializeField, Min(0)] private float buttonSpacing = 4f;
        [Tooltip("Space between the frame and the buttons.")]
        [SerializeField, Min(0)] private int framePadding = 10;
        [SerializeField, Min(240)] private float referenceHeight = 720f;
        [SerializeField] private int sortingOrder = 100;

        /// <summary>Fired with the button's id when a button is clicked.</summary>
        public event Action<string> Clicked;

        private sealed class Entry
        {
            public Button button;
            public bool toggle;
        }

        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        private RTSUISkin skin;
        private RectTransform frame;
        private RectTransform column;
        private Text tooltip;

        private void Awake() => Build();

        private void OnDestroy() => skin?.Dispose();

        private void Build()
        {
            if (skin != null) return;
            skin = new RTSUISkin();
            RTSUISkin.EnsureEventSystem();
            Canvas canvas = RTSUISkin.OverlayCanvas("RTS Side Bar Canvas", transform, sortingOrder, referenceHeight);

            frame = RTSUISkin.NewRect("Bar", canvas.transform);
            skin.BarFrame(frame);
            frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0f, 1f);
            frame.anchoredPosition = new Vector2(screenMargin, -screenMargin);
            frame.sizeDelta = new Vector2(buttonSize + framePadding * 2f, framePadding * 2f);

            column = RTSUISkin.NewRect("Buttons", frame);
            column.anchorMin = column.anchorMax = column.pivot = new Vector2(0.5f, 0.5f);
            column.sizeDelta = new Vector2(buttonSize, 0f);
            var layout = column.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = buttonSpacing;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = layout.childControlHeight = false;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;

            tooltip = skin.Label(frame, "", 18, FontStyle.Bold, RTSUISkin.HighlightColor);
            RectTransform tip = tooltip.rectTransform;
            tip.anchorMin = tip.anchorMax = new Vector2(1f, 0.5f);
            tip.pivot = new Vector2(0f, 0.5f);
            tip.sizeDelta = new Vector2(200f, 24f);
            tooltip.enabled = false;
        }

        public Button AddButton(string id, Sprite icon, string tooltipText, bool toggle)
        {
            Build();
            Button button = skin.IconButton(column, icon, buttonSize, "Button " + id);
            entries[id] = new Entry { button = button, toggle = toggle };

            button.onClick.AddListener(() =>
            {
                Clicked?.Invoke(id);
                EventSystem.current?.SetSelectedGameObject(null);
            });
            var hover = button.gameObject.AddComponent<RTSHover>();
            hover.Entered = () => ShowTooltip(button, tooltipText);
            hover.Exited = () => { if (tooltip != null) tooltip.enabled = false; };

            // The frame grows to fit the buttons.
            float height = entries.Count * buttonSize + (entries.Count - 1) * buttonSpacing;
            column.sizeDelta = new Vector2(buttonSize, height);
            frame.sizeDelta = new Vector2(buttonSize + framePadding * 2f, height + framePadding * 2f);
            tooltip.transform.SetAsLastSibling();
            return button;
        }

        /// <summary>Pushes a toggle button in, or lets it out, without firing <see cref="Clicked"/>.</summary>
        public void SetToggled(string id, bool on)
        {
            if (entries.TryGetValue(id, out Entry entry) && entry.toggle) skin.SetPushed(entry.button, on);
        }

        private void ShowTooltip(Button button, string text)
        {
            if (tooltip == null || string.IsNullOrEmpty(text)) return;
            tooltip.text = text;
            Vector3 centre = frame.InverseTransformPoint(
                button.transform.TransformPoint(((RectTransform)button.transform).rect.center));
            tooltip.rectTransform.anchoredPosition = new Vector2(8f, centre.y - frame.rect.center.y);
            tooltip.enabled = true;
        }
    }
}
