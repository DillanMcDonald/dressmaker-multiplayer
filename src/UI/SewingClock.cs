using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DressmakerVersus
{
    /// <summary>
    /// Pocket-watch at the left edge of the play area while a timed round runs: a ring that drains
    /// with the time left, turning red for the last third (with a bump when it does) and ticking for the last ten seconds.
    /// Everyone sees it until their own dress is in; then the status bar says who's still sewing.
    /// <para>
    /// Where it sits: the workshop's HUD (GeneralCanvas) has the back button at the top-left (10..122 x 40..98 in
    /// 1920x1080 units), the sketchbook's bookmark tabs just right of it (from x 123 along the top), the sidebar on
    /// the right (x 1526 on) and the control hints along the bottom (y 988 on). The strip down the left edge, under
    /// the back button and left of the sketchbook (x 0..123), is free in every workshop scene except the shop, whose
    /// sign and filter button hang there; then the clock drops to the bottom-left corner instead. It never takes
    /// clicks, and fades while the pointer is over it, so whatever is beneath stays usable.
    /// </para>
    /// </summary>
    internal static class SewingClock
    {
        private const float PulseSeconds = 10f, BumpSeconds = 1.2f;
        private const float Width = 112, Height = 150, Margin = 6;
        private static readonly Color Warn = new Color(0.93f, 0.47f, 0.36f);

        private static RectTransform _canvas, _safe, _root;
        private static CanvasGroup _group;
        private static Image _fill;
        private static TMP_Text _time, _caption;
        private static Color _ink;
        private static int _shown = -1;
        private static string _shownCaption;
        private static float _bumpStart = -10f, _nextPlace;

        /// <summary>The spots it may sit in, best first: under the back button, then above the control hints.</summary>
        private static readonly (Vector2 pin, Vector2 offset)[] Spots =
        {
            (new Vector2(0, 1), new Vector2(Margin, -108)),
            (new Vector2(0, 0), new Vector2(Margin, 100)),
            (new Vector2(1, 0), new Vector2(-Margin - Width, 100)),
        };
        private static RectTransform[] _probes;
        private static int _spot = -1;

        /// <summary>A short bounce to draw the eye (the one-third warning, or time being called).</summary>
        public static void Pulse() => _bumpStart = Time.realtimeSinceStartup;

        public static void Update()
        {
            if (!Match.TryGetClock(out float total, out float left))
            {
                if (_root != null && _root.gameObject.activeSelf) _root.gameObject.SetActive(false);
                return;
            }
            if (_root == null && !Create()) return;
            if (!_root.gameObject.activeSelf)
            {
                _root.gameObject.SetActive(true);
                _nextPlace = 0;
            }
            FitPlayArea();
            Place();

            bool warn = left <= total / 3f;
            _fill.fillAmount = Mathf.Clamp01(left / total);
            _fill.color = _time.color = warn ? Warn : _ink;

            int secs = Mathf.CeilToInt(left);
            string caption = Round.Current != null && Round.Current.submitting ? "Handing in" : secs == 0 ? "Time's up!" : warn ? "Hurry!" : "Sewing time";
            if (secs != _shown || caption != _shownCaption)
            {
                _shown = secs;
                _shownCaption = caption;
                _time.text = $"{secs / 60}:{secs % 60:00}";
                _caption.text = caption;
            }
            float pulse = left > 0 && left <= PulseSeconds ? 0.08f * Mathf.Abs(Mathf.Sin(left * Mathf.PI)) : 0f;
            float bump = Time.realtimeSinceStartup - _bumpStart;
            if (bump < BumpSeconds) pulse = Mathf.Max(pulse, 0.18f * Mathf.Sin(bump / BumpSeconds * Mathf.PI));
            _root.localScale = Vector3.one * (1f + pulse);

            // See-through under the pointer, so it never hides what's beneath.
            bool over = RectTransformUtility.RectangleContainsScreenPoint(_root, Input.mousePosition, null);
            _group.alpha = Mathf.MoveTowards(_group.alpha, over ? 0.2f : 1f, Time.unscaledDeltaTime * 5f);
        }

        private static bool Create()
        {
            if (!Theme.Ready) return false;
            var canvas = Theme.Canvas("DressmakerVersus.Clock", 96, persistent: true);
            _canvas = (RectTransform)canvas.transform;
            _safe = Theme.NewRect("PlayArea", _canvas);
            Theme.Pin(_safe, new Vector2(0.5f, 0.5f), Vector2.zero);

            _probes = new RectTransform[Spots.Length];
            for (int i = 0; i < Spots.Length; i++)
            {
                _probes[i] = Theme.NewRect("Spot" + i, _safe);
                Theme.Pin(_probes[i], Spots[i].pin, Spots[i].offset);
                _probes[i].sizeDelta = new Vector2(Width, Height);
            }

            _root = Theme.Tab(_safe, out _caption);
            _root.sizeDelta = new Vector2(Width, Height);
            _group = _root.gameObject.AddComponent<CanvasGroup>();
            _group.blocksRaycasts = _group.interactable = false;
            if (WearHudFrame(_root)) _caption.color = Theme.Ink; // the gold counter's card is light: dark ink, like its number
            _ink = _caption.color;
            _spot = -1;

            // Watch face on top: faint track under a ring that empties anticlockwise from twelve o'clock.
            var ring = Ring();
            var track = Theme.NewRect("Track", _root).gameObject.AddComponent<Image>();
            Face(track.rectTransform, ring, new Color(_ink.r, _ink.g, _ink.b, 0.22f));
            _fill = Theme.NewRect("Fill", _root).gameObject.AddComponent<Image>();
            Face(_fill.rectTransform, ring, _ink);
            _fill.type = Image.Type.Filled;
            _fill.fillMethod = Image.FillMethod.Radial360;
            _fill.fillOrigin = (int)Image.Origin360.Top;
            _fill.fillClockwise = false;

            // Time under the face, then a word on what's happening.
            _time = Object.Instantiate(_caption, _root);
            Theme.Pin(_time.rectTransform, new Vector2(0.5f, 0), new Vector2(0, 36));
            _time.rectTransform.sizeDelta = new Vector2(Width - 8, 42);
            _time.fontSize = 34;
            _time.alignment = TextAlignmentOptions.Center;

            Theme.Pin(_caption.rectTransform, new Vector2(0.5f, 0), new Vector2(0, 14));
            _caption.rectTransform.sizeDelta = new Vector2(Width - 24, 22); // inside the frame's side trim
            _caption.enableAutoSizing = true; // "Sewing time" and "Handing in" shrink to fit; short words stay at full size
            _caption.fontSizeMin = 10;
            _caption.fontSizeMax = 15;
            _caption.alignment = TextAlignmentOptions.Center;
            _shown = -1;
            _shownCaption = null;
            return true;
        }

        /// <summary>
        /// Dress the clock in the frame the game's own gold counter wears (dark wood with brass corners), so it
        /// reads as part of the workshop HUD. Keeps the plain name-tab look if the counter can't be found.
        /// </summary>
        internal static bool WearHudFrame(RectTransform root)
        {
            var back = root.Find("Back")?.GetComponent<Image>();
            var gold = Object.FindFirstObjectByType<GoldDisplay>(FindObjectsInactive.Include);
            if (back == null || gold == null) { Plugin.Log.LogInfo("Clock: no gold counter frame to copy."); return false; }

            Image frame = null;
            var t = gold.transform;
            for (int up = 0; up < 3 && t != null && frame == null; up++, t = t.parent)
            {
                frame = Framed(t);
                for (int i = 0; i < t.childCount && frame == null; i++) frame = Framed(t.GetChild(i));
            }
            if (frame == null) { Plugin.Log.LogInfo("Clock: gold counter has no sliced frame; keeping the tab look."); return false; }

            Plugin.Log.LogInfo($"Clock: wearing HUD frame '{frame.sprite.name}' from {frame.name} (border {frame.sprite.border}, ppu x{frame.pixelsPerUnitMultiplier}).");
            back.sprite = frame.sprite;
            back.type = Image.Type.Sliced;
            back.color = frame.color;
            back.pixelsPerUnitMultiplier = frame.pixelsPerUnitMultiplier;
            return true;
        }

        /// <summary>A visible 9-sliced image with real borders: a frame, not a fill or an icon.</summary>
        private static Image Framed(Transform t)
        {
            var img = t.GetComponent<Image>();
            if (img == null || img.sprite == null || img.type != Image.Type.Sliced || img.sprite.border == Vector4.zero) return null;
            var size = ((RectTransform)t).rect.size;
            return size.x >= 80 && size.y >= 40 ? img : null;
        }

        private static void Face(RectTransform rt, Sprite sprite, Color color)
        {
            Theme.Pin(rt, new Vector2(0.5f, 1), new Vector2(0, -12));
            rt.sizeDelta = new Vector2(60, 60);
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

        private static readonly Vector3[] Corners = new Vector3[4];

        /// <summary>Once a second: the first spot with none of the game's buttons under it (scenes and popups change what's where).</summary>
        private static void Place()
        {
            if (Time.unscaledTime < _nextPlace) return;
            _nextPlace = Time.unscaledTime + 1f;
            int best = 0;
            for (int i = 0; i < Spots.Length; i++)
            {
                if (Covers(ScreenRect(_probes[i], null))) continue;
                best = i;
                break;
            }
            if (best == _spot) return;
            _spot = best;
            Theme.Pin(_root, Spots[best].pin, Spots[best].offset);
            _root.pivot = new Vector2(0.5f, 0.5f); // grow from the middle when it pulses
            _root.anchoredPosition += new Vector2(Spots[best].pin.x > 0.5f ? -Width / 2 : Width / 2, Spots[best].pin.y > 0.5f ? -Height / 2 : Height / 2);
        }

        private static Rect ScreenRect(RectTransform rt, Camera cam)
        {
            rt.GetWorldCorners(Corners);
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, Corners[0]), b = RectTransformUtility.WorldToScreenPoint(cam, Corners[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        /// <summary>Would a clock here sit on one of the game's live buttons? Our own menus don't count.</summary>
        private static bool Covers(Rect spot)
        {
            var all = Selectable.allSelectablesArray;
            foreach (var s in all)
            {
                if (s == null || !s.isActiveAndEnabled || !s.interactable) continue;
                var canvas = s.GetComponentInParent<Canvas>();
                if (canvas == null) continue;
                var root = canvas.rootCanvas;
                if (root.name.StartsWith("DressmakerVersus.")) continue;
                var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
                var r = ScreenRect((RectTransform)s.transform, cam);
                if (r.width < 1 || r.height < 1) continue;
                if (r.Overlaps(spot)) return true;
            }
            return false;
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
