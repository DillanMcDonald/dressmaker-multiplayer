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
        public const string Guid = "dressmaker.multiplayer";
        public const string Name = "Dressmaker Multiplayer";
        public const string Version = "0.9.2";
        /// <summary>Before 0.4.0 the mod was "Dressmaker Versus"; its config file and data folder are carried over once.</summary>
        private const string OldGuid = "dressmaker.versus", OldDataFolder = "DressmakerVersus";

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
            DataDir = Path.Combine(Paths.BepInExRootPath, "DressmakerMultiplayer");
            MigrateFromVersus();
            Updater.CleanUp();
            Directory.CreateDirectory(DataDir);

            _minPlayers = Config.Bind("Multiplayer", "MinPlayers", 2,
                "Minimum players to launch. Lower only for testing.");
            TestSeed.Bind(Config);

            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            Match.Hook();
            Scene = SceneManager.GetActiveScene().name;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Log.LogInfo($"{Name} {Version} loaded. Data folder: {DataDir}");
        }

        private void MigrateFromVersus()
        {
            try
            {
                string oldData = Path.Combine(Paths.BepInExRootPath, OldDataFolder);
                if (Directory.Exists(oldData) && !Directory.Exists(DataDir)) Directory.Move(oldData, DataDir);

                string oldCfg = Path.Combine(Paths.ConfigPath, OldGuid + ".cfg");
                if (File.Exists(oldCfg) && !File.Exists(Config.ConfigFilePath))
                {
                    File.Move(oldCfg, Config.ConfigFilePath);
                    Config.Reload();
                }
            }
            catch (System.Exception e) { Logger.LogWarning("Couldn't carry over Dressmaker Versus files: " + e.Message); }
        }

        private void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            Scene = scene.name;
            if (Scene != SceneNames.TitleScreen) return;

            // Every route to the title ends versus mode (pause menu quit, failed load).
            VersusProfile.OnTitleScreen();
            Gallery.OnTitleScreen();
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
            Direct.Poll();
            Match.Tick();
            Overlay.Update();
            SewingClock.Update();
            LobbyWindow.Update();
            MatchMenu.Update();
            VoteWindow.Update();
            DressView.Update();
            NameDressWindow.Update();
            Steeping.Update();

            if (!VersusProfile.InGame) return;
            VersusProfile.EnsurePrepared();
            Match.InGameTick();
            Round.Tick();
            Gallery.Tick();
        }
    }
}
