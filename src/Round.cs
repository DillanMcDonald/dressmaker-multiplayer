using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Framework;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace DressmakerVersus
{
    internal class RoundState
    {
        public string questId;
        public string themeName;
        public int costCap;
        public int timeLimitSeconds;
        public float startTime;
        public bool submitting;
        public bool briefing;   // customer still at the front desk; the clock hasn't started

        public float Elapsed => briefing ? 0f : Time.realtimeSinceStartup - startTime;
        public float Remaining => timeLimitSeconds > 0 ? Mathf.Max(0f, timeLimitSeconds - Elapsed) : float.PositiveInfinity;
    }

    /// <summary>Result record written next to each submission (the photo is shared with every player for the vote).</summary>
    public class SubmissionResult
    {
        public string theme;
        public int costCap;
        public int goldSpent;
        public float materialCost;
        public float quality;
        public bool allObjectivesMet;
        public int objectivesMet;
        public int objectivesTotal;
        public float secondsUsed;
        public bool timedOut;
        public bool hasDress;
        public bool hasPhoto;
        public List<ObjectiveScore> objectives = new List<ObjectiveScore>();
    }

    public class ObjectiveScore
    {
        public string text;
        public bool numeric;
        public float current;
        public float target;
        public bool met;
    }

    internal static class Round
    {
        public static RoundState Current { get; private set; }
        public static string SubmissionsDir => Path.Combine(Plugin.DataDir, "submissions");

        /// <summary>Raised after a submission is written: (result, folder).</summary>
        public static event Action<SubmissionResult, string> Submitted;

        private static GameManager GM => SingletonBehaviour<GameManager>.Instance;

        public static bool Start(BriefSpec spec)
        {
            if (Current != null)
            {
                Notify.Show("A round is already running.");
                return false;
            }

            QuestState quest;
            try { quest = BriefLoader.Build(spec); }
            catch (Exception e) { ReportBriefError(e); return false; }

            var gm = GM;
            var pp = PlayerProgress.Current;

            // Fresh wallet: no leftover commissions, fabric, accessories or cut pieces; gold = cost cap.
            // Done before Current is set, because the round's patches block gold gains and new commissions.
            if (gm.activeDress != null) gm.ClearDress();
            pp.activeCommissions.Clear();
            pp.activeCommissionIndex = -1;
            pp.ownedFabricPieces.Clear();
            pp.ownedAccessories.Clear();
            pp.cutouts.Clear();
            gm.AddGold(Mathf.Max(0, spec.costCap) - pp.gold);
            gm.BeginCommission(quest);

            Current = new RoundState
            {
                questId = quest.id,
                themeName = quest.questBrief != null ? quest.questBrief.PrettyName : "?",
                costCap = spec.costCap,
                timeLimitSeconds = spec.timeLimitSeconds,
                startTime = Time.realtimeSinceStartup,
            };

            // "In the style of" a character: they walk up to the desk and hand over the brief first.
            var round = Current;
            var character = BriefDelivery.FindCharacter(spec.characterStyle);
            round.briefing = character != null;
            if (!round.briefing || !BriefDelivery.Present(round, character, BriefDelivery.Line(quest, spec), () => BeginDesigning(round)))
                BeginDesigning(round);

            Plugin.Log.LogInfo($"Round started: theme={Current.themeName}, cap={spec.costCap}, " +
                               $"time={spec.timeLimitSeconds}s, objectives={quest.additionalRequirements.Count}");
            Notify.Show($"Happy sewing! You have {spec.costCap} gold" +
                        (spec.timeLimitSeconds > 0 ? $" and {spec.timeLimitSeconds / 60f:0.#} min." : "."), 5f);
            return true;
        }

        /// <summary>Commission in hand: start the clock and open the sketchbook.</summary>
        private static void BeginDesigning(RoundState round)
        {
            if (Current != round) return;
            round.briefing = false;
            round.startTime = Time.realtimeSinceStartup;
            GM.SetScene(GameManager.Scene.Sketchbook);
        }

        private static void ReportBriefError(Exception e)
        {
            Plugin.Log.LogError("Brief error: " + e);
            Notify.Show("Brief error: " + e.Message, 6f);
        }

        public static void Tick()
        {
            if (Current != null && Current.timeLimitSeconds > 0 && Current.Remaining <= 0f)
                Submit(timedOut: true);
        }

        /// <summary>
        /// The one way to submit: from the "return dress to client" button (patched) or on timeout.
        /// Moves to the photo studio first if needed so a photo can be taken.
        /// </summary>
        public static void Submit(bool timedOut)
        {
            if (Current == null || Current.submitting) return;
            Current.submitting = true;
            Plugin.Instance.StartCoroutine(SubmitRoutine(timedOut));
        }

        private static IEnumerator SubmitRoutine(bool timedOut)
        {
            if (timedOut) Notify.Show("Time's up! Submitting your dress...", 4f);
            if (GM.activeDress != null && GM.CurrentScene != GameManager.Scene.Photo)
            {
                GM.SetScene(GameManager.Scene.Photo);
                yield return new WaitForSecondsRealtime(1.5f);
            }
            if (Current == null) yield break; // aborted meanwhile
            WriteSubmission(timedOut);
        }

        private static void WriteSubmission(bool timedOut)
        {
            var round = Current;
            var pp = PlayerProgress.Current;
            var quest = pp.currentQuestState;
            var dress = GM.activeDress;
            int spent = round.costCap - pp.gold;

            var result = new SubmissionResult
            {
                theme = round.themeName,
                costCap = round.costCap,
                goldSpent = spent,
                secondsUsed = round.Elapsed,
                timedOut = timedOut,
                hasDress = dress != null && quest != null,
            };

            string dir = Path.Combine(SubmissionsDir, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(dir);

            if (result.hasDress)
            {
                result.materialCost = dress.state.GetApproximateCost();
                result.quality = Safe(() => dress.GetQualityScore(quest.TargetMeasurements));
                result.allObjectivesMet = Safe(() => dress.DoesDressSatisfyCommission(quest));
                foreach (var req in quest.CompletionRequirements)
                {
                    result.objectives.Add(new ObjectiveScore
                    {
                        numeric = req.HasNumericScore,
                        text = Safe(req.GetSketchbookDisplayString) ?? req.GetType().Name,
                        current = Safe(() => req.GetCurrentScore(dress, quest)),
                        target = Safe(req.GetTargetScore),
                        met = Safe(() => req.IsMet(dress, quest)),
                    });
                }
                result.objectivesTotal = result.objectives.Count;
                result.objectivesMet = result.objectives.Count(o => o.met);

                FileSystem.SaveObjectToJSONFile(dress.state, Path.Combine(dir, "dress.json"));
                result.hasPhoto = TryCapturePhoto(Path.Combine(dir, "photo.png"));
            }

            File.WriteAllText(Path.Combine(dir, "result.json"), JsonConvert.SerializeObject(result, Formatting.Indented));
            Plugin.Log.LogInfo($"Submission saved to {dir}: {result.objectivesMet}/{result.objectivesTotal} objectives, " +
                               $"spent {spent}/{round.costCap}, photo={result.hasPhoto}");

            Cleanup(quest);
            try { Submitted?.Invoke(result, dir); }
            catch (Exception e) { Plugin.Log.LogError("Submitted handler failed: " + e); }
            Notify.Show($"Submitted! {result.objectivesMet}/{result.objectivesTotal} objectives met, spent {spent}/{round.costCap}.", 6f);
        }

        /// <summary>End the round while the workshop scene is still running.</summary>
        public static void Abort(string reason)
        {
            if (Current == null) return;
            Plugin.Log.LogInfo("Round aborted: " + reason);
            Cleanup(PlayerProgress.Current.currentQuestState);
        }

        /// <summary>Drop round state after the workshop scene is gone (back on the title screen).</summary>
        public static void Forget() => Current = null;

        private static void Cleanup(QuestState quest)
        {
            Current = null;
            if (SingletonBehaviour<PhotoScene>.HasInstance)
                SingletonBehaviour<PhotoScene>.Instance.ClearDisplayDress();
            var gm = GM;
            if (gm.activeDress != null) gm.ClearDress();

            var pp = PlayerProgress.Current;
            if (quest != null) pp.activeCommissions.Remove(quest);
            pp.activeCommissionIndex = pp.activeCommissions.Count == 0 ? -1 : 0;
            PlayerProgress.Save();
            gm.SetScene(GameManager.Scene.FrontDesk);
        }

        private static bool TryCapturePhoto(string path)
        {
            try
            {
                if (!SingletonBehaviour<PhotoScene>.HasInstance || GM.CurrentScene != GameManager.Scene.Photo) return false;

                var capture = Traverse.Create(SingletonBehaviour<PhotoScene>.Instance).Field("_capture").GetValue<ScreenshotCapture>();
                if (capture == null) return false;
                capture.CaptureScreenshot();
                var rt = capture.GetPreviewRenderTexture();

                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                File.WriteAllBytes(path, tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Photo capture failed: " + e);
                return false;
            }
        }

        private static T Safe<T>(Func<T> f)
        {
            try { return f(); }
            catch (Exception e) { Plugin.Log.LogWarning("Score read failed: " + e.Message); return default; }
        }
    }
}
