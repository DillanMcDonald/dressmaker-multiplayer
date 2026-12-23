using Framework;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DressmakerVersus
{
    /// <summary>
    /// "My dresses" on the multiplayer menu: opens the multiplayer save's sketchbook on the player's past match
    /// dresses (photo, brief, and the mannequin to turn), using the game's own past-dress pages. Leaving the
    /// sketchbook goes back to the title screen. Never touches the story save: it runs on the multiplayer profile.
    /// </summary>
    internal static class Gallery
    {
        private enum State { Off, Loading, Showing }
        private static State _state;
        private static float _since;
        private static GameManager.Scene _last;

        public static bool Active => _state != State.Off;

        public static void Open()
        {
            if (Active || Match.Active || VersusProfile.Active) return;
            _state = State.Loading;
            _since = -1;
            Plugin.Log.LogInfo("Opening My dresses");
            VersusProfile.Enter();
        }

        /// <summary>Whether the multiplayer save has any finished dresses, read from the title screen without loading it.</summary>
        public static bool HasDresses()
        {
            try
            {
                string dir = SaveFiles.ProfileDir + (VersusProfile.Active ? "" : "-versus") + "/slot0/dresses";
                return FileSystem.DirectoryExists(dir) && FileSystem.ListFiles(dir, "*.json").Length > 0;
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Couldn't look for multiplayer dresses: " + e.Message);
                return true; // let the sketchbook say
            }
        }

        /// <summary>Back on the title screen (by any route): gallery over.</summary>
        public static void OnTitleScreen() => _state = State.Off;

        /// <summary>Every frame in the multiplayer workshop.</summary>
        public static void Tick()
        {
            if (_state == State.Off) return;
            if (Match.Active) { _state = State.Off; return; } // joined a match from here: the match takes over
            if (!SingletonBehaviour<GameManager>.HasInstance || !SingletonBehaviour<Sketchbook>.HasInstance) return;
            var gm = SingletonBehaviour<GameManager>.Instance;

            if (_state == State.Loading)
            {
                var pp = PlayerProgress.Current;
                if (pp == null) return;
                // Let the workshop finish opening (it settles on the front desk first), then turn to the sketchbook.
                if (_since < 0) _since = Time.unscaledTime;
                if (Time.unscaledTime - _since < 1f) return;
                int count = pp.completedQuests.Count;
                if (count == 0)
                {
                    Notify.Show("No multiplayer dresses yet. They'll show up here after your first Dress-Off.", 6f);
                    Leave();
                    return;
                }
                // Open on the newest page; the sketchbook's arrows and dress grid browse the rest.
                var t = Traverse.Create(SingletonBehaviour<Sketchbook>.Instance);
                t.Field("_viewingSection").SetValue(Sketchbook.SketchbookSection.OldDresses);
                t.Field("_oldQuestIndex").SetValue(count - 1);
                gm.SetScene(GameManager.Scene.Sketchbook);
                if (gm.CurrentScene != GameManager.Scene.Sketchbook) return; // not ready yet; try next frame
                _state = State.Showing;
                _last = GameManager.Scene.Sketchbook;
                Notify.Show($"Your multiplayer dresses: {Words.Plural(count, "dress", "dresses")}. Close the sketchbook to go back.", 5f);
                return;
            }

            // The sketchbook's Photo Mode shows the dress in the studio to turn and photograph; its Back goes to the
            // front desk, so turn back to the sketchbook from there. Leaving the sketchbook itself ends the visit.
            var scene = gm.CurrentScene;
            if (scene != _last && _last == GameManager.Scene.Photo && scene != GameManager.Scene.Sketchbook)
            {
                gm.SetScene(GameManager.Scene.Sketchbook);
                scene = gm.CurrentScene;
            }
            _last = scene;
            if (scene != GameManager.Scene.Sketchbook && scene != GameManager.Scene.Photo)
            {
                Plugin.Log.LogInfo($"My dresses closed ({gm.CurrentScene})");
                Leave();
            }
        }

        private static void Leave()
        {
            _state = State.Off;
            SceneManager.LoadScene(SceneNames.TitleScreen); // VersusProfile.OnTitleScreen points saves back at the story
        }
    }
}
