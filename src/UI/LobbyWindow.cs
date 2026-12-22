using System.Collections.Generic;
using System.Linq;
using DressmakerVersus.Net;
using UnityEngine;
using UnityEngine.UI;

namespace DressmakerVersus
{
    /// <summary>Title-screen lobby: create/invite, player list with ready state, host settings, launch.</summary>
    internal static class LobbyWindow
    {
        public static bool IsOpen { get; private set; }
        public static int MinPlayers = 3;

        private static readonly List<GraphicRaycaster> Blocked = new List<GraphicRaycaster>();
        private static Vector2 _scroll;
        private static readonly string[] Difficulty = { "Easy", "Medium", "Hard" };

        public static void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            SteamLobby.EnsureHooked();
            // Stop clicks falling through to the title menu while the window is up.
            Blocked.Clear();
            foreach (var r in Object.FindObjectsByType<GraphicRaycaster>(FindObjectsSortMode.None))
                if (r.enabled) { r.enabled = false; Blocked.Add(r); }
        }

        public static void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            foreach (var r in Blocked) if (r != null) r.enabled = true;
            Blocked.Clear();
        }

        public static void Draw()
        {
            if (!IsOpen) return;
            Gui.Begin();
            GUI.Box(new Rect(0, 0, Screen.width, Screen.height), GUIContent.none, GUIStyle.none);
            GUILayout.BeginArea(Gui.Centered(640, 760), Gui.Window);
            GUILayout.Label("Multiplayer: Dress-Off", Gui.Title);
            GUILayout.Space(8);

            if (!SteamLobby.Ready)
                DrawMessage("Steam isn't running, so multiplayer is unavailable.");
            else if (!SteamLobby.InLobby)
                DrawNoLobby();
            else
                DrawLobby();

            GUILayout.EndArea();
        }

        private static void DrawMessage(string text)
        {
            GUILayout.Label(text, Gui.Label);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Back", Gui.Button)) Close();
        }

        private static void DrawNoLobby()
        {
            GUILayout.Label("Each round one player is the judge and writes the brief; everyone else designs. " +
                            "The judge ranks the dresses anonymously. Everyone judges once.", Gui.Label);
            GUILayout.Space(12);
            if (!string.IsNullOrEmpty(SteamLobby.Status)) GUILayout.Label(SteamLobby.Status, Gui.Label);
            if (GUILayout.Button("Create lobby", Gui.BigButton)) SteamLobby.Create();
            GUILayout.Space(6);
            GUILayout.Label("To join a friend, accept their invite in Steam, or right-click them in your friends list and choose Join Game.", Gui.Small);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Back", Gui.Button)) Close();
        }

        private static void DrawLobby()
        {
            bool host = SteamLobby.IsHost;
            var members = SteamLobby.Members();
            var owner = Steamworks.SteamMatchmaking.GetLobbyOwner(SteamLobby.Lobby);

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Players ({members.Count}/8)", Gui.Label);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Invite friends", Gui.Button)) SteamLobby.Invite();
            GUILayout.EndHorizontal();

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(190));
            foreach (var m in members)
            {
                GUILayout.BeginHorizontal(Gui.Row);
                string name = SteamLobby.Name(m) + (m == SteamLobby.Me ? " (you)" : "");
                GUILayout.Label((m == owner ? "[Host]  " : "") + name, Gui.Label);
                GUILayout.FlexibleSpace();
                GUILayout.Label(SteamLobby.GetMemberFlag(m, SteamLobby.MemberReady) ? "Ready" : "Not ready", Gui.Label, GUILayout.Width(110));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            GUILayout.Space(6);
            GUILayout.Label(host ? "Settings" : "Settings (host decides)", Gui.Label);
            var s = SteamLobby.Settings;
            var n = new LobbySettings
            {
                costCap = Gui.Stepper("Cost cap (gold)", s.costCap, 50, 50, 5000, host),
                timeLimitMinutes = Gui.Stepper("Time limit", s.timeLimitMinutes, 1, 0, 60, host,
                    s.timeLimitMinutes == 0 ? "Off" : $"{s.timeLimitMinutes} min"),
                objectiveBonus = Gui.Toggle("Bonus point: all objectives met", s.objectiveBonus, host),
                judgeCanChange = Gui.Toggle("Judge can change cost/time", s.judgeCanChange, host),
                difficulty = s.difficulty,
            };
            int d = Mathf.Clamp(Mathf.RoundToInt(s.difficulty * 2), 0, 2);
            int nd = Gui.Stepper("Random brief difficulty", d, 1, 0, 2, host, Difficulty[d]);
            n.difficulty = nd / 2f;
            if (host && (n.costCap != s.costCap || n.timeLimitMinutes != s.timeLimitMinutes || n.objectiveBonus != s.objectiveBonus
                         || n.judgeCanChange != s.judgeCanChange || !Mathf.Approximately(n.difficulty, s.difficulty)))
                SteamLobby.PushSettings(n);

            GUILayout.FlexibleSpace();
            bool ready = SteamLobby.GetMemberFlag(SteamLobby.Me, SteamLobby.MemberReady);
            if (GUILayout.Button(ready ? "Ready! (click to unready)" : "I'm ready", Gui.BigButton))
                SteamLobby.SetMemberFlag(SteamLobby.MemberReady, !ready);

            if (host)
            {
                string blocker = Match.LaunchBlocker(MinPlayers);
                GUI.enabled = blocker == null;
                if (GUILayout.Button("Launch", Gui.BigButton)) Match.HostLaunch();
                GUI.enabled = true;
                if (blocker != null) GUILayout.Label(blocker, Gui.Small);
            }
            else
                GUILayout.Label("Waiting for the host to launch...", Gui.Small);

            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Leave lobby", Gui.Button)) SteamLobby.Leave();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close", Gui.Button)) Close();
            GUILayout.EndHorizontal();
        }
    }
}
