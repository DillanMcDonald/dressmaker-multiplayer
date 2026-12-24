using System.Collections.Generic;
using DressmakerVersus.Net;
using Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DressmakerVersus
{
    /// <summary>
    /// Title-screen multiplayer menu: the title background stays, the logo and main buttons are swapped for a
    /// panel built from the game's own menu pieces. Host or join a circle, player list, house rules, ready, start.
    /// </summary>
    internal static class LobbyWindow
    {
        private enum View { None, NoSteam, Home, Friends, Lobby }

        public static bool IsOpen { get; private set; }

        private static readonly string[] Difficulty = { "Easygoing", "Particular", "Fussy" };
        private static readonly List<GameObject> Hidden = new List<GameObject>();
        private static bool _wantOpen, _browsing, _dirty;
        private static RectTransform _panel, _body;
        private static View _view;

        // Home / friends view
        private static TMP_Text _joinStatus;
        private static RectTransform _friendList;
        private static float _nextFriendScan;
        private static string _friendsKey;

        // Lobby view
        private static TMP_Text _playersTitle, _settingsTitle, _status;
        private static RectTransform _playerList;
        private static Cycler _cost, _time, _laps, _difficulty;
        private static Toggle _bonus;
        private static Button _ready, _launch;
        private static float _avatarRetryAt = float.PositiveInfinity; // a player's Steam avatar was still downloading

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
            SteamLobby.Changed -= MarkDirty;
            if (_panel != null) Object.Destroy(_panel.gameObject);
            _panel = null;
            foreach (var go in Hidden) if (go != null) go.SetActive(true);
            Hidden.Clear();
        }

        private static void MarkDirty() => _dirty = true;

        public static void Update()
        {
            if (Plugin.Scene != SceneNames.TitleScreen) { if (IsOpen || _wantOpen) Close(); return; }
            if (_wantOpen && !IsOpen) Build();
            if (!IsOpen) return;
            if (_panel == null) { Close(); return; } // destroyed with the scene
            if (Input.GetKeyDown(KeyCode.Escape) && !Steeping.IsOpen) { Close(); return; }

            var view = !SteamLobby.Ready ? View.NoSteam
                : SteamLobby.InLobby ? View.Lobby
                : _browsing ? View.Friends : View.Home;
            if (view != _view) Show(view);
            if (_view == View.Friends && Time.unscaledTime >= _nextFriendScan) RefreshFriends();
            if (_view == View.Friends && _joinStatus != null && Updater.Status != "" && _joinStatus.text != Updater.Status) _joinStatus.text = Updater.Status;
            if (_view == View.Lobby && Time.unscaledTime >= _avatarRetryAt) { _avatarRetryAt = float.PositiveInfinity; _dirty = true; }
            if (!_dirty) return;
            _dirty = false;
            if (_view == View.Lobby) RefreshLobby();
            else if (_joinStatus != null) _joinStatus.text = SteamLobby.Status;
        }

        private static void Build()
        {
            if (!Theme.Ready) { _wantOpen = false; Plugin.Log.LogError("Multiplayer menu unavailable: menu templates weren't captured."); return; }
            var title = Object.FindFirstObjectByType<TitleScreen>();
            if (title == null) return; // title still loading; try next frame

            // Keep the title background; swap the logo and main buttons for our panel.
            var holder = title.transform.Find("MenuHolder");
            foreach (var name in new[] { "Buttons", "Logo", "LogoShadow" })
            {
                var t = holder != null ? holder.Find(name) : null;
                if (t == null) { Plugin.Log.LogWarning("Title screen has no MenuHolder/" + name); continue; }
                if (t.gameObject.activeSelf) { t.gameObject.SetActive(false); Hidden.Add(t.gameObject); }
            }

            _panel = Theme.Panel(title.transform, "Multiplayer", new Vector2(1500, 840));
            var wipe = title.transform.Find("Wipe");
            if (wipe != null) _panel.SetSiblingIndex(wipe.GetSiblingIndex()); // under the screen wipe
            Theme.CloseButton(_panel, Close);

            _body = Theme.Column(_panel, -1, 18);
            _view = View.None;
            IsOpen = true;
            SteamLobby.Changed += MarkDirty;
        }

        private static void Show(View view)
        {
            _view = view;
            _joinStatus = null;
            _body.DestroyChildren();
            switch (view)
            {
                case View.NoSteam: BuildMessage("Steam needs to be running to sew with friends. Open Steam and come back!"); break;
                case View.Home: BuildHome(); break;
                case View.Friends: BuildFriends(); break;
                case View.Lobby: BuildLobby(); break;
            }
            _dirty = true;
        }

        private static void BuildMessage(string text)
        {
            Theme.Spacer(_body, 0, 1);
            Theme.Text(_body, text, 34, align: TextAlignmentOptions.Center);
            Theme.Spacer(_body, 0, 1);
            Theme.Button(Theme.Row(_body), "Back", Close, 240, 60, 28);
        }

        private static void BuildHome()
        {
            Theme.Text(_body, "Dress-Off", 48, align: TextAlignmentOptions.Center);
            Theme.Text(_body,
                "Gather your friends around the cutting table! Each round, one of you sets the brief: the occasion, " +
                "who it's for and what the dress must have. Then everyone sews to it, setter included. " +
                "When the last dress is in, you all rank them without knowing whose is whose, " +
                "and everyone gets a turn setting the brief.", 30, align: TextAlignmentOptions.Center);
            Theme.Spacer(_body, 0, 1);
            var choices = Theme.Row(_body, 48);
            Theme.Button(choices, "Host a sewing circle", SteamLobby.Create, 470, 84, 36);
            Theme.Button(choices, "Join a friend's circle", () => _browsing = true, 470, 84, 36);
            Theme.Button(choices, "My dresses", () =>
            {
                if (!Gallery.HasDresses())
                {
                    if (_joinStatus != null) _joinStatus.text = "No multiplayer dresses yet. They'll be here after your first Dress-Off.";
                    return;
                }
                Close();
                Gallery.Open();
            }, 330, 84, 36);
            _joinStatus = Theme.Text(_body, "", 28, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            Theme.Size(_joinStatus, -1, 40);
            Theme.Spacer(_body, 0, 1);
            Theme.Button(Theme.Row(_body), "Back", Close, 240, 60, 28);
        }

        private static void BuildFriends()
        {
            Theme.Text(_body, "Friends with an open circle", 40, align: TextAlignmentOptions.Center);
            _friendList = Theme.Group(_body, 10, fill: true);
            _joinStatus = Theme.Text(_body, "", 28, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            Theme.Size(_joinStatus, -1, 40);
            var foot = Theme.Row(_body, 32);
            Theme.Button(foot, "Back", () => _browsing = false, 240, 60, 28);
            Theme.Button(foot, "Look again", RescanFriends, 240, 60, 28);
            RescanFriends();
        }

        private static void RescanFriends()
        {
            _friendsKey = null;
            _nextFriendScan = 0;
        }

        /// <summary>Rescans every couple of seconds; rebuilds rows only when something visible changed.</summary>
        private static void RefreshFriends()
        {
            _nextFriendScan = Time.unscaledTime + 2f;
            var friends = FriendLobbies.Find();
            var avatars = new Texture2D[friends.Count];
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < friends.Count; i++)
            {
                avatars[i] = FriendLobbies.Avatar(friends[i].friend);
                sb.Append(friends[i].friend.m_SteamID).Append(friends[i].version).Append(avatars[i] != null)
                  .Append(friends[i].seated.Count).Append(friends[i].seated.Contains(SteamLobby.Me)).Append(';');
            }
            string key = sb.ToString();
            if (key == _friendsKey) return;
            _friendsKey = key;

            _friendList.DestroyChildren();
            if (friends.Count == 0)
            {
                Theme.Spacer(_friendList, 0, 1);
                Theme.Text(_friendList, "Nobody's sewing right now. Nudge a friend to start a circle, " +
                    "or host your own and invite them over.", 30, align: TextAlignmentOptions.Center);
                Theme.Spacer(_friendList, 0, 1);
                return;
            }
            for (int i = 0; i < friends.Count; i++)
            {
                var f = friends[i];
                var row = Theme.Row(_friendList, 20, TextAnchor.MiddleLeft);
                Theme.Size(row, -1, 76);
                Theme.RoundedPicture(row, avatars[i], 64);
                Theme.Size(Theme.Text(row, f.name, 34, singleLine: true, fit: true), -1, 64, 1);

                bool mismatch = !string.IsNullOrEmpty(f.version) && f.version != Plugin.Version;
                bool behind = mismatch && Updater.IsNewer(f.version);
                bool midMatch = f.seated.Count > 0, mine = f.seated.Contains(SteamLobby.Me);
                if (midMatch && !mismatch)
                {
                    var busy = Theme.Text(row, mine ? "Your match is still on!" : "Mid-match", 24,
                        align: TextAlignmentOptions.Right, singleLine: true, fit: true);
                    busy.color = Theme.Accent;
                    Theme.Size(busy, 360, 64);
                }
                if (mismatch)
                {
                    var note = Theme.Text(row, behind ? $"They're on v{f.version}, you're on v{Plugin.Version}" : $"They need to update to v{Plugin.Version}", 24,
                        align: TextAlignmentOptions.Right, singleLine: true, fit: true);
                    note.color = Theme.Accent;
                    Theme.Size(note, 360, 64);
                }
                var lobby = f.lobby;
                // We're behind: offer the update in place of Join (it downloads the newest release and restarts the game).
                if (behind) Theme.Button(row, "Update", Updater.Start, 180, 60, 30);
                else Theme.SetEnabled(Theme.Button(row, mine ? "Rejoin" : "Join", () => SteamLobby.Join(lobby), 180, 60, 30),
                    !mismatch && (!midMatch || mine));
            }
        }

        private static void BuildLobby()
        {
            var columns = Theme.Row(_body, 36, TextAnchor.UpperCenter, fill: true);

            // Players
            var left = Theme.Column(columns, 600, 12);
            var head = Theme.Row(left, 16);
            _playersTitle = Theme.Text(head, "Around the table", 36, singleLine: true, fit: true);
            Theme.Size(_playersTitle, -1, 64, 1);
            Theme.Button(head, "Invite a friend", SteamLobby.Invite, 250, 60, 28);
            _playerList = Theme.Group(left, 4, fill: true);

            // House rules
            var right = Theme.Column(columns, -1, 12);
            _settingsTitle = Theme.Text(right, "House rules", 36, singleLine: true, fit: true);
            Theme.Size(_settingsTitle, -1, 64);
            var group = Theme.Group(right, 12, fill: true);
            _cost = Theme.Cycle(group, "Fabric budget", d => Edit(s => s.costCap = Steps.Cost(s.costCap, d)), 340);
            _time = Theme.Cycle(group, "Sewing time", d => Edit(s => s.timeLimitMinutes = Steps.Minutes(s.timeLimitMinutes, d)), 340);
            _laps = Theme.Cycle(group, "Number of rounds", d => Edit(s => s.laps = Steps.Laps(s.laps, d)), 340);
            _difficulty = Theme.Cycle(group, "Surprise brief difficulty",
                d => Edit(s => s.difficulty = Mathf.Clamp(DifficultyIndex(s.difficulty) + d, 0, 2) / 2f), 340);
            _bonus = Theme.Toggle(group, "Bonus point for meeting every must-have", v => Edit(s => s.objectiveBonus = v));

            // Footer
            var foot = Theme.Row(_body, 20);
            Theme.Button(foot, "Leave circle", SteamLobby.Leave, 230, 64, 28);
            _status = Theme.Text(foot, "", 26, align: TextAlignmentOptions.Center, fit: true);
            Theme.Size(_status, -1, 64, 1);
            _ready = Theme.Button(foot, "Ready to sew", () =>
                SteamLobby.SetMemberFlag(SteamLobby.MemberReady, SteamLobby.Find(SteamLobby.Me)?.ready != true), 280, 72, 34);
            _launch = Theme.Button(foot, "Let's sew!", Match.HostLaunch, 250, 72, 36);
        }

        private static int DifficultyIndex(float d) => Mathf.Clamp(Mathf.RoundToInt(d * 2), 0, 2);

        /// <summary>Host-only: copy the settings, change one field, publish.</summary>
        private static void Edit(System.Action<LobbySettings> change)
        {
            if (!SteamLobby.IsHost) return;
            var n = SteamLobby.Settings.Clone();
            change(n);
            SteamLobby.PushSettings(n);
        }

        /// <summary>Runs when SteamLobby reports a change, not every frame.</summary>
        private static void RefreshLobby()
        {
            bool host = SteamLobby.IsHost;
            RebuildPlayers(SteamLobby.Members);

            var s = SteamLobby.Settings;
            _settingsTitle.text = host ? "House rules" : "House rules (the host decides)";
            _cost.Set(s.costCap + " gold");
            _time.Set(Steps.MinutesLabel(s.timeLimitMinutes));
            _laps.Set(Steps.LapsLabel(s.laps, SteamLobby.Members.Count));
            _difficulty.Set(Difficulty[DifficultyIndex(s.difficulty)]);
            _cost.Editable = _time.Editable = _laps.Editable = _difficulty.Editable = host;
            _bonus.SetIsOnWithoutNotify(s.objectiveBonus);
            Theme.SetEnabled(_bonus, host);

            bool ready = SteamLobby.Find(SteamLobby.Me)?.ready == true;
            Theme.SetLabel(_ready, ready ? "Ready!<size=70%>\n(click to unready)</size>" : "Ready to sew");
            Theme.SetPressed(_ready, ready);
            _launch.gameObject.SetActive(host);
            if (host)
            {
                string blocker = Match.LaunchBlocker();
                Theme.SetEnabled(_launch, blocker == null);
                _status.text = blocker ?? "Everyone's threaded up!";
            }
            else _status.text = "Waiting for the host to begin...";
        }

        private static void RebuildPlayers(IReadOnlyList<Member> members)
        {
            _playersTitle.text = $"Around the table ({members.Count}/{SteamLobby.MaxMembers})";
            _playerList.DestroyChildren();
            foreach (var m in members)
            {
                var row = Theme.Row(_playerList, 12);
                Theme.Size(row, -1, 48);
                var face = FriendLobbies.Avatar(m.id);
                if (face == null) _avatarRetryAt = Mathf.Min(_avatarRetryAt, Time.unscaledTime + 1f);
                Theme.RoundedPicture(row, face, 44);
                Theme.Size(Theme.Text(row, m.name + (m.id == SteamLobby.Me ? "  (you)" : ""), 30, singleLine: true, fit: true), -1, 48, 1);
                if (m.id == SteamLobby.Owner)
                {
                    var tag = Theme.Text(row, "Host", 24, align: TextAlignmentOptions.Right, singleLine: true);
                    tag.color = Theme.ButtonInk;
                    Theme.Size(tag, 70, 48);
                }
                var state = Theme.Text(row, m.ready ? "Ready" : "Not yet", 28, align: TextAlignmentOptions.Right, singleLine: true);
                state.color = m.ready ? Theme.Ink : Theme.Accent;
                Theme.Size(state, 110, 48);
            }
        }
    }

    /// <summary>Shared ranges for budget and time pickers.</summary>
    internal static class Steps
    {
        public const int CostStep = 50, CostMin = 50, CostMax = 5000, MinutesMax = 60, LapsMax = 5;

        public static int Cost(int v, int dir) => Mathf.Clamp(v + dir * CostStep, CostMin, CostMax);
        public static int Minutes(int v, int dir) => Mathf.Clamp(v + dir, 0, MinutesMax);
        public static string MinutesLabel(int v) => v == 0 ? "No limit" : v + " min";
        public static int Laps(int v, int dir) => Mathf.Clamp(v + dir, 1, LapsMax);
        /// <summary>"2 times around (6 rounds)": each lap, every player sets one brief.</summary>
        public static string LapsLabel(int laps, int players) =>
            (laps == 1 ? "Once around" : laps == 2 ? "Twice around" : laps + " times around") +
            (players > 0 ? $" ({Words.Plural(laps * players, "round")})" : "");
    }
}
