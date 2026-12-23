using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DressmakerVersus.Net;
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
        public string occasion;   // the setter's own words for the brief, if any (the sketchbook shows them)
        public int costCap;
        public int wallet;   // gold at the start: this round's budget plus anything saved from earlier rounds
        public int timeLimitSeconds;
        public float startTime;
        public QuestState quest;
        public bool submitting;
        public bool timedOut;
        public bool handedIn;
        public float handInDeadline;   // watchdog: past this the hand-in is forced, whatever the routine is doing
        public byte[] photo;
        public bool warnedThird;

        public float Elapsed => Time.realtimeSinceStartup - startTime;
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
        public string dressName;
        public List<ObjectiveScore> objectives = new List<ObjectiveScore>();
        /// <summary>The dress itself, in the game's own save format, for the others to see it in 3D. Not written to result.json.</summary>
        [JsonIgnore] public string dressJson;
        /// <summary>The photo studio's backdrop and light colour the maker chose (-1: unknown).</summary>
        public int environment = -1, lightColor = -1;
    }

    public class ObjectiveScore
    {
        public string text;
        /// <summary>The short name the sketchbook's sidebar shows next to its progress bar.</summary>
        public string label;
        public bool numeric;
        public float current;
        public float target;
        public bool met;
    }

    internal static class Round
    {
        public static RoundState Current { get; private set; }

        /// <summary>Gold left unspent at the last submission; added to the next round's budget. Reset when a match starts.</summary>
        public static int Savings;

        /// <summary>The match (lobby) whose fabric and accessories the workshop holds. Leftovers carry from round to round
        /// within one match; the first round of any other match starts with an empty workshop.</summary>
        public static ulong? InventoryMatch;
        public static string SubmissionsDir => Path.Combine(Plugin.DataDir, "submissions");

        /// <summary>Raised after a submission is written: (result, folder).</summary>
        public static event Action<SubmissionResult, string> Submitted;

        private static GameManager GM => SingletonBehaviour<GameManager>.Instance;

        /// <summary>Start sewing to a brief. The clock counts from <paramref name="startedAt"/> (when the brief arrived), so everyone gets the same time.</summary>
        public static bool Start(BriefSpec spec, float startedAt)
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

            // Clean desk: no leftover commissions or cut pieces. Fabric and accessories bought earlier in this match
            // stay in the inventory; a new match starts with none.
            // Gold = this round's budget plus whatever was saved in earlier rounds.
            // Done before Current is set, because the round's patches block gold gains and new commissions.
            if (gm.activeDress != null) gm.ClearDress();
            pp.activeCommissions.Clear();
            pp.activeCommissionIndex = -1;
            pp.cutouts.Clear();
            ulong match = SteamLobby.Lobby.m_SteamID;
            if (InventoryMatch != match)
            {
                pp.ownedFabricPieces.Clear();
                pp.ownedAccessories.Clear();
                InventoryMatch = match;
            }
            int saved = Mathf.Max(0, Savings);
            int wallet = Mathf.Max(0, spec.costCap) + saved;
            pp.gold = wallet;
            gm.AddGold(0); // refreshes the gold display without a "-n" popup when the wallet shrinks
            gm.BeginCommission(quest);

            Current = new RoundState
            {
                questId = quest.id,
                quest = quest,
                themeName = BriefLoader.OccasionOf(spec, quest.questBrief),
                occasion = spec.occasion,
                costCap = spec.costCap,
                wallet = wallet,
                timeLimitSeconds = spec.timeLimitSeconds,
                startTime = startedAt,
            };

            // "In the style of" a character: they walk up to the desk and hand over the brief first.
            var round = Current;
            var character = BriefDelivery.FindCharacter(spec.client);
            if (character == null || !BriefDelivery.Present(round, character, BriefDelivery.Line(quest, spec, wallet), () => BeginDesigning(round)))
                BeginDesigning(round);

            Plugin.Log.LogInfo($"Round started: theme={Current.themeName}, cap={spec.costCap}, saved={saved}, " +
                               $"time={spec.timeLimitSeconds}s, objectives={quest.additionalRequirements.Count}");
            string clock = spec.timeLimitSeconds > 0 ? $" You have {Words.Minutes(spec.timeLimitSeconds)}. Happy sewing!" : " Happy sewing!";
            Notify.Show(saved > 0
                ? $"You received {spec.costCap} gold for the commission, and had {saved} left over in the piggy bank: {wallet} gold to spend.{clock}"
                : $"You received {spec.costCap} gold for the commission.{clock}", 6f);
            return true;
        }

        /// <summary>Commission in hand: open the sketchbook.</summary>
        private static void BeginDesigning(RoundState round)
        {
            if (Current != round) return;
            GM.SetScene(GameManager.Scene.Sketchbook);
        }

        private static void ReportBriefError(Exception e)
        {
            Plugin.Log.LogError("Brief error: " + e);
            Notify.Show("Brief error: " + e.Message, 6f);
        }

        public static void Tick()
        {
            var r = Current;
            if (r == null) return;
            if (r.submitting)
            {
                // Watchdog. Every player waits for this hand-in, so it happens even if the routine stalls or dies.
                if (!r.handedIn && Time.realtimeSinceStartup > r.handInDeadline)
                {
                    Plugin.Log.LogError($"Hand-in: still not done by the deadline (scene {SceneName()}), forcing it.");
                    HandIn(r, NameDressWindow.Take(), r.photo);
                }
                return;
            }
            if (r.timeLimitSeconds <= 0) return;
            if (!r.warnedThird && r.Remaining <= r.timeLimitSeconds / 3f && r.Remaining > 0f)
            {
                r.warnedThird = true;
                Theme.Sound("pauseOpenSound");
                SewingClock.Pulse();
                Notify.Show($"A third of your time left: {Words.Minutes((int)r.Remaining)} to go!", 4f);
            }
            if (r.Remaining <= 0f) Submit(timedOut: true);
        }

        /// <summary>
        /// The one way to submit: from the "return dress to client" button (patched) or on timeout.
        /// Shows the dress in the photo studio (if there's enough of it to photograph), asks for its name,
        /// then hands it in. The hand-in itself is guaranteed: errors and stalls fall through to <see cref="HandIn"/>.
        /// </summary>
        public static void Submit(bool timedOut)
        {
            var r = Current;
            if (r == null || r.submitting) return;
            r.submitting = true;
            r.timedOut = timedOut;
            r.handInDeadline = Time.realtimeSinceStartup + RoutineSeconds;
            Plugin.Log.LogInfo($"Hand-in: {(timedOut ? "time's up" : "handed in")} in {SceneName()}, dress: {DescribeDress(GM.activeDress)}");
            Plugin.Instance.StartCoroutine(Guarded(SubmitRoutine(r), e =>
            {
                Plugin.Log.LogError("Hand-in routine failed, handing in anyway: " + e);
                HandIn(r, NameDressWindow.Take(), r.photo);
            }));
        }

        private const float NameGraceSeconds = 20f;       // to name it once time is up
        private const float NameUntimedSeconds = 120f;    // to name it in a round without a clock
        private const float PhotoSettleSeconds = 1.2f;    // the dress loads over a few frames and the camera glides into place
        private const float SettleSeconds = 5f;           // longest wait for the game to allow a scene change (e.g. mid-cut)
        private const float RoutineSeconds = SettleSeconds * 2 + PhotoSettleSeconds + 3f; // the routine's own waits, plus slack

        private static IEnumerator SubmitRoutine(RoundState r)
        {
            if (r.timedOut) Notify.Show("Time's up! Submitting your dress...", 4f);
            CloseGameMenus();

            var dress = GM.activeDress;
            bool naming = false;
            float nameDeadline = 0f;
            if (dress != null && Theme.Ready)
            {
                // Name it with the time that's left (or a short grace period once time is up). The window is
                // modal and pauses the workshop, so it can sit over any scene, including the photo studio.
                nameDeadline = Time.realtimeSinceStartup + (r.timedOut ? NameGraceSeconds
                    : r.timeLimitSeconds <= 0 ? NameUntimedSeconds
                    : Mathf.Max(NameGraceSeconds, r.Remaining));
                NameDressWindow.Open(r.timedOut, nameDeadline);
                naming = NameDressWindow.IsOpen;
                r.handInDeadline = Mathf.Max(r.handInDeadline, nameDeadline + RoutineSeconds);
            }

            // Photo while the name is typed: the studio renders to its own texture, so the window isn't in it.
            if (CanPhotograph(dress))
            {
                yield return WaitForSceneChange(r);
                if (!Live(r)) yield break;
                if (ShowInPhotoStudio(r, dress))
                {
                    float until = Time.realtimeSinceStartup + PhotoSettleSeconds;
                    while (Time.realtimeSinceStartup < until && Live(r)) yield return null;
                    if (!Live(r)) yield break;
                    r.photo = CapturePhoto();
                }
            }
            else Plugin.Log.LogInfo("Hand-in: nothing on the mannequin yet, so no photo.");

            string name = "";
            if (naming)
            {
                while (NameDressWindow.IsOpen && Time.realtimeSinceStartup < nameDeadline && Live(r)) yield return null;
                if (!Live(r)) yield break;
                name = NameDressWindow.Take();
                Plugin.Log.LogInfo($"Hand-in: named \"{name}\".");
            }

            // Leaving mid-cut would orphan the game's cutting routine, so let it finish first.
            yield return WaitForSceneChange(r);
            if (!Live(r)) yield break;
            HandIn(r, name, r.photo);
        }

        private static bool Live(RoundState r) => Current == r && !r.handedIn;

        private static bool CanChangeScene(GameManager gm) => gm != null && gm.allowSceneChange && !gm.HasPendingUnlocks;

        /// <summary>GameManager.SetScene silently does nothing while a cut is animating or unlocks are pending.</summary>
        private static IEnumerator WaitForSceneChange(RoundState r)
        {
            float until = Time.realtimeSinceStartup + SettleSeconds;
            while (Live(r) && Time.realtimeSinceStartup < until && !CanChangeScene(GM)) yield return null;
        }

        /// <summary>Runs a coroutine, reporting an exception instead of dying silently (Unity just logs it and drops the coroutine).</summary>
        private static IEnumerator Guarded(IEnumerator body, Action<Exception> onError)
        {
            while (true)
            {
                object step;
                try
                {
                    if (!body.MoveNext()) yield break;
                    step = body.Current;
                }
                catch (Exception e) { onError(e); yield break; }
                yield return step;
            }
        }

        /// <summary>The pause menu, the Dress-Off menu and the sketchbook's rename box would sit over the hand-in.</summary>
        private static void CloseGameMenus()
        {
            Try("close the pause menu", () => { if (GM.optionsMenu.IsShowing) GM.optionsMenu.Hide(immediate: true); });
            Try("close the match menu", () => { if (MatchMenu.IsOpen) MatchMenu.Close(); });
            Try("close the rename box", () => { if (Sketchbook.ShowingRename) GM.Sketchbook.RenameOldDressShow(false); });
        }

        /// <summary>
        /// Enough of a dress to photograph: patterns picked and something on the mannequin. The game itself only goes to the
        /// studio with a finished dress (or the mannequin's own photo button), and loading a dress without its patterns throws.
        /// </summary>
        private static bool CanPhotograph(Dress dress)
        {
            try
            {
                var s = dress != null ? dress.state : null;
                if (s == null || s.bodiceDefinition == null || s.skirtDefinition == null || s.panelStates == null) return false;
                return s.finished || s.panelStates.Any(p => p != null && p.placedOnMannequin);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Hand-in: couldn't check the dress: " + e.Message); return false; }
        }

        /// <summary>Put the dress on the studio mannequin and switch to the studio, the way MannequinScene.FinishDress does.</summary>
        private static bool ShowInPhotoStudio(RoundState r, Dress dress)
        {
            try
            {
                if (!SingletonBehaviour<PhotoScene>.HasInstance) return false;
                var studio = SingletonBehaviour<PhotoScene>.Instance;
                var t = Traverse.Create(studio);
                bool shown = GM.CurrentScene == GameManager.Scene.Photo && t.Field("_isActiveDress").GetValue<bool>()
                             && t.Field("_displayDress").GetValue<Dress>() != null;
                if (!shown)
                {
                    studio.LoadDress(dress.state, r.quest ?? PlayerProgress.Current.currentQuestState);
                    studio.SetActiveDressMode(isActive: true);
                }
                // Also when already there: entering resets the studio's own dialogs (photo preview, "not finished?" prompt).
                GM.SetScene(GameManager.Scene.Photo);
                if (GM.CurrentScene != GameManager.Scene.Photo)
                {
                    Plugin.Log.LogWarning($"Hand-in: the game refused the photo studio (allowSceneChange={GM.allowSceneChange}, " +
                                          $"pendingUnlocks={GM.HasPendingUnlocks}), so no photo.");
                    return false;
                }
                Plugin.Log.LogInfo("Hand-in: dress is in the photo studio.");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Hand-in: couldn't show the dress in the photo studio: " + e);
                return false;
            }
        }

        /// <summary>PNG from the studio camera, like PhotoScene.CapturePhoto but without its preview UI.</summary>
        private static byte[] CapturePhoto()
        {
            Dress shown = null;
            try
            {
                if (!SingletonBehaviour<PhotoScene>.HasInstance || GM.CurrentScene != GameManager.Scene.Photo) return null;
                var t = Traverse.Create(SingletonBehaviour<PhotoScene>.Instance);
                var capture = t.Field("_capture").GetValue<ScreenshotCapture>();
                shown = t.Field("_displayDress").GetValue<Dress>();
                if (capture == null || shown == null) { Plugin.Log.LogWarning("Hand-in: studio not ready, so no photo."); return null; }

                // Accessories are drawn by a batcher that the game only switches on for the shot.
                if (shown.AccessoryBatcher != null) shown.AccessoryBatcher.SetRenderersEnabled(enabled: true);
                capture.CaptureScreenshot();
                var rt = capture.GetPreviewRenderTexture();

                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                var png = tex.EncodeToPNG();
                UnityEngine.Object.Destroy(tex);
                Plugin.Log.LogInfo($"Hand-in: photo taken ({png.Length / 1024} KB).");
                return png;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Hand-in: photo capture failed: " + e);
                return null;
            }
            finally
            {
                if (shown != null && shown.AccessoryBatcher != null)
                    Try("hide the accessory batch", () => shown.AccessoryBatcher.SetRenderersEnabled(enabled: false));
            }
        }

        /// <summary>
        /// Score, save and hand in, then tidy the workshop. Runs once per round, from the routine, its error handler or
        /// the watchdog. Every step is guarded on its own: whatever fails, Submitted is raised so the match goes on.
        /// </summary>
        private static void HandIn(RoundState round, string dressName, byte[] photo)
        {
            if (round == null || round.handedIn || Current != round) return;
            round.handedIn = true;

            var result = new SubmissionResult
            {
                theme = round.themeName,
                costCap = round.wallet,
                secondsUsed = round.Elapsed,
                timedOut = round.timedOut,
                dressName = Words.Clean(dressName),
            };
            string dir = Path.Combine(SubmissionsDir, DateTime.Now.ToString("yyyyMMdd-HHmmss"));

            Try("score the dress", () =>
            {
                var pp = PlayerProgress.Current;
                result.goldSpent = round.wallet - pp.gold;
                Savings = Mathf.Max(0, pp.gold);
                (result.environment, result.lightColor) = Studio.Current();

                var quest = round.quest ?? pp.currentQuestState;
                var dress = GM.activeDress;
                result.hasDress = dress != null && dress.state != null && quest != null;
                if (!result.hasDress)
                {
                    // No dress meets nothing, but still out of every must-have (0/4, not 0/0).
                    result.objectivesTotal = Safe(() => quest?.CompletionRequirements.Count(r => r != null) ?? 0);
                    return;
                }

                // GetApproximateCost throws on panels that haven't been cut yet (no fabric): DressState.GetFabricCost.
                result.materialCost = Safe(dress.state.GetApproximateCost, dress.state.GetAccessoryCost);
                result.quality = Safe(() => dress.GetQualityScore(quest.TargetMeasurements));
                result.allObjectivesMet = Safe(() => dress.DoesDressSatisfyCommission(quest));
                foreach (var req in Safe(() => quest.CompletionRequirements.ToList()) ?? new List<QuestRequirement>())
                {
                    if (req == null) continue;
                    result.objectives.Add(new ObjectiveScore
                    {
                        numeric = Safe(() => req.HasNumericScore),
                        text = Safe(req.GetSketchbookDisplayString) ?? req.GetType().Name,
                        label = Safe(req.GetSidebarLabel),
                        current = Safe(() => req.GetCurrentScore(dress, quest)),
                        target = Safe(req.GetTargetScore),
                        met = Safe(() => req.IsMet(dress, quest)),
                    });
                }
                result.objectivesTotal = result.objectives.Count;
                result.objectivesMet = result.objectives.Count(o => o.met);
            });

            if (!result.hasDress && TestSeed.SampleDress != null)
                Try("hand in the test sample", () => photo = UseSample(result, TestSeed.SampleDress) ?? photo);
            Try("create the submission folder", () => Directory.CreateDirectory(dir));
            if (result.hasDress && result.dressJson == null)
            {
                Try("save dress.json", () => FileSystem.SaveObjectToJSONFile(GM.activeDress.state, Path.Combine(dir, "dress.json")));
                Try("pack the dress", () => result.dressJson = DressJson.Write(GM.activeDress.state));
            }
            if (photo != null)
                Try("save photo.png", () => { File.WriteAllBytes(Path.Combine(dir, "photo.png"), photo); result.hasPhoto = true; });
            Try("save result.json", () => File.WriteAllText(Path.Combine(dir, "result.json"), JsonConvert.SerializeObject(result, Formatting.Indented)));
            Plugin.Log.LogInfo($"Submission saved to {dir}: {result.objectivesMet}/{result.objectivesTotal} objectives, " +
                               $"spent {result.goldSpent}/{round.wallet}, photo={result.hasPhoto}, name=\"{result.dressName}\"");

            Try("file the dress in the notebook", () => FileInNotebook(round, result, photo));
            Cleanup(round);
            try { Submitted?.Invoke(result, dir); } // the match says "handed in", with these numbers
            catch (Exception e) { Plugin.Log.LogError("Submitted handler failed: " + e); }
        }

        /// <summary>
        /// Keep the dress in the multiplayer save's sketchbook, the way the game keeps a finished mail order, so the
        /// notebook's past pages (and "My dresses" on the title screen) show this player's multiplayer dresses with
        /// their photo and brief. Only ever runs on the multiplayer profile.
        /// </summary>
        private static void FileInNotebook(RoundState round, SubmissionResult result, byte[] photo)
        {
            if (!VersusProfile.Active || !result.hasDress) return;
            var pp = PlayerProgress.Current;
            var quest = round.quest ?? pp.currentQuestState;
            var state = GM.activeDress?.state ?? (result.dressJson != null ? DressJson.Read(result.dressJson) : null);
            if (pp == null || quest == null || state == null) return;
            if (!pp.activeCommissions.Contains(quest)) pp.activeCommissions.Add(quest); // SealAndRecord takes it from there
            quest.dress = state;
            quest.outcome = QuestDefinition.QuestOutcome.Succeeded;
            var record = pp.SealAndRecord(quest);
            if (!string.IsNullOrEmpty(result.dressName)) record.customName = result.dressName;
            var thumb = photo != null ? Shrink(photo, 768) : null;
            if (thumb != null) FileSystem.WriteBinaryFile(SaveFiles.ThumbnailPath(PlayerProgress.CurrentSlot, record.id), thumb);
            Plugin.Log.LogInfo($"Dress filed in the multiplayer notebook ({pp.completedQuests.Count} so far).");
        }

        /// <summary>The photo at most <paramref name="max"/> pixels across, as PNG (the studio shot is several MB at full size).</summary>
        private static byte[] Shrink(byte[] png, int max)
        {
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            RenderTexture rt = null;
            try
            {
                if (!src.LoadImage(png)) return null;
                if (src.width <= max && src.height <= max) return png;
                float k = (float)max / Mathf.Max(src.width, src.height);
                int w = Mathf.RoundToInt(src.width * k), h = Mathf.RoundToInt(src.height * k);
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(src, rt);
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
                dst.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                dst.Apply();
                RenderTexture.active = prev;
                var bytes = dst.EncodeToPNG();
                UnityEngine.Object.Destroy(dst);
                return bytes;
            }
            finally
            {
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(src);
            }
        }

        /// <summary>Test only: a saved submission's dress, scores and photo in place of an empty dress.</summary>
        private static byte[] UseSample(SubmissionResult result, string folder)
        {
            var saved = JsonConvert.DeserializeObject<SubmissionResult>(File.ReadAllText(Path.Combine(folder, "result.json")));
            result.objectives = saved.objectives;
            result.objectivesTotal = saved.objectivesTotal;
            result.objectivesMet = saved.objectivesMet;
            result.allObjectivesMet = saved.allObjectivesMet;
            result.quality = saved.quality;
            if (string.IsNullOrEmpty(result.dressName)) result.dressName = saved.dressName;
            foreach (var o in result.objectives) if (o.label == null) o.label = o.text?.Split(':')[0];
            result.dressJson = DressJson.Write(FileSystem.LoadObjectFromJSONFile<DressState>(Path.Combine(folder, "dress.json")));
            result.hasDress = true;
            if (saved.environment >= 0) { result.environment = saved.environment; result.lightColor = saved.lightColor; }
            Plugin.Log.LogWarning("Test: handing in the sample dress from " + folder);
            string photo = Path.Combine(folder, "photo.png");
            return File.Exists(photo) ? File.ReadAllBytes(photo) : null;
        }

        /// <summary>End the round while the workshop scene is still running.</summary>
        public static void Abort(string reason)
        {
            var r = Current;
            if (r == null) return;
            Plugin.Log.LogInfo("Round aborted: " + reason);
            r.handedIn = true; // stops a hand-in that's under way
            Cleanup(r);
        }

        /// <summary>Drop round state after the workshop scene is gone (back on the title screen).</summary>
        public static void Forget()
        {
            if (Current != null) Current.handedIn = true;
            Current = null;
            NameDressWindow.Take();
        }

        /// <summary>Take the commission off the books and go back to the front desk, like the game's own hand-in.</summary>
        private static void Cleanup(RoundState round)
        {
            Current = null;
            NameDressWindow.Take();
            var gm = GM;
            Try("clear the studio dress", () =>
            {
                if (SingletonBehaviour<PhotoScene>.HasInstance) SingletonBehaviour<PhotoScene>.Instance.ClearDisplayDress();
            });
            Try("clear the dress", () => { if (gm.activeDress != null) gm.ClearDress(); });
            Try("remove the commission", () =>
            {
                var pp = PlayerProgress.Current;
                var quest = round?.quest ?? pp.currentQuestState;
                if (quest != null) pp.activeCommissions.Remove(quest);
                pp.activeCommissionIndex = pp.activeCommissions.Count == 0 ? -1 : 0;
                PlayerProgress.Save(); // the versus profile: VersusProfile has swapped the save slot
            });
            Try("go to the front desk", () =>
            {
                CloseGameMenus();
                gm.SetScene(GameManager.Scene.FrontDesk);
                if (gm.CurrentScene == GameManager.Scene.FrontDesk) return;
                // Refused (a cut still animating, or unlocks pending). The dress is gone now, so there's nothing left to protect.
                Plugin.Log.LogWarning($"Hand-in: front desk refused (allowSceneChange={gm.allowSceneChange}, pendingUnlocks={gm.HasPendingUnlocks}), forcing it.");
                gm.allowSceneChange = true;
                gm.SetScene(GameManager.Scene.FrontDesk);
                if (gm.CurrentScene != GameManager.Scene.FrontDesk) Plugin.Log.LogError("Hand-in: still not at the front desk.");
            });
        }

        private static string SceneName() => GM != null ? GM.CurrentScene.ToString() : "?";

        private static string DescribeDress(Dress dress)
        {
            try
            {
                if (dress == null) return "none";
                var s = dress.state;
                if (s == null) return "no state";
                if (s.bodiceDefinition == null) return "sketch only";
                var p = s.panelStates ?? new List<PanelState>();
                return $"{p.Count} panels, {p.Count(x => x.hasBeenCut)} cut, {p.Count(x => x.placedOnMannequin)} on the mannequin, " +
                       $"sewn={s.sewingComplete}, finished={s.finished}";
            }
            catch (Exception e) { return "unreadable (" + e.Message + ")"; }
        }

        private static void Try(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { Plugin.Log.LogError($"Hand-in: couldn't {what}: {e}"); }
        }

        private static T Safe<T>(Func<T> f, Func<T> fallback = null)
        {
            try { return f(); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Score read failed: " + e.Message);
                if (fallback == null) return default;
                try { return fallback(); } catch { return default; }
            }
        }
    }
}
