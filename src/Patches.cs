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

    /// <summary>Gold can only go down during a round, so the wallet is a hard cost cap. Every gold gain goes through AddGold.</summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.AddGold))]
    internal static class AddGoldPatch
    {
        private static bool Prefix(int gold) => Round.Current == null || gold <= 0;
    }
}
