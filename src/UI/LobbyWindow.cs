using System.Collections.Generic;
using DressmakerVersus.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DressmakerVersus
{
    /// <summary>
    /// Title-screen multiplayer menu: the title background stays, the logo and main buttons are swapped for a
    /// panel built from the game's own menu pieces. Create/invite, player list, host settings, ready, launch.
    /// </summary>
    internal static class LobbyWindow
    {
        private enum View { None, NoSteam, Home, Friends, Lobby }

        public static bool IsOpen { get; private set; }

        private static readonly string[] Difficulty = { "Easy", "Medium", "Hard" };
        private static readonly List<GameObject> Hidden = new List<GameObject>();
        private static bool _wantOpen;
        private static RectTransform _panel, _body;
        private static View _view;
        private static bool _membersDirty, _browsing;
        private static float _nextFriendScan;
        private static string _friendsKey;
        private static RectTransform _friendList;

        // Lobby view widgets
        private static TMP_Text _playersTitle, _settingsTitle, _status, _noLobbyStatus;
        private static RectTransform _playerList;
        private static Cycler _cost, _time, _difficulty;
        private static Toggle _bonus, _judgeCanChange;
        private static Button _ready, _launch;

        public static void Open()
        {
            SteamLobby.EnsureHooked();
            _wantOpen = true; // built in Update once the title screen and theme are ready
        }

        public static void Close()
        {
            _wantOpen = false;
            _browsing = false;
            if (!IsOpen) return;
            IsOpen = false;
            SteamLobby.MembersChanged -= OnMembersChanged;
            if (_panel != null) Object.Destroy(_panel.gameObject);
            _panel = null;
            foreach (var go in Hidden) if (go != null) go.SetActive(true);
            Hidden.Clear();
        }

        private static void OnMembersChanged() => _membersDirty = true;

        public static void Update()
        {
            if (Plugin.Scene != SceneNames.TitleScreen) { if (IsOpen || _wantOpen) Close(); return; }
            if (_wantOpen && !IsOpen) Build();
            if (!IsOpen) return;
            if (_panel == null) { Close(); return; } // destroyed with the scene

            if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }

            var view = !SteamLobby.Ready ? View.NoSteam
                : SteamLobby.InLobby ? View.Lobby
                : _browsing ? View.Friends : View.Home;
            if (view != _view) Show(view);
            if (_view == View.Lobby) RefreshLobby();
            else if (_view == View.Home || _view == View.Friends)
            {
                _noLobbyStatus.text = SteamLobby.Status;
                if (_view == View.Friends && Time.unscaledTime >= _nextFriendScan) RefreshFriends();
            }
        }

        private static void Build()
        {
            var title = Object.FindFirstObjectByType<TitleScreen>();
            if (!Theme.Ready || title == null) return; // try again next frame

            // Keep the title background; swap the logo and main buttons for our panel.
            var holder = title.transform.Find("MenuHolder");
            foreach (var name in new[] { "Buttons", "Logo", "LogoShadow" })
            {
                var t = holder != null ? holder.Find(name) : null;
                if (t != null && t.gameObject.activeSelf) { t.gameObject.SetActive(false); Hidden.Add(t.gameObject); }
            }

            _panel = Theme.Panel(title.transform, "Multiplayer", new Vector2(1500, 820));
            var wipe = title.transform.Find("Wipe");
            if (wipe != null) _panel.SetSiblingIndex(wipe.GetSiblingIndex()); // under the screen wipe
            Theme.CloseButton(_panel, Close);

            _body = Theme.Column(_panel, -1, 16);
            _view = View.None;
            IsOpen = true;
            SteamLobby.MembersChanged += OnMembersChanged;
        }

        private static void Show(View view)
        {
            _view = view;
            foreach (Transform c in _body) Object.Destroy(c.gameObject);
            switch (view)
            {
                case View.NoSteam: BuildMessage("Steam isn't running, so multiplayer is unavailable."); break;
                case View.Home: BuildHome(); break;
                case View.Friends: BuildFriends(); break;
                case View.Lobby: BuildLobby(); break;
            }
        }

        private static void BuildMessage(string text)
        {
            Theme.Text(_body, text, 34, align: TextAlignmentOptions.Center);
            Theme.Spacer(_body);
            Theme.Button(Theme.Row(_body), "Back", Close);
        }

private static void BuildHome()
        {
            Theme.Text(_body, "Dress-Off", 46, align: TextAlignmentOptions.Center);
            Theme.Text(_body,
                "Each round one player is the judge and writes the brief: a theme, a character's style, objectives and a budget. " +
                "Everyone else designs a dress to match. The judge ranks the dresses without knowing who made them, " +
                "and everyone gets a turn as judge.", 30, align: TextAlignmentOptions.Center);
            Theme.Spacer(_body, 0, 1);
            var choices = Theme.Row(_body, 40);
            Theme.Button(choices, "Make a lobby", SteamLobby.Create, 420, 84, 38);
            Theme.Button(choices, "Join a friend", () => _browsing = true, 420, 84, 38);
            _noLobbyStatus = Theme.Text(_body, "", 28, align: TextAlignmentOptions.Center);
            Theme.Spacer(_body, 0, 1);
            Theme.Button(Theme.Row(_body), "Back", Close, 240, 60, 28);
        }

        private static void BuildFriends()
        {
            Theme.Text(_body, "Friends in a lobby", 40, align: TextAlignmentOptions.Center);
            _friendList = Theme.Group(_body, 8);
            Theme.Size(_friendList, -1, -1, 1, 1);
            _noLobbyStatus = Theme.Text(_body, "", 28, align: TextAlignmentOptions.Center);
            var foot = Theme.Row(_body, 30);
            Theme.Button(foot, "Back", () => _browsing = false, 240, 60, 28);
            Theme.Button(foot, "Refresh", () => { _friendsKey = null; _nextFriendScan = 0; }, 240, 60, 28);
            _friendsKey = null;
            _nextFriendScan = 0;
        }

        /// <summary>Rescans every couple of seconds; rebuilds rows only when something visible changed.</summary>
        private static void RefreshFriends()
        {
            _nextFriendScan = Time.unscaledTime + 2f;
            var friends = FriendLobbies.Find();
            var key = new System.Text.StringBuilder();
            foreach (var f in friends)
                key.Append(f.friend.m_SteamID).Append(f.version).Append(FriendLobbies.Avatar(f.friend) != null).Append(';');
            if (key.ToString() == _friendsKey) return;
            _friendsKey = key.ToString();

            foreach (Transform c in _friendList) Object.Destroy(c.gameObject);
            if (friends.Count == 0)
            {
                Theme.Text(_friendList, "None of your friends are in a Dress-Off lobby right now. " +
                    "Ask one to make a lobby, or make your own and invite them.", 30, align: TextAlignmentOptions.Center);
                Theme.Spacer(_friendList, 0, 1);
                return;
            }
            foreach (var f in friends)
            {
                var row = Theme.Row(_friendList, 20, TextAnchor.MiddleLeft);
                Theme.Size(row, -1, 76);

                var pic = new GameObject("Avatar", typeof(RectTransform)).AddComponent<RawImage>();
                pic.transform.SetParent(row, false);
                pic.texture = FriendLobbies.Avatar(f.friend);
                if (pic.texture == null) pic.color = new Color(0, 0, 0, 0.15f);
                pic.raycastTarget = false;
                Theme.Size(pic, 64, 64);

                var name = Theme.Text(row, f.name, 34);
                name.textWrappingMode = TextWrappingModes.NoWrap;
                name.overflowMode = TextOverflowModes.Ellipsis;
                Theme.Size(name, -1, 64, 1);

                bool mismatch = !string.IsNullOrEmpty(f.version) && f.version != Plugin.Version;
                if (mismatch)
                {
                    var note = Theme.Text(row, $"Host has v{f.version}, you have v{Plugin.Version}", 24, align: TextAlignmentOptions.Right);
                    note.color = Theme.Accent;
                    Theme.Size(note, 380, 64);
                }
                var lobby = f.lobby;
                var join = Theme.Button(row, "Join", () => SteamLobby.Join(lobby), 180, 60, 30);
                Theme.SetEnabled(join, !mismatch);
            }
            Theme.Spacer(_friendList, 0, 1);
        }

        private static void BuildLobby()
        {
            var columns = Theme.Row(_body, 36, TextAnchor.UpperCenter);
            Theme.Size(columns, -1, -1, 1, 1);

            // Players
            var left = Theme.Column(columns, 640, 12);
            var head = Theme.Row(left, 16);
            _playersTitle = Theme.Text(head, "Players", 36);
            Theme.Size(_playersTitle, -1, 64, 1);
            Theme.Button(head, "Invite friends", SteamLobby.Invite, 260, 60, 28);
            _playerList = Theme.Group(left, 4);
            Theme.Size(_playerList, -1, -1, 1, 1);
            _membersDirty = true;

            // Settings
            var right = Theme.Column(columns, -1, 12);
            _settingsTitle = Theme.Text(right, "Settings", 36);
            Theme.Size(_settingsTitle, -1, 64);
            var group = Theme.Group(right, 6);
            Theme.Size(group, -1, -1, 1, 1);
            _cost = Theme.Cycle(group, "Cost cap (gold)", () => Edit(s => s.costCap = Steps.Cost(s.costCap, -1)), () => Edit(s => s.costCap = Steps.Cost(s.costCap, +1)), 360);
            _time = Theme.Cycle(group, "Time limit", () => Edit(s => s.timeLimitMinutes = Steps.Minutes(s.timeLimitMinutes, -1)), () => Edit(s => s.timeLimitMinutes = Steps.Minutes(s.timeLimitMinutes, +1)), 360);
            _difficulty = Theme.Cycle(group, "Random brief difficulty", () => Edit(s => s.difficulty = StepDifficulty(s.difficulty, -1)), () => Edit(s => s.difficulty = StepDifficulty(s.difficulty, +1)), 360);
            _bonus = Theme.Toggle(group, "Bonus point when every objective is met", v => Edit(s => s.objectiveBonus = v));
            _judgeCanChange = Theme.Toggle(group, "Judge can change cost and time", v => Edit(s => s.judgeCanChange = v));

            // Footer
            var foot = Theme.Row(_body, 20);
            Theme.Button(foot, "Leave lobby", SteamLobby.Leave, 240, 64, 28);
            _status = Theme.Text(foot, "", 26, align: TextAlignmentOptions.Center);
            Theme.Size(_status, -1, 64, 1);
            _ready = Theme.Button(foot, "I'm ready", () =>
                SteamLobby.SetMemberFlag(SteamLobby.MemberReady, SteamLobby.Find(SteamLobby.Me)?.ready != true), 300, 72, 34);
            _launch = Theme.Button(foot, "Launch", Match.HostLaunch, 260, 72, 36);
        }

        private static float StepDifficulty(float d, int dir) => Mathf.Clamp(Mathf.RoundToInt(d * 2) + dir, 0, 2) / 2f;

        /// <summary>Host-only: copy the settings, change one field, publish.</summary>
        private static void Edit(System.Action<LobbySettings> change)
        {
            if (!SteamLobby.IsHost) return;
            var s = SteamLobby.Settings;
            var n = new LobbySettings
            {
                costCap = s.costCap, timeLimitMinutes = s.timeLimitMinutes, objectiveBonus = s.objectiveBonus,
                judgeCanChange = s.judgeCanChange, difficulty = s.difficulty,
            };
            change(n);
            SteamLobby.PushSettings(n);
        }

        private static void RefreshLobby()
        {
            bool host = SteamLobby.IsHost;
            var members = SteamLobby.Members;
            if (_membersDirty) RebuildPlayers(members);

            var s = SteamLobby.Settings;
            _settingsTitle.text = host ? "Settings" : "Settings (the host decides)";
            _cost.Set(s.costCap.ToString());
            _time.Set(Steps.MinutesLabel(s.timeLimitMinutes));
            _difficulty.Set(Difficulty[Mathf.Clamp(Mathf.RoundToInt(s.difficulty * 2), 0, 2)]);
            _cost.Editable = _time.Editable = _difficulty.Editable = host;
            _bonus.SetIsOnWithoutNotify(s.objectiveBonus);
            _judgeCanChange.SetIsOnWithoutNotify(s.judgeCanChange);
            Theme.SetEnabled(_bonus, host);
            Theme.SetEnabled(_judgeCanChange, host);

            bool ready = SteamLobby.Find(SteamLobby.Me)?.ready == true;
            Theme.SetLabel(_ready, ready ? "Ready!" : "I'm ready");
            _launch.gameObject.SetActive(host);
            if (host)
            {
                string blocker = Match.LaunchBlocker();
                Theme.SetEnabled(_launch, blocker == null);
                _status.text = blocker ?? "Everyone's ready!";
            }
            else _status.text = "Waiting for the host to launch...";
        }

        private static void RebuildPlayers(IReadOnlyList<Member> members)
        {
            _membersDirty = false;
            _playersTitle.text = $"Players ({members.Count}/{SteamLobby.MaxMembers})";
            foreach (Transform c in _playerList) Object.Destroy(c.gameObject);
            foreach (var m in members)
            {
                var row = Theme.Row(_playerList, 12);
                Theme.Size(row, -1, 48);
                var name = Theme.Text(row, m.name + (m.id == SteamLobby.Me ? "  (you)" : ""), 30);
                name.textWrappingMode = TextWrappingModes.NoWrap;
                name.overflowMode = TextOverflowModes.Ellipsis;
                Theme.Size(name, -1, 48, 1);
                if (m.id == SteamLobby.Owner)
                {
                    var tag = Theme.Text(row, "Host", 24, align: TextAlignmentOptions.Right);
                    tag.color = Theme.ButtonInk;
                    Theme.Size(tag, 80, 48);
                }
                var state = Theme.Text(row, m.ready ? "Ready" : "Not ready", 28, align: TextAlignmentOptions.Right);
                state.color = m.ready ? Theme.Ink : Theme.Accent;
                Theme.Size(state, 150, 48);
            }
            Theme.Spacer(_playerList, 0, 1);
        }
    }

    /// <summary>Shared ranges for cost and time pickers.</summary>
    internal static class Steps
    {
        public const int CostStep = 50, CostMin = 50, CostMax = 5000, MinutesMax = 60;

        public static int Cost(int v, int dir) => Mathf.Clamp(v + dir * CostStep, CostMin, CostMax);
        public static int Minutes(int v, int dir) => Mathf.Clamp(v + dir, 0, MinutesMax);
        public static string MinutesLabel(int v) => v == 0 ? "Off" : v + " min";
    }
}
