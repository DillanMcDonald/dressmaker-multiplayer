using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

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

/// <summary>Status bar at the top of the screen, drawn as the game's dark name tab.</summary>
    internal static class Overlay
    {
        private static string _text;
        private static Canvas _canvas;
        private static TMP_Text _label;

        public static void Update()
        {
            string text = Build();
            if (text == _text) return;
            _text = text;
            if (_label == null)
            {
                if (!Theme.Ready) { _text = null; return; } // retry once the templates exist
                _canvas = Theme.Canvas("DressmakerVersus.Status", 95, persistent: true);
                _canvas.GetComponent<GraphicRaycaster>().enabled = false;
                _label = Theme.Pill(_canvas.transform, "");
                var rt = (RectTransform)_label.transform.parent;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0, -16);
            }
            _canvas.gameObject.SetActive(text != null);
            if (text != null) _label.text = text;
        }

        private static string Build()
        {
            if (Plugin.Scene == SceneNames.TitleScreen)
                return LobbyWindow.IsOpen || VersusProfile.Active ? null : "F9: solo versus sandbox";
            if (!VersusProfile.InGame) return null;

            var r = Round.Current;
            if (r != null)
            {
                string timer = r.timeLimitSeconds > 0 ? $"  |  {TimeSpan.FromSeconds(Mathf.Ceil(r.Remaining)):m\\:ss}" : "";
                string tag = Match.Active ? "Round " + (Match.RoundIndex + 1) : "Versus";
                return $"{tag}  |  {r.themeName}  |  Gold left {PlayerProgress.Current.gold} / {r.costCap}{timer}";
            }
            if (Match.Active) return Match.StatusLine() + "  |  F9: leave match";
            return "Versus  |  F8: start round   F7: view last submission   F9: back to title";
        }
    }

    /// <summary>Writes the valid names for brief.json, so briefs can be written by hand.</summary>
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
            foreach (var b in BriefLoader.Themes)
                sb.AppendLine($"{b.name} : {b.PrettyName}");

            sb.AppendLine("\n== Character styles (characterStyle) = job name : character : style targets");
            foreach (var q in BriefLoader.CharacterStyles)
                sb.AppendLine($"{q.name} : {q.questGiverCharacter.name} : {BriefLoader.StyleTargets(q)}");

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
            var root = Round.SubmissionsDir;
            var latest = Directory.Exists(root)
                ? Directory.GetDirectories(root).OrderByDescending(d => d).FirstOrDefault(d => File.Exists(Path.Combine(d, "dress.json")))
                : null;
            if (latest == null)
            {
                Notify.Show("No submitted dresses yet.");
                yield break;
            }

            var state = FileSystem.LoadObjectFromJSONFile<DressState>(Path.Combine(latest, "dress.json"));
            if (state == null)
            {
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
