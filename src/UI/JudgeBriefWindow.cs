using System.Collections.Generic;
using System.Linq;
using DressmakerVersus.Net;
using Framework;
using UnityEngine;

namespace DressmakerVersus
{
    /// <summary>The judge writes the round brief: theme, a character's style, objectives, cost and time.</summary>
    internal static class JudgeBriefWindow
    {
        public static bool IsOpen { get; private set; }

        private static List<QuestBrief> _themes;
        private static List<QuestDefinition> _styles;
        private static List<ItemTag> _tags;
        private static string[] _themeLabels, _styleLabels;
        private static int _theme, _style = -1, _tag, _tagMin = 50, _quality;
        private static int _cost, _minutes, _preset;
        private static readonly List<RequirementSpec> _objectives = new List<RequirementSpec>();
        private static readonly List<string> _objectiveText = new List<string>(); // cached BriefLoader.Describe
        private static Vector2 _scroll;
        private static bool _minimized;

        public static void Open()
        {
            _themes = BriefLoader.Themes;
            _styles = BriefLoader.CharacterStyles;
            _tags = ItemTag.AllItemTags.ToList();
            _themeLabels = _themes.Select(t => t.PrettyName).ToArray();
            _styleLabels = _styles.Select(q => $"{q.questGiverCharacter.PrettyName}: {q.PrettyName}  ({BriefLoader.StyleTargets(q)})").ToArray();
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
            _objectives.Clear();
            _objectiveText.Clear();
            foreach (var o in r.requirements.Where(o => o.type != "Quality")) AddObjective(o);
        }

        private static void AddObjective(RequirementSpec o)
        {
            _objectives.Add(o);
            _objectiveText.Add(BriefLoader.Describe(o));
        }

        private static void RemoveObjective(int i)
        {
            _objectives.RemoveAt(i);
            _objectiveText.RemoveAt(i);
        }

        private static void AddRandomExtra()
        {
            var have = new HashSet<string>(_objectives.Select(o => o.type));
            for (int i = 0; i < 10; i++)
            {
                var extra = BriefLoader.Random(SteamLobby.Settings.difficulty).requirements
                    .Where(o => o.type != "Quality" && o.type != "Tag" && !have.Contains(o.type)).ToList();
                if (extra.Count == 0) continue;
                AddObjective(extra.ChooseRandom());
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

            _theme = Gui.Cycle("Theme", _theme, _themes.Count, i => _themeLabels[i]);
            Gui.EndRow();
            _style = Gui.Cycle("Style", _style, _styles.Count, i => i < 0 ? "(none)" : _styleLabels[i], allowNone: true);
            Gui.EndRow();
            _quality = Gui.Stepper("Minimum quality", _quality, 5, 0, 100, true, _quality == 0 ? "None" : _quality.ToString());

            GUILayout.Space(6);
            GUILayout.Label("Objectives", Gui.Label);
            for (int i = 0; i < _objectives.Count; i++)
            {
                GUILayout.BeginHorizontal(Gui.Row);
                GUILayout.Label(_objectiveText[i], Gui.Label);
                if (GUILayout.Button("x", Gui.Button, GUILayout.Width(36))) { RemoveObjective(i); i--; }
                GUILayout.EndHorizontal();
            }

            // Add a style tag objective
            _tag = Gui.Cycle(null, _tag, _tags.Count, i => _tags[i].name);
            GUILayout.Label($"at least {_tagMin}", Gui.Label, GUILayout.Width(110));
            _tagMin = Mathf.RoundToInt(GUILayout.HorizontalSlider(_tagMin, 10, 150, GUILayout.Width(120)) / 5f) * 5;
            if (GUILayout.Button("Add tag", Gui.Button))
                AddObjective(new RequirementSpec { type = "Tag", tag = _tags[_tag].name, min = _tagMin });
            Gui.EndRow();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Add random objective", Gui.Button)) AddRandomExtra();
            if (GUILayout.Button("Randomize everything", Gui.Button)) Randomize();
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            bool canChange = SteamLobby.Settings.judgeCanChange;
            _cost = Gui.CostStepper(_cost, canChange);
            _minutes = Gui.MinutesStepper(_minutes, canChange);

            GUILayout.EndScrollView();

            GUILayout.Space(8);
            if (GUILayout.Button("Send brief to designers", Gui.BigButton)) SendBrief();
            GUILayout.EndArea();
        }

        private static void SendBrief()
        {
            var spec = BuildSpec();
            try { BriefLoader.Build(spec); } // validate before sending
            catch (System.Exception e) { Notify.Show("Brief problem: " + e.Message, 5f); return; }
            Match.JudgeSendBrief(spec);
        }
    }
}
