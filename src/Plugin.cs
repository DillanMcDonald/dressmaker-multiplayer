using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using DressmakerVersus.Net;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DressmakerVersus
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "dressmaker.versus";
        public const string Name = "Dressmaker Versus";
        public const string Version = "0.2.0";

        internal static ManualLogSource Log;
        internal static string DataDir;

        private ConfigEntry<KeyCode> _keyToggleVersus;
        private ConfigEntry<KeyCode> _keyStartRound;
        private ConfigEntry<KeyCode> _keyViewLatest;
        private ConfigEntry<KeyCode> _keyNextRound;
        private ConfigEntry<KeyCode> _keyLobby;
        private ConfigEntry<int> _minPlayers;
        private bool _joinHintShown;

        private void Awake()
        {
            Log = Logger;
            DataDir = Path.Combine(Paths.BepInExRootPath, "DressmakerVersus");
            Directory.CreateDirectory(DataDir);

            _keyToggleVersus = Config.Bind("Keys", "ToggleVersusProfile", KeyCode.F9,
                "On the title screen: enter the solo versus sandbox. In versus: save, leave any match, return to title.");
            _keyStartRound = Config.Bind("Keys", "StartRound", KeyCode.F8,
                "Solo sandbox only: start a round from brief.json.");
            _keyViewLatest = Config.Bind("Keys", "ViewLatestSubmission", KeyCode.F7,
                "In versus: load the most recent submitted dress into the photo studio.");
            _keyNextRound = Config.Bind("Keys", "HostNextRound", KeyCode.F6,
                "Match host: advance to the next judge once all dresses are in (until the judging screen exists).");
            _keyLobby = Config.Bind("Keys", "OpenLobby", KeyCode.F10,
                "On the title screen: open the multiplayer lobby (same as the Multiplayer button).");
            _minPlayers = Config.Bind("Multiplayer", "MinPlayers", 3,
                "Minimum players to launch. Lower only for testing.");

            BriefLoader.EnsureExampleBrief();
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            TitleButton.Install(this);
            Match.Hook();
            Log.LogInfo($"{Name} {Version} loaded. Data folder: {DataDir}");
        }

        private void Update()
        {
            string scene = SceneManager.GetActiveScene().name;
            SteamLobby.EnsureHooked();
            LobbyWindow.MinPlayers = Mathf.Max(1, _minPlayers.Value);

            HandleInvites(scene);

            if (scene == "TitleScreen" && Input.GetKeyDown(_keyLobby.Value))
                LobbyWindow.Open();

            if (Input.GetKeyDown(_keyToggleVersus.Value))
            {
                if (scene == "TitleScreen" && !LobbyWindow.IsOpen && !Match.Active)
                    VersusProfile.Enter();
                else if (VersusProfile.Active && scene == "PatternCutting")
                {
                    if (Match.Active)
                    {
                        Match.Leave();
                        SteamLobby.Leave();
                    }
                    VersusProfile.Exit();
                }
            }

            if (Match.Active) Match.HostTick();

            if (!VersusProfile.Active || scene != "PatternCutting" || !PlayerProgress.HasSaveLoaded)
                return;

            VersusProfile.EnsurePrepared();
            Match.InGameTick();

            if (!Match.Active && Input.GetKeyDown(_keyStartRound.Value))
                Round.StartFromBriefFile();

            if (Input.GetKeyDown(_keyViewLatest.Value))
                StartCoroutine(SubmissionViewer.ViewLatest());

            if (Match.Active && Input.GetKeyDown(_keyNextRound.Value))
                Match.HostNextRound();

            Round.Tick(this);
        }

        /// <summary>Steam invites / "Join Game": join from the title screen; elsewhere ask the player to go back to title.</summary>
        private void HandleInvites(string scene)
        {
            if (SteamLobby.PendingJoin == Steamworks.CSteamID.Nil) return;
            if (Match.Active)
            {
                SteamLobby.PendingJoin = Steamworks.CSteamID.Nil;
                return;
            }
            if (scene == "TitleScreen")
            {
                var id = SteamLobby.PendingJoin;
                SteamLobby.PendingJoin = Steamworks.CSteamID.Nil;
                _joinHintShown = false;
                if (SteamLobby.InLobby) SteamLobby.Leave();
                LobbyWindow.Open();
                SteamLobby.Join(id);
            }
            else if (!_joinHintShown)
            {
                _joinHintShown = true;
                Notify.Show("Lobby invite received: go back to the title screen to join.", 6f);
            }
        }

        private void OnGUI()
        {
            string scene = SceneManager.GetActiveScene().name;
            Overlay.Draw(scene);
            if (scene == "TitleScreen") LobbyWindow.Draw();
            if (scene == "PatternCutting") JudgeBriefWindow.Draw();
        }
    }
}
