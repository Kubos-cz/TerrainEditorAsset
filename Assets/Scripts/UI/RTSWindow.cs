using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TerrainEditor
{
    /// <summary>
    /// A window in the middle of the screen, in the toolbar's style: a steel frame with a title bar (title, optional
    /// Back button, close button) and a content area. It has its own canvas above the bars. Create it with
    /// AddComponent, then call <see cref="Build"/>. While it is open, <see cref="Refresh"/> runs four times a second.
    /// The game keeps running; the tools ignore clicks on it, as on any UI.
    /// </summary>
    public abstract class RTSWindow : MonoBehaviour
    {
        protected const float Padding = 12f;
        protected const float TitleHeight = 30f;
        public const float RowHeight = 32f;
        private const float RefreshInterval = 0.25f;
        private const int SortingOrder = 110;
        private const float ReferenceHeight = 720f;

        private static readonly List<RTSWindow> openWindows = new List<RTSWindow>();

        /// <summary>Fired when the window closes.</summary>
        public event Action<RTSWindow> Closed;

        protected RTSUISkin Skin { get; private set; }
        /// <summary>The area under the title bar.</summary>
        protected RectTransform Content { get; private set; }
        /// <summary>The size of <see cref="Content"/>.</summary>
        protected Vector2 ContentSize =>
            new Vector2(Size.x - Padding * 2f, Size.y - Padding * 2f - TitleHeight - 6f);

        /// <summary>In reference pixels (720 high).</summary>
        protected virtual Vector2 Size => new Vector2(640f, 440f);

        private Canvas canvas;
        private RectTransform frame;
        private Text titleText;
        private Button backButton;
        private Action back;
        private float nextRefresh;

        public bool IsOpen => canvas != null && canvas.gameObject.activeSelf;

        protected string Title
        {
            set { if (titleText != null) titleText.text = value; }
        }

        public void Build(RTSUISkin skin)
        {
            Skin = skin;
            RTSUISkin.EnsureEventSystem();
            canvas = RTSUISkin.OverlayCanvas("Window Canvas", transform, SortingOrder, ReferenceHeight);

            frame = RTSUISkin.NewRect("Frame", canvas.transform);
            skin.Frame(frame); // a raycast target: clicks on the window don't reach the world
            frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 0.5f);
            frame.sizeDelta = Size;

            // Drag the window from anywhere: drags on widgets that don't use them bubble up to the frame.
            frame.gameObject.AddComponent<RTSDragHandle>().Init(frame, canvas);

            titleText = skin.Label(frame, "", 20, FontStyle.Bold, RTSUISkin.HighlightColor);
            titleText.raycastTarget = false;
            RTSUISkin.TopLeft(titleText.rectTransform, Padding + 4f, Padding, Size.x - 160f, TitleHeight);

            Button close = skin.TextButton(frame, "X", TitleHeight, TitleHeight);
            RTSUISkin.TopLeft((RectTransform)close.transform, Size.x - Padding - TitleHeight, Padding, TitleHeight, TitleHeight);
            close.onClick.AddListener(Close);

            backButton = skin.TextButton(frame, "Back", 64f, TitleHeight);
            RTSUISkin.TopLeft((RectTransform)backButton.transform, Size.x - Padding - TitleHeight - 70f, Padding, 64f, TitleHeight);
            backButton.onClick.AddListener(() => back?.Invoke());
            backButton.gameObject.SetActive(false);

            Content = RTSUISkin.NewRect("Content", frame);
            RTSUISkin.TopLeft(Content, Padding, Padding + TitleHeight + 6f, ContentSize.x, ContentSize.y);

            OnBuild();
            canvas.gameObject.SetActive(false);
        }

        /// <summary>Makes the window's widgets under <see cref="Content"/>.</summary>
        protected abstract void OnBuild();

        /// <summary>Brings what the window shows up to date.</summary>
        protected abstract void Refresh();

        protected virtual void OnClosed() { }

        public void Open()
        {
            if (canvas == null) return;
            if (!IsOpen) GameSound.PlayUI(SoundIds.UIWindowOpen);
            canvas.gameObject.SetActive(true);
            openWindows.Remove(this); // the newest window is the topmost
            openWindows.Add(this);
            RefreshNow();
        }

        public void Close()
        {
            if (!IsOpen) return;
            GameSound.PlayUI(SoundIds.UIWindowClose);
            canvas.gameObject.SetActive(false);
            openWindows.Remove(this);
            OnClosed();
            Closed?.Invoke(this);
        }

        protected void RefreshNow()
        {
            nextRefresh = Time.unscaledTime + RefreshInterval;
            Refresh();
        }

        /// <summary>Shows the Back button with an action, or hides it with null.</summary>
        protected void SetBack(Action action)
        {
            back = action;
            if (backButton != null) backButton.gameObject.SetActive(action != null);
        }

        protected virtual void Update()
        {
            if (IsOpen && Time.unscaledTime >= nextRefresh) RefreshNow();
        }

        protected virtual void OnDestroy() => openWindows.Remove(this);

        /// <summary>Closes the window opened last. Returns false if none is open. Used by Esc.</summary>
        public static bool CloseTopmost()
        {
            for (int i = openWindows.Count - 1; i >= 0; i--)
            {
                RTSWindow window = openWindows[i];
                if (window == null) { openWindows.RemoveAt(i); continue; }
                window.Close();
                return true;
            }
            return false;
        }

        /// <summary>Whether an open window covers a screen point, so that OnGUI labels (drawn over all UI) can
        /// leave it alone.</summary>
        public static bool CoversScreenPoint(Vector2 screenPoint)
        {
            foreach (RTSWindow window in openWindows)
                if (window != null && RectTransformUtility.RectangleContainsScreenPoint(window.frame, screenPoint, null))
                    return true;
            return false;
        }

        #region Widgets

        /// <summary>A text button that needs a second click within 3 seconds to act.</summary>
        protected Button ConfirmButton(Transform parent, string text, float width, float height, Action confirmed)
        {
            Button button = Skin.TextButton(parent, text, width, height);
            var confirm = button.gameObject.AddComponent<RTSConfirmButton>();
            confirm.Init(button, text);
            confirm.Confirmed += confirmed;
            return button;
        }

        /// <summary>
        /// A vertically scrolling list with a thin scrollbar, filling <paramref name="area"/>. Returns the content:
        /// add rows to it with <see cref="NewRow"/>.
        /// </summary>
        protected RectTransform ScrollList(RectTransform area)
        {
            const float barWidth = 8f;
            var scroll = area.gameObject.AddComponent<ScrollRect>();

            RectTransform viewport = RTSUISkin.NewRect("Viewport", area);
            RTSUISkin.Stretch(viewport);
            viewport.offsetMax = new Vector2(-barWidth - 4f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear; // catches the mouse wheel between rows

            RectTransform content = RTSUISkin.NewRect("Rows", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 2f;
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            RectTransform bar = RTSUISkin.NewRect("Scrollbar", area);
            bar.anchorMin = new Vector2(1f, 0f);
            bar.anchorMax = Vector2.one;
            bar.pivot = new Vector2(1f, 0.5f);
            bar.sizeDelta = new Vector2(barWidth, 0f);
            scroll.verticalScrollbar = Scrollbar(bar, UnityEngine.UI.Scrollbar.Direction.BottomToTop);
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 24f;
            return content;
        }

        /// <summary>A thin scrollbar filling <paramref name="rect"/>.</summary>
        protected static Scrollbar Scrollbar(RectTransform rect, Scrollbar.Direction direction)
        {
            rect.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f);
            RectTransform handle = RTSUISkin.NewRect("Handle", rect);
            RTSUISkin.Stretch(handle);
            Image image = handle.gameObject.AddComponent<Image>();
            image.color = new Color32(176, 172, 160, 255);

            var scrollbar = rect.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = image;
            scrollbar.direction = direction;
            scrollbar.navigation = new Navigation { mode = Navigation.Mode.None };
            return scrollbar;
        }

        /// <summary>A list row, 32 high, with a faint background. Place its cells with <see cref="Cell"/>.</summary>
        protected static RectTransform NewRow(RectTransform list, int index)
        {
            RectTransform row = RTSUISkin.NewRect("Row", list);
            row.sizeDelta = new Vector2(0f, RowHeight);
            Image back = row.gameObject.AddComponent<Image>();
            back.color = new Color(0f, 0f, 0f, index % 2 == 0 ? 0.28f : 0.16f);
            back.raycastTarget = false;
            return row;
        }

        /// <summary>Places a widget in a row, <paramref name="x"/> from its left edge, vertically centred.</summary>
        protected static void Cell(Component widget, float x, float width, float height)
        {
            var rect = (RectTransform)widget.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(x, 0f);
            rect.sizeDelta = new Vector2(width, height);
        }

        /// <summary>A label cell in a row.</summary>
        protected Text TextCell(Transform row, string text, float x, float width, Color colour, FontStyle style = FontStyle.Normal)
        {
            Text label = Skin.Label(row, text, 14, style, colour);
            Cell(label, x, width, 20f);
            return label;
        }

        /// <summary>Removes the children of a rect at once.</summary>
        protected static void Clear(RectTransform rect)
        {
            for (int i = rect.childCount - 1; i >= 0; i--)
            {
                GameObject child = rect.GetChild(i).gameObject;
                child.SetActive(false);
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child); // a window built outside Play mode (the self-test)
            }
        }

        #endregion
    }

    /// <summary>Drags a window's frame by its title bar, keeping it on screen.</summary>
    public class RTSDragHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IPointerDownHandler
    {
        private RectTransform frame;
        private Canvas canvas;

        public void Init(RectTransform target, Canvas owner)
        {
            frame = target;
            canvas = owner;
        }

        public void OnPointerDown(PointerEventData e) => frame.SetAsLastSibling();

        public void OnBeginDrag(PointerEventData e) { }

        public void OnDrag(PointerEventData e)
        {
            if (frame == null || canvas == null) return;
            Vector2 position = frame.anchoredPosition + e.delta / canvas.scaleFactor;
            // Keep the whole frame on screen (or centred, if it is bigger than the screen).
            Vector2 room = (((RectTransform)canvas.transform).rect.size - frame.rect.size) * 0.5f;
            position.x = Mathf.Clamp(position.x, -Mathf.Max(0f, room.x), Mathf.Max(0f, room.x));
            position.y = Mathf.Clamp(position.y, -Mathf.Max(0f, room.y), Mathf.Max(0f, room.y));
            frame.anchoredPosition = position;
        }
    }
}
