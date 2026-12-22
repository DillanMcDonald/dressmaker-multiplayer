using Framework;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace DressmakerVersus
{
    /// <summary>
    /// Keeps versus play in a separate save profile folder ("&lt;steamid&gt;-versus") so the
    /// player's career saves are never read or written while versus mode is active.
    /// </summary>
    internal static class VersusProfile
    {
        private const string Suffix = "-versus";
        private static readonly AccessTools.FieldRef<string> ProfileField =
            AccessTools.StaticFieldRefAccess<string>(AccessTools.Field(typeof(SaveFiles), "_profile"));

        private static string _careerProfile;
        private static bool _prepared;

        /// <summary>True while the game is pointed at the versus profile folder.</summary>
        public static bool Active => SaveFiles.Profile.EndsWith(Suffix);

        /// <summary>True between Enter() and Exit(); used by the save guard.</summary>
        public static bool SessionOpen { get; private set; }

        public static void Enter()
        {
            if (Active) return;
            _careerProfile = SaveFiles.Profile;
            ProfileField() = _careerProfile + Suffix;
            SessionOpen = true;
            _prepared = false;

            PlayerProgress.CurrentSlot = 0;
            if (!PlayerProgress.PeekSlot(0).occupied)
                PlayerProgress.Reset();

            Plugin.Log.LogInfo($"Entered versus profile '{SaveFiles.Profile}'");
            SceneManager.LoadScene("PatternCutting");
        }

        public static void Exit()
        {
            if (!Active) return;
            Round.Abort("Left versus mode");
            PlayerProgress.Save();
            ProfileField() = _careerProfile;
            SessionOpen = false;
            _prepared = false;
            Plugin.Log.LogInfo($"Returned to career profile '{SaveFiles.Profile}'");
            SceneManager.LoadScene("TitleScreen");
        }

        /// <summary>One-time setup after the versus profile has loaded: unlock everything, skip tutorials.</summary>
        public static void EnsurePrepared()
        {
            if (_prepared || !SingletonBehaviour<GameManager>.HasInstance) return;
            _prepared = true;

            var pp = PlayerProgress.Current;
            pp.UnlockEverything();
            var profile = pp.profile;
            foreach (var f in typeof(SaveProfile).GetFields())
                if (f.FieldType == typeof(bool) && f.Name.StartsWith("hasShow"))
                    f.SetValue(profile, true);

            PlayerProgress.Save();
            Catalog.Write();
            Notify.Show("Versus sandbox ready. F8: start round from brief.json");
        }
    }
}
