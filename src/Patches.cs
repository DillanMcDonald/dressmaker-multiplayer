using HarmonyLib;

namespace DressmakerVersus
{
    /// <summary>"Return dress to client" during a versus round submits to the competition instead.</summary>
    [HarmonyPatch(typeof(PhotoScene), nameof(PhotoScene.SubmitCommission))]
    internal static class SubmitPatch
    {
        private static bool Prefix()
        {
            if (!Round.IsRoundQuest(PlayerProgress.Current.currentQuestState)) return true;
            if (!Round.Current.submitting) Round.Submit(timedOut: false);
            return false;
        }
    }

    /// <summary>No selling or gifting the round dress: both would bypass the cost cap or the submission.</summary>
    [HarmonyPatch(typeof(PhotoScene), nameof(PhotoScene.SellDress))]
    internal static class SellPatch
    {
        private static bool Prefix()
        {
            if (Round.Current == null) return true;
            Notify.Show("Selling is disabled during a versus round.");
            return false;
        }
    }

    [HarmonyPatch(typeof(PhotoScene), nameof(PhotoScene.GiftDress))]
    internal static class GiftPatch
    {
        private static bool Prefix()
        {
            if (Round.Current == null) return true;
            Notify.Show("Gifting is disabled during a versus round.");
            return false;
        }
    }

    /// <summary>Gold can only go down during a round, so the wallet is a hard cost cap.</summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.AddGold))]
    internal static class AddGoldPatch
    {
        private static bool Prefix(int gold) => Round.Current == null || gold <= 0;
    }

    /// <summary>No taking other commissions mid-round.</summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.BeginCommission))]
    internal static class BeginCommissionPatch
    {
        private static bool Prefix()
        {
            if (Round.Current == null) return true;
            Notify.Show("Finish the versus round first.");
            return false;
        }
    }

    /// <summary>
    /// Safety net: if versus mode was entered but the game is somehow pointed back at the career
    /// profile while a versus session is open, refuse to save rather than overwrite career data.
    /// </summary>
    [HarmonyPatch(typeof(PlayerProgress), nameof(PlayerProgress.Save))]
    internal static class SaveGuardPatch
    {
        private static bool Prefix(ref bool __result)
        {
            if (VersusProfile.SessionOpen && !VersusProfile.Active)
            {
                Plugin.Log.LogError("Blocked a save: versus session open but profile is not the versus profile.");
                __result = false;
                return false;
            }
            return true;
        }
    }
}
