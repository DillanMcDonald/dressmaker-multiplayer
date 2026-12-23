using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace DressmakerVersus
{
    /// <summary>"Return dress to client" during a versus round submits to the competition instead.</summary>
    [HarmonyPatch(typeof(PhotoScene), nameof(PhotoScene.SubmitCommission))]
    internal static class SubmitPatch
    {
        private static bool Prefix()
        {
            if (Round.Current == null) return true;
            Round.Submit(timedOut: false);
            return false;
        }
    }

    /// <summary>
    /// Actions that would bypass the round: selling or gifting the dress (money / skipping submission)
    /// and taking another commission. All are refused while a round runs.
    /// </summary>
    [HarmonyPatch]
    internal static class RoundBlockPatch
    {
        private static readonly Dictionary<MethodBase, string> Messages = new Dictionary<MethodBase, string>
        {
            [AccessTools.Method(typeof(PhotoScene), nameof(PhotoScene.SellDress))] = "Selling is disabled during a versus round.",
            [AccessTools.Method(typeof(PhotoScene), nameof(PhotoScene.GiftDress))] = "Gifting is disabled during a versus round.",
            [AccessTools.Method(typeof(GameManager), nameof(GameManager.BeginCommission))] = "Finish the versus round first.",
        };

        private static IEnumerable<MethodBase> TargetMethods() => Messages.Keys;

        private static bool Prefix(MethodBase __originalMethod)
        {
            if (Round.Current == null) return true;
            Notify.Show(Messages[__originalMethod]);
            return false;
        }
    }

    /// <summary>The photo studio's "Sell off the rack" and gift buttons have no place in a match: hide them, not just refuse them.</summary>
    [HarmonyPatch(typeof(PhotoScene), "Show")]
    internal static class StudioButtonsPatch
    {
        private static void Postfix(PhotoScene __instance)
        {
            if (!VersusProfile.Active) return;
            var t = Traverse.Create(__instance);
            t.Field("sellDressButton").GetValue<UnityEngine.GameObject>()?.SetActive(false);
            __instance.giftDressButton?.SetActive(false);
        }
    }

    /// <summary>A brief in the setter's own words: the sketchbook (and anything else reading the quest's summary) shows them.</summary>
    [HarmonyPatch(typeof(QuestRecord), nameof(QuestRecord.Summary), MethodType.Getter)]
    internal static class OccasionPatch
    {
        private static void Postfix(QuestRecord __instance, ref string __result)
        {
            var round = Round.Current;
            if (round != null && !string.IsNullOrEmpty(round.occasion) && ReferenceEquals(__instance, round.quest))
                __result = round.occasion;
        }
    }

    /// <summary>The sketchbook adds "Reward: 0" under a brief's must-haves; a match brief pays nothing, so leave it off.</summary>
    [HarmonyPatch(typeof(Sketchbook), "Show", typeof(bool))]
    internal static class SketchbookRewardPatch
    {
        private static void Postfix(Sketchbook __instance)
        {
            var quest = PlayerProgress.Current?.currentQuestState;
            if (!VersusProfile.Active || quest == null || quest.Budget > 0 || __instance.requirementsText == null) return;
            __instance.requirementsText.text = quest.GetRequirementsString() ?? "";
        }
    }

    /// <summary>
    /// The versus save never completes a quest, so the game always treats it as the first-ever quest and would grey
    /// out every station (the shop included) until the desk bell is rung. Tutorials are skipped there, so keep them usable.
    /// </summary>
    [HarmonyPatch(typeof(TutorialManager), nameof(TutorialManager.EnableAllButtons))]
    internal static class StationButtonsPatch
    {
        private static bool Prefix(bool enabled) => enabled || !VersusProfile.Active;
    }

    /// <summary>
    /// Gold can only go down during a round, so the wallet is a hard cost cap. Every gold gain goes through AddGold
    /// (commission and mail-order payouts, dress sales, story rewards); there is no sell-back of materials, and
    /// accessories taken off a dress return to the inventory, not the wallet. Round.Start sets the wallet before the round begins.
    /// </summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.AddGold))]
    internal static class AddGoldPatch
    {
        private static bool Prefix(int gold) => Round.Current == null || gold <= 0;
    }

    /// <summary>
    /// Steam achievements belong to the story game. In multiplayer everything is unlocked and dresses are sewn for a
    /// match, so the game's checks (a 5000-gold dress, max quality, a ruffle skirt, campaign progress) must not fire.
    /// </summary>
    [HarmonyPatch]
    internal static class AchievementsPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(SteamAchievements), nameof(SteamAchievements.EvaluateAll));
            yield return AccessTools.Method(typeof(SteamAchievements), nameof(SteamAchievements.Unlock), new[] { typeof(AchievementDefinition) });
            yield return AccessTools.Method(typeof(SteamAchievements), nameof(SteamAchievements.Unlock), new[] { typeof(string) });
        }

        private static bool Prefix() => !VersusProfile.Active;
    }

    /// <summary>
    /// Last line of defence for the story saves: multiplayer progress is never written once the game points back at
    /// the story profile (VersusProfile also drops it from memory on the way to the title screen).
    /// </summary>
    [HarmonyPatch(typeof(PlayerProgress), nameof(PlayerProgress.Save))]
    internal static class CareerSaveGuardPatch
    {
        private static bool Prefix(ref bool __result)
        {
            if (VersusProfile.MaySave()) return true;
            Plugin.Log.LogWarning("Refused to save multiplayer progress into the story save.");
            __result = false;
            return false;
        }
    }

    /// <summary>In the 3D view the scroll wheel zooms (DressView), so the studio mustn't also spin the dress with it.</summary>
    [HarmonyPatch(typeof(Mannequin), nameof(Mannequin.ProcessInput))]
    internal static class DressViewScrollPatch
    {
        private static void Prefix(ref bool allowScrollRotate)
        {
            if (DressView.IsOpen) allowScrollRotate = false;
        }
    }
}
