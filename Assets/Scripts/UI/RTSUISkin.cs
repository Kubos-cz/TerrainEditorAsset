using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif
using Object = UnityEngine.Object;

namespace TerrainEditor
{
    /// <summary>
    /// The shared look of the game's UI: the procedurally drawn pixel-art sprites (steel frames, bevelled button,
    /// sunken well, separator), the font, and builders for the widgets made of them. Every bar and window creates
    /// one, and calls <see cref="Dispose"/> when it goes away.
    /// </summary>
    public sealed class RTSUISkin : IDisposable
    {
        public static readonly Color DefaultFrameColor = new Color32(104, 110, 120, 255);
        public static readonly Color DefaultButtonColor = new Color32(176, 172, 160, 255);
        public static readonly Color DefaultIconBackColor = new Color32(70, 74, 82, 255);
        /// <summary>The pale yellow of tooltips and headings.</summary>
        public static readonly Color HighlightColor = new Color32(255, 240, 170, 255);

        /// <summary>Size of one "art pixel" of the graphics, in reference pixels.</summary>
        public int PixelScale { get; }
        public Font Font { get; }
        public Sprite FrameSprite { get; }
        public Sprite BarFrameSprite { get; }
        public Sprite ButtonSprite { get; }
        public Sprite PressedSprite { get; }
        public Sprite WellSprite { get; }
        public Sprite SeparatorSprite { get; }

        private readonly List<Object> generated = new List<Object>();

        public RTSUISkin() : this(DefaultFrameColor, DefaultButtonColor, DefaultIconBackColor, 2) { }

        public RTSUISkin(Color frameColor, Color buttonColor, Color iconBackColor, int pixelScale)
        {
            PixelScale = pixelScale;
            Font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            FrameSprite = MakeSprite("RTSToolbarFrame", 16, 6, frameColor, (x, y, s) => DrawFrame(x, y, s, true));
            BarFrameSprite = MakeSprite("RTSBarFrame", 16, 6, frameColor, (x, y, s) => DrawFrame(x, y, s, false));
            ButtonSprite = MakeSprite("RTSToolbarButton", 8, 3, buttonColor, (x, y, s) => Bevel(x, y, s, false));
            PressedSprite = MakeSprite("RTSToolbarButtonPressed", 8, 3, buttonColor, (x, y, s) => Bevel(x, y, s, true));
            WellSprite = MakeSprite("RTSToolbarWell", 6, 2, iconBackColor, DrawWell);
            SeparatorSprite = MakeSprite("RTSToolbarSeparator", 4, 1, frameColor, DrawSeparator);
        }

        public void Dispose()
        {
            foreach (Object o in generated)
                if (o == null) continue;
                else if (Application.isPlaying) Object.Destroy(o);
                else Object.DestroyImmediate(o);
            generated.Clear();
        }

        #region Widgets

        public static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5; // UI
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>Fills the parent, <paramref name="inset"/> in from every side.</summary>
        public static void Stretch(RectTransform rect, float inset = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }

        /// <summary>Places a rect <paramref name="x"/>, <paramref name="y"/> from its parent's top left corner.</summary>
        public static void TopLeft(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        /// <summary>A sliced image of one of the skin's sprites.</summary>
        private Image Sliced(RectTransform rect, Sprite sprite)
        {
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 1f / PixelScale;
            return image;
        }

        /// <summary>The riveted steel frame of a window.</summary>
        public Image Frame(RectTransform rect) => Sliced(rect, FrameSprite);

        /// <summary>The frame of a bar: without the inner groove, which a bar's buttons would mostly cover, leaving
        /// stray lines between them.</summary>
        public Image BarFrame(RectTransform rect) => Sliced(rect, BarFrameSprite);

        /// <summary>A dark sunken well.</summary>
        public Image Well(RectTransform rect) => Sliced(rect, WellSprite);

        /// <summary>A group divider, <paramref name="height"/> high.</summary>
        public RectTransform Separator(Transform parent, float height)
        {
            RectTransform rect = NewRect("Separator", parent);
            rect.sizeDelta = new Vector2(4f * PixelScale, height);
            Sliced(rect, SeparatorSprite).raycastTarget = false;
            return rect;
        }

        private Button Bevelled(RectTransform rect)
        {
            Image face = Sliced(rect, ButtonSprite);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = face;
            button.transition = Selectable.Transition.SpriteSwap;
            button.spriteState = new SpriteState
            {
                pressedSprite = PressedSprite, selectedSprite = ButtonSprite, highlightedSprite = ButtonSprite,
            };
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => GameSound.PlayUI(SoundIds.UIClick));
            return button;
        }

