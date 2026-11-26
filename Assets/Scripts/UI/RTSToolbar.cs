using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace TerrainEditor
{
    /// <summary>One button on the <see cref="RTSToolbar"/>.</summary>
    [Serializable]
    public class RTSToolbarIcon
    {
        [Tooltip("Name other scripts use to find this icon.")]
        public string id = "Tool";
        [Tooltip("Picture on the button. If empty, the button is a blank placeholder.")]
        public Sprite icon;
        [Tooltip("Text shown above the bar while the mouse is over the button.")]
        public string tooltip = "Tool";
        [Tooltip("Draw a divider before this button, to group buttons.")]
        public bool separatorBefore;
        public bool interactable = true;
        [Tooltip("On/off button: stays pressed in while on.")]
        public bool toggle;
        [Tooltip("Current state of a toggle button.")]
        public bool isOn;
        [Tooltip("Called when the button is clicked.")]
        public UnityEvent onClick = new UnityEvent();
    }

    /// <summary>
    /// Old-school RTS toolbar along the bottom of the screen: a riveted steel frame holding a row of square,
    /// bevelled icon buttons, split into groups by dividers.
    ///
    /// Holds the list of icons (<see cref="Icons"/>). The UI is built in code when the game starts, including
    /// its own canvas and, if the scene has none, an EventSystem. The frame and button graphics are drawn
    /// procedurally as pixel art, so no image assets are needed except the icons themselves.
    /// Change the list from code with <see cref="AddIcon"/>, <see cref="RemoveIcon"/> or by editing
    /// <see cref="Icons"/> and calling <see cref="Rebuild"/>.
    ///
    /// A second, smaller row of buttons (the "sub bar") can be opened above any button with
    /// <see cref="ShowSubBar"/>, e.g. the brush's Ground / Water modes. Its clicks fire <see cref="SubIconClicked"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public class RTSToolbar : MonoBehaviour
    {
        public enum BarAlignment { Left, Center, Right, Stretch }

        /// <summary>Default icon of the terrain brush button (used when the component is added or reset).</summary>
        public const string BrushIconPath = "Assets/Textures/Icons/Icon_Excavator.png";

        /// <summary>Default icon of the object placer (decorations) button.</summary>
        public const string PlaceIconPath = "Assets/Textures/Icons/Icon_Box.png";

        [SerializeField] private List<RTSToolbarIcon> icons = DefaultIcons(null);

        /// <summary>The brush and decoration placer on/off buttons followed by blank placeholder buttons in groups.</summary>
        private static List<RTSToolbarIcon> DefaultIcons(Sprite brushIcon, Sprite placeIcon = null) => new List<RTSToolbarIcon>
        {
            new RTSToolbarIcon { id = "brush", icon = brushIcon, tooltip = "Terrain Brush (B)", toggle = true },
            new RTSToolbarIcon { id = "place", icon = placeIcon, tooltip = "Decorations (P)", toggle = true },
            new RTSToolbarIcon { id = "empty2", tooltip = "" },
            new RTSToolbarIcon { id = "empty3", tooltip = "", separatorBefore = true },
            new RTSToolbarIcon { id = "empty4", tooltip = "" },
            new RTSToolbarIcon { id = "empty5", tooltip = "", separatorBefore = true },
            new RTSToolbarIcon { id = "empty6", tooltip = "" },
            new RTSToolbarIcon { id = "empty7", tooltip = "", separatorBefore = true },
        };

#if UNITY_EDITOR
        private void Reset()
        {
            icons = DefaultIcons(UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(BrushIconPath),
                                 UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(PlaceIconPath));
        }
#endif

        [Header("Layout")]
        [SerializeField] private BarAlignment alignment = BarAlignment.Center;
        [Tooltip("Gap between the bar and the screen edges, in reference pixels.")]
        [SerializeField, Min(0)] private float screenMargin = 6f;
        [Tooltip("Size of one button, in reference pixels.")]
        [SerializeField, Min(16)] private float buttonSize = 44f;
        [SerializeField, Min(0)] private float buttonSpacing = 4f;
        [Tooltip("Space between the frame and the buttons.")]
        [SerializeField, Min(0)] private int framePadding = 10;
        [Tooltip("Screen height the sizes above are designed for. The bar scales with the screen.")]
        [SerializeField, Min(240)] private float referenceHeight = 720f;
        [Tooltip("Size of one 'art pixel' of the frame and button graphics, in reference pixels.")]
        [SerializeField, Range(1, 4)] private int pixelScale = 2;

        [Header("Colours")]
        [SerializeField] private Color frameColor = new Color32(104, 110, 120, 255);
        [SerializeField] private Color buttonColor = new Color32(176, 172, 160, 255);
        [SerializeField] private Color iconBackColor = new Color32(70, 74, 82, 255);
        [SerializeField] private Color tooltipColor = new Color32(255, 240, 170, 255);

        [Tooltip("Sorting order of the toolbar canvas.")]
        [SerializeField] private int sortingOrder = 100;

        /// <summary>Fired with the icon's index when any button is clicked (after the icon's own onClick).</summary>
        public event Action<int, RTSToolbarIcon> IconClicked;

        /// <summary>Fired when a sub bar button is clicked: (id of the button the sub bar belongs to, clicked icon).</summary>
        public event Action<string, RTSToolbarIcon> SubIconClicked;

        /// <summary>The icons on the bar. Call <see cref="Rebuild"/> after changing the list directly.</summary>
        public List<RTSToolbarIcon> Icons => icons;

        /// <summary>The bar's frame, for placing other UI relative to it.</summary>
        public RectTransform BarRect => bar;

        private Canvas canvas;
        private RectTransform bar;
        private RectTransform row;
        private Text tooltipText;
        private readonly List<Button> buttons = new List<Button>();

        // Sub bar: a second, smaller frame floating above the button it belongs to.
        private RectTransform subBar;
        private RectTransform subRow;
        private string subOwnerId;
        private readonly List<RTSToolbarIcon> subIcons = new List<RTSToolbarIcon>();
        private readonly List<Button> subButtons = new List<Button>();
        private readonly List<UnityEngine.Object> generated = new List<UnityEngine.Object>();
        private Sprite frameSprite, buttonSprite, pressedSprite, wellSprite, separatorSprite;
        private Font font;

        #region Public API

        public int Count => icons.Count;

        public int IndexOf(string id) => icons.FindIndex(i => i.id == id);

        public RTSToolbarIcon Get(string id)
        {
            int i = IndexOf(id);
            return i >= 0 ? icons[i] : null;
        }

        public RTSToolbarIcon AddIcon(string id, Sprite icon, string tooltip, UnityAction onClick = null,
                                      bool separatorBefore = false)
        {
            var item = new RTSToolbarIcon { id = id, icon = icon, tooltip = tooltip, separatorBefore = separatorBefore };
            if (onClick != null) item.onClick.AddListener(onClick);
            icons.Add(item);
            Rebuild();
            return item;
        }

        public bool RemoveIcon(string id)
        {
            int i = IndexOf(id);
            if (i < 0) return false;
            icons.RemoveAt(i);
            Rebuild();
            return true;
        }

        /// <summary>Sets a toggle button's on/off state without firing its click events.</summary>
        public void SetToggled(string id, bool on)
        {
            int i = IndexOf(id);
            if (i < 0) return;
            icons[i].isOn = on;
            UpdateToggleVisual(i);
        }

        public bool IsToggled(string id)
        {
            int i = IndexOf(id);
            return i >= 0 && icons[i].isOn;
        }

        public void SetInteractable(string id, bool value)
        {
            int i = IndexOf(id);
            if (i < 0) return;
            icons[i].interactable = value;
            if (i < buttons.Count && buttons[i] != null) buttons[i].interactable = value;
        }

        /// <summary>
        /// Opens a second row of buttons above the button <paramref name="ownerId"/> (replacing any open sub bar).
        /// Toggle icons in it behave like radio buttons only if the caller sets them with <see cref="SetSubToggled"/>.
        /// </summary>
        public void ShowSubBar(string ownerId, IList<RTSToolbarIcon> items)
        {
            if (bar == null) return;
            if (subBar == null) BuildSubBar();
            subOwnerId = ownerId;
            subIcons.Clear();
            subIcons.AddRange(items);

            for (int i = subRow.childCount - 1; i >= 0; i--)
                Destroy(subRow.GetChild(i).gameObject);
            subButtons.Clear();
            for (int i = 0; i < subIcons.Count; i++)
            {
                if (subIcons[i].separatorBefore && i > 0) CreateSeparator(subRow);
                int index = i;
                Button b = BuildButton(subIcons[i], subRow, "Sub " + subIcons[i].id);
                b.onClick.AddListener(() => OnSubButtonClicked(index));
                b.gameObject.AddComponent<RTSToolbarButton>().Init(this, index, true);
                subButtons.Add(b);
                ApplyToggleVisual(b, subIcons[i]);
            }
            subBar.gameObject.SetActive(true);
            PositionSubBar();
        }

        /// <summary>Closes the sub bar.</summary>
        public void HideSubBar()
        {
            subOwnerId = null;
            if (subBar != null) subBar.gameObject.SetActive(false);
            PlaceTooltip();
            HideTooltip();
        }

        /// <summary>Id of the button whose sub bar is open, or null.</summary>
        public string SubBarOwner => subBar != null && subBar.gameObject.activeSelf ? subOwnerId : null;

        /// <summary>Sets a sub bar toggle's on/off state without firing click events.</summary>
        public void SetSubToggled(string id, bool on)
        {
            for (int i = 0; i < subIcons.Count; i++)
            {
                if (subIcons[i].id != id) continue;
                subIcons[i].isOn = on;
                if (i < subButtons.Count) ApplyToggleVisual(subButtons[i], subIcons[i]);
            }
        }

        /// <summary>Rebuilds the buttons from <see cref="Icons"/>.</summary>
        public void Rebuild()
        {
            if (row == null) return;
            for (int i = row.childCount - 1; i >= 0; i--)
                Destroy(row.GetChild(i).gameObject);
            buttons.Clear();
            for (int i = 0; i < icons.Count; i++)
            {
                if (icons[i].separatorBefore && i > 0) CreateSeparator();
                CreateButton(i);
            }
            HideTooltip();
        }

        #endregion

        #region Build

        private void Awake()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            CreateSprites();
            EnsureEventSystem();
            BuildBar();
            Rebuild();
        }

        private void LateUpdate()
        {
            if (subBar != null && subBar.gameObject.activeSelf) PositionSubBar();
        }

        private void OnDestroy()
        {
            foreach (UnityEngine.Object o in generated)
                if (o != null) Destroy(o);
            generated.Clear();
        }

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            go.AddComponent<InputSystemUIInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
        }

        private void BuildBar()
        {
            // Own overlay canvas, scaled with the screen height so the bar keeps its chunky proportions.
            var canvasGo = new GameObject("RTS Toolbar Canvas", typeof(RectTransform));
            canvasGo.transform.SetParent(transform, false);
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            canvas.pixelPerfect = true;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(referenceHeight * 16f / 9f, referenceHeight);
            scaler.matchWidthOrHeight = 1f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // Frame.
            bar = NewRect("Bar", canvasGo.transform);
            Image frame = bar.gameObject.AddComponent<Image>();
            frame.sprite = frameSprite;
            frame.type = Image.Type.Sliced;
            frame.pixelsPerUnitMultiplier = 1f / pixelScale;

            float height = buttonSize + framePadding * 2f;
            switch (alignment)
            {
                case BarAlignment.Left: SetAnchors(bar, 0f, 0f, new Vector2(0f, 0f)); break;
                case BarAlignment.Right: SetAnchors(bar, 1f, 1f, new Vector2(1f, 0f)); break;
                case BarAlignment.Stretch: SetAnchors(bar, 0f, 1f, new Vector2(0.5f, 0f)); break;
                default: SetAnchors(bar, 0.5f, 0.5f, new Vector2(0.5f, 0f)); break;
            }
            float x = alignment == BarAlignment.Left ? screenMargin : alignment == BarAlignment.Right ? -screenMargin : 0f;
            bar.anchoredPosition = new Vector2(x, screenMargin);
            if (alignment == BarAlignment.Stretch)
                bar.sizeDelta = new Vector2(-screenMargin * 2f, height);
            else
                bar.sizeDelta = new Vector2(0f, height);

            // Row of buttons; the bar grows to fit it unless it is stretched.
            row = NewRect("Buttons", bar);
            row.anchorMin = row.anchorMax = new Vector2(alignment == BarAlignment.Stretch ? 0f : 0.5f, 0.5f);
            row.pivot = new Vector2(alignment == BarAlignment.Stretch ? 0f : 0.5f, 0.5f);
            row.anchoredPosition = new Vector2(alignment == BarAlignment.Stretch ? framePadding : 0f, 0f);
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = buttonSpacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = false;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            var fitter = row.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            if (alignment != BarAlignment.Stretch)
                bar.gameObject.AddComponent<RTSToolbarFit>().Init(row, framePadding);

            // Tooltip, sitting just above the bar.
            var tipRect = NewRect("Tooltip", bar);
            tipRect.anchorMin = tipRect.anchorMax = new Vector2(0.5f, 1f);
            tipRect.pivot = new Vector2(0.5f, 0f);
            tipRect.anchoredPosition = new Vector2(0f, 4f);
            tipRect.sizeDelta = new Vector2(400f, 24f);
            tooltipText = tipRect.gameObject.AddComponent<Text>();
            tooltipText.font = font;
            tooltipText.fontSize = 18;
            tooltipText.fontStyle = FontStyle.Bold;
            tooltipText.alignment = TextAnchor.LowerCenter;
            tooltipText.color = tooltipColor;
            tooltipText.raycastTarget = false;
            var shadow = tipRect.gameObject.AddComponent<Shadow>();
            shadow.effectColor = Color.black;
            shadow.effectDistance = new Vector2(2f, -2f);
            HideTooltip();
        }

        private Button CreateButton(int index)
        {
            RTSToolbarIcon item = icons[index];
            Button button = BuildButton(item, row, "Button " + (string.IsNullOrEmpty(item.id) ? index.ToString() : item.id));
            button.onClick.AddListener(() => OnButtonClicked(index));
            button.gameObject.AddComponent<RTSToolbarButton>().Init(this, index);
            buttons.Add(button);
            UpdateToggleVisual(index);
            return button;
        }

        /// <summary>One bevelled square button with its sunken icon well, under <paramref name="parent"/>.</summary>
        private Button BuildButton(RTSToolbarIcon item, RectTransform parent, string name)
        {
            RectTransform rt = NewRect(name, parent);
            rt.sizeDelta = new Vector2(buttonSize, buttonSize);

            Image face = rt.gameObject.AddComponent<Image>();
            face.sprite = buttonSprite;
            face.type = Image.Type.Sliced;
            face.pixelsPerUnitMultiplier = 1f / pixelScale;

            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = face;
            button.transition = Selectable.Transition.SpriteSwap;
            button.spriteState = new SpriteState { pressedSprite = pressedSprite, selectedSprite = buttonSprite, highlightedSprite = buttonSprite };
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.interactable = item.interactable;

            // Dark sunken well behind the icon, like the old bars.
            float inset = 3f * pixelScale;
            RectTransform well = NewRect("Well", rt);
            Stretch(well, inset);
            Image wellImage = well.gameObject.AddComponent<Image>();
            wellImage.sprite = wellSprite;
            wellImage.type = Image.Type.Sliced;
            wellImage.pixelsPerUnitMultiplier = 1f / pixelScale;
            wellImage.raycastTarget = false;

            RectTransform content = NewRect("Icon", well);
            Stretch(content, 2f * pixelScale);
            if (item.icon != null)
            {
                Image img = content.gameObject.AddComponent<Image>();
                img.sprite = item.icon;
                img.preserveAspect = true;
                img.raycastTarget = false;
            }
            // No icon: a blank placeholder button (just the empty well).
            return button;
        }

        /// <summary>The sub bar's frame and row (built once, on first use).</summary>
        private void BuildSubBar()
        {
            subBar = NewRect("SubBar", bar);
            Image frame = subBar.gameObject.AddComponent<Image>();
            frame.sprite = frameSprite;
            frame.type = Image.Type.Sliced;
            frame.pixelsPerUnitMultiplier = 1f / pixelScale;
            subBar.anchorMin = subBar.anchorMax = new Vector2(0f, 1f);
            subBar.pivot = new Vector2(0.5f, 0f);
            subBar.sizeDelta = new Vector2(0f, buttonSize + framePadding * 2f);

            subRow = NewRect("Buttons", subBar);
            subRow.anchorMin = subRow.anchorMax = subRow.pivot = new Vector2(0.5f, 0.5f);
            var layout = subRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = buttonSpacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = false;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            var fitter = subRow.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            subBar.gameObject.AddComponent<RTSToolbarFit>().Init(subRow, framePadding);
            subBar.gameObject.SetActive(false);
            if (tooltipText != null) tooltipText.transform.SetAsLastSibling(); // tooltip stays on top
        }

        /// <summary>The tooltip sits above the main bar, or above the sub bar while it is open.</summary>
        private void PlaceTooltip()
        {
            if (tooltipText == null) return;
            bool subOpen = subBar != null && subBar.gameObject.activeSelf;
            float y = subOpen ? subBar.sizeDelta.y - pixelScale * 2f + 4f : 4f;
            tooltipText.rectTransform.anchoredPosition = new Vector2(0f, y);
        }

        /// <summary>Centres the sub bar over its owner button, kept on screen, sitting on top of the main bar.</summary>
        private void PositionSubBar()
        {
            int i = IndexOf(subOwnerId);
            float x = bar.rect.width * 0.5f;
            if (i >= 0 && i < buttons.Count && buttons[i] != null)
            {
                var owner = (RectTransform)buttons[i].transform;
                Vector3 local = bar.InverseTransformPoint(owner.TransformPoint(owner.rect.center));
                x = local.x - bar.rect.xMin;
            }

            // Keep it inside the screen.
            var canvasRect = (RectTransform)canvas.transform;
            float half = subBar.sizeDelta.x * 0.5f;
            float barLeftInCanvas = canvasRect.InverseTransformPoint(bar.TransformPoint(new Vector3(bar.rect.xMin, 0f))).x
                                    - canvasRect.rect.xMin;
            float minX = screenMargin + half - barLeftInCanvas;
            float maxX = canvasRect.rect.width - screenMargin - half - barLeftInCanvas;
            if (minX <= maxX) x = Mathf.Clamp(x, minX, maxX);

            subBar.anchoredPosition = new Vector2(x, -pixelScale * 2f); // overlap the frame's top edge slightly
            PlaceTooltip();
        }

        private void OnSubButtonClicked(int index)
        {
            if (index < 0 || index >= subIcons.Count) return;
            RTSToolbarIcon item = subIcons[index];
            if (item.toggle)
            {
                item.isOn = !item.isOn;
                if (index < subButtons.Count) ApplyToggleVisual(subButtons[index], item);
            }
            item.onClick?.Invoke();
            SubIconClicked?.Invoke(subOwnerId, item);
            EventSystem.current?.SetSelectedGameObject(null);
        }

        private void CreateSeparator() => CreateSeparator(row);

        private void CreateSeparator(RectTransform parent)
        {
            RectTransform rt = NewRect("Separator", parent);
            rt.sizeDelta = new Vector2(4f * pixelScale, buttonSize);
            Image img = rt.gameObject.AddComponent<Image>();
            img.sprite = separatorSprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f / pixelScale;
            img.raycastTarget = false;
        }

        private void OnButtonClicked(int index)
        {
            if (index < 0 || index >= icons.Count) return;
            RTSToolbarIcon item = icons[index];
            if (item.toggle)
            {
                item.isOn = !item.isOn;
                UpdateToggleVisual(index);
            }
            item.onClick?.Invoke();
            IconClicked?.Invoke(index, item);
            EventSystem.current?.SetSelectedGameObject(null); // don't keep keyboard focus on the bar
        }

        /// <summary>A toggle that is on stays pressed in.</summary>
        private void UpdateToggleVisual(int index)
        {
            if (index < 0 || index >= buttons.Count || buttons[index] == null) return;
            ApplyToggleVisual(buttons[index], icons[index]);
        }

        private void ApplyToggleVisual(Button button, RTSToolbarIcon item)
        {
            if (button == null) return;
            bool on = item.toggle && item.isOn;
            Sprite face = on ? pressedSprite : buttonSprite;
            ((Image)button.targetGraphic).sprite = face;
            button.spriteState = new SpriteState
            {
                pressedSprite = pressedSprite,
                selectedSprite = face,
                highlightedSprite = face,
                disabledSprite = face,
            };
        }

        internal void ShowTooltip(int index)
        {
            if (tooltipText == null || index < 0 || index >= icons.Count) return;
            tooltipText.text = icons[index].tooltip;
            tooltipText.enabled = !string.IsNullOrEmpty(tooltipText.text);
        }

        internal void ShowSubTooltip(int index)
        {
            if (tooltipText == null || index < 0 || index >= subIcons.Count) return;
            tooltipText.text = subIcons[index].tooltip;
            tooltipText.enabled = !string.IsNullOrEmpty(tooltipText.text);
        }

        internal void HideTooltip()
        {
            if (tooltipText != null) tooltipText.enabled = false;
        }

        #endregion

        #region Pixel-art sprites

        // All graphics are tiny pixel-art textures, 9-sliced so they stretch without blurring the bevels.

        private void CreateSprites()
        {
            frameSprite = MakeSprite("RTSToolbarFrame", 16, 6, frameColor, DrawFrame);
            buttonSprite = MakeSprite("RTSToolbarButton", 8, 3, buttonColor, (x, y, s) => Bevel(x, y, s, false));
            pressedSprite = MakeSprite("RTSToolbarButtonPressed", 8, 3, buttonColor, (x, y, s) => Bevel(x, y, s, true));
            wellSprite = MakeSprite("RTSToolbarWell", 6, 2, iconBackColor, DrawWell);
            separatorSprite = MakeSprite("RTSToolbarSeparator", 4, 1, frameColor, DrawSeparator);
        }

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
        private static Color DrawFrame(int x, int y, int s)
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

        #region Helpers

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5; // UI
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static void SetAnchors(RectTransform rt, float minX, float maxX, Vector2 pivot)
        {
            rt.anchorMin = new Vector2(minX, 0f);
            rt.anchorMax = new Vector2(maxX, 0f);
            rt.pivot = pivot;
        }

        private static void Stretch(RectTransform rt, float inset)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(inset, inset);
            rt.offsetMax = new Vector2(-inset, -inset);
        }

        #endregion
    }
}
