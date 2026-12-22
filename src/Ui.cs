using System;
using System.Collections;
using DressmakerVersus.Net;
using Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DressmakerVersus
{
    /// <summary>
    /// Message notes, shown centred under the status bar and above every mod menu,
    /// drawn as small paper cards in the game's panel style.
    /// </summary>
    internal static class Notify
    {
        private const int MaxShown = 3;
        private static RectTransform _stack;

        public static void Show(string text, float seconds = 3f)
        {
            Plugin.Log.LogInfo("[notify] " + text);
            if (!EnsureStack()) return;
            if (_stack.childCount >= MaxShown) Object.Destroy(_stack.GetChild(0).gameObject);
            _stack.anchoredPosition = new Vector2(0, -Below());
            var bubble = Theme.Bubble(_stack, text);
            Plugin.Instance.StartCoroutine(Play(bubble.GetComponent<CanvasGroup>(), seconds));
        }

        /// <summary>Under whatever sits at the top centre: the status bar or the setter's "Round N" tab.</summary>
        private static float Below()
        {
            if (BriefWindow.ShowingBrief) return BriefWindow.HeaderBottom + 12;
            return Theme.StatusBarInset;
        }

        private static bool EnsureStack()
        {
            if (_stack != null) return true;
            if (!Theme.Ready) return false;
            var canvas = Theme.Canvas("DressmakerVersus.Bubbles", 120, persistent: true);
            _stack = Theme.NewRect("Stack", canvas.transform);
            Theme.Pin(_stack, new Vector2(0.5f, 1f), new Vector2(0, -Theme.StatusBarInset));
            _stack.sizeDelta = new Vector2(900, 0);
            var layout = _stack.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.spacing = 8;
            layout.childControlWidth = layout.childControlHeight = false;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            return true;
        }

        /// <summary>Pop in and fade up, wait, fade out. Unscaled time so pauses don't freeze it.</summary>
        private static IEnumerator Play(CanvasGroup group, float seconds)
        {
            for (float t = 0; t < 0.25f && group != null; t += Time.unscaledDeltaTime)
            {
                float k = 1f - Mathf.Pow(1f - t / 0.25f, 4); // quartic out, like the game's
                group.alpha = k;
                group.transform.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, k);
                yield return null;
            }
            if (group == null) yield break;
            group.alpha = 1;
            group.transform.localScale = Vector3.one;
            yield return new WaitForSecondsRealtime(seconds);
            for (float t = 0; t < 0.25f && group != null; t += Time.unscaledDeltaTime)
            {
                group.alpha = 1f - t / 0.25f;
                yield return null;
            }
            if (group != null) Object.Destroy(group.gameObject);
        }
    }

    /// <summary>
    /// Status bar at the top of the screen, drawn as the game's dark name tab.
    /// Everything a player needs is shown here or in the menus; no hotkeys.
    /// </summary>
    internal static class Overlay
    {
        private static string _text;
        private static TMP_Text _label;
        private static GameObject _root;

        public static void Update()
        {
            string text = Build();
            if (text == _text) return;
            if (_label == null && !Create()) return;
            _text = text;
            _root.SetActive(text != null);
            if (text != null) _label.text = text;
        }

        private static bool Create()
        {
            if (!Theme.Ready) return false; // retry once the templates exist
            var canvas = Theme.Canvas("DressmakerVersus.Status", 95, persistent: true);
            _root = canvas.gameObject;
            _label = Theme.Pill(canvas.transform, "");
            Theme.Pin((RectTransform)_label.transform.parent, new Vector2(0.5f, 1f), new Vector2(0, -16));
            return true;
        }

        private static string Build()
        {
            if (!VersusProfile.InGame) return null;

            if (!Match.Active) return null;
            switch (Match.Phase)
            {
                case MatchPhase.Loading: return "Waiting for everyone to arrive...";
                case MatchPhase.Over: return "That's the match!";
                default: return "Round " + (Match.RoundIndex + 1);
            }
        }
    }
}