        /// <summary>A bevelled square button with its sunken well and an icon in it (none = a blank well).</summary>
        public Button IconButton(Transform parent, Sprite icon, float size, string name = "Button")
        {
            RectTransform rect = NewRect(name, parent);
            rect.sizeDelta = new Vector2(size, size);
            Button button = Bevelled(rect);

            // Dark sunken well behind the icon, like the old bars.
            RectTransform well = NewRect("Well", rect);
            Stretch(well, 3f * PixelScale);
            Well(well).raycastTarget = false;

            RectTransform content = NewRect("Icon", well);
            Stretch(content, 2f * PixelScale);
            if (icon != null)
            {
                Image image = content.gameObject.AddComponent<Image>();
                image.sprite = icon;
                image.preserveAspect = true;
                image.raycastTarget = false;
            }
            return button;
        }

        /// <summary>The same bevel with a centred label instead of an icon.</summary>
        public Button TextButton(Transform parent, string text, float width, float height)
        {
            RectTransform rect = NewRect("Button " + text, parent);
            rect.sizeDelta = new Vector2(width, height);
            Button button = Bevelled(rect);
            Text label = Label(rect, text, 14, FontStyle.Bold, Color.white);
            Stretch(label.rectTransform);
            label.alignment = TextAnchor.MiddleCenter;
            button.onClick.AddListener(() => EventSystem.current?.SetSelectedGameObject(null)); // keep no keyboard focus
            return button;
        }

        /// <summary>A line of text with a black shadow, like the tooltip.</summary>
        public Text Label(Transform parent, string text, int size, FontStyle style, Color colour)
        {
            RectTransform rect = NewRect("Label", parent);
            Text label = rect.gameObject.AddComponent<Text>();
            label.font = Font;
            label.text = text;
            label.fontSize = size;
            label.fontStyle = style;
            label.color = colour;
            label.alignment = TextAnchor.MiddleLeft;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            var shadow = rect.gameObject.AddComponent<Shadow>();
            shadow.effectColor = Color.black;
            float depth = size >= 16 ? 2f : 1f;
            shadow.effectDistance = new Vector2(depth, -depth);
            return label;
        }

        /// <summary>
        /// A one-line text field in the sunken well, in the bars' font (docs/RailNetwork.md section 8.2). While it has
        /// focus, <see cref="RTSTools.TypingInUI"/> is true and the tools leave the keys alone.
        /// </summary>
        public InputField InputField(Transform parent, string text, float width, float height, int fontSize = 14,
                                     string placeholder = "")
        {
            RectTransform rect = NewRect("Input", parent);
            rect.sizeDelta = new Vector2(width, height);
            Image well = Well(rect);

            RectTransform area = NewRect("Text Area", rect);
            Stretch(area, 3f * PixelScale);
            area.gameObject.AddComponent<RectMask2D>();

            Text hint = Label(area, placeholder, fontSize, FontStyle.Italic, new Color(1f, 1f, 1f, 0.35f));
            Stretch(hint.rectTransform);
            Text label = Label(area, text, fontSize, FontStyle.Normal, Color.white);
            Stretch(label.rectTransform);
            label.supportRichText = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;

            var field = rect.gameObject.AddComponent<InputField>();
            field.textComponent = label;
            field.placeholder = hint;
            field.targetGraphic = well;
            field.lineType = UnityEngine.UI.InputField.LineType.SingleLine;
            field.caretColor = HighlightColor;
            field.customCaretColor = true;
            field.selectionColor = new Color(1f, 0.94f, 0.67f, 0.35f);
            field.navigation = new Navigation { mode = Navigation.Mode.None };
            field.text = text;
            return field;
        }

