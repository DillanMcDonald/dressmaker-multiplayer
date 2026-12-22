using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DressmakerVersus
{
    /// <summary>
    /// "Name your dress": shown when a dress is handed in, before it goes to the vote.
    /// Everyone sees the name on the ballot. It closes when the player submits, or when Round's
    /// deadline passes, and whatever was typed is used.
    /// </summary>
    internal static class NameDressWindow
    {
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
            _canvas = Theme.Canvas("DressmakerVersus.NameDress", 105);
            Theme.Backdrop(_canvas.transform, 0.45f);
            var panel = Theme.Panel(_canvas.transform, "Name your dress", new Vector2(1000, 460));
            Theme.Text(panel, timedOut
                    ? "Time's up! Quick, give it a name before it goes on the rack."
                    : "Every dress on the rack needs a name. Everyone will see it when you vote.",
                28, body: true, align: TextAlignmentOptions.Center, fit: true).color = Theme.ButtonInk;
            var row = Theme.Row(panel, 0);
            _input = Theme.InputField(row, "Call it something lovely...", 760, 72);
            _input.onSubmit.AddListener(_ => Submit());
            var foot = Theme.Row(panel, 24);
            _clock = Theme.Text(foot, "", 26, body: true, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            _clock.color = Theme.ButtonInk;
            Theme.Size(_clock, 300, 64);
            Theme.Button(foot, "Hand it in", Submit, 300, 72, 32);
            Theme.Sound("pauseOpenSound");
            _input.ActivateInputField();
        }

        public static void Update()
        {
            if (!IsOpen || _clock == null) return;
            float left = _deadline - Time.realtimeSinceStartup;
            int s = Mathf.Max(0, Mathf.CeilToInt(left));
            _clock.text = float.IsInfinity(left) ? "" : $"{s / 60}:{s % 60:00} to hand it in";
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
