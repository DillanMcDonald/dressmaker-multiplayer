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
        public const string Version = "0.2.1";

        internal static Plugin Instance;
        internal static ManualLogSource Log;
        internal static string DataDir;
        /// <summary>Name of the active scene, cached on scene load (Scene.name allocates).</summary>
        internal static string Scene { get; private set; } = "";
        internal static int MinPlayers => Mathf.Max(1, Instance._minPlayers.Value);

        private ConfigEntry<KeyCode> _keyToggleVersus;
        private ConfigEntry<KeyCode> _keyStartRound;
        private ConfigEntry<KeyCode> _keyViewLatest;
        private ConfigEntry<KeyCode> _keyNextRound;
        private ConfigEntry<KeyCode> _keyLobby;
        private ConfigEntry<int> _minPlayers;

        private void Awake()
        {
            Instance = this;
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
            Match.Hook();
            Scene = SceneManager.GetActiveScene().name;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Log.LogInfo($"{Name} {Version} loaded. Data folder: {DataDir}");
        }

        private void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            Scene = scene.name;
            if (Scene != SceneNames.TitleScreen) return;

            // Every route to the title ends versus mode (F9, pause menu quit, failed load).
            VersusProfile.OnTitleScreen();
            StartCoroutine(TitleButton.Add());
            SteamLobby.EnsureHooked();
            SteamLobby.JoinPending();
        }

        private void Update()
        {
            SteamLobby.EnsureHooked();
            Overlay.Update();

            if (Scene == SceneNames.TitleScreen)
            {
                if (Input.GetKeyDown(_keyLobby.Value)) LobbyWindow.Open();
                if (Input.GetKeyDown(_keyToggleVersus.Value) && !LobbyWindow.IsOpen && !Match.Active) VersusProfile.Enter();
                return;
            }

            if (!VersusProfile.InGame) return;
            VersusProfile.EnsurePrepared();
            Match.InGameTick();
            Round.Tick();

            if (Input.GetKeyDown(_keyToggleVersus.Value)) VersusProfile.Exit();
            if (!Match.Active && Input.GetKeyDown(_keyStartRound.Value)) Round.StartFromBriefFile();
            if (Input.GetKeyDown(_keyViewLatest.Value)) StartCoroutine(SubmissionViewer.ViewLatest());
            if (Match.Active && Input.GetKeyDown(_keyNextRound.Value)) Match.HostNextRound();
        }

        private void OnGUI()
        {
            Gui.Begin();
            Overlay.Draw();
            if (Scene == SceneNames.TitleScreen) LobbyWindow.Draw();
            else if (Scene == SceneNames.PatternCutting) JudgeBriefWindow.Draw();
        }
    }
}