        /// <summary>A small square of a colour with a black outline, e.g. a line's colour.</summary>
        public Image ColourSwatch(Transform parent, Color colour, float size)
        {
            RectTransform rect = NewRect("Swatch", parent);
            rect.sizeDelta = new Vector2(size, size);
            Image outline = rect.gameObject.AddComponent<Image>();
            outline.color = Color.black;
            outline.raycastTarget = false;
            RectTransform inner = NewRect("Colour", rect);
            Stretch(inner, 2f);
            Image image = inner.gameObject.AddComponent<Image>();
            image.color = colour;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>Keeps a button pushed in (a toggle that is on) or lets it out.</summary>
        public void SetPushed(Button button, bool pushed)
        {
            if (button == null) return;
            Sprite face = pushed ? PressedSprite : ButtonSprite;
            ((Image)button.targetGraphic).sprite = face;
            button.spriteState = new SpriteState
            {
                pressedSprite = PressedSprite,
                selectedSprite = face,
                highlightedSprite = face,
                disabledSprite = face,
            };
        }

        /// <summary>Enables or disables a text button, greying its label.</summary>
        public static void SetEnabled(Button button, bool enabled)
        {
            if (button == null) return;
            button.interactable = enabled;
            Text label = button.GetComponentInChildren<Text>();
            if (label != null) label.color = enabled ? Color.white : new Color(1f, 1f, 1f, 0.35f);
        }

        /// <summary>Makes an EventSystem if the scene has none.</summary>
        public static void EnsureEventSystem()
        {
            if (EventSystem.current != null || Object.FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            go.AddComponent<InputSystemUIInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
        }

        /// <summary>A screen overlay canvas that scales with the screen height, as every bar and window has.</summary>
        public static Canvas OverlayCanvas(string name, Transform parent, int sortingOrder, float referenceHeight)
        {
            var canvasGo = new GameObject(name, typeof(RectTransform));
            canvasGo.transform.SetParent(parent, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            canvas.pixelPerfect = true;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(referenceHeight * 16f / 9f, referenceHeight);
            scaler.matchWidthOrHeight = 1f;
            canvasGo.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        #endregion

        #region Pixel-art sprites

        // All graphics are tiny pixel-art textures, 9-sliced so they stretch without blurring the bevels.

        private Sprite MakeSprite(string name, int size, int border, Color baseColor, Func<int, int, int, Color> shade)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Color f = shade(x, y, size);
                    px[x + y * size] = new Color(Mathf.Clamp01(baseColor.r * f.r), Mathf.Clamp01(baseColor.g * f.g),
                                                 Mathf.Clamp01(baseColor.b * f.b), baseColor.a * f.a);
                }
            tex.SetPixels(px);
            tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                                       SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            sprite.name = name;
            generated.Add(tex);
            generated.Add(sprite);
            return sprite;
        }

        // Shade factors, multiplied into the base colour when the texture is drawn.
        private static readonly Color Light = new Color(1.45f, 1.45f, 1.45f, 1f);
        private static readonly Color Mid = Color.white;
        private static readonly Color Dark = new Color(0.55f, 0.55f, 0.55f, 1f);
        private static readonly Color Black = new Color(0.08f, 0.08f, 0.1f, 1f);

        /// <summary>Steel frame: black outline, raised bevel, an inner groove and a rivet in each corner.</summary>
        private static Color DrawFrame(int x, int y, int s, bool groove)
        {
            int m = s - 1;
            if (x == 0 || y == 0 || x == m || y == m) return Black;

            // Rivets (2x2 with a highlight) in the corners of the frame border.
            if (IsRivet(x, y, 2) || IsRivet(m - x, y, 2) || IsRivet(x, m - y, 2) || IsRivet(m - x, m - y, 2))
            {
                bool topLeftPixel = (x == 2 || x == m - 3) && (y == 3 || y == m - 2);
                return topLeftPixel ? Light : Dark;
            }

            if (x == 1 || y == m - 1) return Light;   // raised: lit from the top left
            if (x == m - 1 || y == 1) return Dark;

            if (!groove) return Mid;

            // Inner groove where the frame meets the face.
            if (x == 5 && y >= 5 && y <= m - 5 || y == m - 5 && x >= 5 && x <= m - 5) return Dark;
            if (x == m - 5 && y >= 5 && y <= m - 5 || y == 5 && x >= 5 && x <= m - 5) return Light;
            return Mid;
        }

        private static bool IsRivet(int x, int y, int at) => (x == at || x == at + 1) && (y == at || y == at + 1);

        /// <summary>Square button: black outline and a 2-pixel bevel, inverted when pressed.</summary>
        private static Color Bevel(int x, int y, int s, bool pressed)
        {
            int m = s - 1;
            if (x == 0 || y == 0 || x == m || y == m) return Black;
            bool topLeft = x <= 2 || y >= m - 2;
            bool bottomRight = x >= m - 2 || y <= 2;
            if (topLeft && !bottomRight) return pressed ? Dark : Light;
            if (bottomRight && !topLeft) return pressed ? Light : Dark;
            if (topLeft && bottomRight) return Mid; // the two diagonal corners
            return pressed ? new Color(0.85f, 0.85f, 0.85f, 1f) : Mid;
        }

        /// <summary>Sunken well behind an icon: dark top-left, light bottom-right.</summary>
        private static Color DrawWell(int x, int y, int s)
        {
            int m = s - 1;
            if (x == 0 || y == m) return Black;
            if (x == m || y == 0) return Light;
            return Mid;
        }

        /// <summary>Vertical groove between button groups.</summary>
        private static Color DrawSeparator(int x, int y, int s)
        {
            if (x == 1) return Dark;
            if (x == 2) return Light;
            return new Color(1f, 1f, 1f, 0f);
        }

        #endregion
    }
}
