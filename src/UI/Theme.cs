using System;
using System.Collections.Generic;
using System.Linq;
using Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DressmakerVersus
{
    /// <summary>
    /// Builds menus out of the game's own UI pieces. On the title screen we clone the save-slot panel, menu
    /// buttons and option rows into a hidden DontDestroyOnLoad root, then instantiate from those templates in
    /// any scene. The clones keep the game's sprites and fonts alive, so the look matches the main menu exactly.
    /// </summary>
    internal static class Theme
    {
        public static readonly Color Ink = new Color(0.357f, 0.251f, 0.239f);
        public static readonly Color ButtonInk = new Color(0.349f, 0.302f, 0.291f);
        public static readonly Color Accent = new Color(0.660f, 0.257f, 0.159f);

        /// <summary>Space kept clear at the top of the screen for the status bar.</summary>
        public const float StatusBarInset = 76;

        public static bool Ready => _root != null;

        private static Transform _root;
        private static GameObject _panel, _pill, _button, _group, _cycleRow, _toggleRow, _close, _text, _bodyText;
        private static CanvasScaler _scaler;

        /// <summary>Call on the title screen. Templates survive scene changes, so this only runs once per process.</summary>
        public static void Capture()
        {
            if (Ready) return;
            var title = Object.FindFirstObjectByType<TitleScreen>();
            if (title == null) { Plugin.Log.LogWarning("Theme: title screen not found."); return; }

            var t = title.transform;
            var menu = title.optionsMenu.transform.Find("Menu");
            var slots = title.saveSlotPopup.transform;
            try
            {
                var rootGo = new GameObject("DressmakerVersus.Templates");
                rootGo.SetActive(false);
                Object.DontDestroyOnLoad(rootGo);
                _root = rootGo.transform;

                _panel = Template(slots, "Panel");
                Clear(_panel.transform, "border", "Header");
                Object.DestroyImmediate(_panel.GetComponent<ContentSizeFitter>());

                _pill = Template(Need(slots, "Header"), "Pill");
                _button = Template(Need(t, "MenuHolder/Buttons/Play"), "Button");
                _group = Template(Need(menu, "VideoOptions"), "Group");
                Clear(_group.transform);
                _cycleRow = Template(Need(menu, "VideoOptions/Resolution"), "CycleRow");
                _toggleRow = Template(Need(menu, "Gameplay/Sewing Assist"), "ToggleRow");
                _close = Template(Need(title.optionsMenu.transform, "LanguageBacking/LanguageDialog/Dialogue/CloseButton"), "Close");
                _text = Template(Need(menu, "VideoOptions/Resolution/Text (TMP)"), "Text");
                _bodyText = Template(Need(slots, "Header/Name"), "BodyText");

                var scaler = new GameObject("Scaler").AddComponent<CanvasScaler>();
                scaler.transform.SetParent(_root, false);
                Copy(t.GetComponent<CanvasScaler>(), scaler);
                _scaler = scaler;
                Plugin.Log.LogInfo("Theme templates captured.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Theme: couldn't capture menu templates (game UI changed?): " + e);
                if (_root != null) Object.Destroy(_root.gameObject);
                _root = null;
            }
        }

        /// <summary>Destroy children (except the named ones). Back to front: destroying shifts the indices.</summary>
        private static void Clear(Transform t, params string[] keep)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
                if (System.Array.IndexOf(keep, t.GetChild(i).name) < 0) Object.DestroyImmediate(t.GetChild(i).gameObject);
        }

        private static Transform Need(Transform from, string path) =>
            from.Find(path) ?? throw new InvalidOperationException("missing " + from.name + "/" + path);

        /// <summary>Clone, then strip game scripts, localization and click handlers so only visuals and layout remain.</summary>
        private static GameObject Template(Transform source, string name)
        {
            var go = Object.Instantiate(source.gameObject, _root, false);
            go.name = name;
            go.SetActive(true);
            foreach (var c in go.GetComponentsInChildren<Component>(true))
            {
                if (c == null || c is Transform) continue;
                var type = c.GetType();
                if (type.Name.Contains("Localize") || type.Assembly == typeof(TitleScreen).Assembly) Object.DestroyImmediate(c);
            }
            foreach (var b in go.GetComponentsInChildren<Button>(true)) b.onClick = new Button.ButtonClickedEvent();
            foreach (var tg in go.GetComponentsInChildren<Toggle>(true)) tg.onValueChanged = new Toggle.ToggleEvent();
            return go;
        }

        private static void Copy(CanvasScaler from, CanvasScaler to)
        {
            if (from == null) { to.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; to.referenceResolution = new Vector2(1920, 1080); to.matchWidthOrHeight = 1; return; }
            to.uiScaleMode = from.uiScaleMode;
            to.referenceResolution = from.referenceResolution;
            to.screenMatchMode = from.screenMatchMode;
            to.matchWidthOrHeight = from.matchWidthOrHeight;
            to.referencePixelsPerUnit = from.referencePixelsPerUnit;
        }

        private static GameObject Make(GameObject template, Transform parent)
        {
            var go = Object.Instantiate(template, parent, false);
            go.name = template.name;
            return go;
        }

        public static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>Fixed size (or -1 to leave to the layout) plus flexible share of spare space.</summary>
        public static void Size(Component c, float width = -1, float height = -1, float flexW = 0, float flexH = 0)
        {
            var le = c.gameObject.GetOrAddComponent<LayoutElement>();
            le.ignoreLayout = false;
            le.minWidth = le.preferredWidth = width;
            le.minHeight = le.preferredHeight = height;
            le.flexibleWidth = flexW;
            le.flexibleHeight = flexH;
        }

        internal static void IgnoreLayout(Component c) => c.gameObject.GetOrAddComponent<LayoutElement>().ignoreLayout = true;

        /// <summary>Children sized by the group. Columns stretch children across; rows keep their widths.</summary>
        private static void Layout<T>(GameObject go, float spacing, RectOffset padding, TextAnchor align) where T : HorizontalOrVerticalLayoutGroup
        {
            var g = go.GetComponent<HorizontalOrVerticalLayoutGroup>();
            if (g != null && !(g is T)) { Object.DestroyImmediate(g); g = null; }
            var lg = (T)g ?? go.AddComponent<T>();
            lg.spacing = spacing;
            lg.padding = padding ?? new RectOffset();
            lg.childAlignment = align;
            lg.childControlWidth = lg.childControlHeight = true;
            lg.childForceExpandWidth = lg is VerticalLayoutGroup;
            lg.childForceExpandHeight = false;
        }

        public static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        /// <summary>Anchor and pivot at one point of the parent (e.g. (0.5,1) = top centre), offset from it.</summary>
        public static void Pin(RectTransform rt, Vector2 point, Vector2 offset)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = point;
            rt.anchoredPosition = offset;
        }

        /// <summary>Full-size sliced image copying another image's sprite.</summary>
        private static Image SlicedImage(Transform parent, Image like, string name)
        {
            var img = NewRect(name, parent).gameObject.AddComponent<Image>();
            Stretch(img.rectTransform);
            img.sprite = like.sprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = like.pixelsPerUnitMultiplier;
            img.raycastTarget = false;
            return img;
        }

        // ---- containers ----

        /// <summary>Full-screen overlay canvas scaled like the game's menus.</summary>
        public static Canvas Canvas(string name, int order, bool persistent = false)
        {
            var go = new GameObject(name, typeof(RectTransform));
            if (persistent) Object.DontDestroyOnLoad(go);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            Copy(_scaler, go.AddComponent<CanvasScaler>());
            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        /// <summary>Dark full-screen backing that also swallows clicks meant for the scene behind.</summary>
        public static void Backdrop(Transform parent, float alpha)
        {
            var img = NewRect("Backdrop", parent).gameObject.AddComponent<Image>();
            Stretch(img.rectTransform);
            img.color = new Color(0, 0, 0, alpha);
        }

        /// <summary>The save-slot panel look: warm card, double border and a dark name tab on the top edge.</summary>
        public static RectTransform Panel(Transform parent, string title, Vector2 size, float offsetY = 0)
        {
            var go = Make(_panel, parent);
            var rt = (RectTransform)go.transform;
            Pin(rt, new Vector2(0.5f, 0.5f), new Vector2(0, offsetY));
            rt.sizeDelta = size;
            Layout<VerticalLayoutGroup>(go, 16, new RectOffset(48, 48, 62, 40), TextAnchor.UpperCenter);
            var header = go.transform.Find("Header");
            header.GetComponentInChildren<TMP_Text>().text = title;
            Headers.RemoveAll(h => h == null);
            Headers.Add((RectTransform)header);
            IgnoreLayout(header);
            IgnoreLayout(go.transform.Find("border"));
            return rt;
        }

        private static readonly List<RectTransform> Headers = new List<RectTransform>();
        private static readonly Vector3[] Corners = new Vector3[4];

        /// <summary>
        /// How far down from the top of the screen (in <paramref name="canvas"/> units) the lowest panel title tab
        /// near the top reaches, or 0. Lets toasts sit under whatever menu is open.
        /// </summary>
        public static float TopTabsBottom(Canvas canvas)
        {
            float lowest = 0, scale = Mathf.Max(0.01f, canvas.scaleFactor);
            foreach (var h in Headers)
            {
                if (h == null || !h.gameObject.activeInHierarchy) continue;
                h.GetWorldCorners(Corners);
                float below = (Screen.height - Corners[0].y) / scale; // overlay canvases: world = screen pixels
                if (below < 0.3f * Screen.height / scale) lowest = Mathf.Max(lowest, below);
            }
            return lowest;
        }

        /// <summary>Bordered inset box, as used for each block of the options menu.</summary>
        public static RectTransform Group(Transform parent, float spacing = 6, bool fill = false)
        {
            var go = Make(_group, parent);
            Layout<VerticalLayoutGroup>(go, spacing, new RectOffset(24, 24, 16, 16), TextAnchor.UpperCenter);
            if (fill) Size(go.transform, -1, -1, 1, 1);
            return (RectTransform)go.transform;
        }

        public static RectTransform Column(Transform parent, float width = -1, float spacing = 12)
        {
            var rt = NewRect("Column", parent);
            Layout<VerticalLayoutGroup>(rt.gameObject, spacing, null, TextAnchor.UpperCenter);
            Size(rt, width, -1, width < 0 ? 1 : 0, 1);
            return rt;
        }

        public static RectTransform Row(Transform parent, float spacing = 16, TextAnchor align = TextAnchor.MiddleCenter, bool fill = false)
        {
            var rt = NewRect("Row", parent);
            Layout<HorizontalLayoutGroup>(rt.gameObject, spacing, null, align);
            if (fill) Size(rt, -1, -1, 1, 1);
            return rt;
        }

        /// <summary>Empty element that soaks up spare space in a layout group.</summary>
        public static void Spacer(Transform parent, float flexW = 1, float flexH = 1) =>
            Size(NewRect("Spacer", parent), 0, 0, flexW, flexH);

        // ---- widgets ----

        /// <summary>
        /// Menu text in the title font (body=true: the dialog font). singleLine cuts long text with "...";
        /// fit shrinks it (down to 18) so it never spills out of its box.
        /// </summary>
        public static TMP_Text Text(Transform parent, string text, float size = 30, bool body = false,
            TextAlignmentOptions align = TextAlignmentOptions.Left, bool singleLine = false, bool fit = false)
        {
            var t = Make(body ? _bodyText : _text, parent).GetComponent<TMP_Text>();
            t.text = text;
            t.color = Ink;
            t.alignment = align;
            t.fontStyle = TMPro.FontStyles.Normal;
            t.raycastTarget = false;
            Shape(t, size, singleLine, fit);
            return t;
        }

        private static void Shape(TMP_Text t, float size, bool singleLine, bool fit)
        {
            t.fontSize = size;
            t.enableAutoSizing = fit;
            t.fontSizeMin = Mathf.Min(18, size);
            t.fontSizeMax = size;
            t.textWrappingMode = singleLine ? TextWrappingModes.NoWrap : TextWrappingModes.Normal;
            t.overflowMode = singleLine || fit ? TextOverflowModes.Ellipsis : TextOverflowModes.Overflow;
        }

        /// <summary>One-line text box in the options menu's bordered-box style, with a faint placeholder.</summary>
        public static TMP_InputField InputField(Transform parent, string placeholder, float width, float height = 64, int maxChars = 40)
        {
            var box = NewRect("InputField", parent);
            Size(box, width, height);
            var back = SlicedImage(box, _group.GetComponent<Image>(), "Back");
            back.color = Ink;
            var fill = SlicedImage(box, _panel.GetComponent<Image>(), "Fill");
            fill.color = Color.Lerp(_panel.GetComponent<Image>().color, Color.white, 0.35f);
            fill.rectTransform.offsetMin = new Vector2(4, 4);
            fill.rectTransform.offsetMax = new Vector2(-4, -4);
            fill.transform.SetAsFirstSibling();

            var area = NewRect("TextArea", box);
            Stretch(area);
            area.offsetMin = new Vector2(20, 6);
            area.offsetMax = new Vector2(-20, -6);
            area.gameObject.AddComponent<RectMask2D>();

            TMP_Text Line(string name, string text, Color color)
            {
                var t = Text(area, text, height * 0.5f, body: true, align: TextAlignmentOptions.MidlineLeft, singleLine: true);
                t.name = name;
                t.color = color;
                t.overflowMode = TextOverflowModes.Overflow;
                t.richText = false;
                Stretch(t.rectTransform);
                IgnoreLayout(t);
                return t;
            }
            var placeholderText = Line("Placeholder", placeholder, Ink.WithAlpha(0.45f));
            var text = Line("Text", "", Ink);

            var input = box.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = area;
            input.textComponent = text;
            input.placeholder = placeholderText;
            input.characterLimit = maxChars;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.richText = false;
            input.caretColor = Ink;
            input.customCaretColor = true;
            input.caretWidth = 2;
            input.selectionColor = Accent.WithAlpha(0.35f);
            input.targetGraphic = fill;
            input.pointSize = text.fontSize;
            // AddComponent ran OnEnable before the text parts were assigned, so TMP skipped making the caret and
            // hooking the label. Re-enable now that they're set.
            box.gameObject.SetActive(false);
            box.gameObject.SetActive(true);
            return input;
        }

        /// <summary>Cream menu button with the paw-stitched outline. The label shrinks to fit inside it.</summary>
        public static Button Button(Transform parent, string label, Action onClick, float width = 300, float height = 64, float fontSize = 32)
        {
            var go = Make(_button, parent);
            var t = go.GetComponentInChildren<TMP_Text>(true);
            t.text = label;
            t.alignment = TextAlignmentOptions.Center;
            Shape(t, fontSize, true, true);
            IgnoreLayout(t); // fill the button, inside the stitched border
            Stretch(t.rectTransform);
            t.margin = new Vector4(22, 4, 22, 4);
            Size(go.transform, width, height);
            var b = go.GetComponent<Button>();
            if (onClick != null) b.onClick.AddListener(() => onClick());
            return b;
        }

        public static void SetLabel(Button b, string label) => b.GetComponentInChildren<TMP_Text>(true).text = label;

        /// <summary>Shows a button as switched on (pressed in, accent label) or back to normal.</summary>
        public static void SetPressed(Button b, bool on)
        {
            if (!NormalTints.TryGetValue(b, out var normal)) NormalTints[b] = normal = b.colors;
            var tint = normal;
            if (on)
            {
                tint.normalColor = ReadyGreen;
                tint.highlightedColor = tint.selectedColor = Color.Lerp(ReadyGreen, Color.white, 0.15f);
                tint.pressedColor = Color.Lerp(ReadyGreen, Color.black, 0.12f);
            }
            b.colors = tint;
            if (b.transition != Selectable.Transition.ColorTint && b.targetGraphic != null)
                b.targetGraphic.color = on ? ReadyGreen : Color.white;
            var t = b.GetComponentInChildren<TMP_Text>(true);
            t.color = on ? Ink : ButtonInk;
            t.richText = true;
        }

        /// <summary>A soft green like the thread spools on the title screen, for a switched-on button ("Ready!").</summary>
        public static readonly Color ReadyGreen = new Color(0.74f, 0.86f, 0.66f);
        private static readonly Dictionary<Button, ColorBlock> NormalTints = new Dictionary<Button, ColorBlock>();

        /// <summary>Dims and disables a control (or re-enables it).</summary>
        public static void SetEnabled(Selectable s, bool on)
        {
            s.interactable = on;
            s.gameObject.GetOrAddComponent<CanvasGroup>().alpha = on ? 1f : 0.45f;
        }

        public static void CloseButton(RectTransform panel, Action onClick)
        {
            var go = Make(_close, panel);
            IgnoreLayout(go.transform);
            Pin((RectTransform)go.transform, new Vector2(1, 1), new Vector2(-30, -30)); // clear of the corner ornament
            go.GetComponent<Button>().onClick.AddListener(() => onClick());
        }

        /// <summary>"Label   &lt; value &gt;" row from the options menu. step(-1) / step(+1) on the arrows.</summary>
        public static Cycler Cycle(Transform parent, string label, Action<int> step, float labelWidth = 300, float height = 52)
        {
            var go = Make(_cycleRow, parent);
            Layout<HorizontalLayoutGroup>(go, 12, null, TextAnchor.MiddleLeft);
            Size(go.transform, -1, height, 1);

            var text = go.transform.Find("Text (TMP)").GetComponent<TMP_Text>();
            text.text = label;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            Shape(text, text.fontSize, true, true);
            Size(text, labelWidth, height);

            var options = go.transform.Find("Options");
            Layout<HorizontalLayoutGroup>(options.gameObject, 6, null, TextAnchor.MiddleCenter);
            Size(options, -1, height, 1);
            var c = new Cycler
            {
                Left = options.Find("Left").GetComponent<Button>(),
                Right = options.Find("Right").GetComponent<Button>(),
                Value = options.Find("Option").GetComponent<TMP_Text>(),
            };
            Size(c.Left, 46, 46);
            Size(c.Right, 46, 46);
            c.Value.alignment = TextAlignmentOptions.Center;
            Shape(c.Value, c.Value.fontSize, false, true);
            Size(c.Value, 0, height, 1);
            c.Left.onClick.AddListener(() => step(-1));
            c.Right.onClick.AddListener(() => step(+1));
            return c;
        }

        /// <summary>"Label   [x]" checkbox row from the options menu.</summary>
        public static Toggle Toggle(Transform parent, string label, Action<bool> changed, float height = 52)
        {
            var go = Make(_toggleRow, parent);
            Layout<HorizontalLayoutGroup>(go, 12, new RectOffset(0, 6, 0, 0), TextAnchor.MiddleLeft);
            Size(go.transform, -1, height, 1);
            var text = go.transform.Find("Text (TMP)").GetComponent<TMP_Text>();
            text.text = label;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            Shape(text, text.fontSize, true, true);
            Size(text, 0, height, 1);
            var toggle = go.GetComponentInChildren<Toggle>(true);
            Size(toggle, 40, 40);
            toggle.onValueChanged.AddListener(v => changed(v));
            return toggle;
        }

        /// <summary>
        /// Picture with the game's rounded-corner shape (masked by its roundedButton sprite) and a thin border.
        /// Square unless a height is given. Set the returned image's texture later if it isn't ready yet;
        /// until then the faint placeholder shows the caption, if one is given.
        /// </summary>
        public static RawImage RoundedPicture(Transform parent, Texture texture, float width, float height = -1, string caption = null)
        {
            var holder = NewRect("RoundedPicture", parent);
            Size(holder, width, height < 0 ? width : height);

            float side = Mathf.Min(width, height < 0 ? width : height);
            var clip = RoundedImage(holder, "Clip", ring: false, side);
            clip.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            var pic = NewRect("Picture", clip.transform).gameObject.AddComponent<RawImage>();
            Stretch(pic.rectTransform);
            pic.raycastTarget = false;
            if (!string.IsNullOrEmpty(caption))
            {
                var note = Text(holder, caption, Mathf.Clamp((height < 0 ? width : height) / 6f, 18, 32), body: true,
                    align: TextAlignmentOptions.Center, fit: true);
                note.name = "Caption";
                note.color = ButtonInk;
                Stretch(note.rectTransform);
                note.margin = new Vector4(8, 4, 8, 4);
                IgnoreLayout(note);
            }
            SetPicture(pic, texture);

            // Thin ink ring as a sibling of the mask, so it isn't clipped and covers the mask's hard edge.
            RoundedImage(holder, "Border", ring: true, side).color = Ink;
            return pic;
        }

        // A smooth rounded rectangle drawn once (the game's panel sprites have ornaments and ticks
        // that look messy at avatar size). Fill for masks, ring for the border; both 9-sliced.
        private const int RoundTex = 64, RoundRadius = 24;
        private const float RoundRing = 3.5f;
        private static Sprite _roundFill, _roundRing;

        private static Image RoundedImage(Transform parent, string name, bool ring, float side)
        {
            var img = NewRect(name, parent).gameObject.AddComponent<Image>();
            Stretch(img.rectTransform);
            img.sprite = ring ? (_roundRing ?? (_roundRing = RoundedSprite(true))) : (_roundFill ?? (_roundFill = RoundedSprite(false)));
            img.type = Image.Type.Sliced;
            // Corner radius about a fifth of the picture, so small avatars and big photos look alike.
            img.pixelsPerUnitMultiplier = RoundRadius / Mathf.Clamp(side * 0.2f, 8f, 26f);
            img.raycastTarget = false;
            return img;
        }

        private static Sprite RoundedSprite(bool ring)
        {
            var tex = new Texture2D(RoundTex, RoundTex, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[RoundTex * RoundTex];
            float half = RoundTex / 2f, inner = half - RoundRadius;
            for (int y = 0; y < RoundTex; y++)
                for (int x = 0; x < RoundTex; x++)
                {
                    // Signed distance from the rounded-rect edge (negative inside), sampled at pixel centres.
                    float qx = Mathf.Max(Mathf.Abs(x + 0.5f - half) - inner, 0f), qy = Mathf.Max(Mathf.Abs(y + 0.5f - half) - inner, 0f);
                    float d = Mathf.Sqrt(qx * qx + qy * qy) - RoundRadius + 0.5f;
                    float a = Mathf.Clamp01(0.5f - d);
                    if (ring) a -= Mathf.Clamp01(0.5f - (d + RoundRing));
                    px[y * RoundTex + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            Object.DontDestroyOnLoad(tex);
            float b = RoundRadius;
            return Sprite.Create(tex, new Rect(0, 0, RoundTex, RoundTex), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
        }

        /// <summary>Plays one of the game's SoundController sounds by field name, e.g. "buttonClick" (SoundManager.dll isn't referenced).</summary>
        public static void Sound(string field)
        {
            if (!SingletonBehaviour<SoundController>.HasInstance) return;
            var controller = SingletonBehaviour<SoundController>.Instance;
            if (controller != _soundsOf) { Sounds.Clear(); _soundsOf = controller; }
            if (!Sounds.TryGetValue(field, out var s))
            {
                var bank = HarmonyLib.Traverse.Create(controller).Field(field).GetValue();
                var play = bank?.GetType().GetMethods().FirstOrDefault(m => m.Name == "Play");
                s = (bank, play, play?.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray());
                Sounds[field] = s;
            }
            s.play?.Invoke(s.bank, s.args);
        }

        private static readonly Dictionary<string, (object bank, System.Reflection.MethodInfo play, object[] args)> Sounds =
            new Dictionary<string, (object, System.Reflection.MethodInfo, object[])>();
        private static SoundController _soundsOf;

        /// <summary>The RoundedPicture's outer rect (holder → clip → picture), to size or place it.</summary>
        public static RectTransform HolderOf(RawImage pic) => (RectTransform)pic.transform.parent.parent;

        /// <summary>Show a texture in a RoundedPicture (a faint placeholder while it's null).</summary>
        public static void SetPicture(RawImage pic, Texture texture)
        {
            pic.texture = texture;
            pic.color = texture == null ? new Color(0, 0, 0, 0.15f) : Color.white;
            // Fill the frame without stretching: scale to cover it and let the rounded mask crop the overflow.
            var fit = pic.GetComponent<AspectRatioFitter>();
            if (fit == null) fit = pic.gameObject.AddComponent<AspectRatioFitter>();
            fit.enabled = texture != null && texture.height > 0;
            if (fit.enabled)
            {
                fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fit.aspectRatio = texture.width / (float)texture.height;
            }
            else Stretch(pic.rectTransform);
            var caption = HolderOf(pic).Find("Caption");
            if (caption != null) caption.gameObject.SetActive(texture == null);
        }

        /// <summary>Dark name tab (the save menu's header), used for the status bar.</summary>
        public static TMP_Text Pill(Transform parent, string text)
        {
            var go = Make(_pill, parent);
            foreach (var g in go.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;
            var t = go.GetComponentInChildren<TMP_Text>(true);
            t.text = text;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }

        /// <summary>
        /// Message note in the game's paper style: the warm card of its panels, an ink border ring,
        /// a soft drop shadow and one line of ink text, sized to fit.
        /// </summary>
        public static RectTransform Bubble(Transform parent, string text)
        {
            var rt = NewRect("Bubble", parent);
            var shadow = SlicedImage(rt, _panel.GetComponent<Image>(), "Shadow");
            shadow.color = new Color(0, 0, 0, 0.28f);
            shadow.rectTransform.offsetMin = new Vector2(2, -6);
            shadow.rectTransform.offsetMax = new Vector2(2, -6);
            IgnoreLayout(shadow.transform);
            var card = SlicedImage(rt, _panel.GetComponent<Image>(), "Card");
            card.color = _panel.GetComponent<Image>().color;
            IgnoreLayout(card.transform);
            var ring = SlicedImage(rt, _group.GetComponent<Image>(), "Border");
            ring.color = Ink;
            ring.rectTransform.offsetMin = new Vector2(6, 6);
            ring.rectTransform.offsetMax = new Vector2(-6, -6);
            IgnoreLayout(ring.transform);

            var row = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(34, 34, 16, 16);
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            var fit = rt.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var t = Text(rt, text, 30, singleLine: true);
            t.enableAutoSizing = false;
            t.fontSize = 30;
            t.color = Ink;
            t.raycastTarget = false;
            rt.gameObject.AddComponent<CanvasGroup>();
            return rt;
        }

        /// <summary>The pill's dark name-tab look at any size, with one label in its font. Size and place it yourself.</summary>
        public static RectTransform Tab(Transform parent, out TMP_Text label)
        {
            var rt = NewRect("Tab", parent);
            var back = SlicedImage(rt, _pill.GetComponentInChildren<Image>(true), "Back");
            back.color = _pill.GetComponentInChildren<Image>(true).color;
            label = Object.Instantiate(_pill.GetComponentInChildren<TMP_Text>(true), rt, false);
            foreach (var c in label.GetComponents<Component>())
                if (c is ContentSizeFitter || c is LayoutElement) Object.DestroyImmediate(c);
            label.enableAutoSizing = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;
            return rt;
        }
    }

    /// <summary>Handle to a "&lt; value &gt;" row.</summary>
    internal sealed class Cycler
    {
        public TMP_Text Value;
        public Button Left, Right;

        public void Set(string value) => Value.text = value;

        public bool Editable
        {
            set { Theme.SetEnabled(Left, value); Theme.SetEnabled(Right, value); }
        }
    }
}
