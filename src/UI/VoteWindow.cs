using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DressmakerVersus.Net;
using Framework;
using Steamworks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DressmakerVersus
{
    /// <summary>
    /// The end of each round and of the match, on one modal canvas: the ballot (rank every dress,
    /// shown by the name its maker gave it), the round results with the winner revealed last, the final
    /// podium and a slow scroll back through each round's best dress. Which view shows follows Match.Phase.
    /// </summary>
    internal static class VoteWindow
    {

        private static Canvas _canvas;
        private static RectTransform _panel, _body;
        private static Coroutine _anim;

        // Pictures still waiting for a photo or a Steam avatar, filled in as they arrive.
        private static readonly List<(CSteamID id, RawImage pic)> _photos = new List<(CSteamID, RawImage)>();
        private static readonly List<(CSteamID id, RawImage pic)> _faces = new List<(CSteamID, RawImage)>();
        private static float _nextFaceCheck;

        // Ballot view
        private static readonly List<CSteamID> _ranking = new List<CSteamID>();
        private static readonly Dictionary<CSteamID, RectTransform> _badges = new Dictionary<CSteamID, RectTransform>();
        private static TMP_Text _ballotStatus;
        private static Button _send, _restart, _countNow;
        private static bool _ballotDirty;
        private static string _ballotKey;
        private static float _nextBallotCheck;

        // Results view: the host's button or the waiting line, whoever is host right now.
        private static GameObject _hostButton, _waitLine;
        private static TMP_Text _waitText;

        public static bool IsOpen => _canvas != null;
        /// <summary>Open and on screen (not hidden behind the 3D view).</summary>
        public static bool IsShowing => _canvas != null && _canvas.gameObject.activeSelf;

        public static void Open()
        {
            if (!Theme.Ready) { Plugin.Log.LogError("Vote screen unavailable: menu templates weren't captured."); return; }
            Close();
            _canvas = Theme.Canvas("DressmakerVersus.Vote", 100);
            Theme.Backdrop(_canvas.transform, 0.6f);
            switch (Match.Phase)
            {
                case MatchPhase.Voting: ShowBallot(); break;
                case MatchPhase.Results: ShowResults(); break;
                case MatchPhase.Over: ShowPodium(); break;
                default: Close(); break;
            }
        }

        public static void Close()
        {
            if (_anim != null && Plugin.Instance != null) Plugin.Instance.StopCoroutine(_anim);
            _anim = null;
            if (_canvas != null) Object.Destroy(_canvas.gameObject);
            _canvas = null;
            _photos.Clear();
            _faces.Clear();
            _badges.Clear();
        }

        /// <summary>Called every frame: late photos and avatars drop in, the ballot keeps count.</summary>
        public static void Update()
        {
            if (!IsOpen) return;
            if (!Match.Active || !VersusProfile.InGame) { Close(); return; }
            Fill(_photos, id => Match.Photos.TryGetValue(id, out var t) ? t : null);
            if (_faces.Count > 0 && Time.unscaledTime >= _nextFaceCheck)
            {
                _nextFaceCheck = Time.unscaledTime + 0.25f; // Steam may still be downloading them
                Fill(_faces, FriendLobbies.Avatar);
            }
            if (_ballotStatus != null) RefreshBallot();
            if (_hostButton != null && _hostButton.activeSelf != Match.CanAdvance)
            {
                _hostButton.SetActive(Match.CanAdvance);
                _waitLine.SetActive(!Match.CanAdvance);
            }
            if (_waitText != null && _waitLine.activeSelf) _waitText.text = Match.WaitingLine() ?? "";
        }

        private static void Fill(List<(CSteamID id, RawImage pic)> waiting, Func<CSteamID, Texture> source)
        {
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                var (id, pic) = waiting[i];
                var tex = pic != null ? source(id) : null;
                if (pic != null && tex == null) continue;
                if (pic != null) Theme.SetPicture(pic, tex);
                waiting.RemoveAt(i);
            }
        }

        /// <summary>A picture of a player's dress (or face) that fills itself in once it arrives.</summary>
        private static RawImage Picture(List<(CSteamID, RawImage)> waiting, Transform parent, CSteamID id, Texture tex,
            float width, float height = -1, string caption = null)
        {
            var pic = Theme.RoundedPicture(parent, tex, width, height, caption);
            if (tex == null) waiting.Add((id, pic));
            return pic;
        }

        private static RawImage DressPicture(Transform parent, CSteamID id, float width, float height, bool caption = true) =>
            Picture(_photos, parent, id, Match.Photos.TryGetValue(id, out var t) ? t : null, width, height, caption ? PhotoCaption(id) : null);

        private static void NewPanel(string title, Vector2 size)
        {
            if (_panel != null) Object.Destroy(_panel.gameObject);
            _panel = Theme.Panel(_canvas.transform, title, size, -Theme.StatusBarInset / 2);
            _body = Theme.Column(_panel, -1, 14);
            _ballotStatus = null;
            _hostButton = _waitLine = null;
            _waitText = null;
            _countNow = null;
            _prompt = null;
            _slots.Clear();
            _views.Clear();
            _photos.Clear();
            _faces.Clear();
        }

        private static void Run(IEnumerator routine)
        {
            if (_anim != null) Plugin.Instance.StopCoroutine(_anim);
            _anim = Plugin.Instance.StartCoroutine(routine);
        }

        // ---------- ballot ----------

        private const float CardW = 366, CardPhoto = 230, BarH = 30, BarGap = 4;

        private static readonly List<Button> _slots = new List<Button>();
        private static TMP_Text _prompt;
        private static readonly List<(CSteamID id, Button button)> _views = new List<(CSteamID, Button)>();
        private static string _viewsKey;
        private static RequirementProgressDisplay _barPrefab;

        /// <summary>Hide the window (picks kept) while a dress is shown in 3D, and back.</summary>
        public static void SetHidden(bool hidden)
        {
            if (_canvas != null) _canvas.gameObject.SetActive(!hidden);
        }

        private static void ShowBallot()
        {
            _ranking.Clear();
            NewPanel("Rank the dresses", new Vector2(1640, 900));
            var brief = Theme.Text(_body, BriefLine(), 26, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            brief.color = Theme.ButtonInk;
            Theme.Size(brief, -1, 34);

            // Your ranking, one slot per place: fills as dresses are clicked; click a slot to take that pick back.
            int n = Match.VoteOrder.Count;
            var strip = Theme.Row(_body, 12);
            Theme.Size(strip, -1, 68);
            Theme.Size(Theme.Text(strip, "Your ranking:", 28, singleLine: true, fit: true), 190, 64);
            float slotW = Mathf.Min(240, (1500 - 190 - 12 * n) / (float)Mathf.Max(1, n));
            for (int i = 0; i < n; i++)
            {
                int place = i;
                var slot = Theme.Button(strip, "", () => Unrank(place), slotW, 64, 24);
                var t = slot.GetComponentInChildren<TMP_Text>(true);
                t.textWrappingMode = TextWrappingModes.Normal; // a long name takes two lines
                t.overflowMode = TextOverflowModes.Ellipsis;
                t.alignment = TextAlignmentOptions.Left;
                t.lineSpacing = -12;
                const float medal = 46;
                t.margin = new Vector4(16 + medal + 10, 2, 16, 2);
                var m = Medals.Medal(slot.transform, i + 1, medal, out _);
                Theme.IgnoreLayout(m);
                Theme.Pin(m, new Vector2(0, 0.5f), new Vector2(14, 0));
                m.sizeDelta = new Vector2(medal, medal);
                _slots.Add(slot);
            }

            _prompt = Theme.Text(_body, "", 34, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            _prompt.color = Theme.Accent;
            Theme.Size(_prompt, -1, 44);

            // The dresses, scrolling if there are more than fit.
            int rows = Match.VoteOrder.Select(id => Match.Submissions.TryGetValue(id, out var s) ? s.objectives?.Count ?? 0 : 0).DefaultIfEmpty(0).Max();
            rows = Mathf.Max(1, rows);
            float cellH = 16 + CardPhoto + 4 + 32 + 4 + rows * (BarH + BarGap) + 4 + 46 + 16;
            var viewport = Theme.NewRect("Viewport", _body);
            Theme.Size(viewport, -1, -1, 1, 1);
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0); // catches the scroll wheel
            var content = Theme.NewRect("Dresses", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.sizeDelta = Vector2.zero;
            var g = content.gameObject.AddComponent<GridLayoutGroup>();
            g.cellSize = new Vector2(CardW, cellH);
            g.spacing = new Vector2(22, 18);
            g.childAlignment = TextAnchor.UpperCenter;
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = Mathf.Clamp(n, 1, 4);
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            foreach (var id in Match.VoteOrder) Card(content, id, rows);
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40;

            var foot = Theme.Row(_body, 24);
            _restart = Theme.Button(foot, "Start over", () => { _ranking.Clear(); _ballotDirty = true; Theme.Sound("eraserSound"); }, 230, 64, 28);
            _ballotStatus = Theme.Text(foot, "", 28, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            Theme.Size(_ballotStatus, -1, 64, 1);
            _send = Theme.Button(foot, "Send my vote", () =>
            {
                if (_ranking.Count != Match.VoteOrder.Count || Match.HaveVoted) return;
                Theme.Sound("letterWhoosh");
                Match.SendBallot(new List<CSteamID>(_ranking));
            }, 340, 76, 34);
            // Once the host has voted, they needn't wait on someone who's wandered off.
            _countNow = Theme.Button(foot, "Count the votes", Match.HostCountVotes, 340, 76, 30);
            _ballotDirty = true;
            _viewsKey = null;
            RefreshBallot();
        }

        private static void Card(RectTransform grid, CSteamID id, int rows)
        {
            var card = Theme.Group(grid, 4);
            var button = card.gameObject.AddComponent<Button>();
            button.targetGraphic = card.GetComponent<Image>();
            button.onClick.AddListener(() => ToggleRank(id));

            // Square, like the studio's photos, so nothing is cut off.
            var photoRow = Theme.Row(card, 0);
            Theme.Size(photoRow, -1, CardPhoto);
            var picHolder = Theme.NewRect("Photo", photoRow);
            Theme.Size(picHolder, CardPhoto, CardPhoto);
            Theme.Stretch(Theme.HolderOf(DressPicture(picHolder, id, CardPhoto, CardPhoto))); // fill the slot (not a layout group)

            // Place medal and "Yours" in the card's margins either side of the photo, never over the dress.
            float margin = (CardW - CardPhoto) / 2 - 8;
            float medalSize = Mathf.Min(margin, 60);
            var medal = Medals.Medal(card, 1, medalSize, out _);
            Theme.IgnoreLayout(medal);
            Theme.Pin(medal, new Vector2(0, 1), new Vector2(8 + (margin - medalSize) / 2, -14));
            medal.sizeDelta = new Vector2(medalSize, medalSize);
            medal.gameObject.SetActive(false);
            _badges[id] = medal;
            if (id == SteamLobby.Me)
            {
                // Same outlined look as the medals opposite, in the accent red, so it reads as a tag, not a place.
                var mine = Medals.Tag(card, "Yours", margin, 34);
                Theme.IgnoreLayout(mine);
                Theme.Pin(mine, new Vector2(1, 1), new Vector2(-8, -14 - (medalSize - 34) / 2));
            }

            Theme.Size(Theme.Text(card, Match.DressName(id), 28, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 32);
            Bars(card, id, rows);

            var viewRow = Theme.Row(card, 0);
            Theme.Size(viewRow, -1, 46);
            var view = Theme.Button(viewRow, "See it in 3D", () => DressView.Open(id, Match.DressName(id)), 240, 46, 24);
            _views.Add((id, view));
        }

        /// <summary>Each must-have's score, drawn with the sketchbook sidebar's own progress bars.</summary>
        private static void Bars(RectTransform card, CSteamID id, int rows)
        {
            var holder = Theme.NewRect("MustHaves", card);
            var layout = holder.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = BarGap;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            Theme.Size(holder, -1, rows * (BarH + BarGap));

            Match.Submissions.TryGetValue(id, out var sub);
            if (sub == null || !sub.hasDress || sub.objectives == null || sub.objectives.Count == 0)
            {
                var note = Theme.Text(holder, MustHaveLine(id), 22, body: true, align: TextAlignmentOptions.Center, fit: true);
                note.color = Theme.ButtonInk;
                Theme.Size(note, -1, BarH * 2);
                return;
            }
            foreach (var o in sub.objectives) Bar(holder, o, CardW - 48);
        }

        /// <summary>One must-have's score as the sketchbook sidebar draws it (plain text if its bar can't be found).</summary>
        internal static void Bar(RectTransform parent, ObjectiveScore o, float width)
        {
            var slot = Theme.NewRect("Bar", parent);
            Theme.Size(slot, -1, BarH);
            string label = o.label ?? o.text ?? "";
            string score = o.numeric ? $"{Mathf.FloorToInt(o.current)}/{Mathf.RoundToInt(o.target)}" : "";
            var prefab = BarPrefab();
            if (prefab != null)
            {
                try
                {
                    var d = Object.Instantiate(prefab, slot, false);
                    d.enabled = false; // no animation or sound: these are final scores
                    var rt = (RectTransform)d.transform;
                    float h0 = rt.rect.height > 1 ? rt.rect.height : 40f;
                    float k = BarH / h0;
                    rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.anchoredPosition = Vector2.zero;
                    rt.localScale = Vector3.one * k;
                    rt.sizeDelta = new Vector2(width / k, h0);
                    var t = HarmonyLib.Traverse.Create(d);
                    Color C(string f) => t.Field(f).GetValue<Color>();
                    float f01 = o.numeric && o.target > 0 ? Mathf.Clamp01(o.current / o.target) : o.met ? 1f : 0f;
                    d.labelText.text = label;
                    d.labelText.enableAutoSizing = true; // long must-haves shrink to fit rather than trail off
                    d.labelText.fontSizeMax = d.labelText.fontSize;
                    d.labelText.fontSizeMin = d.labelText.fontSize * 0.55f;
                    d.scoreText.text = score + (o.met ? (o.numeric ? " " : "") + "<sprite name=\"tick\">" : "");
                    d.scoreText.color = C("scoreColour");
                    d.fill.fillAmount = d.flash.fillAmount = f01;
                    d.fill.color = o.met ? C("barColourComplete") : C("barColourIncomplete");
                    d.outline.color = o.met ? C("outlineColourComplete") : C("outlineColourIncomplete");
                    foreach (var gr in d.GetComponentsInChildren<Graphic>(true)) gr.raycastTarget = false; // clicks go to the card
                    slot.gameObject.AddComponent<BarFit>().Init(rt, k, h0); // follow the row's width from now on
                    return;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("Couldn't draw a must-have bar: " + e.Message);
                    foreach (Transform c in slot) Object.Destroy(c.gameObject);
                }
            }
            var line = Theme.Text(slot, $"{label}  {score}{(o.met ? "  \u2713" : "")}", 22, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            line.color = o.met ? Theme.Ink : Theme.ButtonInk;
            Theme.Stretch(line.rectTransform);
        }

        /// <summary>The sketchbook sidebar's progress-bar row, from the workshop's commission display.</summary>
        private static RequirementProgressDisplay BarPrefab()
        {
            if (_barPrefab != null) return _barPrefab;
            try
            {
                var display = Object.FindObjectsByType<ComissionScoreDisplay>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
                if (display != null) _barPrefab = HarmonyLib.Traverse.Create(display).Field("scorePrefab").GetValue<RequirementProgressDisplay>();
                if (_barPrefab == null) Plugin.Log.LogWarning("Must-have bars unavailable; showing them as text.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("Must-have bars unavailable: " + e.Message); }
            return _barPrefab;
        }

        private static void ToggleRank(CSteamID id)
        {
            if (Match.HaveVoted) return;
            if (_ranking.Remove(id)) Theme.Sound("pathItemRemove");
            else { _ranking.Add(id); Theme.Sound("pinInsert"); }
            _ballotDirty = true;
        }

        private static void Unrank(int place)
        {
            if (Match.HaveVoted || place >= _ranking.Count) return;
            _ranking.RemoveAt(place);
            Theme.Sound("pathItemRemove");
            _ballotDirty = true;
        }

        /// <summary>What to do next, in so many words.</summary>
        private static string Prompt(int ranked, int total)
        {
            if (Match.HaveVoted) return "Vote sent!";
            if (ranked == 0) return total == 1 ? "Click the dress to rank it" : "Click your favourite dress first";
            if (ranked < total - 1) return $"Now click your {Words.Ordinal(ranked + 1)} favourite";
            if (ranked == total - 1) return $"Last one: click the dress that's left to put it {Words.Ordinal(total)}";
            return "All ranked! Send your vote, or click a pick above to change it";
        }

        /// <summary>Redraws the picks when the ranking changes; the lines under them four times a second (ballots, leavers, the vote's clock).</summary>
        private static void RefreshBallot()
        {
            bool voted = Match.HaveVoted;
            if (_ballotDirty)
            {
                foreach (var kv in _badges)
                {
                    int place = _ranking.IndexOf(kv.Key);
                    kv.Value.gameObject.SetActive(place >= 0);
                    if (place >= 0) Medals.Set(kv.Value, place + 1);
                }
                for (int i = 0; i < _slots.Count; i++)
                {
                    bool filled = i < _ranking.Count;
                    // The slot's medal says the place; the label is the dress put there.
                    Theme.SetLabel(_slots[i], filled ? Match.DressName(_ranking[i]) : "");
                    // No pressed outline here: its side flourishes run over the dress name in a slot this small.
                    _slots[i].GetComponentInChildren<TMP_Text>(true).color = Theme.Ink;
                    _slots[i].interactable = filled && !voted;
                    _slots[i].gameObject.GetOrAddComponent<CanvasGroup>().alpha = filled ? 1f : 0.5f;
                }
            }
            else if (Time.unscaledTime < _nextBallotCheck) return;
            _nextBallotCheck = Time.unscaledTime + 0.25f;

            // The 3D buttons wake up as the dresses arrive.
            string views = string.Concat(_views.Select(v => DressView.Has(v.id) ? "1" : "0"));
            if (views != _viewsKey)
            {
                _viewsKey = views;
                foreach (var (id, b) in _views)
                {
                    bool has = DressView.Has(id);
                    bool sewn = Match.Submissions.TryGetValue(id, out var s) && s.hasDress;
                    Theme.SetLabel(b, has ? "See it in 3D" : sewn ? "3D on its way..." : "Nothing to see");
                    Theme.SetEnabled(b, has);
                }
            }

            int total = Match.VoteOrder.Count;
            string text = voted ? Match.WaitingLine() ?? "Vote sent!" : "";
            if (!voted && Match.VoteEndsAt > 0)
            {
                int left = Mathf.Max(0, Mathf.CeilToInt(Match.VoteEndsAt - Time.realtimeSinceStartup));
                text = left > 0 ? $"{left / 60}:{left % 60:00} left to vote" : "Voting's closed";
            }
            bool countNow = voted && SteamLobby.IsHost && Match.WaitingOn.Count > 0;
            string key = text + countNow + _ranking.Count + voted;
            if (!_ballotDirty && key == _ballotKey) return;
            _ballotDirty = false;
            _ballotKey = key;
            _ballotStatus.text = text;
            _prompt.text = Prompt(_ranking.Count, total);
            Theme.SetEnabled(_send, !voted && _ranking.Count == total);
            Theme.SetEnabled(_restart, !voted && _ranking.Count > 0);
            _send.gameObject.SetActive(!countNow);
            _countNow.gameObject.SetActive(countNow);
            if (voted) foreach (var s in _slots) s.interactable = false;
        }

        // ---------- round results ----------

        private static void ShowResults()
        {
            bool last = Match.RoundIndex + 1 >= Match.RoundCount;
            NewPanel("The votes are in", new Vector2(1640, 900));
            Theme.Size(Theme.Text(_body, BriefLine(), 30, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 40);

            var standings = Match.RoundStandings;
            var columns = Theme.Row(_body, 36, TextAnchor.UpperCenter, fill: true);

            // Left: the winner, revealed last.
            var left = Theme.Column(columns, 660, 10);
            var winnerBox = Theme.Group(left, 10, fill: true);
            var winnerGroup = winnerBox.gameObject.AddComponent<CanvasGroup>();
            if (standings.Count > 0)
            {
                var w = standings[0].id;
                var tied = standings.Where(s => s.place == 1).Select(s => s.id).ToList();
                for (int i = 0; i < Mathf.Min(TestSeed.FakePlaces, 2); i++) tied.Add(w); // test only: a made-up tie
                if (tied.Count == 1)
                {
                    Theme.Size(Theme.Text(winnerBox, "Best dress", 30, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 40);
                    DressPicture(Theme.Row(winnerBox, 0), w, 420, 420);
                    Theme.Size(Theme.Text(winnerBox, Match.DressName(w), 44, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 56);
                    var by = Theme.Text(winnerBox, $"by {SteamLobby.Name(w)}  \u00b7  {PointsLine(w)}", 26, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                    by.color = Theme.ButtonInk;
                    Theme.Size(by, -1, 36);
                }
                else
                {
                    // A tie for best dress: every winner side by side, each with its name and maker, the shared points below.
                    var stack = winnerBox.GetComponent<VerticalLayoutGroup>();
                    stack.childForceExpandHeight = false;
                    stack.childAlignment = TextAnchor.MiddleCenter;
                    var title = Theme.Text(winnerBox, tied.Count == 2 ? "It's a tie!" : $"A {tied.Count}-way tie!", 36, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                    title.color = Theme.Accent;
                    Theme.Size(title, -1, 44);
                    float gap = 16, colW = (600 - gap * (tied.Count - 1)) / tied.Count, pic = Mathf.Min(300, colW);
                    var side = Theme.Row(winnerBox, gap, TextAnchor.UpperCenter);
                    foreach (var t in tied)
                    {
                        var col = Theme.Column(side, colW, 6);
                        Theme.Size(col, colW, -1, 0, 0); // only as tall as its dress, so the group can centre
                        DressPicture(Theme.Row(col, 0), t, pic, pic);
                        Theme.Size(Theme.Text(col, Match.DressName(t), tied.Count == 2 ? 32 : 26, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 42);
                        var maker = Theme.Text(col, "by " + SteamLobby.Name(t), 24, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                        maker.color = Theme.ButtonInk;
                        Theme.Size(maker, -1, 32);
                    }
                    var shared = Theme.Text(winnerBox, $"{PointsLine(w)} each", 26, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                    shared.color = Theme.ButtonInk;
                    Theme.Size(shared, -1, 36);
                }
            }

            // Right: everyone's place, revealed from last to first.
            var right = Theme.Column(columns, -1, 10);
            Theme.Size(Theme.Text(right, "This round", 36, singleLine: true, fit: true), -1, 48);
            var list = Theme.Group(right, 6, fill: true);
            var rows = new List<CanvasGroup>();
            foreach (var s in standings)
            {
                var row = Theme.Row(list, 14);
                Theme.Size(row, -1, 78);
                Medals.Medal(row, s.place, 64, out _);
                Picture(_faces, row, s.id, FriendLobbies.Avatar(s.id), 64);
                Theme.Size(Theme.Text(row, $"{Match.DressName(s.id)}  <size=70%>{SteamLobby.Name(s.id)}</size>", 30, singleLine: true, fit: true), -1, 78, 1);
                Theme.Size(Theme.Text(row, PointsShort(s.id), 28, align: TextAlignmentOptions.Right, singleLine: true, fit: true), 120, 78);
                var total = Theme.Text(row, Match.TotalOf(s.id) + " total", 24, body: true, align: TextAlignmentOptions.Right, singleLine: true, fit: true);
                total.color = Theme.ButtonInk;
                Theme.Size(total, 110, 78);
                rows.Add(row.gameObject.AddComponent<CanvasGroup>());
            }

            var foot = Theme.Row(_body, 24);
            Theme.Spacer(foot, 1, 0);
            _hostButton = Theme.Button(foot, last ? "Final results" : "Next round", Match.HostNextRound, 320, 72, 32).gameObject;
            var wait = Theme.Text(foot, Match.WaitingLine() ?? "", 28, align: TextAlignmentOptions.Right, singleLine: true, fit: true);
            Theme.Size(wait, 640, 72);
            _waitLine = wait.gameObject;
            _waitText = wait;
            _hostButton.SetActive(Match.CanAdvance);
            _waitLine.SetActive(!Match.CanAdvance);

            Run(RevealResults(rows, winnerGroup, winnerBox));
        }

        /// <summary>Places appear from last to first, then the winner pops in with confetti.</summary>
        private static IEnumerator RevealResults(List<CanvasGroup> rows, CanvasGroup winner, RectTransform winnerBox)
        {
            foreach (var r in rows) r.alpha = 0;
            winner.alpha = 0;
            yield return new WaitForSecondsRealtime(0.6f);
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                if (rows[i] == null) yield break;
                Fx.FadeIn(rows[i], 0f);
                Theme.Sound("scoreDisplayIncrement");
                yield return new WaitForSecondsRealtime(i == 0 ? 0.9f : 0.55f);
            }
            if (winner == null) yield break;
            winner.alpha = 1;
            Fx.Pop(winnerBox);
            Celebrate(90);
        }

        private static void Celebrate(int confetti)
        {
            Theme.Sound("unlockFanfareSound");
            Theme.Sound("confettiSound");
            Fx.Confetti(_panel, confetti);
            _anim = null;
        }

        // ---------- final podium ----------

        private static void ShowPodium()
        {
            NewPanel("Final results", new Vector2(1640, 900));
            var standings = Match.MatchStandings;
            for (int i = 0, extra = TestSeed.FakePlaces; i < extra && standings.Count > 0; i++)
            {
                // Test only: fill the podium with made-up places, some tied, below the real ones.
                var last = standings[standings.Count - 1];
                int place = i % 3 == 2 ? last.place : standings.Count + 1;
                standings.Add(new Standing { id = last.id, points = Mathf.Max(0, last.points - (place == last.place ? 0 : 1)), place = place });
            }
            var stars = standings.Where(s => s.place == 1).Select(s => SteamLobby.Name(s.id)).ToList();
            string headline = stars.Count == 0 ? ""
                : stars.Count == 1 ? $"{stars[0]} is the star of the sewing circle!"
                : $"{string.Join(" and ", stars)} share the crown!";
            Theme.Size(Theme.Text(_body, headline, 40, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 56);

            // Podium: everyone gets a step. The winner stands in the middle, 2nd to the left, 3rd to the right, and
            // so on outwards, each step lower. Gold, silver and bronze for the top three; plain after that.
            // Step height follows the place, so ties stand level and share a colour.
            int count = standings.Count;
            float gap = count > 5 ? 14 : 28;
            float colW = Mathf.Min(330, (1500 - gap * (count - 1)) / Mathf.Max(1, count));
            var order = new List<int>();
            for (int i = 0; i < count; i++)
                if (i % 2 == 1) order.Insert(0, i); else order.Add(i);
            var podium = Theme.Row(_body, gap, TextAnchor.LowerCenter);
            Theme.Size(podium, -1, 560);
            var blocks = new List<(LayoutElement block, float height)>();
            foreach (int slot in order)
            {
                var s = standings[slot];
                int p = s.place;
                bool medal = p <= 3;
                var col = Theme.Column(podium, colW, 8);
                col.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.LowerCenter;
                float face = p == 1 ? 128 : medal ? 100 : 76;
                var faceRow = Theme.Row(col, 0);
                Theme.Size(faceRow, -1, face);
                Picture(_faces, faceRow, s.id, FriendLobbies.Avatar(s.id), face);
                Theme.Size(Theme.Text(col, SteamLobby.Name(s.id), p == 1 ? 44 : medal ? 36 : 28, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, medal ? 56 : 42);
                var pts = Theme.Text(col, Words.Points(s.points), medal ? 30 : 24, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                pts.color = Theme.ButtonInk;
                Theme.Size(pts, -1, medal ? 48 : 36);
                float height = PodiumStep(p);
                var block = Medals.Plate(col, p);
                var label = Theme.Text(block, Words.Ordinal(p), p == 1 ? 72 : medal ? 56 : 40, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                label.color = Medals.Ink;
                Theme.Size(label, -1, Mathf.Min(110, height - 24));
                var le = block.gameObject.GetOrAddComponent<LayoutElement>();
                le.minHeight = le.preferredHeight = 0;
                blocks.Add((le, height));
            }

            Theme.Spacer(_body, 0, 1);
            var foot = Theme.Row(_body, 32);
            Theme.Button(foot, "Look back at the best dresses", ShowLookBack, 480, 72, 30);
            Theme.Button(foot, "Back to the lobby", Match.ReturnToLobby, 340, 72, 30);
            Run(RaisePodium(blocks, standings.Count > 0));
        }

        /// <summary>How tall a place's podium step stands: the top three tall, everyone after a little lower each.</summary>
        private static float PodiumStep(int place) =>
            place == 1 ? 260 : place == 2 ? 190 : place == 3 ? 130 : Mathf.Max(56, 96 - 12 * (place - 4));

        private static IEnumerator RaisePodium(List<(LayoutElement block, float height)> blocks, bool hasWinner)
        {
            yield return new WaitForSecondsRealtime(0.4f);
            Theme.Sound("successSound");
            for (float t = 0; t < 1.2f; t += Time.unscaledDeltaTime)
            {
                float k = Fx.EaseOut(t / 1.2f, 3);
                foreach (var (block, height) in blocks)
                    if (block != null) block.minHeight = block.preferredHeight = height * k;
                yield return null;
            }
            foreach (var (block, height) in blocks)
                if (block != null) block.minHeight = block.preferredHeight = height;
            if (hasWinner) Celebrate(140);
            else _anim = null;
        }

        // ---------- look back ----------

        private const float ScrollSpeed = 70f;

        /// <summary>Each round's brief and best dress, scrolling slowly by; scroll by hand any time.</summary>
        private static void ShowLookBack()
        {
            Theme.Sound("newspaperSound");
            NewPanel("The best of the match", new Vector2(1500, 900));

            var viewport = Theme.NewRect("Viewport", _body);
            Theme.Size(viewport, -1, -1, 1, 1);
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0); // catches the scroll wheel
            var content = Theme.NewRect("Content", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.sizeDelta = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 40;
            layout.padding = new RectOffset(80, 80, 40, 60);
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            foreach (var r in Match.History)
            {
                var section = Theme.Group(content, 10);
                Theme.Size(Theme.Text(section, $"Round {r.index + 1}, set by {r.setter}", 40, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 52);
                Theme.Text(section, $"\u201c{r.theme}\u201d", 30, body: true, align: TextAlignmentOptions.Center);
                if (!string.IsNullOrEmpty(r.style))
                    Theme.Text(section, "For " + r.style, 26, body: true, align: TextAlignmentOptions.Center, fit: true).color = Theme.ButtonInk;
                if (r.mustHaves.Count > 0)
                    Theme.Text(section, "Must-haves: " + string.Join("  \u00b7  ", r.mustHaves), 24, body: true, align: TextAlignmentOptions.Center).color = Theme.ButtonInk;
                var picRow = Theme.Row(section, 0);
                Theme.RoundedPicture(picRow, r.photo, 560, 560, "No photo of this one");
                Theme.Size(Theme.Text(section, $"Best dress: {r.dressName} by {SteamLobby.Name(r.winner)}  ({Words.Points(r.winnerPoints)})", 34,
                    align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 48);
            }
            var end = Theme.Group(content, 14);
            Theme.Text(end, "Thanks for sewing together!", 44, align: TextAlignmentOptions.Center);
            Theme.Button(Theme.Row(end, 0), "Back to the lobby", Match.ReturnToLobby, 360, 76, 32);

            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40;

            var foot = Theme.Row(_body, 32);
            Theme.Button(foot, "Back to the podium", ShowPodium, 340, 64, 28);
            Theme.Button(foot, "Back to the lobby", Match.ReturnToLobby, 340, 64, 28);
            Run(AutoScroll(scroll));
        }

        /// <summary>Drift down the page; any wheel or drag pauses it for a few seconds.</summary>
        private static IEnumerator AutoScroll(ScrollRect scroll)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            float pausedUntil = 0;
            while (scroll != null)
            {
                if (Input.mouseScrollDelta.y != 0 || Input.GetMouseButton(0)) pausedUntil = Time.unscaledTime + 4f;
                float overflow = scroll.content.rect.height - scroll.viewport.rect.height;
                if (overflow > 0 && Time.unscaledTime >= pausedUntil && scroll.verticalNormalizedPosition > 0)
                    scroll.verticalNormalizedPosition = Mathf.Max(0, scroll.verticalNormalizedPosition - ScrollSpeed * Time.unscaledDeltaTime / overflow);
                yield return null;
            }
        }

        // ---------- text ----------

        private static string BriefLine() => string.IsNullOrEmpty(Match.CurrentTheme) ? "" : $"\u201c{Match.CurrentTheme}\u201d";

        /// <summary>What the empty picture says: why there's no photo, or that it's still on its way.</summary>
        private static string PhotoCaption(CSteamID id)
        {
            if (!Match.Submissions.TryGetValue(id, out var s)) return "Photo on its way...";
            if (!s.hasDress) return "Nothing sewn in time";
            return s.hasPhoto ? "Photo on its way..." : "No photo";
        }

        private static string MustHaveLine(CSteamID id)
        {
            if (!Match.Submissions.TryGetValue(id, out var s)) return "";
            if (!s.hasDress) return "Nothing sewn in time";
            return s.objectivesTotal == 0 ? "No must-haves" : s.allMet ? "Every must-have met" : $"{s.objectivesMet} of {s.objectivesTotal} must-haves";
        }

        private static string PointsShort(CSteamID id) => "+" + Match.RoundPointsOf(id) + (Match.RoundBonus.Contains(id) ? "*" : "");

        private static string PointsLine(CSteamID id) =>
            "+" + Words.Points(Match.RoundPointsOf(id)) + (Match.RoundBonus.Contains(id) ? " (1 for meeting every must-have)" : "");
    }
}
