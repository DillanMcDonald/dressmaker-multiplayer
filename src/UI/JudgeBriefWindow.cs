using System.Collections.Generic;
using System.Linq;
using DressmakerVersus.Net;
using UnityEngine;

namespace DressmakerVersus
{
    /// <summary>The judge writes the round brief: theme, a character's style, objectives, cost and time.</summary>
    internal static class JudgeBriefWindow
    {
        public static bool IsOpen { get; private set; }

        private static List<QuestBrief> _themes;
        private static List<QuestDefinition> _styles;   // jobs that carry style tag targets
        private static List<ItemTag> _tags;
        private static int _theme, _style = -1, _tag, _tagMin = 50, _quality;
        private static int _cost, _minutes, _preset;
        private static List<RequirementSpec> _objectives = new List<RequirementSpec>();
        private static Vector2 _scroll;
        private static bool _minimized;

        public static void Open()
        {
            _themes = QuestBrief.AllQuestBriefs.Where(b => !b.deprecated).ToList();
            _styles = QuestDefinition.AllQuestDefinitions
                .Where(q => q.questGiverCharacter != null && q.completionRequirements.OfType<TagScoreRequirement>().Any())
                .ToList();
            _tags = ItemTag.AllItemTags.ToList();
            var s = SteamLobby.Settings;
            _cost = s.costCap;
            _minutes = s.timeLimitMinutes;
            Randomize();
            _minimized = false;
            IsOpen = true;
        }

        public static void Close() => IsOpen = false;

        private static void Randomize()
        {
            var r = BriefLoader.Random(SteamLobby.Settings.difficulty);
            _theme = Mathf.Max(0, _themes.FindIndex(t => t.name == r.theme));
            _preset = r.measurementPreset;
            _style = -1;
            _quality = (int)(r.requirements.FirstOrDefault(o => o.type == "Quality")?.min ?? 0);
            _objectives = r.requirements.Where(o => o.type != "Quality").ToList();
        }

        private static void AddRandomExtra()
        {
            var have = new HashSet<string>(_objectives.Select(o => o.type));
            for (int i = 0; i < 10; i++)
            {
                var extra = BriefLoader.Random(SteamLobby.Settings.difficulty).requirements
                    .Where(o => o.type != "Quality" && o.type != "Tag" && !have.Contains(o.type)).ToList();
                if (extra.Count == 0) continue;
                _objectives.Add(extra[Random.Range(0, extra.Count)]);
                return;
            }
            Notify.Show("Couldn't find another kind of objective to add.");
        }

        private static BriefSpec BuildSpec()
        {
            var reqs = new List<RequirementSpec>();
            if (_quality > 0) reqs.Add(new RequirementSpec { type = "Quality", min = _quality });
            reqs.AddRange(_objectives);
            return new BriefSpec
            {
                theme = _themes[_theme].name,
                characterStyle = _style >= 0 ? _styles[_style].name : null,
                costCap = _cost,
                timeLimitSeconds = _minutes * 60,
                measurementPreset = _preset,
                requirements = reqs,
            };
        }

        public static void Draw()
        {
            if (!IsOpen) return;
            Gui.Begin();
            if (_minimized)
            {
                if (GUI.Button(new Rect(Gui.VW - 260, 60, 240, 44), "Open judge brief", Gui.Button)) _minimized = false;
                return;
            }

            GUILayout.BeginArea(Gui.Centered(720, 820), Gui.Window);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"You're the judge: round {Match.RoundIndex + 1}", Gui.Title);
            if (GUILayout.Button("_", Gui.Button, GUILayout.Width(40))) _minimized = true;
            GUILayout.EndHorizontal();
            GUILayout.Label("Set the brief. Designers see the theme, style and objectives in their sketchbook.", Gui.Small);

            _scroll = GUILayout.BeginScrollView(_scroll);

