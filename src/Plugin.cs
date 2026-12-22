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
        public const string Version = "0.3.0";

        internal static Plugin Instance;
        internal static ManualLogSource Log;
        internal static string DataDir;
        /// <summary>Name of the active scene, cached on scene load (Scene.name allocates).</summary>
        internal static string Scene { get; private set; } = "";
        internal static int MinPlayers => Mathf.Max(1, Instance._minPlayers.Value);

        private ConfigEntry<int> _minPlayers;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            DataDir = Path.Combine(Paths.BepInExRootPath, "DressmakerVersus");
            Directory.CreateDirectory(DataDir);

            _minPlayers = Config.Bind("Multiplayer", "MinPlayers", 3,
                "Minimum players to launch. Lower only for testing.");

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

            // Every route to the title ends versus mode (pause menu quit, failed load).
            VersusProfile.OnTitleScreen();
            StartCoroutine(TitleButton.Add());
            SteamLobby.EnsureHooked();
            SteamLobby.JoinPending();
            if (Match.ReturnToLobbyPending) { Match.ReturnToLobbyPending = false; LobbyWindow.Open(); }
        }

        private void Update()
        {
            SteamLobby.EnsureHooked();
            PhotoShare.EnsureHooked();
            PhotoShare.Poll();
            Overlay.Update();
            SewingClock.Update();
            LobbyWindow.Update();
            MatchMenu.Update();
            VoteWindow.Update();

            if (!VersusProfile.InGame) return;
            VersusProfile.EnsurePrepared();
            Match.InGameTick();
            Round.Tick();
        }
    }
}
