using System;
using System.Collections;
using System.Linq;
using Framework;
using DressmakerVersus.Net;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DressmakerVersus
{
    /// <summary>
    /// When a brief names a client (a story character), that character walks up to the
    /// front desk and hands over the commission, using the game's own customer entrance
    /// (DialoguePresenter.ShowCharacterEntrance: door sound, portrait fade-in, bell, dialogue box).
    /// The text is our own (the brief), not a Yarn node, and ends with an "Accept" choice button.
    /// Anything missing -> returns false and the caller takes the old direct path to the sketchbook.
    /// </summary>
    internal static class BriefDelivery
    {
        /// <summary>True while a delivery owns the front desk; blocks the desk's own presentation loop.</summary>
        public static bool Active { get; private set; }

        private const float AutoAcceptSeconds = 45f;
        private const float CharDelay = 0.02f;

        /// <summary>The brief's client (CharacterDefinition name), or null.</summary>
        public static CharacterDefinition FindCharacter(string client)
        {
            try
            {
                var c = BriefLoader.ClientOf(client);
                return c != null && c.sprite != null ? c : null;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Brief delivery: character lookup failed: " + e.Message);
                return null;
            }
        }

        /// <summary>What the customer says.</summary>
        public static string Line(QuestState quest, BriefSpec spec, int wallet)
        {
            // Themes are already the customer's own words ("I need a dress for my job as blacksmith.").
            string theme = BriefLoader.OccasionOf(spec, quest.questBrief).Trim();
            if (theme.Length == 0) theme = "I need something special.";
            else if (!".!?".Contains(theme[theme.Length - 1])) theme += ".";
            string time = spec.timeLimitSeconds > 0 ? " and " + Words.Minutes(spec.timeLimitSeconds) : "";
            int n = quest.additionalRequirements?.Count ?? 0;
            string reqs = n > 0 ? " I've written my wishes in your sketchbook." : "";
            return $"Hello, dressmaker! {theme} " +
                   $"You have <sprite=0>{wallet} to spend{time}.{reqs}";
        }

        /// <summary>
        /// Show the walk-up for <paramref name="round"/>. Calls <paramref name="onAccepted"/> once, when the
        /// player accepts (or the delivery has to bail out while the round is still current).
        /// Returns false without side effects worth undoing if the front desk can't be used.
        /// </summary>
        public static bool Present(RoundState round, CharacterDefinition character, string line, Action onAccepted)
        {
            if (Active || character == null) return false;
            try
            {
                var gm = SingletonBehaviour<GameManager>.Instance;
                var fd = SingletonBehaviour<FrontDesk>.Instance;
                if (gm == null || fd == null)
                {
                    Plugin.Log.LogWarning("Brief delivery: no GameManager/FrontDesk instance; using direct path.");
                    return false;
                }
                // DialoguePresenter derives from a YarnSpinner type we don't reference; handle it as a Component.
                var presenter = Traverse.Create(fd).Field("dialoguePresenter").GetValue() as Component;
                if (presenter == null || fd.questHolder == null || fd.dialogueHolder == null || fd.dialogueText == null)
                {
                    Plugin.Log.LogWarning("Brief delivery: front desk dialogue objects missing; using direct path.");
                    return false;
                }

                Active = true; // set before SetScene so FrontDesk.Show() doesn't start its own presentation
                gm.SetScene(GameManager.Scene.FrontDesk);
                if (gm.CurrentScene != GameManager.Scene.FrontDesk || !fd.isActiveAndEnabled)
                {
                    Active = false;
                    Plugin.Log.LogWarning("Brief delivery: could not switch to the front desk; using direct path.");
                    return false;
                }
                Plugin.Instance.StartCoroutine(Run(round, character, line, fd, presenter, onAccepted));
                return true;
            }
            catch (Exception e)
            {
                Active = false;
                Plugin.Log.LogWarning("Brief delivery failed to start: " + e);
                return false;
            }
        }

        private static IEnumerator Run(RoundState round, CharacterDefinition character, string line,
                                       FrontDesk fd, Component presenter, Action onAccepted)
        {
            bool accepted = false, entered = false, failed = false;
            Button acceptButton = null;
            var gm = SingletonBehaviour<GameManager>.Instance;

            // Abort conditions: round ended/replaced, scene left, objects destroyed (back to title).
            bool Gone() => fd == null || presenter == null || Round.Current != round
                           || gm == null || gm.CurrentScene != GameManager.Scene.FrontDesk;

            try
            {
                SetNav(fd, false);
                fd.questHolder.SetActive(true);
                fd.dialogueHolder.SetActive(false);
                fd.dialogueCanvas.alpha = 0f;
                SetNight(fd, character == CharacterDefinition.Vivian);
                Call(presenter, "SetCharacter", character, null);
                if (fd.nameText != null) fd.nameText.text = character.PrettyName ?? "";
                fd.dialogueText.text = "";
                try
                {
                    AccessTools.Method(typeof(MusicController), "PlaySpecial", new[] { typeof(CharacterDefinition) })
                        ?.Invoke(SingletonBehaviour<MusicController>.Instance, new object[] { character });
                }
                catch { /* music is optional */ }
                Call(presenter, "ShowCharacterEntrance", (Action)(() => entered = true));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Brief delivery setup failed: " + e);
                failed = true;
            }

            // Walk-up: door, portrait fade-in, bell (~1.5 s). Guard with a timeout.
            float t0 = Time.realtimeSinceStartup;
            while (!failed && !entered && !Gone() && Time.realtimeSinceStartup - t0 < 6f) yield return null;

            if (!failed && !Gone())
            {
                // Dialogue box fade-in + typewriter.
                TextMeshProUGUI text = fd.dialogueText;
                try
                {
                    fd.dialogueHolder.SetActive(true);
                    text.text = line;
                    text.maxVisibleCharacters = 0;
                    text.ForceMeshUpdate();
                    LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)fd.dialogueHolder.transform);
                }
                catch (Exception e) { Plugin.Log.LogWarning("Brief delivery text failed: " + e); }

                int total = text != null ? text.textInfo.characterCount : 0;
                float shown = 0f, alpha = 0f;
                bool skip = false;
                while (!Gone() && (alpha < 1f || shown < total))
                {
                    if (ClickDown()) skip = true;
                    alpha = Mathf.MoveTowards(alpha, 1f, Time.unscaledDeltaTime / 0.15f);
                    fd.dialogueCanvas.alpha = alpha;
                    shown = skip ? total : shown + Time.unscaledDeltaTime / CharDelay;
                    if (text != null) text.maxVisibleCharacters = Mathf.Min(total, (int)shown);
                    yield return null;
                }
                if (text != null && !Gone()) text.maxVisibleCharacters = 99999;

                acceptButton = !Gone() ? MakeAcceptButton(presenter, () => accepted = true) : null;
                if (acceptButton == null) Plugin.Log.LogInfo("Brief delivery: no choice button; click anywhere to accept.");

                // Wait for the player (auto-accept so nobody can stall in the dialogue).
                yield return null; // don't count the click that finished the typewriter
                float t1 = Time.realtimeSinceStartup;
                while (!accepted && !Gone() && Time.realtimeSinceStartup - t1 < AutoAcceptSeconds)
                {
                    if (acceptButton == null && ClickDown()) accepted = true;
                    yield return null;
                }
            }

            // Tear down: same look as the game's own CharacterFadeoutAnim, but quick.
            if (acceptButton != null) UnityEngine.Object.Destroy(acceptButton.gameObject);
            if (fd != null && presenter != null)
            {
                try
                {
                    HideChoices(presenter);
                    fd.dialogueHolder.SetActive(false);
                    float m = 0f;
                    var img = fd.characterSprite;
                    while (!Gone() && img != null && m < 1f)
                    {
                        m = Mathf.MoveTowards(m, 1f, Time.unscaledDeltaTime * 2f);
                        img.color = img.color.WithAlpha(1f - m);
                        yield return null;
                    }
                }
                finally
                {
                    if (fd != null)
                    {
                        if (fd.characterSprite != null) fd.characterSprite.color = fd.characterSprite.color.WithAlpha(0f);
                        if (fd.dialogueCanvas != null) fd.dialogueCanvas.alpha = 0f;
                        fd.questHolder.SetActive(false);
                        SetNav(fd, true);
                    }
                }
            }

            Active = false;
            if (Round.Current == round)
            {
                Plugin.Log.LogInfo(accepted ? "Brief delivered and accepted." : "Brief delivery ended without a click; continuing.");
                try { onAccepted?.Invoke(); }
                catch (Exception e) { Plugin.Log.LogError("Brief accept handler failed: " + e); }
            }
            else if (fd != null && fd.isActiveAndEnabled)
            {
                // Round aborted during the walk-up: let the desk resume its normal presentation.
                fd.StartPresentationLoop();
            }
        }

        private static void Call(Component target, string method, params object[] args)
        {
            var m = AccessTools.Method(target.GetType(), method)
                    ?? throw new MissingMethodException(target.GetType().Name, method);
            m.Invoke(target, args);
        }

        private static bool ClickDown() =>
            Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) ||
            Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);

        /// <summary>One "Accept" option in the game's dialogue choice list (DialoguePresenter.RunOptionsAsync look).</summary>
        private static Button MakeAcceptButton(Component presenter, Action onClick)
        {
            try
            {
                var tr = Traverse.Create(presenter);
                var container = tr.Field("choiceContainer").GetValue<Transform>();
                var prefab = tr.Field("choiceButtonPrefab").GetValue<Button>();
                if (container == null || prefab == null) return null;
                container.gameObject.SetActive(true);
                var button = UnityEngine.Object.Instantiate(prefab, container);
                button.gameObject.SetActive(true);
                button.onClick.RemoveAllListeners();
                var label = button.GetComponentInChildren<TextMeshProUGUI>();
                if (label != null) label.text = "Accept commission";
                button.onClick.AddListener(() => onClick());
                return button;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Brief delivery: accept button failed: " + e.Message);
                return null;
            }
        }

        private static void HideChoices(Component presenter)
        {
            try
            {
                var container = Traverse.Create(presenter).Field("choiceContainer").GetValue<Transform>();
                if (container != null) container.gameObject.SetActive(false);
            }
            catch { /* cosmetic */ }
        }

        private static void SetNav(FrontDesk fd, bool enabled)
        {
            try { AccessTools.Method(typeof(FrontDesk), "SetAllNavigationButtonsEnabled").Invoke(fd, new object[] { enabled }); }
            catch (Exception e) { Plugin.Log.LogWarning("Brief delivery: nav toggle failed: " + e.Message); }
        }

        private static void SetNight(FrontDesk fd, bool night)
        {
            try
            {
                var bg = Traverse.Create(fd).Field("nightBackground").GetValue<Image>();
                if (bg != null) bg.color = Color.white.WithAlpha(night ? 1f : 0f);
            }
            catch { /* cosmetic */ }
        }
    }

    /// <summary>
    /// During a match the front desk belongs to the Dress-Off: the game's own queue (story visitors,
    /// gossip, debriefs) never starts, and the bell can't summon a customer.
    /// </summary>
    [HarmonyPatch(typeof(FrontDesk), nameof(FrontDesk.StartPresentationLoop))]
    internal static class BriefDeliveryDeskPatch
    {
        private static bool Prefix() => !BriefDelivery.Active && !Match.Active;
    }

    /// <summary>Greys out the desk bell for the whole match, so it can't be clicked at all.</summary>
    internal static class DeskBell
    {
        private static Selectable _bell;
        private static FrontDesk _desk;

        public static void Sync()
        {
            if (!SingletonBehaviour<FrontDesk>.HasInstance) return;
            var desk = SingletonBehaviour<FrontDesk>.Instance;
            if (desk != _desk)
            {
                _desk = desk;
                var field = Traverse.Create(desk).Field("bellButton").GetValue();
                _bell = field as Selectable ?? (field as GameObject)?.GetComponent<Selectable>() ?? (field as Component)?.GetComponent<Selectable>();
                if (_bell == null) Plugin.Log.LogWarning("Desk bell button not found; the bell stays clickable (rings are still refused).");
            }
            if (_bell == null) return;
            bool usable = !Match.Active;
            if (_bell.interactable != usable) _bell.interactable = usable;
        }
    }

    [HarmonyPatch(typeof(FrontDesk), "RingBell")]
    internal static class BriefDeliveryBellPatch
    {
        private static bool Prefix()
        {
            if (!Match.Active) return true;
            Notify.Show(Match.Phase == MatchPhase.Briefing
                ? $"No walk-ins today: {SteamLobby.Name(Match.Setter)} is still writing the brief."
                : "No walk-ins during a Dress-Off. Your customer is the brief!", 3f);
            return false;
        }
    }
}
