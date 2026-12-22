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

        public float Elapsed => Time.realtimeSinceStartup - startTime;
        public float Remaining => timeLimitSeconds > 0 ? Mathf.Max(0f, timeLimitSeconds - Elapsed) : float.PositiveInfinity;
    }

    /// <summary>Result record written next to each submission (and later sent to the judge).</summary>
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

        public static bool IsRoundQuest(QuestRecord q) => Current != null && q != null && q.id == Current.questId;

        public static void StartFromBriefFile()
        {
            BriefSpec spec;
            try { spec = BriefLoader.Load(); }
            catch (Exception e)
            {
                Plugin.Log.LogError("Brief error: " + e);
                Notify.Show("Brief error: " + e.Message, 6f);
                return;
            }
            Start(spec);
        }

        /// <summary>Raised after a submission is written: (result, folder).</summary>
        public static event Action<SubmissionResult, string> Submitted;

        public static bool Start(BriefSpec spec)
        {
            if (Current != null)
            {
                Notify.Show("A round is already running.");
                return false;
            }

            QuestState quest;
            try
            {
                quest = BriefLoader.Build(spec);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Brief error: " + e);
                Notify.Show("Brief error: " + e.Message, 6f);
                return false;
            }

            var gm = SingletonBehaviour<GameManager>.Instance;
            var pp = PlayerProgress.Current;

            // Fresh wallet: no leftover commissions, fabric, accessories or cut pieces.
            if (gm.activeDress != null) gm.ClearDress();
            pp.activeCommissions.Clear();
            pp.activeCommissionIndex = -1;
            pp.ownedFabricPieces.Clear();
            pp.ownedAccessories.Clear();
            pp.cutouts.Clear();
            pp.gold = Mathf.Max(0, spec.costCap);
            gm.AddGold(0); // refresh gold display

            gm.BeginCommission(quest);
            Current = new RoundState
            {
                questId = quest.id,
                themeName = quest.questBrief != null ? quest.questBrief.PrettyName : "?",
                costCap = spec.costCap,
                timeLimitSeconds = spec.timeLimitSeconds,
                startTime = Time.realtimeSinceStartup,
            };
            gm.SetScene(GameManager.Scene.Sketchbook);

            Plugin.Log.LogInfo($"Round started: theme={Current.themeName}, cap={spec.costCap}, " +
                               $"time={spec.timeLimitSeconds}s, objectives={quest.additionalRequirements.Count}");
            Notify.Show($"Round started: {Current.themeName}. Budget {spec.costCap}" +
                        (spec.timeLimitSeconds > 0 ? $", {spec.timeLimitSeconds / 60f:0.#} min" : ""), 5f);
            return true;
        }

        public static void Tick(MonoBehaviour host)
        {
            if (Current == null || Current.submitting || Current.timeLimitSeconds <= 0) return;
            if (Current.Remaining <= 0f)
                host.StartCoroutine(AutoSubmit());
        }

        private static IEnumerator AutoSubmit()
        {
            Current.submitting = true;
            Notify.Show("Time's up! Submitting your dress...", 4f);
            var gm = SingletonBehaviour<GameManager>.Instance;
            if (gm.activeDress != null && gm.CurrentScene != GameManager.Scene.Photo)
            {
                gm.SetScene(GameManager.Scene.Photo);
                yield return new WaitForSecondsRealtime(1.5f);
            }
            Submit(timedOut: true);
        }

        /// <summary>Called from the "return dress to client" button (patched) or on timeout.</summary>
        public static void Submit(bool timedOut)
        {
            var round = Current;
            if (round == null) return;
            round.submitting = true;

            var gm = SingletonBehaviour<GameManager>.Instance;
            var pp = PlayerProgress.Current;
            var quest = pp.currentQuestState;
            var dress = gm.activeDress;

            int spent = round.costCap - pp.gold;
            if (spent > round.costCap)
            {
                Notify.Show($"Over the cost cap ({spent} / {round.costCap}). Cannot submit.", 5f);
                round.submitting = false;
                return;
            }

            var result = new SubmissionResult
            {
                theme = round.themeName,
                costCap = round.costCap,
                goldSpent = spent,
                secondsUsed = round.Elapsed,
                timedOut = timedOut,
                hasDress = dress != null && quest != null,
            };

            string dir = Path.Combine(Plugin.DataDir, "submissions", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(dir);

            if (result.hasDress)
            {
                result.materialCost = dress.state.GetApproximateCost();
                result.quality = Safe(() => dress.GetQualityScore(quest.TargetMeasurements));
                result.allObjectivesMet = Safe(() => dress.DoesDressSatisfyCommission(quest));
                foreach (var req in quest.CompletionRequirements)
                {
                    var o = new ObjectiveScore { numeric = req.HasNumericScore };
                    o.text = Safe(req.GetSketchbookDisplayString) ?? req.GetType().Name;
                    o.current = Safe(() => req.GetCurrentScore(dress, quest));
                    o.target = Safe(req.GetTargetScore);
                    o.met = Safe(() => req.IsMet(dress, quest));
                    result.objectives.Add(o);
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

        public static void Abort(string reason)
        {
            if (Current == null) return;
            Plugin.Log.LogInfo("Round aborted: " + reason);
            Cleanup(PlayerProgress.HasSaveLoaded ? PlayerProgress.Current.currentQuestState : null);
        }

        private static void Cleanup(QuestState quest)
        {
            Current = null;
            if (SingletonBehaviour<PhotoScene>.HasInstance)
                SingletonBehaviour<PhotoScene>.Instance.ClearDisplayDress();
            var gm = SingletonBehaviour<GameManager>.Instance;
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
                if (!SingletonBehaviour<PhotoScene>.HasInstance) return false;
                var gm = SingletonBehaviour<GameManager>.Instance;
                if (gm.CurrentScene != GameManager.Scene.Photo) return false;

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
