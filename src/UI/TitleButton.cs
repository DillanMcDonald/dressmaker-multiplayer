using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DressmakerVersus
{
    /// <summary>Adds a "Multiplayer" button to the title menu by cloning the game's own Play button.</summary>
    internal static class TitleButton
    {
        public static IEnumerator Add()
        {
            yield return null;
            yield return null;
            Theme.Capture();
            Rejoin.TryOnTitle(); // the game closed mid-match last time: back to it (needs the menu templates just captured)

            var buttons = Object.FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var play = buttons.Where(b => Calls(b, "Play")).OrderByDescending(b => b.gameObject.activeInHierarchy).FirstOrDefault();
            if (play == null)
            {
                Plugin.Log.LogWarning("Title Play button not found; Multiplayer button not added.");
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
            AddVersionTag(play.GetComponentInParent<Canvas>().rootCanvas.transform);
            Plugin.Log.LogInfo("Multiplayer button added to title menu.");
        }

        /// <summary>
        /// Faint "DM v0.3.0" in the bottom-left corner, mirroring the game's build stamp, so it's clear the mod is on.
        /// Clicking it pours a cup of tea (the Steeping game): a little secret, playable in the lobby too.
        /// </summary>
        private static void AddVersionTag(Transform canvas)
        {
            if (!Theme.Ready) return;
            var tag = Theme.Text(canvas, "DM v" + Plugin.Version, 30, singleLine: true);
            tag.alignment = TextAlignmentOptions.BottomLeft;
            tag.color = new Color(1f, 1f, 1f, 0.35f);
            tag.raycastTarget = true;
            Theme.Pin(tag.rectTransform, Vector2.zero, new Vector2(24, 12));
            tag.rectTransform.sizeDelta = new Vector2(tag.preferredWidth + 8, 40);
            var button = tag.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(Steeping.Open);
            tag.gameObject.AddComponent<VersionHover>().Init(tag);
        }

        /// <summary>The version tag brightens a little under the pointer: a hint that it does something.</summary>
        private class VersionHover : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler
        {
            private TMP_Text _t;
            public void Init(TMP_Text t) => _t = t;
            public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e) => _t.color = new Color(1f, 1f, 1f, 0.8f);
            public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) => _t.color = new Color(1f, 1f, 1f, 0.35f);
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
            var below = parent.GetComponentsInChildren<Button>(false)
                .Select(b => (RectTransform)b.transform)
                .Where(t => t.parent == parent && t != playRt && t != rt && t.anchoredPosition.y < playRt.anchoredPosition.y)
                .OrderByDescending(t => t.anchoredPosition.y).ToList();

            float step = below.Count > 0
                ? playRt.anchoredPosition.y - below[0].anchoredPosition.y
                : playRt.rect.height * 1.2f;

            rt.anchoredPosition = playRt.anchoredPosition - new Vector2(0, step);
            foreach (var t in below) t.anchoredPosition -= new Vector2(0, step);
        }
    }
}
