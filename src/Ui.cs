using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using Framework;
using UnityEngine;

namespace DressmakerVersus
{
    internal static class Notify
    {
        public static void Show(string text, float seconds = 3f)
        {
            Plugin.Log.LogInfo("[notify] " + text);
            if (SingletonBehaviour<NotificationHandler>.HasInstance)
                SingletonBehaviour<NotificationHandler>.Instance.ShowNotification(text, seconds);
        }
    }

    /// <summary>Minimal IMGUI status bar. Replaced by proper uGUI screens in later milestones.</summary>
    internal static class Overlay
    {
        private static GUIStyle _style;

        public static void Draw(string scene)
        {
            Gui.Begin();
            if (_style == null)
                _style = new GUIStyle(GUI.skin.box) { fontSize = 18, alignment = TextAnchor.MiddleCenter, wordWrap = false };

            string text = null;
            if (scene == "TitleScreen" && !VersusProfile.Active)
                text = LobbyWindow.IsOpen ? null : "F9: solo versus sandbox";
            else if (VersusProfile.Active && scene == "PatternCutting" && PlayerProgress.HasSaveLoaded)
            {
                var r = Round.Current;
                string match = Match.StatusLine();
                if (r != null)
                {
                    int gold = PlayerProgress.Current.gold;
                    string timer = r.timeLimitSeconds > 0 ? $"  |  {TimeSpan.FromSeconds(Mathf.Ceil(r.Remaining)):m\\:ss}" : "";
                    text = $"{(match != null ? "ROUND " + (Match.RoundIndex + 1) : "VERSUS")}  |  {r.themeName}  |  Gold left {gold} / {r.costCap}{timer}";
                }
                else if (match != null)
                    text = match + "  |  F9: leave match";
                else
                    text = "VERSUS  |  F8: start round   F7: view last submission   F9: back to title";
            }
            if (text == null) return;

            var size = _style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect((Gui.VW - size.x - 24) / 2f, 6, size.x + 24, size.y + 10), text, _style);
        }
    }

    /// <summary>Writes the valid names for brief.json, so briefs can be written by hand until the brief UI exists.</summary>
    internal static class Catalog
    {
        public static void Write()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Valid names for brief.json (case-insensitive)\n");
            sb.AppendLine("== Requirement types\nQuality, Tag, FabricType, FabricComposition, FabricVariety, ColorType, ColorComposition, ColorVariety, AccessoryCount, AccessoryVariety, TrimLength, SpecificGarment\n");
            sb.AppendLine("== Style tags (Tag)\n" + string.Join(", ", ItemTag.AllItemTags.Select(t => t.name)) + "\n");
            sb.AppendLine("== Fabric types\n" + string.Join(", ", FabricType.AllFabricTypes.Select(t => t.name)) + "\n");
            sb.AppendLine("== Colors\n" + string.Join(", ", Enum.GetNames(typeof(ColorType))) + "\n");
            sb.AppendLine("== Accessory types\n" + string.Join(", ", AccessoryType.AllAccessoryTypes.Select(t => t.name)) + "\n");
            sb.AppendLine("== Body presets (measurementPreset index)\n0.." + (QuestGenerationRules.Instance.measurementPresets.Count - 1) + "\n");

            sb.AppendLine("== Themes (theme) = name : display name");
            foreach (var b in QuestBrief.AllQuestBriefs.Where(b => !b.deprecated))
                sb.AppendLine($"{b.name} : {b.PrettyName}");

            sb.AppendLine("\n== Character styles (characterStyle) = job name : character : style targets");
            foreach (var q in QuestDefinition.AllQuestDefinitions)
            {
                var tags = q.completionRequirements.OfType<TagScoreRequirement>().ToList();
                if (tags.Count == 0 || q.questGiverCharacter == null) continue;
                string targets = string.Join(", ", tags.Select(t =>
                    $"{t.tag?.name} {(t.comparisonType == ComparisonType.AtMost ? "<=" : ">=")} {t.targetScore}"));
                sb.AppendLine($"{q.name} : {q.questGiverCharacter.name} : {targets}");
            }

            sb.AppendLine("\n== Garments (SpecificGarment)");
            foreach (var g in PlayerProgress.Current.unlockedPatterns)
                sb.AppendLine(g.name);

            File.WriteAllText(Path.Combine(Plugin.DataDir, "catalog.txt"), sb.ToString());
        }
    }

    /// <summary>Loads a submitted dress into the photo studio: the basis of the judge's 3D view.</summary>
    internal static class SubmissionViewer
    {
        public static IEnumerator ViewLatest()
        {
            if (Round.Current != null)
            {
                Notify.Show("Finish the round before viewing submissions.");
                yield break;
            }
            var root = Path.Combine(Plugin.DataDir, "submissions");
            var latest = Directory.Exists(root)
                ? Directory.GetDirectories(root).OrderByDescending(d => d).FirstOrDefault(d => File.Exists(Path.Combine(d, "dress.json")))
                : null;
            if (latest == null)
            {
                Notify.Show("No submitted dresses yet.");
                yield break;
            }

            DressState state;
            try
            {
                var json = new JSONObject(File.ReadAllText(Path.Combine(latest, "dress.json")));
                var des = new JSONDeserializer();
                des.BeginDeserialization();
                state = des.Deserialize<DressState>(json);
                des.EndDeserialization();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Could not read dress: " + e);
                Notify.Show("Could not read that dress file.");
                yield break;
            }

            SingletonBehaviour<GameManager>.Instance.SetScene(GameManager.Scene.Photo);
            yield return new WaitForSecondsRealtime(0.5f);
            SingletonBehaviour<PhotoScene>.Instance.LoadDress(state, null);
            Notify.Show("Viewing " + Path.GetFileName(latest));
        }
    }
}
