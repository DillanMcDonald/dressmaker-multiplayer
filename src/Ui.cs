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
        private static Canvas _canvas;

        public static void Show(string text, float seconds = 3f)
        {
            Plugin.Log.LogInfo("[notify] " + text);
            if (!EnsureStack()) return;
            if (_stack.childCount >= MaxShown) Object.Destroy(_stack.GetChild(0).gameObject);
            _stack.anchoredPosition = new Vector2(0, -Below());
            var bubble = Theme.Bubble(_stack, text);
            Plugin.Instance.StartCoroutine(Play(bubble.GetComponent<CanvasGroup>(), seconds));
        }

        /// <summary>Under whatever sits at the top centre: the status bar, or an open menu's title tab.</summary>
        private static float Below() => Mathf.Max(Theme.StatusBarInset, Theme.TopTabsBottom(_canvas) + 12);

        private static bool EnsureStack()
        {
            if (_stack != null) return true;
            if (!Theme.Ready) return false;
            _canvas = Theme.Canvas("DressmakerVersus.Bubbles", 120, persistent: true);
            _stack = Theme.NewRect("Stack", _canvas.transform);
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
                float k = Fx.EaseOut(t / 0.25f, 4); // quartic out, like the game's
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
        private static string _shown;
        private static float _next;
        private static TMP_Text _label;
        private static GameObject _root;
        private static CanvasGroup _group;

        /// <summary>
        /// Four times a second: the line says who everyone is waiting on, so it changes as dresses
        /// and ballots come in, not only with the phase. Redraws only when the words change.
        /// </summary>
        public static void Update()
        {
            // See-through under the pointer, like the sewing clock, so it never hides the game's own buttons beneath.
            if (_group != null && _root.activeSelf)
            {
                bool over = RectTransformUtility.RectangleContainsScreenPoint((RectTransform)_label.transform.parent, Input.mousePosition, null);
                _group.alpha = Mathf.MoveTowards(_group.alpha, over ? 0.15f : 1f, Time.unscaledDeltaTime * 5f);
            }
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.25f;
            if (_label == null && !Create()) return;
            string text = VersusProfile.InGame ? Match.PhaseTitle() : null;
            if (text == _shown) return;
            _shown = text;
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
            _group = canvas.gameObject.AddComponent<CanvasGroup>();
            _group.blocksRaycasts = _group.interactable = false;
            _root.SetActive(false);
            _shown = null;
            return true;
        }

    }
}