            // Theme
            GUILayout.BeginHorizontal(Gui.Row);
            GUILayout.Label("Theme", Gui.Label, GUILayout.Width(120));
            if (GUILayout.Button("<", Gui.Button, GUILayout.Width(36))) _theme = (_theme - 1 + _themes.Count) % _themes.Count;
            GUILayout.Label(_themes[_theme].PrettyName, Gui.Label, GUILayout.Width(400));
            if (GUILayout.Button(">", Gui.Button, GUILayout.Width(36))) _theme = (_theme + 1) % _themes.Count;
            GUILayout.EndHorizontal();

            // Character style
            GUILayout.BeginHorizontal(Gui.Row);
            GUILayout.Label("Style", Gui.Label, GUILayout.Width(120));
            if (GUILayout.Button("<", Gui.Button, GUILayout.Width(36))) _style = _style <= -1 ? _styles.Count - 1 : _style - 1;
            GUILayout.Label(_style < 0 ? "(none)" : StyleLabel(_styles[_style]), Gui.Label, GUILayout.Width(400));
            if (GUILayout.Button(">", Gui.Button, GUILayout.Width(36))) _style = _style >= _styles.Count - 1 ? -1 : _style + 1;
            GUILayout.EndHorizontal();

            _quality = Gui.Stepper("Minimum quality", _quality, 5, 0, 100, true, _quality == 0 ? "None" : _quality.ToString());

            // Objectives
            GUILayout.Space(6);
            GUILayout.Label("Objectives", Gui.Label);
            for (int i = 0; i < _objectives.Count; i++)
            {
                GUILayout.BeginHorizontal(Gui.Row);
                GUILayout.Label(BriefLoader.Describe(_objectives[i]), Gui.Label);
                if (GUILayout.Button("x", Gui.Button, GUILayout.Width(36))) { _objectives.RemoveAt(i); i--; }
                GUILayout.EndHorizontal();
            }

            // Add a style tag objective
            GUILayout.BeginHorizontal(Gui.Row);
            if (GUILayout.Button("<", Gui.Button, GUILayout.Width(36))) _tag = (_tag - 1 + _tags.Count) % _tags.Count;
            GUILayout.Label(_tags[_tag].name, Gui.Label, GUILayout.Width(130));
            if (GUILayout.Button(">", Gui.Button, GUILayout.Width(36))) _tag = (_tag + 1) % _tags.Count;
            GUILayout.Label($"at least {_tagMin}", Gui.Label, GUILayout.Width(110));
            _tagMin = Mathf.RoundToInt(GUILayout.HorizontalSlider(_tagMin, 10, 150, GUILayout.Width(120)) / 5f) * 5;
            if (GUILayout.Button("Add tag", Gui.Button))
                _objectives.Add(new RequirementSpec { type = "Tag", tag = _tags[_tag].name, min = _tagMin });
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Add random objective", Gui.Button)) AddRandomExtra();
            if (GUILayout.Button("Randomize everything", Gui.Button)) Randomize();
            GUILayout.EndHorizontal();

            // Cost / time
            GUILayout.Space(6);
            bool canChange = SteamLobby.Settings.judgeCanChange;
            _cost = Gui.Stepper("Cost cap (gold)", _cost, 50, 50, 5000, canChange);
            _minutes = Gui.Stepper("Time limit", _minutes, 1, 0, 60, canChange, _minutes == 0 ? "Off" : $"{_minutes} min");

            GUILayout.EndScrollView();

            GUILayout.Space(8);
            if (GUILayout.Button("Send brief to designers", Gui.BigButton))
            {
                var spec = BuildSpec();
                try { BriefLoader.Build(spec); } // validate before sending
                catch (System.Exception e) { Notify.Show("Brief problem: " + e.Message, 5f); GUILayout.EndArea(); return; }
                Match.JudgeSendBrief(spec);
            }
            GUILayout.EndArea();
        }

        private static string StyleLabel(QuestDefinition q)
        {
            var targets = q.completionRequirements.OfType<TagScoreRequirement>()
                .Select(t => $"{t.tag.name} {(t.comparisonType == ComparisonType.AtMost ? "≤" : "≥")}{t.targetScore}");
            return $"{q.questGiverCharacter.PrettyName}: {q.PrettyName}  ({string.Join(", ", targets)})";
        }
    }
}
