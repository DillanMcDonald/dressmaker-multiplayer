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
    /// shown as A, B, C...), the round results with the winner revealed last, the final podium and
    /// a slow scroll back through each round's best dress. Which view shows follows Match.Phase.
    /// </summary>
    internal static class VoteWindow
    {
        private const float CardWidth = 360, PhotoW = 330, PhotoH = 186;

        private static Canvas _canvas;
        private static RectTransform _panel, _body;
        private static Coroutine _anim;

        // Ballot view
        private static readonly List<CSteamID> _ranking = new List<CSteamID>();
        private static readonly Dictionary<CSteamID, RawImage> _pictures = new Dictionary<CSteamID, RawImage>();
        private static readonly Dictionary<CSteamID, RawImage> _avatars = new Dictionary<CSteamID, RawImage>();
        private static readonly Dictionary<CSteamID, TMP_Text> _badges = new Dictionary<CSteamID, TMP_Text>();
        private static TMP_Text _ballotStatus;
        private static Button _send, _restart;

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
            _pictures.Clear();
            _avatars.Clear();
            _badges.Clear();
        }

        /// <summary>Called every frame: late photos drop in, the ballot keeps count.</summary>
        public static void Update()
        {
            if (!IsOpen) return;
            if (!Match.Active || !VersusProfile.InGame) { Close(); return; }
            foreach (var kv in _pictures)
                if (kv.Value != null && kv.Value.texture == null && Match.Photos.TryGetValue(kv.Key, out var tex))
                    Theme.SetPicture(kv.Value, tex);
            foreach (var kv in _avatars) // Steam may still be downloading them
                if (kv.Value != null && kv.Value.texture == null && FriendLobbies.Avatar(kv.Key) is Texture2D face)
                    Theme.SetPicture(kv.Value, face);
            if (_ballotStatus != null) RefreshBallot();
        }

        private static void NewPanel(string title, Vector2 size)
        {
            if (_panel != null) Object.Destroy(_panel.gameObject);
            _panel = Theme.Panel(_canvas.transform, title, size, -Theme.StatusBarInset / 2);
            _body = Theme.Column(_panel, -1, 14);
            _ballotStatus = null;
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
            _restart = Theme.Button(foot, "Start over", () => { _ranking.Clear(); Theme.Sound("eraserSound"); }, 230, 64, 28);
            _ballotStatus = Theme.Text(foot, "", 28, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            Theme.Size(_ballotStatus, -1, 64, 1);
            _send = Theme.Button(foot, "Send my vote", () =>
            {
                if (_ranking.Count != Match.VoteOrder.Count || Match.HaveVoted) return;
                Theme.Sound("letterWhoosh");
                Match.SendBallot(new List<CSteamID>(_ranking));
            }, 340, 76, 34);
            RefreshBallot();
        }

        private static void Card(RectTransform grid, CSteamID id)
        {
            var card = Theme.Group(grid, 6);
            var button = card.gameObject.AddComponent<Button>();
            button.targetGraphic = card.GetComponent<Image>();
            button.onClick.AddListener(() => ToggleRank(id));

            var picHolder = Theme.NewRect("Photo", card);
            Theme.Size(picHolder, PhotoW, PhotoH);
            Match.Photos.TryGetValue(id, out var tex);
            _pictures[id] = Theme.RoundedPicture(picHolder, tex, PhotoW, PhotoH, PhotoCaption(id));
            Theme.Stretch((RectTransform)_pictures[id].transform.parent.parent); // fill the slot (not a layout group)

            // Place badge in the photo's corner, in the game's dark name-tab style.
            var badge = Theme.Tab(picHolder, out var badgeText);
            Theme.Pin(badge, new Vector2(0, 1), new Vector2(-6, 8));
            badge.sizeDelta = new Vector2(96, 48);
            badgeText.rectTransform.anchorMin = Vector2.zero;
            badgeText.rectTransform.anchorMax = Vector2.one;
            badgeText.rectTransform.offsetMin = badgeText.rectTransform.offsetMax = Vector2.zero;
            badgeText.alignment = TextAlignmentOptions.Center;
            badgeText.fontSize = 28;
            _badges[id] = badgeText;

            string mine = id == SteamLobby.Me ? "  (yours)" : "";
            Theme.Size(Theme.Text(card, "Dress " + Match.Letter(id) + mine, 32, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 40);
            var info = Theme.Text(card, MustHaveLine(id), 24, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            info.color = Theme.ButtonInk;
            Theme.Size(info, -1, 30);
        }

        private static void ToggleRank(CSteamID id)
        {
            if (Match.HaveVoted) return;
            if (_ranking.Remove(id)) Theme.Sound("pathItemRemove");
            else { _ranking.Add(id); Theme.Sound("pinInsert"); }
        }

        private static void RefreshBallot()
        {
            foreach (var kv in _badges)
            {
                int place = _ranking.IndexOf(kv.Key);
                kv.Value.transform.parent.gameObject.SetActive(place >= 0);
                if (place >= 0) kv.Value.text = Ordinal(place + 1);
            }
            int total = Match.VoteOrder.Count, waiting = Match.Present.Count() - Match.Ballots.Count;
            bool voted = Match.HaveVoted;
            _ballotStatus.text = voted
                ? (waiting > 0 ? $"Vote sent! Waiting on {waiting} more..." : "Vote sent! Counting...")
                : _ranking.Count == total ? "All ranked. Happy with it?" : $"Ranked {_ranking.Count} of {total}";
            Theme.SetEnabled(_send, !voted && _ranking.Count == total);
            Theme.SetEnabled(_restart, !voted && _ranking.Count > 0);
        }

        // ---------- round results ----------

        private static void ShowResults()
        {
            bool last = Match.RoundIndex + 1 >= Match.RoundCount;
            NewPanel($"Round {Match.RoundIndex + 1} results", new Vector2(1640, 900));
            Theme.Size(Theme.Text(_body, BriefLine(), 30, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 40);

            var standings = Match.RoundPoints.OrderByDescending(kv => kv.Value).ThenBy(kv => Match.VoteOrder.IndexOf(kv.Key)).ToList();
            var columns = Theme.Row(_body, 36, TextAnchor.UpperCenter, fill: true);

            // Left: the winner, revealed last.
            var left = Theme.Column(columns, 660, 10);
            var winnerBox = Theme.Group(left, 10, fill: true);
            var winnerGroup = winnerBox.gameObject.AddComponent<CanvasGroup>();
            if (standings.Count > 0)
            {
                var w = standings[0].Key;
                Theme.Size(Theme.Text(winnerBox, "Best dress", 30, align: TextAlignmentOptions.Center, singleLine: true), -1, 40);
                var pic = Theme.RoundedPicture(winnerBox, Match.Photos.TryGetValue(w, out var t) ? t : null, 600, 338, PhotoCaption(w));
                _pictures[w] = pic;
                Theme.Size(Theme.Text(winnerBox, SteamLobby.Name(w), 48, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 60);
                var pts = Theme.Text(winnerBox, PointsLine(w), 28, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                pts.color = Theme.ButtonInk;
                Theme.Size(pts, -1, 36);
            }

            // Right: everyone's place, revealed from last to first.
            var right = Theme.Column(columns, -1, 10);
            Theme.Size(Theme.Text(right, "This round", 36, singleLine: true), -1, 48);
            var list = Theme.Group(right, 6, fill: true);
            var rows = new List<CanvasGroup>();
            for (int i = 0; i < standings.Count; i++)
            {
                var id = standings[i].Key;
                var row = Theme.Row(list, 14);
                Theme.Size(row, -1, 78);
                Theme.Size(Theme.Text(row, Ordinal(i + 1), 34, singleLine: true), 70, 78);
                _pictures[id] = Theme.RoundedPicture(row, Match.Photos.TryGetValue(id, out var t) ? t : null, 128, 72);
                Theme.Size(Theme.Text(row, $"{SteamLobby.Name(id)}  <size=70%>(Dress {Match.Letter(id)})</size>", 30, singleLine: true, fit: true), -1, 78, 1);
                var pts = Theme.Text(row, PointsShort(id), 28, align: TextAlignmentOptions.Right, singleLine: true);
                Theme.Size(pts, 120, 78);
                var total = Theme.Text(row, (Match.Totals.TryGetValue(id, out int tot) ? tot : 0) + " total", 24, body: true,
                    align: TextAlignmentOptions.Right, singleLine: true);
                total.color = Theme.ButtonInk;
                Theme.Size(total, 110, 78);
                rows.Add(row.gameObject.AddComponent<CanvasGroup>());
            }

            var foot = Theme.Row(_body, 24);
            Theme.Spacer(foot, 1, 0);
            if (SteamLobby.IsHost) Theme.Button(foot, last ? "Final results" : "Next round", Match.HostNextRound, 320, 72, 32);
            else Theme.Size(Theme.Text(foot, "Waiting for the host to carry on...", 28, align: TextAlignmentOptions.Right, singleLine: true), 520, 72);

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
            Theme.Sound("unlockFanfareSound");
            Theme.Sound("confettiSound");
            Fx.Confetti(_panel);
            _anim = null;
        }

        // ---------- final podium ----------

        private static void ShowPodium()
        {
            NewPanel("Final results", new Vector2(1640, 900));
            var standings = Match.SetterOrder
                .Select(id => new KeyValuePair<CSteamID, int>(id, Match.Totals.TryGetValue(id, out int t) ? t : 0))
                .OrderByDescending(kv => kv.Value).ToList();
            Theme.Size(Theme.Text(_body, standings.Count > 0 ? $"{SteamLobby.Name(standings[0].Key)} is the star of the sewing circle!" : "",
                40, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 56);

            // Podium: 2nd, 1st, 3rd, rising from the floor.
            _avatars.Clear();
            var podium = Theme.Row(_body, 28, TextAnchor.LowerCenter);
            Theme.Size(podium, -1, 560);
            var blocks = new List<(LayoutElement block, float height)>();
            var winnerColumn = (RectTransform)null;
            foreach (int place in new[] { 1, 0, 2 })
            {
                if (place >= standings.Count) continue;
                var col = Theme.Column(podium, 330, 8);
                col.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.LowerCenter;
                float face = place == 0 ? 128 : 100;
                var faceRow = Theme.Row(col, 0);
                Theme.Size(faceRow, -1, face);
                _avatars[standings[place].Key] = Theme.RoundedPicture(faceRow, FriendLobbies.Avatar(standings[place].Key), face);
                Theme.Size(Theme.Text(col, SteamLobby.Name(standings[place].Key), place == 0 ? 44 : 36,
                    align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 56);
                int points = standings[place].Value;
                var pts = Theme.Text(col, points + (points == 1 ? " point" : " points"), 30, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                pts.color = Theme.ButtonInk;
                Theme.Size(pts, -1, 48);
                var block = Theme.Group(col, 0);
                var number = Theme.Text(block, Ordinal(place + 1), place == 0 ? 72 : 56, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
                Theme.Size(number, -1, 110);
                var le = block.gameObject.GetOrAddComponent<LayoutElement>();
                le.minHeight = le.preferredHeight = 0;
                blocks.Add((le, place == 0 ? 260 : place == 1 ? 190 : 130));
                if (place == 0) winnerColumn = col;
            }

            // Everyone else, in order.
            if (standings.Count > 3)
                Theme.Text(_body, string.Join("     ", standings.Skip(3).Select((kv, i) => $"{Ordinal(i + 4)}  {SteamLobby.Name(kv.Key)}  {kv.Value} pts")),
                    28, body: true, align: TextAlignmentOptions.Center, fit: true).color = Theme.ButtonInk;

            Theme.Spacer(_body, 0, 1);
            var foot = Theme.Row(_body, 32);
            Theme.Button(foot, "Look back at the best dresses", ShowLookBack, 480, 72, 30);
            Theme.Button(foot, "Back to the lobby", Match.ReturnToLobby, 340, 72, 30);
            Run(RaisePodium(blocks, winnerColumn));
        }

        private static IEnumerator RaisePodium(List<(LayoutElement block, float height)> blocks, RectTransform winner)
        {
            yield return new WaitForSecondsRealtime(0.4f);
            Theme.Sound("successSound");
            for (float t = 0; t < 1.2f; t += Time.unscaledDeltaTime)
            {
                float k = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / 1.2f), 3);
                foreach (var (block, height) in blocks)
                    if (block != null) block.minHeight = block.preferredHeight = height * k;
                yield return null;
            }
            foreach (var (block, height) in blocks)
                if (block != null) block.minHeight = block.preferredHeight = height;
            if (winner == null) yield break;
            Theme.Sound("unlockFanfareSound");
            Theme.Sound("confettiSound");
            Fx.Confetti(_panel, 140);
            _anim = null;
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
                Theme.Size(Theme.Text(section, $"Best dress: {r.winnerName}  ({r.winnerPoints} points)", 34, align: TextAlignmentOptions.Center, singleLine: true, fit: true), -1, 48);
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

        private static string BriefLine()
        {
            var spec = Match.CurrentBrief;
            if (spec == null) return "";
            var theme = BriefLoader.Themes.FirstOrDefault(t => t.name == spec.theme);
            return theme != null ? $"\u201c{theme.PrettyName}\u201d" : "";
        }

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

        private static string PointsShort(CSteamID id) =>
            "+" + (Match.RoundPoints.TryGetValue(id, out int p) ? p : 0) + (Match.RoundBonus.Contains(id) ? "*" : "");

        private static string PointsLine(CSteamID id)
        {
            int p = Match.RoundPoints.TryGetValue(id, out int v) ? v : 0;
            return $"+{p} points" + (Match.RoundBonus.Contains(id) ? " (includes 1 for meeting every must-have)" : "");
        }

        public static string Ordinal(int n)
        {
            if (n % 100 >= 11 && n % 100 <= 13) return n + "th";
            switch (n % 10) { case 1: return n + "st"; case 2: return n + "nd"; case 3: return n + "rd"; default: return n + "th"; }
        }
    }
}
