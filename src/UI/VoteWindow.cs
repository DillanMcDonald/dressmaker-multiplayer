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
        private const float CardWidth = 360, PhotoW = 330, PhotoH = 186;

        private static Canvas _canvas;
        private static RectTransform _panel, _body;
        private static Coroutine _anim;

        // Pictures still waiting for a photo or a Steam avatar, filled in as they arrive.
        private static readonly List<(CSteamID id, RawImage pic)> _photos = new List<(CSteamID, RawImage)>();
        private static readonly List<(CSteamID id, RawImage pic)> _faces = new List<(CSteamID, RawImage)>();
        private static float _nextFaceCheck;

        // Ballot view
        private static readonly List<CSteamID> _ranking = new List<CSteamID>();
        private static readonly Dictionary<CSteamID, TMP_Text> _badges = new Dictionary<CSteamID, TMP_Text>();
        private static TMP_Text _ballotStatus;
        private static Button _send, _restart, _countNow;
        private static bool _ballotDirty;
        private static string _ballotKey;
        private static float _nextBallotCheck;

        // Results view: the host's button or the waiting line, whoever is host right now.
        private static GameObject _hostButton, _waitLine;
        private static TMP_Text _waitText;

        public static bool IsOpen => _canvas != null;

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
            _photos.Clear();
            _faces.Clear();
        }

        private static void Run(IEnumerator routine)
        {
            if (_anim != null) Plugin.Instance.StopCoroutine(_anim);
            _anim = Plugin.Instance.StartCoroutine(routine);
        }

        // ---------- ballot ----------

        private static void ShowBallot()
        {
            _ranking.Clear();
            NewPanel($"Round {Match.RoundIndex + 1}: time to vote", new Vector2(1640, 900));
            Theme.Text(_body, "Click the dresses from your favourite to your least favourite. Nobody can see whose is whose; yours is marked just for you.",
                26, body: true, align: TextAlignmentOptions.Center, fit: true).color = Theme.ButtonInk;
            Theme.Size(Theme.Text(_body, BriefLine(), 30, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 40);

            var grid = Theme.NewRect("Dresses", _body);
            Theme.Size(grid, -1, -1, 1, 1);
            var g = grid.gameObject.AddComponent<GridLayoutGroup>();
            g.cellSize = new Vector2(CardWidth, 292);
            g.spacing = new Vector2(22, 18);
            g.childAlignment = TextAnchor.UpperCenter;
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = 4;
            foreach (var id in Match.VoteOrder) Card(grid, id);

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
            RefreshBallot();
        }

        private static void Card(RectTransform grid, CSteamID id)
        {
            var card = Theme.Group(grid, 4);
            var button = card.gameObject.AddComponent<Button>();
            button.targetGraphic = card.GetComponent<Image>();
            button.onClick.AddListener(() => ToggleRank(id));

            var picHolder = Theme.NewRect("Photo", card);
            Theme.Size(picHolder, PhotoW, PhotoH);
            Theme.Stretch(Theme.HolderOf(DressPicture(picHolder, id, PhotoW, PhotoH))); // fill the slot (not a layout group)

            // Place badge in the photo's corner, in the game's dark name-tab style.
            var badge = Theme.Tab(picHolder, out var badgeText);
            Theme.Pin(badge, new Vector2(0, 1), new Vector2(-6, 8));
            badge.sizeDelta = new Vector2(96, 48);
            Theme.Stretch(badgeText.rectTransform);
            badgeText.alignment = TextAlignmentOptions.Center;
            badgeText.fontSize = 28;
            _badges[id] = badgeText;

            Theme.Size(Theme.Text(card, Match.DressName(id), 30, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 40);
            string mine = id == SteamLobby.Me ? "Yours  \u00b7  " : "";
            var info = Theme.Text(card, mine + MustHaveLine(id), 22, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            info.color = Theme.ButtonInk;
            Theme.Size(info, -1, 30);
        }

        private static void ToggleRank(CSteamID id)
        {
            if (Match.HaveVoted) return;
            if (_ranking.Remove(id)) Theme.Sound("pathItemRemove");
            else { _ranking.Add(id); Theme.Sound("pinInsert"); }
            _ballotDirty = true;
        }

        /// <summary>Redraws the badges when the ranking changes; the line under them four times a second (ballots, leavers, the vote's clock).</summary>
        private static void RefreshBallot()
        {
            if (_ballotDirty)
            {
                foreach (var kv in _badges)
                {
                    int place = _ranking.IndexOf(kv.Key);
                    kv.Value.transform.parent.gameObject.SetActive(place >= 0);
                    if (place >= 0) kv.Value.text = Words.Ordinal(place + 1);
                }
            }
            else if (Time.unscaledTime < _nextBallotCheck) return;
            _nextBallotCheck = Time.unscaledTime + 0.25f;

            int total = Match.VoteOrder.Count;
            bool voted = Match.HaveVoted;
            string text = voted
                ? Match.WaitingLine() ?? "Vote sent!"
                : _ranking.Count == total ? "All ranked. Happy with it?" : $"Ranked {_ranking.Count} of {total}";
            if (!voted && Match.VoteEndsAt > 0)
            {
                int left = Mathf.Max(0, Mathf.CeilToInt(Match.VoteEndsAt - Time.realtimeSinceStartup));
                if (left <= 30) text += left > 0 ? $"  ·  {left}s left to vote" : "  ·  Voting's closed";
            }
            bool countNow = voted && SteamLobby.IsHost && Match.WaitingOn.Count > 0;
            string key = text + countNow + _ranking.Count;
            if (!_ballotDirty && key == _ballotKey) return;
            _ballotDirty = false;
            _ballotKey = key;
            _ballotStatus.text = text;
            Theme.SetEnabled(_send, !voted && _ranking.Count == total);
            Theme.SetEnabled(_restart, !voted && _ranking.Count > 0);
            _send.gameObject.SetActive(!countNow);
            _countNow.gameObject.SetActive(countNow);
        }

        // ---------- round results ----------

        private static void ShowResults()
        {
            bool last = Match.RoundIndex + 1 >= Match.RoundCount;
            NewPanel($"Round {Match.RoundIndex + 1} results", new Vector2(1640, 900));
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
                bool tied = standings.Count > 1 && standings[1].place == 1;
                Theme.Size(Theme.Text(winnerBox, tied ? "Best dress (a tie!)" : "Best dress", 30, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 40);
                DressPicture(winnerBox, w, 600, 338);
                Theme.Size(Theme.Text(winnerBox, Match.DressName(w), 44, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 56);
                var by = Theme.Text(winnerBox, $"by {SteamLobby.Name(w)}  \u00b7  {PointsLine(w)}", 26, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                by.color = Theme.ButtonInk;
                Theme.Size(by, -1, 36);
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
                Theme.Size(Theme.Text(row, Words.Ordinal(s.place), 34, singleLine: true, fit: true), 70, 78);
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
            var stars = standings.Where(s => s.place == 1).Select(s => SteamLobby.Name(s.id)).ToList();
            string headline = stars.Count == 0 ? ""
                : stars.Count == 1 ? $"{stars[0]} is the star of the sewing circle!"
                : $"{string.Join(" and ", stars)} share the crown!";
            Theme.Size(Theme.Text(_body, headline, 40, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 56);

            // Podium: 2nd, 1st, 3rd, rising from the floor. Block height follows the place, so ties stand level.
            var podium = Theme.Row(_body, 28, TextAnchor.LowerCenter);
            Theme.Size(podium, -1, 560);
            var blocks = new List<(LayoutElement block, float height)>();
            foreach (int slot in new[] { 1, 0, 2 })
            {
                if (slot >= standings.Count) continue;
                var s = standings[slot];
                bool top = s.place == 1;
                var col = Theme.Column(podium, 330, 8);
                col.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.LowerCenter;
                float face = top ? 128 : 100;
                var faceRow = Theme.Row(col, 0);
                Theme.Size(faceRow, -1, face);
                Picture(_faces, faceRow, s.id, FriendLobbies.Avatar(s.id), face);
                Theme.Size(Theme.Text(col, SteamLobby.Name(s.id), top ? 44 : 36, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 56);
                var pts = Theme.Text(col, Words.Points(s.points), 30, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                pts.color = Theme.ButtonInk;
                Theme.Size(pts, -1, 48);
                var block = Theme.Group(col, 0);
                Theme.Size(Theme.Text(block, Words.Ordinal(s.place), top ? 72 : 56, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 110);
                var le = block.gameObject.GetOrAddComponent<LayoutElement>();
                le.minHeight = le.preferredHeight = 0;
                blocks.Add((le, s.place == 1 ? 260 : s.place == 2 ? 190 : 130));
            }

            // Everyone else, in order.
            if (standings.Count > 3)
                Theme.Text(_body, string.Join("     ", standings.Skip(3).Select(s => $"{Words.Ordinal(s.place)}  {SteamLobby.Name(s.id)}  {Words.Points(s.points)}")),
                    28, body: true, align: TextAlignmentOptions.Center, fit: true).color = Theme.ButtonInk;

            Theme.Spacer(_body, 0, 1);
            var foot = Theme.Row(_body, 32);
            Theme.Button(foot, "Look back at the best dresses", ShowLookBack, 480, 72, 30);
            Theme.Button(foot, "Back to the lobby", Match.ReturnToLobby, 340, 72, 30);
            Run(RaisePodium(blocks, standings.Count > 0));
        }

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
                    Theme.Text(section, "In the style of " + r.style, 26, body: true, align: TextAlignmentOptions.Center, fit: true).color = Theme.ButtonInk;
                if (r.mustHaves.Count > 0)
                    Theme.Text(section, "Must-haves: " + string.Join("  \u00b7  ", r.mustHaves), 24, body: true, align: TextAlignmentOptions.Center).color = Theme.ButtonInk;
                var picRow = Theme.Row(section, 0);
                Theme.RoundedPicture(picRow, r.photo, 800, 450, "No photo of this one");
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
