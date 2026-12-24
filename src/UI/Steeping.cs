using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DressmakerVersus
{
    /// <summary>
    /// "A cup of tea": a small falling-leaves puzzle for idle moments. Clumps of tea leaves drift into a cup that
    /// narrows towards the bottom; fill a layer and it steeps away. When the leaves reach the rim, they're read for a
    /// fortune. Opened from the "DM vX" tag on the title screen (and so in the lobby), or with "Tea break?" in the
    /// workshop once you've handed in. Keys only while it's open; closes the moment the match needs you.
    /// Nothing here touches the match or any save but its own best score.
    /// </summary>
    internal static class Steeping
    {
        private const int Cols = 10, Rows = 17;
        private const float Cell = 40;
        private const int LayersPerSteep = 6;

        /// <summary>Clumps of two to four leaves, as (x, y) cells.</summary>
        private static readonly Vector2Int[][] Clumps =
        {
            new[] { V(0, 0), V(1, 0) },
            new[] { V(0, 0), V(1, 0), V(2, 0) },
            new[] { V(0, 0), V(1, 0), V(0, 1) },
            new[] { V(0, 0), V(1, 0), V(0, 1), V(1, 1) },
            new[] { V(0, 0), V(1, 0), V(1, 1), V(2, 1) },
            new[] { V(0, 0), V(1, 0), V(2, 0), V(0, 1) },
        };

        private static readonly string[] Fortunes =
        {
            "A bird: something bold will serve you well this round.",
            "A key: the must-haves are easier than they look.",
            "A bell: good news arrives with the next brief.",
            "A ribbon: a finishing touch will tie it all together.",
            "A moon: trust the quieter colours tonight.",
            "A star: someone will love your dress more than you expect.",
            "A needle: patience now, and the seams will thank you.",
            "A flower: let the fabric do the talking.",
            "A teapot: a friend is about to surprise you.",
            "A crown: aim high; the judges are in a generous mood.",
            "A bridge: an old idea will carry you somewhere new.",
            "A butterfly: change the sleeves. Trust me.",
            "A spool: there's more thread left than you think.",
            "A heart: sew the one you'd wear yourself.",
            "A ladder: one rung at a time, and you'll reach the podium.",
            "A cat: be curious, and a little bit fussy.",
        };

        private static Canvas _canvas;
        private static RectTransform _board, _preview, _overlay;
        private static Image[,] _tea, _leaves;
        private static Image[,] _nextLeaves;
        private static TMP_Text _sips, _best, _steep, _overText;
        private static Sprite _leaf;
        private static float[,] _angles;

        private static bool[,] _filled;
        private static Vector2Int[] _clump, _next;
        private static Vector2Int _pos;
        private static int _score, _bestScore = -1, _layers, _level;
        private static bool _over;
        private static float _fallTimer, _holdTimer;
        private static int _holdDir;
        private static System.Random _rng;

        // The workshop's "Tea break?" button.
        private static Canvas _offerCanvas;
        private static GameObject _offer;

        public static bool IsOpen => _canvas != null;

        private static Vector2Int V(int x, int y) => new Vector2Int(x, y);

        /// <summary>The cup narrows towards the bottom: how many cells are walled off on each side of row y.</summary>
        private static int Inset(int y) => y < 2 ? 3 : y < 5 ? 2 : y < 9 ? 1 : 0;
        private static bool InCup(int x, int y) => y >= 0 && y < Rows && x >= Inset(y) && x < Cols - Inset(y);

        /// <summary>Somewhere idle play makes sense: the title screen and lobby, or the workshop after handing in.</summary>
        private static bool Allowed() =>
            Plugin.Scene == SceneNames.TitleScreen && !Match.Active
            || Match.Active && VersusProfile.InGame && Match.Phase == MatchPhase.Designing && Match.HaveHandedIn;

        public static void Open()
        {
            if (IsOpen || !Theme.Ready || !Allowed()) return;
            _canvas = Theme.Canvas("DressmakerVersus.Tea", 115);
            Theme.Backdrop(_canvas.transform, 0.55f);
            var panel = Theme.Panel(_canvas.transform, "A cup of tea", new Vector2(980, 960));
            Theme.CloseButton(panel, Close);

            var row = Theme.Row(panel, 48, TextAnchor.UpperCenter);
            Theme.Size(row, -1, -1, 1, 1);
            BuildCup(row);
            BuildSide(row);
            if (_bestScore < 0) _bestScore = LoadBest();
            Theme.Sound("pageTurnSound");
            NewGame();
        }

        public static void Close()
        {
            if (_canvas != null) Object.Destroy(_canvas.gameObject);
            _canvas = null;
            _tea = _leaves = _nextLeaves = null;
        }

        // ---------- building ----------

        private static void BuildCup(RectTransform row)
        {
            var holder = Theme.NewRect("Cup", row);
            Theme.Size(holder, Cols * Cell + 40, Rows * Cell + 60);

            _board = Theme.NewRect("Board", holder);
            _board.anchorMin = _board.anchorMax = new Vector2(0.5f, 0);
            _board.pivot = new Vector2(0.5f, 0);
            _board.anchoredPosition = new Vector2(0, 40);
            _board.sizeDelta = new Vector2(Cols * Cell, Rows * Cell);

            // The saucer under the cup.
            var saucer = Theme.NewRect("Saucer", holder).gameObject.AddComponent<Image>();
            saucer.sprite = Theme.RoundedFill;
            saucer.type = Image.Type.Sliced;
            saucer.color = new Color(0.82f, 0.77f, 0.72f);
            var srt = saucer.rectTransform;
            srt.anchorMin = srt.anchorMax = new Vector2(0.5f, 0);
            srt.pivot = new Vector2(0.5f, 0);
            srt.anchoredPosition = new Vector2(0, 14);
            srt.sizeDelta = new Vector2(Cols * Cell - 2 * 3 * Cell + 120, 22);

            _leaf = _leaf != null ? _leaf : MakeLeaf();
            _tea = new Image[Cols, Rows];
            _leaves = new Image[Cols, Rows];
            _angles = new float[Cols, Rows];
            var rnd = new System.Random(7);
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Cols; x++)
                {
                    if (!InCup(x, y)) continue;
                    var tea = Theme.NewRect($"Tea{x},{y}", _board).gameObject.AddComponent<Image>();
                    Place(tea.rectTransform, x, y, Cell);
                    tea.raycastTarget = false;
                    _tea[x, y] = tea;
                    var leaf = Theme.NewRect("Leaf", tea.transform).gameObject.AddComponent<Image>();
                    leaf.sprite = _leaf;
                    leaf.raycastTarget = false;
                    Theme.Stretch(leaf.rectTransform);
                    _angles[x, y] = (float)rnd.NextDouble() * 360f;
                    leaf.rectTransform.localEulerAngles = new Vector3(0, 0, _angles[x, y]);
                    leaf.enabled = false;
                    _leaves[x, y] = leaf;
                }

            // The cup's walls: an ink edge wherever the tea meets the outside.
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Cols; x++)
                {
                    if (!InCup(x, y)) continue;
                    if (!InCup(x - 1, y)) Wall(x * Cell - 3, y * Cell - (InCup(x, y - 1) ? 0 : 3), 3, Cell + (InCup(x, y - 1) ? 0 : 3));
                    if (!InCup(x + 1, y)) Wall((x + 1) * Cell, y * Cell - (InCup(x, y - 1) ? 0 : 3), 3, Cell + (InCup(x, y - 1) ? 0 : 3));
                    if (!InCup(x, y - 1)) Wall(x * Cell - 3, y * Cell - 3, Cell + 6, 3);
                }

            // The cup's rim, a line across the top.
            var rim = Theme.NewRect("Rim", _board).gameObject.AddComponent<Image>();
            rim.color = Theme.Ink;
            rim.raycastTarget = false;
            rim.rectTransform.anchorMin = new Vector2(0, 1);
            rim.rectTransform.anchorMax = new Vector2(1, 1);
            rim.rectTransform.pivot = new Vector2(0.5f, 0);
            rim.rectTransform.sizeDelta = new Vector2(16, 4);
            rim.rectTransform.anchoredPosition = Vector2.zero;

            // Game over: the reading, over the cup.
            _overlay = Theme.NewRect("Reading", _board);
            Theme.Stretch(_overlay);
            var shade = _overlay.gameObject.AddComponent<Image>();
            shade.sprite = Theme.RoundedFill;
            shade.type = Image.Type.Sliced;
            shade.color = new Color(0.93f, 0.89f, 0.84f, 0.93f);
            shade.raycastTarget = false;
            _overText = Theme.Text(_overlay, "", 30, body: true, align: TextAlignmentOptions.Center);
            Theme.Stretch(_overText.rectTransform);
            _overText.margin = new Vector4(24, 24, 24, 24);
            _overlay.gameObject.SetActive(false);
        }

        private static void BuildSide(RectTransform row)
        {
            var side = Theme.Column(row, 360, 14);
            Theme.Size(side, 360, -1, 0, 1);

            _sips = Theme.Text(side, "0 sips", 48, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            _sips.color = Theme.Accent;
            Theme.Size(_sips, 360, 60);
            _best = Theme.Text(side, "", 26, body: true, align: TextAlignmentOptions.Center, singleLine: true);
            _steep = Theme.Text(side, "", 26, body: true, align: TextAlignmentOptions.Center, singleLine: true);

            Theme.Spacer(side, 0, 0);
            Theme.Text(side, "Next", 28, align: TextAlignmentOptions.Center, singleLine: true);
            var holder = Theme.Row(side, 0);
            Theme.Size(holder, -1, 2 * Cell + 8);
            _preview = Theme.NewRect("Next", holder);
            Theme.Size(_preview, 3 * Cell, 2 * Cell);
            _nextLeaves = new Image[3, 2];
            for (int y = 0; y < 2; y++)
                for (int x = 0; x < 3; x++)
                {
                    var leaf = Theme.NewRect("Leaf", _preview).gameObject.AddComponent<Image>();
                    leaf.sprite = _leaf;
                    leaf.raycastTarget = false;
                    Place(leaf.rectTransform, x, y, Cell);
                    leaf.rectTransform.localEulerAngles = new Vector3(0, 0, 40 + 70 * x + 50 * y);
                    _nextLeaves[x, y] = leaf;
                }

            Theme.Spacer(side, 0, 1);
            var keys = Theme.Text(side,
                "<b>A</b> / <b>D</b>  move\n<b>W</b>  turn\n<b>S</b>  sink faster\n<b>Space</b>  drop\n<b>Esc</b>  close",
                26, body: true, align: TextAlignmentOptions.Center);
            keys.color = Theme.ButtonInk;
            keys.lineSpacing = 8;
            Theme.Size(Theme.Text(side, "Fill a layer of the cup and it steeps away.", 24, body: true, align: TextAlignmentOptions.Center), -1, 64);
        }

        private static void Wall(float x, float y, float w, float h)
        {
            var img = Theme.NewRect("Wall", _board).gameObject.AddComponent<Image>();
            img.color = Theme.Ink;
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.zero;
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static void Place(RectTransform rt, int x, int y, float cell)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.zero;
            rt.sizeDelta = new Vector2(cell, cell);
            rt.anchoredPosition = new Vector2(x * cell, y * cell);
        }

        /// <summary>A tea leaf: two arcs meeting in points, with a paler vein, drawn once.</summary>
        private static Sprite MakeLeaf()
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            var body = new Color(0.30f, 0.33f, 0.18f);
            var vein = new Color(0.55f, 0.55f, 0.32f);
            float r = n * 0.72f, off = r - n * 0.29f; // two circles whose overlap is the leaf
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    // Leaf along the diagonal: rotate into leaf space.
                    float cx = x + 0.5f - n / 2f, cy = y + 0.5f - n / 2f;
                    float u = (cx + cy) * 0.7071f, v = (cy - cx) * 0.7071f;
                    float d1 = Mathf.Sqrt(u * u + (v - off) * (v - off)), d2 = Mathf.Sqrt(u * u + (v + off) * (v + off));
                    float inside = Mathf.Clamp01(Mathf.Min(r - d1, r - d2) + 0.5f);
                    inside *= Mathf.Clamp01((n * 0.49f - Mathf.Abs(u)) + 0.5f);
                    float shade = 0.85f + 0.15f * Mathf.Clamp01(-v / (n * 0.2f) + 0.5f);
                    var c = body * shade;
                    if (Mathf.Abs(v) < 1.1f && Mathf.Abs(u) < n * 0.38f) c = Color.Lerp(c, vein, 0.8f);
                    c.a = inside;
                    px[y * n + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100);
        }

        // ---------- play ----------

        private static void NewGame()
        {
            _filled = new bool[Cols, Rows];
            _rng = new System.Random();
            _score = _layers = _level = 0;
            _over = false;
            _overlay.gameObject.SetActive(false);
            _next = Clumps[_rng.Next(Clumps.Length)];
            Spawn();
            Draw();
        }

        private static void Spawn()
        {
            _clump = _next;
            _next = Clumps[_rng.Next(Clumps.Length)];
            int w = _clump.Max(c => c.x) + 1, h = _clump.Max(c => c.y) + 1;
            _pos = new Vector2Int((Cols - w) / 2, Rows - h);
            _fallTimer = 0;
            if (!Fits(_clump, _pos)) GameOver();
        }

        private static bool Fits(Vector2Int[] clump, Vector2Int pos) =>
            clump.All(c => InCup(pos.x + c.x, pos.y + c.y) && !_filled[pos.x + c.x, pos.y + c.y]);

        private static float FallInterval => Mathf.Max(0.07f, 0.65f * Mathf.Pow(0.85f, _level));

        public static void Update()
        {
            if (_canvas == null)
            {
                _canvas = null; // destroyed with its scene
                UpdateOffer();
                return;
            }
            if (!Allowed())
            {
                bool voting = Match.Active && Match.Phase >= MatchPhase.Voting;
                Notify.Show(voting ? $"Time to vote! Your cup came to {Words.Plural(_score, "sip")}." : $"Tea's over: {Words.Plural(_score, "sip")}.", 5f);
                SaveBest();
                Close();
                return;
            }
            UpdateOffer();
            // Space and Enter would also "click" whatever button was last selected behind the cup (Ready, in the lobby).
            var events = UnityEngine.EventSystems.EventSystem.current;
            if (events != null && events.currentSelectedGameObject != null) events.SetSelectedGameObject(null);
            if (Input.GetKeyDown(KeyCode.Escape)) { SaveBest(); Close(); return; }

            if (_over)
            {
                if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return)) { Theme.Sound("pageTurnSound"); NewGame(); }
                return;
            }

            bool changed = false;
            int dir = (Key(KeyCode.A, KeyCode.LeftArrow) ? -1 : 0) + (Key(KeyCode.D, KeyCode.RightArrow) ? 1 : 0);
            if (Down(KeyCode.A, KeyCode.LeftArrow)) { changed |= Move(-1); _holdDir = -1; _holdTimer = 0.17f; }
            else if (Down(KeyCode.D, KeyCode.RightArrow)) { changed |= Move(1); _holdDir = 1; _holdTimer = 0.17f; }
            else if (dir != 0 && dir == _holdDir)
            {
                _holdTimer -= Time.unscaledDeltaTime;
                if (_holdTimer <= 0) { changed |= Move(dir); _holdTimer = 0.055f; }
            }
            else _holdDir = 0;

            if (Down(KeyCode.W, KeyCode.UpArrow)) changed |= Turn();
            if (Input.GetKeyDown(KeyCode.Space))
            {
                while (Fits(_clump, _pos + Vector2Int.down)) _pos += Vector2Int.down;
                Lock();
                Draw();
                return;
            }

            _fallTimer += Time.unscaledDeltaTime;
            float interval = Key(KeyCode.S, KeyCode.DownArrow) ? Mathf.Min(0.045f, FallInterval) : FallInterval;
            if (_fallTimer >= interval)
            {
                _fallTimer = 0;
                if (Fits(_clump, _pos + Vector2Int.down)) _pos += Vector2Int.down;
                else Lock();
                changed = true;
            }
            if (changed) Draw();
        }

        private static bool Key(KeyCode a, KeyCode b) => Input.GetKey(a) || Input.GetKey(b);
        private static bool Down(KeyCode a, KeyCode b) => Input.GetKeyDown(a) || Input.GetKeyDown(b);

        private static bool Move(int dx)
        {
            var to = _pos + new Vector2Int(dx, 0);
            if (!Fits(_clump, to)) return false;
            _pos = to;
            return true;
        }

        /// <summary>A quarter turn; nudged a step or two sideways if the cup's wall is in the way.</summary>
        private static bool Turn()
        {
            var turned = _clump.Select(c => new Vector2Int(c.y, -c.x)).ToArray();
            int minX = turned.Min(c => c.x), minY = turned.Min(c => c.y);
            turned = turned.Select(c => new Vector2Int(c.x - minX, c.y - minY)).ToArray();
            foreach (int dx in new[] { 0, -1, 1, -2, 2 })
            {
                var to = _pos + new Vector2Int(dx, 0);
                if (!Fits(turned, to)) continue;
                _clump = turned;
                _pos = to;
                return true;
            }
            return false;
        }

        private static void Lock()
        {
            foreach (var c in _clump) _filled[_pos.x + c.x, _pos.y + c.y] = true;
            int cleared = Steep();
            if (cleared > 0)
            {
                int[] sips = { 0, 100, 250, 450, 700 };
                _score += sips[Mathf.Min(cleared, 4)] * (_level + 1);
                _layers += cleared;
                _level = _layers / LayersPerSteep;
                Theme.Sound("eraserSound");
            }
            else Theme.Sound("pinInsert");
            Spawn();
        }

        /// <summary>Full layers steep away and the leaves above settle down a layer; any that land outside the narrower cup spill.</summary>
        private static int Steep()
        {
            int cleared = 0;
            for (int y = 0; y < Rows; y++)
            {
                bool full = true;
                for (int x = Inset(y); x < Cols - Inset(y); x++) full &= _filled[x, y];
                if (!full) continue;
                cleared++;
                for (int yy = y; yy < Rows; yy++)
                    for (int x = 0; x < Cols; x++)
                    {
                        bool above = yy + 1 < Rows && _filled[x, yy + 1];
                        _filled[x, yy] = above && InCup(x, yy);
                    }
                y--; // look at this layer again: it's new
            }
            return cleared;
        }

        private static void GameOver()
        {
            _over = true;
            bool record = _score > _bestScore;
            if (record) _bestScore = _score;
            SaveBest();
            // Read the leaves: the shape they settled in picks the fortune.
            int seed = 0;
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Cols; x++)
                    if (_filled[x, y]) seed = seed * 31 + x * 7 + y * 13;
            string fortune = Fortunes[Mathf.Abs(seed) % Fortunes.Length];
            _overText.text = $"<size=40>The leaves have settled</size>\n\n<i>{fortune}</i>\n\n" +
                             $"{Words.Plural(_score, "sip")}{(record && _score > 0 ? "  (your best yet!)" : "")}\n\n" +
                             "<size=26>Space for another cup</size>";
            _overlay.gameObject.SetActive(true);
            _overlay.SetAsLastSibling();
            Theme.Sound("letterWhoosh");
        }

        private static void Draw()
        {
            if (_leaves == null) return;
            var active = new HashSet<Vector2Int>(_over ? Enumerable.Empty<Vector2Int>() : _clump.Select(c => c + _pos));
            float depth = Mathf.Clamp01(_level / 8f);
            var teaTop = Color.Lerp(new Color(0.85f, 0.70f, 0.47f), new Color(0.52f, 0.32f, 0.19f), depth);
            var teaBottom = Color.Lerp(new Color(0.74f, 0.55f, 0.33f), new Color(0.38f, 0.22f, 0.13f), depth);
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Cols; x++)
                {
                    if (_tea[x, y] == null) continue;
                    _tea[x, y].color = Color.Lerp(teaBottom, teaTop, y / (float)(Rows - 1));
                    var leaf = _leaves[x, y];
                    bool on = _filled[x, y] || active.Contains(new Vector2Int(x, y));
                    leaf.enabled = on;
                    if (on) leaf.color = active.Contains(new Vector2Int(x, y)) ? Color.white : new Color(0.82f, 0.80f, 0.74f); // settled leaves a shade darker
                }
            for (int y = 0; y < 2; y++)
                for (int x = 0; x < 3; x++)
                    _nextLeaves[x, y].enabled = _next.Contains(new Vector2Int(x, y));
            _sips.text = Words.Plural(_score, "sip");
            _best.text = _bestScore > 0 ? $"Best: {Words.Plural(Mathf.Max(_bestScore, _score), "sip")}" : "";
            _steep.text = $"Steep {_level + 1}";
        }

        // ---------- the workshop's offer ----------

        /// <summary>After you've handed in, a small "Tea break?" button in the workshop's corner.</summary>
        private static void UpdateOffer()
        {
            bool want = !IsOpen && Theme.Ready && Match.Active && VersusProfile.InGame
                        && Match.Phase == MatchPhase.Designing && Match.HaveHandedIn;
            if (!want)
            {
                if (_offer != null) _offer.SetActive(false);
                return;
            }
            if (_offer == null)
            {
                if (_offerCanvas != null) Object.Destroy(_offerCanvas.gameObject);
                _offerCanvas = Theme.Canvas("DressmakerVersus.TeaOffer", 94, persistent: true);
                var b = Theme.Button(_offerCanvas.transform, "Tea break?", Open, 240, 60, 28);
                Theme.IgnoreLayout(b);
                Theme.Pin((RectTransform)b.transform, new Vector2(0, 0), new Vector2(28, 28));
                ((RectTransform)b.transform).sizeDelta = new Vector2(240, 60);
                _offer = b.gameObject;
            }
            if (!_offer.activeSelf) _offer.SetActive(true);
        }

        // ---------- best score ----------

        private static string BestPath => Path.Combine(Plugin.DataDir, "tea-best.txt");

        private static int LoadBest()
        {
            try { return File.Exists(BestPath) && int.TryParse(File.ReadAllText(BestPath).Trim(), out int b) ? b : 0; }
            catch { return 0; }
        }

        private static void SaveBest()
        {
            if (_score <= 0 || _score < LoadBest()) return;
            _bestScore = Mathf.Max(_bestScore, _score);
            try { File.WriteAllText(BestPath, _bestScore.ToString()); }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't keep the tea score: " + e.Message); }
        }
    }
}
