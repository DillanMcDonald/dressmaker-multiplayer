using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DressmakerVersus
{
    /// <summary>Adds a "Multiplayer" button to the title menu by cloning the game's own Play button.</summary>
    internal static class TitleButton
    {
        private static MonoBehaviour _host;

        public static void Install(MonoBehaviour host)
        {
            _host = host;
            SceneManager.sceneLoaded += (scene, _) =>
            {
                if (scene.name == "TitleScreen") _host.StartCoroutine(AddButton());
            };
        }

        private static IEnumerator AddButton()
        {
            yield return null;
            yield return null;

            var buttons = Object.FindObjectsByType<Button>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var play = buttons.FirstOrDefault(b => Calls(b, "Play"));
            if (play == null)
            {
                Plugin.Log.LogWarning("Title Play button not found; use the F10 key to open the lobby instead.");
                yield break;
            }

            var clone = Object.Instantiate(play.gameObject, play.transform.parent);
            clone.name = "MultiplayerButton";

            // Remove localization components so they don't overwrite our label.
            foreach (var c in clone.GetComponentsInChildren<Component>(true))
                if (c != null && c.GetType().Name.Contains("Localize"))
                    Object.DestroyImmediate(c);

            var label = clone.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = "Multiplayer";

            var btn = clone.GetComponent<Button>();
            btn.onClick = new Button.ButtonClickedEvent();
            btn.onClick.AddListener(LobbyWindow.Open);

            Place(play, clone.GetComponent<RectTransform>());
            Plugin.Log.LogInfo("Multiplayer button added to title menu.");
        }

        private static bool Calls(Button b, string method)
        {
            for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
                if (b.onClick.GetPersistentMethodName(i) == method) return true;
            return false;
        }

        /// <summary>Directly under Play. With a layout group that's just sibling order; otherwise shift the buttons below down.</summary>
        private static void Place(Button play, RectTransform rt)
        {
            var parent = play.transform.parent;
            rt.SetSiblingIndex(play.transform.GetSiblingIndex() + 1);
            if (parent.GetComponent<LayoutGroup>() != null) return;

            var playRt = (RectTransform)play.transform;
            var others = parent.GetComponentsInChildren<Button>(false)
                .Select(b => (RectTransform)b.transform)
                .Where(t => t.parent == parent && t != playRt && t != rt)
                .ToList();
            var below = others.Where(t => t.anchoredPosition.y < playRt.anchoredPosition.y)
                .OrderByDescending(t => t.anchoredPosition.y).ToList();

            float step = below.Count > 0
                ? playRt.anchoredPosition.y - below[0].anchoredPosition.y
                : playRt.rect.height * 1.2f;

            rt.anchoredPosition = playRt.anchoredPosition - new Vector2(0, step);
            foreach (var t in below) t.anchoredPosition -= new Vector2(0, step);
        }
    }
}
