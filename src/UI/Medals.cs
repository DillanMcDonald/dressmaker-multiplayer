using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DressmakerVersus
{
    /// <summary>
    /// Places drawn as medals: gold, silver and bronze for the top three, a plain filled disc after that.
    /// Used on the ballot, the round results and the final podium so a place always looks the same.
    /// </summary>
    internal static class Medals
    {
        public static readonly Color Gold = new Color(0.80f, 0.68f, 0.43f);   // muted, to sit with the paper and wood
        public static readonly Color Silver = new Color(0.74f, 0.73f, 0.72f);
        public static readonly Color Bronze = new Color(0.69f, 0.53f, 0.41f);
        /// <summary>Everyone after third: filled, in the panels' paper tone, a shade darker.</summary>
        public static readonly Color Plain = new Color(0.82f, 0.77f, 0.72f);
        /// <summary>The "Yours" tag: the accent red, softened.</summary>
        public static readonly Color Rose = new Color(0.58f, 0.37f, 0.32f);
        /// <summary>Darker than Theme.Ink so the place still reads on bronze.</summary>
        public static readonly Color Ink = new Color(0.24f, 0.16f, 0.14f);

        public static Color Of(int place) => place == 1 ? Gold : place == 2 ? Silver : place == 3 ? Bronze : Plain;

        private const int Tex = 128;
        private static Sprite _disc, _ring;

        /// <summary>A round medal with the place written on it. Sized and placed by the caller's layout.</summary>
        public static RectTransform Medal(Transform parent, int place, float size, out TMP_Text label)
        {
            var rt = Theme.NewRect("Medal", parent);
            Theme.Size(rt, size, size);
            rt.sizeDelta = new Vector2(size, size);

            var disc = Image(rt, "Disc", _disc ?? (_disc = Make(ring: false)));
            disc.color = Of(place);
            Image(rt, "Ring", _ring ?? (_ring = Make(ring: true))).color = Ink;

            label = Theme.Text(rt, Words.Ordinal(place), size * 0.42f, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            Theme.IgnoreLayout(label);
            Theme.Stretch(label.rectTransform);
            float pad = size * 0.12f;
            label.margin = new Vector4(pad, pad * 0.6f, pad, pad);
            label.color = Ink;
            label.raycastTarget = false;
            return rt;
        }

        /// <summary>Recolour and relabel a medal made by <see cref="Medal"/>.</summary>
        public static void Set(RectTransform medal, int place)
        {
            medal.Find("Disc").GetComponent<Image>().color = Of(place);
            medal.GetComponentInChildren<TMP_Text>(true).text = Words.Ordinal(place);
        }

        /// <summary>A small rounded label (e.g. "Yours"): softened accent red, cream lettering, ink border.</summary>
        public static RectTransform Tag(Transform parent, string text, float width, float height)
        {
            var rt = Theme.NewRect("Tag", parent);
            Theme.Size(rt, width, height);
            rt.sizeDelta = new Vector2(width, height);
            var fill = Theme.RoundedImage(rt, "Fill", ring: false, height * 2.2f);
            fill.color = Rose;
            Theme.RoundedImage(rt, "Border", ring: true, height * 2.2f).color = Ink;
            var label = Theme.Text(rt, text, height * 0.62f, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            Theme.IgnoreLayout(label);
            Theme.Stretch(label.rectTransform);
            label.margin = new Vector4(6, 2, 6, 3);
            label.color = new Color(0.99f, 0.95f, 0.88f);
            label.raycastTarget = false;
            return rt;
        }

        /// <summary>A rounded block filled with a place's colour and an ink border; lays its children out top to bottom.</summary>
        public static RectTransform Plate(Transform parent, int place, float spacing = 0)
        {
            var rt = Theme.NewRect("Plate", parent);
            var fill = Theme.RoundedImage(rt, "Fill", ring: false, 120);
            fill.color = Of(place);
            Theme.IgnoreLayout(fill);
            // A lighter band along the top edge, like light catching the step.
            var shine = Theme.RoundedImage(rt, "Shine", ring: false, 120);
            shine.color = new Color(1, 1, 1, 0.14f);
            shine.rectTransform.anchorMin = new Vector2(0, 1);
            shine.rectTransform.anchorMax = new Vector2(1, 1);
            shine.rectTransform.pivot = new Vector2(0.5f, 1);
            shine.rectTransform.offsetMin = new Vector2(6, -18);
            shine.rectTransform.offsetMax = new Vector2(-6, -5);
            Theme.IgnoreLayout(shine);
            var ring = Theme.RoundedImage(rt, "Border", ring: true, 120);
            ring.color = Ink;
            Theme.IgnoreLayout(ring);

            var layout = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.padding = new RectOffset(8, 8, 14, 8);
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return rt;
        }

        private static Image Image(RectTransform parent, string name, Sprite sprite)
        {
            var img = Theme.NewRect(name, parent).gameObject.AddComponent<Image>();
            Theme.Stretch(img.rectTransform);
            Theme.IgnoreLayout(img);
            img.sprite = sprite;
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>
        /// White disc with a struck look (a raised rim, an engraved inner circle, lit from above), tinted by colour;
        /// or the thin outline drawn over it in ink.
        /// </summary>
        private static Sprite Make(bool ring)
        {
            var tex = new Texture2D(Tex, Tex, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[Tex * Tex];
            float half = Tex / 2f, outer = half - 1.5f, line = 6f;
            for (int y = 0; y < Tex; y++)
                for (int x = 0; x < Tex; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float inside = Mathf.Clamp01(outer - d + 0.5f); // anti-aliased edge
                    float a, v = 1f;
                    if (ring)
                    {
                        a = inside * Mathf.Clamp01(d - (outer - line) + 0.5f);
                        // Engraved inner circle, fainter.
                        float r2 = outer * 0.72f;
                        a = Mathf.Max(a, 0.45f * Mathf.Clamp01(1.2f - Mathf.Abs(d - r2)));
                    }
                    else
                    {
                        a = inside;
                        float r = d / outer;
                        if (r > 0.74f) v = 0.86f + 0.10f * (dy / outer);  // rim, lit from above
                        else v = 0.97f + 0.05f * (dy / outer);            // face
                        v = Mathf.Clamp01(v);
                    }
                    byte c = (byte)Mathf.RoundToInt(v * 255);
                    px[y * Tex + x] = new Color32(c, c, c, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            Object.DontDestroyOnLoad(tex);
            return Sprite.Create(tex, new Rect(0, 0, Tex, Tex), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }
    }
}
