using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DressmakerVersus
{
    /// <summary>
    /// Pocket-watch in the top-left corner of the play area while a timed round runs: a ring that drains
    /// with the time left, turning red for the last third (with a bump when it does) and ticking for the last ten seconds.
    /// Everyone sees it.
    /// </summary>
    internal static class SewingClock
    {
        private const float PulseSeconds = 10f, BumpSeconds = 1.2f;
        private static readonly Color Warn = new Color(0.93f, 0.47f, 0.36f);

        private static RectTransform _canvas, _safe, _root;
        private static Image _fill;
        private static TMP_Text _time, _caption;
        private static Color _ink;
        private static int _shown = -1;
        private static float _bumpStart = -10f;

        /// <summary>A short bounce to draw the eye (the one-third warning).</summary>
        public static void Pulse() => _bumpStart = Time.realtimeSinceStartup;

        public static void Update()
        {
            if (!Match.TryGetClock(out float total, out float left))
            {
                if (_root != null && _root.gameObject.activeSelf) _root.gameObject.SetActive(false);
                return;
            }
            if (_root == null && !Create()) return;
            if (!_root.gameObject.activeSelf) _root.gameObject.SetActive(true);
            FitPlayArea();

            bool warn = left <= total / 3f;
            _fill.fillAmount = Mathf.Clamp01(left / total);
            _fill.color = _time.color = warn ? Warn : _ink;

            int secs = Mathf.CeilToInt(left);
            if (secs != _shown)
            {
                _shown = secs;
                _time.text = $"{secs / 60}:{secs % 60:00}";
                _caption.text = secs == 0 ? "Time's up!" : warn ? "Hurry!" : "Sewing time";
            }
            float pulse = left > 0 && left <= PulseSeconds ? 0.08f * Mathf.Abs(Mathf.Sin(left * Mathf.PI)) : 0f;
            float bump = Time.realtimeSinceStartup - _bumpStart;
            if (bump < BumpSeconds) pulse = Mathf.Max(pulse, 0.18f * Mathf.Sin(bump / BumpSeconds * Mathf.PI));
            _root.localScale = Vector3.one * (1f + pulse);
        }

        private static bool Create()
        {
            if (!Theme.Ready) return false;
            var canvas = Theme.Canvas("DressmakerVersus.Clock", 96, persistent: true);
            _canvas = (RectTransform)canvas.transform;
            _safe = Theme.NewRect("PlayArea", _canvas);
            Theme.Pin(_safe, new Vector2(0.5f, 0.5f), Vector2.zero);

            _root = Theme.Tab(_safe, out _caption);
            Theme.Pin(_root, new Vector2(0, 1), new Vector2(24, -16));
            _root.sizeDelta = new Vector2(200, 84);
            _ink = _caption.color;

            // Watch face: faint track under a ring that empties anticlockwise from twelve o'clock.
            var ring = Ring();
            var track = Theme.NewRect("Track", _root).gameObject.AddComponent<Image>();
            Place(track.rectTransform, ring, new Color(_ink.r, _ink.g, _ink.b, 0.22f));
            _fill = Theme.NewRect("Fill", _root).gameObject.AddComponent<Image>();
            Place(_fill.rectTransform, ring, _ink);
            _fill.type = Image.Type.Filled;
            _fill.fillMethod = Image.FillMethod.Radial360;
            _fill.fillOrigin = (int)Image.Origin360.Top;
            _fill.fillClockwise = false;

            Theme.Pin(_caption.rectTransform, new Vector2(0, 1), new Vector2(84, -10));
            _caption.rectTransform.sizeDelta = new Vector2(104, 26);
            _caption.fontSize = 18;
            _caption.alignment = TextAlignmentOptions.Left;

            _time = Object.Instantiate(_caption, _root);
            Theme.Pin(_time.rectTransform, new Vector2(0, 0), new Vector2(84, 8));
            _time.rectTransform.sizeDelta = new Vector2(104, 46);
            _time.fontSize = 38;
            _shown = -1;
            return true;
        }

        private static void Place(RectTransform rt, Sprite sprite, Color color)
        {
            Theme.Pin(rt, new Vector2(0, 0.5f), new Vector2(16, 0));
            rt.sizeDelta = new Vector2(56, 56);
            var img = rt.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
        }

        /// <summary>The game is pillarboxed to 16:9 on wide screens; keep the clock inside the picture.</summary>
        private static void FitPlayArea()
        {
            var r = _canvas.rect;
            _safe.sizeDelta = new Vector2(Mathf.Min(r.width, r.height * 16f / 9f), r.height);
        }

        private static Sprite _ring;

        /// <summary>Anti-aliased ring drawn once; the radial fill turns it into the clock hand's sweep.</summary>
        private static Sprite Ring()
        {
            if (_ring != null) return _ring;
            const int size = 128;
            const float outer = size / 2f - 1, inner = outer - 14;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f));
                float a = Mathf.Clamp01(outer - d + 0.5f) * Mathf.Clamp01(d - inner + 0.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(px);
            tex.Apply();
            _ring = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            _ring.hideFlags = HideFlags.HideAndDontSave;
            return _ring;
        }
    }
}
