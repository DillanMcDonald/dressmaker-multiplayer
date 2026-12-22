using System;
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

        public static LayoutElement Size(Component c, float width = -1, float height = -1, float flexW = 0, float flexH = 0)
        {
            var le = c.GetComponent<LayoutElement>();
            if (!le) le = c.gameObject.AddComponent<LayoutElement>();
            le.ignoreLayout = false;
            le.minWidth = le.preferredWidth = width;
            le.minHeight = le.preferredHeight = height;
            le.flexibleWidth = flexW;
            le.flexibleHeight = flexH;
            return le;
        }

        private static T Layout<T>(GameObject go, float spacing, RectOffset padding, TextAnchor align, bool expandW, bool expandH) where T : HorizontalOrVerticalLayoutGroup
        {
            var g = go.GetComponent<HorizontalOrVerticalLayoutGroup>();
            if (g != null && !(g is T)) { Object.DestroyImmediate(g); g = null; }
            var lg = (T)g ?? go.AddComponent<T>();
            lg.spacing = spacing;
            lg.padding = padding ?? new RectOffset();
            lg.childAlignment = align;
            lg.childControlWidth = lg.childControlHeight = true;
            lg.childForceExpandWidth = expandW;
            lg.childForceExpandHeight = expandH;
            return lg;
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
        public static Image Backdrop(Transform parent, float alpha)
        {
            var go = new GameObject("Backdrop", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Stretch((RectTransform)go.transform);
            var img = go.AddComponent<Image>();
            img.color = new Color(0, 0, 0, alpha);
            return img;
        }

        /// <summary>The save-slot panel look: warm card, double border and a dark name tab on the top edge.</summary>
        public static RectTransform Panel(Transform parent, string title, Vector2 size)
        {
            var go = Make(_panel, parent);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = size;
            Layout<VerticalLayoutGroup>(go, 14, new RectOffset(44, 44, 52, 36), TextAnchor.UpperCenter, true, false);
            var header = go.transform.Find("Header");
            header.GetComponentInChildren<TMP_Text>().text = title;
            Size(header, ignore: true);
            Size(go.transform.Find("border"), ignore: true);
            return rt;
        }

        private static void Size(Transform t, bool ignore)
        {
            var le = t.GetComponent<LayoutElement>();
            if (!le) le = t.gameObject.AddComponent<LayoutElement>();
            le.ignoreLayout = ignore;
        }

        public static void SetTitle(RectTransform panel, string title) =>
            panel.Find("Header").GetComponentInChildren<TMP_Text>().text = title;

        /// <summary>Bordered inset box, as used for each block of the options menu.</summary>
        public static RectTransform Group(Transform parent, float spacing = 6)
        {
            var go = Make(_group, parent);
            Layout<VerticalLayoutGroup>(go, spacing, new RectOffset(22, 22, 14, 14), TextAnchor.UpperCenter, true, false);
            return (RectTransform)go.transform;
        }

        public static RectTransform Column(Transform parent, float width = -1, float spacing = 12)
        {
            var go = new GameObject("Column", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Layout<VerticalLayoutGroup>(go, spacing, null, TextAnchor.UpperCenter, true, false);
            Size(go.transform, width, -1, width < 0 ? 1 : 0, 1);
            return (RectTransform)go.transform;
        }

        public static RectTransform Row(Transform parent, float spacing = 16, TextAnchor align = TextAnchor.MiddleCenter)
        {
            var go = new GameObject("Row", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Layout<HorizontalLayoutGroup>(go, spacing, null, align, false, false);
            return (RectTransform)go.transform;
        }

        /// <summary>Empty element that soaks up spare space in a layout group.</summary>
        public static void Spacer(Transform parent, float flexW = 1, float flexH = 1)
        {
            var go = new GameObject("Spacer", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Size(go.transform, 0, 0, flexW, flexH);
        }

        public static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        // ---- widgets ----

        /// <summary>Menu text in the title font. body=true uses the dialog font (smaller, for paragraphs).</summary>
        public static TMP_Text Text(Transform parent, string text, float size = 30, bool body = false, TextAlignmentOptions align = TextAlignmentOptions.Left)
        {
            var go = Make(body ? _bodyText : _text, parent);
            var t = go.GetComponent<TMP_Text>();
            t.text = text;
            t.fontSize = size;
            t.color = Ink;
            t.alignment = align;
            t.enableAutoSizing = false;
            t.fontStyle = FontStyles.Normal;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            return t;
        }

        /// <summary>Cream menu button with the paw-stitched outline.</summary>
        public static Button Button(Transform parent, string label, Action onClick, float width = 300, float height = 64, float fontSize = 32)
        {
            var go = Make(_button, parent);
            var t = go.GetComponentInChildren<TMP_Text>(true);
            t.text = label;
            t.fontSize = fontSize;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            Size(go.transform, width, height);
            var b = go.GetComponent<Button>();
            if (onClick != null) b.onClick.AddListener(() => onClick());
            return b;
        }

        public static void SetLabel(Button b, string label) => b.GetComponentInChildren<TMP_Text>(true).text = label;

        /// <summary>Dims and disables a control (or re-enables it).</summary>
        public static void SetEnabled(Selectable s, bool on)
        {
            s.interactable = on;
            var g = s.GetComponent<CanvasGroup>();
            if (!g) g = s.gameObject.AddComponent<CanvasGroup>();
            g.alpha = on ? 1f : 0.45f;
        }

        public static Button CloseButton(RectTransform panel, Action onClick)
        {
            var go = Make(_close, panel);
            Size(go.transform, ignore: true);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1, 1);
            rt.anchoredPosition = new Vector2(-18, -18);
            var b = go.GetComponent<Button>();
            b.onClick.AddListener(() => onClick());
            return b;
        }

        /// <summary>"Label   &lt; value &gt;" row from the options menu.</summary>
        public static Cycler Cycle(Transform parent, string label, Action prev, Action next, float labelWidth = 300, float height = 50)
        {
            var go = Make(_cycleRow, parent);
            Layout<HorizontalLayoutGroup>(go, 10, null, TextAnchor.MiddleLeft, false, false);
            Size(go.transform, -1, height, 1);
            var c = new Cycler { Row = go };
            c.Label = go.transform.Find("Text (TMP)").GetComponent<TMP_Text>();
            c.Label.text = label;
            c.Label.textWrappingMode = TextWrappingModes.NoWrap;
            Size(c.Label, labelWidth, height);
            if (string.IsNullOrEmpty(label)) c.Label.gameObject.SetActive(false);

            var options = go.transform.Find("Options");
            Layout<HorizontalLayoutGroup>(options.gameObject, 4, null, TextAnchor.MiddleCenter, false, false);
            Size(options, -1, height, 1);
            c.Left = options.Find("Left").GetComponent<Button>();
            c.Right = options.Find("Right").GetComponent<Button>();
            Size(c.Left, 46, 46);
            Size(c.Right, 46, 46);
            c.Value = options.Find("Option").GetComponent<TMP_Text>();
            c.Value.alignment = TextAlignmentOptions.Center;
            c.Value.enableAutoSizing = true;
            c.Value.fontSizeMin = 18;
            c.Value.fontSizeMax = c.Value.fontSize;
            c.Value.textWrappingMode = TextWrappingModes.Normal;
            c.Value.overflowMode = TextOverflowModes.Ellipsis;
            Size(c.Value, 0, height, 1);
            c.Left.onClick.AddListener(() => prev());
            c.Right.onClick.AddListener(() => next());
            return c;
        }

        /// <summary>"Label   [x]" checkbox row from the options menu.</summary>
        public static Toggle Toggle(Transform parent, string label, Action<bool> changed, float height = 50)
        {
            var go = Make(_toggleRow, parent);
            Layout<HorizontalLayoutGroup>(go, 10, new RectOffset(0, 6, 0, 0), TextAnchor.MiddleLeft, false, false);
            Size(go.transform, -1, height, 1);
            var text = go.transform.Find("Text (TMP)").GetComponent<TMP_Text>();
            text.text = label;
            Size(text, 0, height, 1);
            var toggle = go.GetComponentInChildren<Toggle>(true);
            Size(toggle, 40, 40);
            toggle.onValueChanged.AddListener(v => changed(v));
            return toggle;
        }

        /// <summary>Picture with the game's rounded-corner shape (masked by its roundedButton sprite) and a thin border.</summary>
        public static RawImage RoundedPicture(Transform parent, Texture texture, float size)
        {
            var holder = new GameObject("RoundedPicture", typeof(RectTransform));
            holder.transform.SetParent(parent, false);
            Size(holder.transform, size, size);

            var src = _panel.GetComponent<Image>();
            var clip = new GameObject("Clip", typeof(RectTransform)).AddComponent<Image>();
            clip.transform.SetParent(holder.transform, false);
            Stretch(clip.rectTransform);
            clip.sprite = src.sprite;
            clip.type = Image.Type.Sliced;
            clip.pixelsPerUnitMultiplier = src.pixelsPerUnitMultiplier;
            clip.raycastTarget = false;
            clip.gameObject.AddComponent<Mask>().showMaskGraphic = false;

            var pic = new GameObject("Picture", typeof(RectTransform)).AddComponent<RawImage>();
            pic.transform.SetParent(clip.transform, false);
            Stretch(pic.rectTransform);
            pic.texture = texture;
            pic.raycastTarget = false;
            if (texture == null) pic.color = new Color(0, 0, 0, 0.15f);

            // Border ring as a sibling of the mask so it isn't clipped.
            var ringSrc = _group.GetComponent<Image>();
            var ring = new GameObject("Border", typeof(RectTransform)).AddComponent<Image>();
            ring.transform.SetParent(holder.transform, false);
            Stretch(ring.rectTransform);
            ring.sprite = ringSrc.sprite;
            ring.type = Image.Type.Sliced;
            ring.pixelsPerUnitMultiplier = ringSrc.pixelsPerUnitMultiplier;
            ring.color = Ink;
            ring.raycastTarget = false;
            return pic;
        }

        /// <summary>Dark name tab (the save menu's header), used for the status bar.</summary>
        public static TMP_Text Pill(Transform parent, string text)
        {
            var go = Make(_pill, parent);
            var t = go.GetComponentInChildren<TMP_Text>(true);
            t.text = text;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }
    }

    /// <summary>Handle to a "&lt; value &gt;" row.</summary>
    internal sealed class Cycler
    {
        public GameObject Row;
        public TMP_Text Label, Value;
        public Button Left, Right;

        public void Set(string value) => Value.text = value;

        public bool Editable
        {
            set { Theme.SetEnabled(Left, value); Theme.SetEnabled(Right, value); }
        }
    }
}
