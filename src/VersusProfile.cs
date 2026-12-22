using System.Linq;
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
        /// <summary>The game's own "unlock story-reward items" step, which it only runs with -enablecheats.</summary>
        private static readonly System.Action<PlayerProgress> UnlockHiddenItems =
            AccessTools.MethodDelegate<System.Action<PlayerProgress>>(AccessTools.Method(typeof(PlayerProgress), "UnlockHiddenItems"));

        private static string _careerProfile;
        private static bool _prepared;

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

        /// <summary>
        /// Every route back to the title (the pause menu's Save and Quit, a failed load) ends versus mode here:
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
            // The whole shop: every prestige unlock and character pattern, plus the story-reward fabrics and
            // accessories. No "new" markers, since everything is new in a fresh versus save.
            pp.UnlockEverything();
            UnlockHiddenItems(pp);
            // The hidden set includes unfinished fabrics with no material (88 of them). The shop throws building
            // their bolts, which leaves the shelf half-filled and breaks the scene change; the game itself drops
            // them on load, so do the same. Same for accessories with no model.
            pp.unlockedFabrics.RemoveAll(f => f == null || f.material == null);
            pp.unlockedAccessories.RemoveAll(a => a == null || a.prefab == null);
            // Patterns no character or story step unlocks: only the finished ones (the Empire Princess pair);
            // the rest are designer stubs with no icon, sketch or meshes that would break the sketchbook.
            foreach (var gc in GarmentComponent.AllGarmentComponents)
                if (!pp.unlockedPatterns.Contains(gc) && IsFinished(gc))
                    pp.unlockedPatterns.Add(gc);
            pp.newFabrics.Clear();
            pp.newAccessories.Clear();
            Plugin.Log.LogInfo($"Versus shop unlocked: {pp.unlockedFabrics.Count}/{Fabric.AllFabrics.Count(f => f.material != null)} fabrics, " +
                               $"{pp.unlockedAccessories.Count}/{AccessoryDefinition.AllAccessoryDefinitions.Count(a => a.prefab != null)} accessories, " +
                               $"{pp.unlockedPatterns.Count}/{GarmentComponent.AllGarmentComponents.Length} patterns");
            foreach (var f in typeof(SaveProfile).GetFields())
                if (f.FieldType == typeof(bool) && f.Name.StartsWith("hasShow"))
                    f.SetValue(pp.profile, true);
            PlayerProgress.Save();

            Match.OnInGame();
        }

        /// <summary>A pattern with an icon, a sketch and a mesh for every panel; unfinished ones have none of these.</summary>
        private static bool IsFinished(GarmentComponent gc) =>
            gc != null && gc.icon != null && gc.variations != null && gc.variations.Count > 0 &&
            gc.variations.All(v => v.sketchedSprite != null && v.panels.Count > 0 && v.panels.All(p => p.mannequinMesh != null));
    }
}
