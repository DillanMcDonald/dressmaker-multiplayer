using Framework;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace DressmakerVersus
{
    /// <summary>
    /// Keeps versus play in a separate save profile folder ("&lt;steamid&gt;-versus") so the
    /// player's career saves are never read or written while versus mode is active.
    /// The game resolves SaveFiles._profile once at startup; only this class changes it afterwards.
    /// </summary>
    internal static class VersusProfile
    {
        private const string Suffix = "-versus";
        private static readonly AccessTools.FieldRef<string> ProfileField =
            AccessTools.StaticFieldRefAccess<string>(AccessTools.Field(typeof(SaveFiles), "_profile"));

        private static string _careerProfile;
        private static bool _prepared;
        private static bool _catalogWritten;

        /// <summary>True while the game is pointed at the versus profile folder.</summary>
        public static bool Active { get; private set; }

        /// <summary>Versus profile loaded and the workshop scene running: rounds can start, overlays apply.</summary>
        public static bool InGame => Active && Plugin.Scene == SceneNames.PatternCutting && PlayerProgress.HasSaveLoaded;

        public static void Enter()
        {
            if (Active) return;
            _careerProfile = SaveFiles.Profile;
            ProfileField() = _careerProfile + Suffix;
            Active = true;
            _prepared = false;

            PlayerProgress.CurrentSlot = 0;
            if (!PlayerProgress.PeekSlot(0).occupied)
                PlayerProgress.Reset();

            Plugin.Log.LogInfo($"Entered versus profile '{SaveFiles.Profile}'");
            SceneManager.LoadScene(SceneNames.PatternCutting);
        }

        /// <summary>F9 in game: end any round cleanly, save, and go to the title (where OnTitleScreen finishes the job).</summary>
        public static void Exit()
        {
            if (!InGame) return;
            Round.Abort("Left versus mode");
            PlayerProgress.Save();
            SceneManager.LoadScene(SceneNames.TitleScreen);
        }

        /// <summary>
        /// Every route back to the title (F9, the pause menu's quit, a failed load) ends versus mode here:
        /// leave the match and lobby, and point saves back at the career profile.
        /// </summary>
        public static void OnTitleScreen()
        {
            if (!Active) return;
            Round.Forget();
            if (Match.Active)
            {
                Match.Leave();
                Net.SteamLobby.Leave();
            }
            ProfileField() = _careerProfile;
            Active = false;
            _prepared = false;
            Plugin.Log.LogInfo($"Returned to career profile '{SaveFiles.Profile}'");
        }

        /// <summary>One-time setup after the versus profile has loaded: unlock everything, skip tutorials.</summary>
        public static void EnsurePrepared()
        {
            if (_prepared || !SingletonBehaviour<GameManager>.HasInstance) return;
            _prepared = true;

            var pp = PlayerProgress.Current;
            pp.UnlockEverything();
            foreach (var f in typeof(SaveProfile).GetFields())
                if (f.FieldType == typeof(bool) && f.Name.StartsWith("hasShow"))
                    f.SetValue(pp.profile, true);
            PlayerProgress.Save();

            if (!_catalogWritten)
            {
                _catalogWritten = true;
                Catalog.Write();
            }
            Match.OnInGame();
            if (!Match.Active) Notify.Show("Versus sandbox ready. F8: start round from brief.json");
        }
    }
}
