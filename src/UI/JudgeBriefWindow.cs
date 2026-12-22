using System.Collections.Generic;
using System.Linq;
using DressmakerVersus.Net;
using Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DressmakerVersus
{
    /// <summary>The judge writes the round brief: theme, a character's style, objectives, cost and time.</summary>
    internal static class JudgeBriefWindow
    {
        public static bool IsOpen { get; private set; }

        private const int MaxObjectives = 8;

        private static List<QuestBrief> _themes;
        private static List<QuestDefinition> _styles;
        private static List<ItemTag> _tags;
        private static string[] _themeLabels, _styleLabels;
        private static int _theme, _style = -1, _tag, _tagMin = 50, _quality;
        private static int _cost, _minutes, _preset;
        private static readonly List<RequirementSpec> _objectives = new List<RequirementSpec>();
        private static bool _objectivesDirty;

        private static Canvas _canvas;
        private static GameObject _full, _mini;
        private static RectTransform _panel, _objectiveList;
        private static Cycler _themeRow, _styleRow, _qualityRow, _costRow, _timeRow, _tagRow, _tagMinRow;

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
            IsOpen = true;
            Build();
        }

        public static void Close()
        {
            IsOpen = false;
            if (_canvas != null) Object.Destroy(_canvas.gameObject);
            _canvas = null;
        }

        private static void Randomize()
        {
            var r = BriefLoader.Random(SteamLobby.Settings.difficulty);
            _theme = Mathf.Max(0, _themes.FindIndex(t => t.name == r.theme));
            _preset = r.measurementPreset;
            _style = -1;
            _quality = (int)(r.requirements.FirstOrDefault(o => o.type == "Quality")?.min ?? 0);
            _objectives.Clear();
            _objectives.AddRange(r.requirements.Where(o => o.type != "Quality"));
            _objectivesDirty = true;
        }

        private static void AddObjective(RequirementSpec o)
        {
            if (_objectives.Count >= MaxObjectives) { Notify.Show($"That's plenty: at most {MaxObjectives} objectives."); return; }
            _objectives.Add(o);
            _objectivesDirty = true;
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

        private static int Wrap(int i, int dir, int count, bool allowNone = false)
        {
            int lo = allowNone ? -1 : 0, span = count - lo;
            return (i - lo + dir + span) % span + lo;
        }

        private static void Build()
        {
            if (!Theme.Ready) { Plugin.Log.LogError("Judge menu: theme not captured."); return; }
            if (_canvas != null) Object.Destroy(_canvas.gameObject);
            _canvas = Theme.Canvas("DressmakerVersus.JudgeBrief", 90);

            _full = new GameObject("Full", typeof(RectTransform));
            _full.transform.SetParent(_canvas.transform, false);
            Theme.Stretch((RectTransform)_full.transform);
            Theme.Backdrop(_full.transform, 0.55f);
            _panel = Theme.Panel(_full.transform, "You're the judge", new Vector2(1560, 860));
            _panel.anchoredPosition = new Vector2(0, -40); // clear of the status bar

            var body = Theme.Column(_panel, -1, 14);
            Theme.Text(body, "Write the brief. Designers see the theme, style and objectives in their sketchbook, but not who set it.",
                26, body: true, align: TextAlignmentOptions.Center).color = Theme.ButtonInk;

            var columns = Theme.Row(body, 32, TextAnchor.UpperCenter);
            Theme.Size(columns, -1, -1, 1, 1);

            // Left: the look and the limits
            var left = Theme.Column(columns, 720, 10);
            Theme.Text(left, "The look", 36);
            var look = Theme.Group(left, 4);
            _themeRow = Theme.Cycle(look, "Theme", () => _theme = Wrap(_theme, -1, _themes.Count), () => _theme = Wrap(_theme, +1, _themes.Count), 180);
            _styleRow = Theme.Cycle(look, "Style", () => _style = Wrap(_style, -1, _styles.Count, true), () => _style = Wrap(_style, +1, _styles.Count, true), 180, 84);
            _qualityRow = Theme.Cycle(look, "Min. quality", () => _quality = Mathf.Max(0, _quality - 5), () => _quality = Mathf.Min(100, _quality + 5), 180);
            Theme.Text(left, "Limits", 36);
            var limits = Theme.Group(left, 4);
            _costRow = Theme.Cycle(limits, "Cost cap", () => _cost = Steps.Cost(_cost, -1), () => _cost = Steps.Cost(_cost, +1), 180);
            _timeRow = Theme.Cycle(limits, "Time limit", () => _minutes = Steps.Minutes(_minutes, -1), () => _minutes = Steps.Minutes(_minutes, +1), 180);
            bool canChange = SteamLobby.Settings.judgeCanChange;
            _costRow.Editable = _timeRow.Editable = canChange;
            if (!canChange) Theme.Text(left, "The host fixed cost and time for every round.", 22, body: true).color = Theme.ButtonInk;

            // Right: objectives
            var right = Theme.Column(columns, -1, 10);
            Theme.Text(right, "Objectives", 36);
            _objectiveList = Theme.Group(right, 2);
            Theme.Size(_objectiveList, -1, -1, 1, 1);
            var add = Theme.Group(right, 4);
            _tagRow = Theme.Cycle(add, "Style tag", () => _tag = Wrap(_tag, -1, _tags.Count), () => _tag = Wrap(_tag, +1, _tags.Count), 200);
            _tagMinRow = Theme.Cycle(add, "At least", () => _tagMin = Mathf.Max(10, _tagMin - 5), () => _tagMin = Mathf.Min(150, _tagMin + 5), 200);
            var addRow = Theme.Row(add, 12);
            Theme.Button(addRow, "Add tag", () => AddObjective(new RequirementSpec { type = "Tag", tag = _tags[_tag].name, min = _tagMin }), 200, 56, 26);
            Theme.Button(addRow, "Add random", AddRandomExtra, 220, 56, 26);
            Theme.Button(addRow, "Randomize all", Randomize, 230, 56, 26);
            _objectivesDirty = true;

            // Footer
            var foot = Theme.Row(body, 24);
            Theme.Button(foot, "Hide", () => SetMinimized(true), 200, 64, 28);
            Theme.Spacer(foot, 1, 0);
            Theme.Button(foot, "Send brief to designers", SendBrief, 460, 76, 36);

            // Minimized: a single button under the status bar
            var miniButton = Theme.Button(_canvas.transform, "Judge brief", () => SetMinimized(false), 260, 60, 28);
            var rt = (RectTransform)miniButton.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = new Vector2(0, -80);
            rt.sizeDelta = new Vector2(260, 60);
            _mini = miniButton.gameObject;
            SetMinimized(false);
        }

        private static void SetMinimized(bool minimized)
        {
            _full.SetActive(!minimized);
            _mini.SetActive(minimized);
        }

        public static void Update()
        {
            if (!IsOpen || _canvas == null) return;
            if (!_full.activeSelf) return;

            Theme.SetTitle(_panel, $"Round {Match.RoundIndex + 1}: you're the judge");
            _themeRow.Set(_themeLabels[_theme]);
            _styleRow.Set(_style < 0 ? "Any (no character style)" : _styleLabels[_style]);
            _qualityRow.Set(_quality == 0 ? "None" : _quality.ToString());
            _costRow.Set(_cost + " gold");
            _timeRow.Set(Steps.MinutesLabel(_minutes));
            _tagRow.Set(_tags[_tag].name);
            _tagMinRow.Set(_tagMin.ToString());
            if (_objectivesDirty) RebuildObjectives();
        }

        private static void RebuildObjectives()
        {
            _objectivesDirty = false;
            foreach (Transform c in _objectiveList) Object.Destroy(c.gameObject);
            if (_objectives.Count == 0)
                Theme.Text(_objectiveList, "No objectives: designers only have to follow the theme.", 26, body: true).color = Theme.ButtonInk;
            for (int i = 0; i < _objectives.Count; i++)
            {
                int index = i;
                var row = Theme.Row(_objectiveList, 10);
                Theme.Size(row, -1, 52);
                var text = Theme.Text(row, BriefLoader.Describe(_objectives[i]), 28);
                text.enableAutoSizing = true;
                text.fontSizeMin = 18;
                text.fontSizeMax = 28;
                Theme.Size(text, -1, 52, 1);
                Theme.Button(row, "Remove", () => { _objectives.RemoveAt(index); _objectivesDirty = true; }, 140, 46, 22);
            }
            Theme.Spacer(_objectiveList, 0, 1);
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
