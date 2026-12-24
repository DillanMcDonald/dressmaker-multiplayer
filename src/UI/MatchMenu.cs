using System;
using DressmakerVersus.Net;
using Framework;
using HarmonyLib;
using Steamworks;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DressmakerVersus
{
    /// <summary>
    /// What Esc opens during a match: who's at the table, and the ways out. The game's own options
    /// (sound, graphics, controls) are one button away; its save and reset buttons are hidden in versus.
    /// </summary>
    internal static class MatchMenu
    {
        private static Canvas _canvas;
        private static RectTransform _body;
        private static TMP_Text _status;
        private static RectTransform _players;
        private static Button _hostAction;
        private static float _nextRefresh;

        public static bool IsOpen => _canvas != null;

        public static void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public static void Open()
        {
            if (!Theme.Ready) { Plugin.Log.LogError("Match menu unavailable: menu templates weren't captured."); return; }
            Close();
            Theme.Sound("pauseOpenSound");
            _canvas = Theme.Canvas("DressmakerVersus.MatchMenu", 110);
            Theme.Backdrop(_canvas.transform, 0.6f);
            var panel = Theme.Panel(_canvas.transform, "Dress-Off", new Vector2(1240, 760));
            Theme.CloseButton(panel, Close);
            _body = Theme.Column(panel, -1, 16);
            ShowMain();
        }

        public static void Close()
        {
            if (_canvas == null) return;
            Object.Destroy(_canvas.gameObject);
            _canvas = null;
            Theme.Sound("pauseCloseSound");
        }

        public static void Update()
        {
            if (!IsOpen) return;
            if (!Match.Active || !VersusProfile.InGame) { Close(); return; }
            if (_players == null || Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.5f;
            Refresh();
        }

        private static void ShowMain()
        {
            _body.DestroyChildren();
            _status = Theme.Text(_body, "", 34, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            Theme.Size(_status, -1, 56);
            var note = Theme.Text(_body, "The others keep sewing while this is open, and so does the clock.",
                26, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            note.color = Theme.ButtonInk;
            Theme.Size(note, -1, 40);

            var columns = Theme.Row(_body, 36, TextAnchor.UpperCenter, fill: true);
            var left = Theme.Column(columns, 600, 12);
            Theme.Size(Theme.Text(left, "Around the table", 36, singleLine: true, fit: true), -1, 56);
            _players = Theme.Group(left, 4, fill: true);

            var right = Theme.Column(columns, -1, 18);
            Theme.Spacer(right, 0, 1);
            Theme.Button(right, "Back to sewing", Close, 420, 76, 34);
            Theme.Button(right, "Settings", OpenSettings, 420, 64, 30);
            // The host's way on when the table is waiting: skip a brief, call time, count the votes, next round.
            _hostAction = Theme.Button(right, "Next round", RunHostAction, 420, 64, 30);
            Theme.Button(right, "Leave the circle", () => Confirm(
                "Leave the circle?",
                "You'll head back to the title screen and the others will carry on without you. " +
                "Your dress in progress stays behind.", "Leave", LeaveToTitle), 420, 64, 30);
            Theme.Button(right, "Quit to desktop", () => Confirm(
                "Quit the game?",
                "You'll leave the circle and close Dressmaker. The others will carry on without you.",
                "Quit", QuitToDesktop), 420, 64, 30);
            Theme.Spacer(right, 0, 1);

            _nextRefresh = 0;
            Refresh();
        }

        private static void Refresh()
        {
            _status.text = Match.StatusLine() ?? "";
            var action = Match.HostAction();
            _hostAction.gameObject.SetActive(action != null);
            if (action != null)
            {
                Theme.SetEnabled(_hostAction, action.Value.enabled);
                Theme.SetLabel(_hostAction, action.Value.label);
            }

            _players.DestroyChildren();
            foreach (var id in Match.SetterOrder)
            {
                var row = Theme.Row(_players, 12);
                Theme.Size(row, -1, 48);
                Theme.Size(Theme.Text(row, SteamLobby.Name(id) + (id == SteamLobby.Me ? "  (you)" : ""), 30,
                    singleLine: true, fit: true), -1, 48, 1);
                var state = Theme.Text(row, PlayerState(id), 28, align: TextAlignmentOptions.Right, singleLine: true, fit: true);
                state.color = id == Match.Setter && Match.Phase == MatchPhase.Briefing ? Theme.Accent : Theme.ButtonInk;
                Theme.Size(state, 170, 48);
                var pts = Theme.Text(row, Words.Points(Match.TotalOf(id)), 28,
                    align: TextAlignmentOptions.Right, singleLine: true, fit: true);
                Theme.Size(pts, 130, 48);
            }
        }

        private static void RunHostAction()
        {
            var action = Match.HostAction();
            if (action == null || !action.Value.enabled) return;
            var (_, _, title, text, act) = action.Value;
            if (title == null) { act(); Close(); return; }
            Confirm(title, text, "Yes", () => { act(); Close(); });
        }

        private static string PlayerState(CSteamID id)
        {
            if (Match.IsAway(id)) return "Reconnecting...";
            if (SteamLobby.Find(id) == null) return "Left";
            switch (Match.Phase)
            {
                case MatchPhase.Loading: return SteamLobby.Find(id).inGame ? "Here" : "Arriving";
                case MatchPhase.Briefing: return id == Match.Setter ? "Setting the brief" : "Waiting";
                case MatchPhase.Designing: return Match.Submissions.ContainsKey(id) ? "Dress is in" : "Sewing";
                case MatchPhase.Voting: return Match.Ballots.ContainsKey(id) ? "Voted" : "Voting";
                default: return "";
            }
        }

        private static void Confirm(string title, string text, string yes, Action onYes)
        {
            _players = null; // stop refreshing the main view
            _body.DestroyChildren();
            Theme.Spacer(_body, 0, 1);
            Theme.Text(_body, title, 44, align: TextAlignmentOptions.Center, singleLine: true);
            Theme.Text(_body, text, 30, body: true, align: TextAlignmentOptions.Center);
            Theme.Spacer(_body, 0, 1);
            var buttons = Theme.Row(_body, 40);
            Theme.Button(buttons, "Stay", ShowMain, 260, 72, 32);
            Theme.Button(buttons, yes, onYes, 260, 72, 32);
        }

        private static void OpenSettings()
        {
            Close();
            if (SingletonBehaviour<GameManager>.HasInstance) SingletonBehaviour<GameManager>.Instance.optionsMenu.Show();
        }

        private static void LeaveToTitle()
        {
            Close();
            PlayerOptions.Save();
            PlayerProgress.Save();
            SceneManager.LoadScene(SceneNames.TitleScreen); // VersusProfile.OnTitleScreen leaves the match and lobby
        }

        private static void QuitToDesktop()
        {
            Close();
            Match.Leave();
            SteamLobby.Leave();
            PlayerOptions.Save();
            PlayerProgress.Save();
            Application.Quit();
        }
    }

    /// <summary>Esc during a match opens the Dress-Off menu; from the game's settings it goes back to it.</summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.ShowHideOptions))]
    internal static class MatchMenuEscPatch
    {
        private static bool Prefix(GameManager __instance)
        {
            if (NameDressWindow.IsOpen || BriefWindow.Typing) return false; // Esc while typing only leaves the text box
            if (Steeping.IsOpen) return false; // Esc closes the tea game, nothing else
            if (!Match.Active || !VersusProfile.InGame) return true;
            if (__instance.optionsMenu.IsShowing)
            {
                __instance.optionsMenu.Hide();
                MatchMenu.Open();
            }
            else MatchMenu.Toggle();
            return false;
        }
    }

    /// <summary>
    /// The workshop treats the Dress-Off menu like its pause menu (no sewing clicks behind it). The vote window counts only
    /// while it's on screen: hidden behind the 3D view it mustn't stop the studio turning the dress by mouse.
    /// </summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.IsPaused), MethodType.Getter)]
    internal static class MatchMenuPausedPatch
    {
        private static void Postfix(ref bool __result) => __result |= MatchMenu.IsOpen || VoteWindow.IsShowing || NameDressWindow.IsOpen || BriefWindow.Typing || Steeping.IsOpen;
    }

    /// <summary>
    /// In versus the game's pause menu is only for settings: saving and leaving go through the
    /// Dress-Off menu, and resetting progress would wipe the versus profile mid-match.
    /// </summary>
    [HarmonyPatch(typeof(PauseMenu), nameof(PauseMenu.Show))]
    internal static class PauseMenuVersusPatch
    {
        private static readonly string[] Hidden = { "SaveTitle", "SaveQuit", "PromptReset" };

        private static void Postfix(PauseMenu __instance)
        {
            foreach (var b in __instance.GetComponentsInChildren<Button>(true))
            {
                for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
                {
                    if (Array.IndexOf(Hidden, b.onClick.GetPersistentMethodName(i)) < 0) continue;
                    b.gameObject.SetActive(!VersusProfile.Active);
                    break;
                }
            }
        }
    }
}
