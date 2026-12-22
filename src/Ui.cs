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
    /// The game's blue message bubbles, shown centred under the status bar and above every mod menu.
    /// Drawn by the mod in the game's bubble style; the game's own handler (top-left, under our menus) isn't used.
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

        /// <summary>Under whatever sits at the top centre: the status bar, the judge's "Round N" tab, or the host's Next round button.</summary>
        private static float Below()
        {
            if (JudgeBriefWindow.ShowingBrief) return JudgeBriefWindow.HeaderBottom + 12;
            if (Overlay.NextRoundShown) return Theme.StatusBarInset + 72;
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
                group.transform.localScale = Vector3.one * Mathf.Lerp(0.85f, 1f, k);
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
    /// Status bar at the top of the screen, drawn as the game's dark name tab, plus the match host's
    /// "Next round" button under it. Everything a player needs is shown here or in the menus; no hotkeys.
    /// </summary>
    internal static class Overlay
    {
        private static string _text;
        private static TMP_Text _label;
        private static GameObject _root, _nextRound;

        public static bool NextRoundShown => _nextRound != null && _nextRound.activeInHierarchy;

        public static void Update()
        {
            string text = Build();
            bool next = text != null && Match.Phase == MatchPhase.AllSubmitted && SteamLobby.IsHost;
            if (text == _text && (_nextRound == null || next == _nextRound.activeSelf)) return;
            if (_label == null && !Create()) return;
            _text = text;
            _root.SetActive(text != null);
            if (text != null) _label.text = text;
            _nextRound.SetActive(next);
        }

        private static bool Create()
        {
            if (!Theme.Ready) return false; // retry once the templates exist
            var canvas = Theme.Canvas("DressmakerVersus.Status", 95, persistent: true);
            _root = canvas.gameObject;
            _label = Theme.Pill(canvas.transform, "");
            Theme.Pin((RectTransform)_label.transform.parent, new Vector2(0.5f, 1f), new Vector2(0, -16));

            var next = Theme.Button(canvas.transform, "Next round", Match.HostNextRound, 260, 60, 28);
            var rt = (RectTransform)next.transform;
            Theme.Pin(rt, new Vector2(0.5f, 1f), new Vector2(0, -Theme.StatusBarInset));
            rt.sizeDelta = new Vector2(260, 60);
            _nextRound = next.gameObject;
            return true;
        }

        private static string Build()
        {
            if (!VersusProfile.InGame) return null;

            var r = Round.Current;
            if (r != null)
            {
                string tag = "Round " + (Match.RoundIndex + 1);
                return $"{tag}  |  {r.themeName}  |  {PlayerProgress.Current.gold} of {r.costCap} gold left";
            }
            return Match.Active ? Match.StatusLine() : null;
        }
    }
}
