using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace DressmakerVersus
{
    /// <summary>
    /// "Name your dress": shown when a dress is handed in, before it goes to the vote.
    /// Everyone sees the name on the ballot. It closes when the player submits, or when Round's
    /// deadline passes, and whatever was typed is used.
    /// Modal: the backdrop takes every click, the workshop counts as paused (MatchMenuPausedPatch) so the game's
    /// keys and mouse are ignored, Esc doesn't open a menu (MatchMenuEscPatch), and the text box keeps the focus.
    /// </summary>
    internal static class NameDressWindow
    {
        /// <summary>Above the Dress-Off menu (110) so nothing of ours can cover it; below the scene wipe (130).</summary>
        private const int SortingOrder = 115;

        private static Canvas _canvas;
        private static TMP_InputField _input;
        private static TMP_Text _clock;
        private static float _deadline;
        private static string _taken = "";

        public static bool IsOpen => _canvas != null;

        public static void Open(bool timedOut, float deadline)
        {
            Close();
            _taken = "";
            _deadline = deadline;
            if (!Theme.Ready) return;
            _canvas = Theme.Canvas("DressmakerVersus.NameDress", SortingOrder);
            Theme.Backdrop(_canvas.transform, 0.45f);
            var panel = Theme.Panel(_canvas.transform, "Name your dress", new Vector2(1000, 460));
            Theme.Text(panel, timedOut
                    ? "Time's up! Quick, give it a name before it goes on the rack."
                    : "Every dress on the rack needs a name. Everyone will see it when you vote.",
                28, body: true, align: TextAlignmentOptions.Center, fit: true).color = Theme.ButtonInk;
            var row = Theme.Row(panel, 0);
            _input = Theme.InputField(row, "Call it something lovely...", 760, 72);
            _input.onFocusSelectAll = false;             // clicking back in mustn't select the name, or the next key wipes it
            _input.restoreOriginalTextOnEscape = false;  // Esc just leaves the box; Update puts the focus back
            _input.onSubmit.AddListener(_ => Submit());
            var foot = Theme.Row(panel, 24);
            _clock = Theme.Text(foot, "", 26, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            _clock.color = Theme.ButtonInk;
            Theme.Size(_clock, 300, 64);
            Theme.Button(foot, "Hand it in", Submit, 300, 72, 32);
            Theme.Sound("pauseOpenSound");
            Focus();
            Plugin.Log.LogInfo("Name window open" + (EventSystem.current == null ? " (no EventSystem: typing won't work)" : "") + CoveringCanvases());
        }

        public static void Update()
        {
            if (!IsOpen) return;
            // Keep the caret in the box: a click on the backdrop or Esc deselects it, and the player should
            // be able to just type. Only while no control of ours (the button) is being used.
            if (_input != null && !_input.isFocused)
            {
                var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                if (selected == null || !selected.transform.IsChildOf(_canvas.transform)) Focus();
            }
            if (_clock == null) return;
            float left = _deadline - Time.realtimeSinceStartup;
            int s = Mathf.Max(0, Mathf.CeilToInt(left));
            _clock.text = float.IsInfinity(left) ? "" : $"{s / 60}:{s % 60:00} to hand it in";
        }

        /// <summary>Select the box in the EventSystem (TMP_InputField only reads keys while selected) and start editing.</summary>
        private static void Focus()
        {
            if (_input == null) return;
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != _input.gameObject)
                EventSystem.current.SetSelectedGameObject(_input.gameObject);
            _input.ActivateInputField();
        }

        /// <summary>For the log: other click-taking overlays drawn above this window would steal its clicks.</summary>
        private static string CoveringCanvases()
        {
            var above = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)
                .Where(c => c != _canvas && c.isActiveAndEnabled && c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay
                            && c.sortingOrder >= SortingOrder && c.GetComponent<UnityEngine.UI.GraphicRaycaster>() != null)
                .Select(c => $"{c.name}({c.sortingOrder})").ToList();
            return above.Count == 0 ? "" : "; overlays above it: " + string.Join(", ", above);
        }

        private static void Submit()
        {
            if (!IsOpen) return;
            Theme.Sound("letterWhoosh");
            Close();
        }

        /// <summary>The name typed (or "" if none); closes the window if it's still open.</summary>
        public static string Take()
        {
            if (_input != null) _taken = Words.Clean(_input.text);
            Close();
            return _taken;
        }

        private static void Close()
        {
            if (_input != null) _taken = Words.Clean(_input.text);
            if (_canvas != null) Object.Destroy(_canvas.gameObject);
            _canvas = null;
            _input = null;
            _clock = null;
        }
    }
}
