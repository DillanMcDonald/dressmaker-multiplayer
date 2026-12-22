using System;
using System.Collections.Generic;
using System.Linq;
using DressmakerVersus.Net;
using Framework;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DressmakerVersus
{
    /// <summary>The judge writes the round brief: occasion, a character's style, must-haves, budget and time.</summary>
    internal static class JudgeBriefWindow
    {
        private const int MaxObjectives = 6; // more doesn't fit the list, and is no fun to sew

        private static List<QuestBrief> _themes;
        private static List<QuestDefinition> _styles;
        private static string[] _themeLabels, _styleLabels;
        private static int _theme, _style = -1, _quality;
        private static int _kind, _option, _amount = MustHaveKinds.All[0].Default;
        private static List<KeyValuePair<string, string>> _options;
        private static int _preset;
        private static readonly List<RequirementSpec> _objectives = new List<RequirementSpec>();

        private static Canvas _canvas;
        private static GameObject _full, _mini;
        private static RectTransform _objectiveList;
        private static Cycler _themeRow, _styleRow, _qualityRow, _costRow, _timeRow, _kindRow, _whichRow, _amountRow;

        /// <summary>The full brief is on screen (not hidden to look around the shop).</summary>
        public static bool ShowingBrief => _canvas != null && _full != null && _full.activeSelf;

        /// <summary>Distance from the top of the screen to the bottom of the panel's "Round N" tab, in canvas units.</summary>
        public const float HeaderBottom = 540 - PanelHeight / 2 + Theme.StatusBarInset / 2 + 12; // 1080-tall canvas

        private const float PanelHeight = 900;

        public static void Open()
        {
            _themes = BriefLoader.Themes;
            _styles = BriefLoader.CharacterStyles;
            _themeLabels = _themes.Select(t => t.PrettyName).ToArray();
            _styleLabels = _styles.Select(q => $"{q.questGiverCharacter.PrettyName}: {q.PrettyName}  ({BriefLoader.StyleTargets(q)})").ToArray();
            RandomizeValues();
            SetKind(_kind);
            Build();
            Sync();
            RebuildObjectives();
        }

        public static void Close()
        {
            if (_canvas != null) Object.Destroy(_canvas.gameObject);
            _canvas = null;
        }

        private static MustHaveKind Kind => MustHaveKinds.All[_kind];

        /// <summary>Switch the builder to another kind of must-have, keeping the choice in range.</summary>
        private static void SetKind(int kind)
        {
            _kind = kind;
            _options = Kind.HasOptions ? Kind.Options() : new List<KeyValuePair<string, string>>();
            _option = 0;
            _amount = Kind.Default;
        }

        private static void RandomizeValues()
        {
            var r = BriefLoader.Random(SteamLobby.Settings.difficulty);
            _theme = Mathf.Max(0, _themes.FindIndex(t => t.name == r.theme));
            _preset = r.measurementPreset;
            _style = -1;
            _quality = (int)(r.requirements.FirstOrDefault(o => o.type == "Quality")?.min ?? 0);
            _objectives.Clear();
            _objectives.AddRange(r.requirements.Where(o => o.type != "Quality").Take(MaxObjectives));
        }

        private static void AddObjective(RequirementSpec o)
        {
            if (_objectives.Count >= MaxObjectives) { Notify.Show($"That's plenty! Up to {MaxObjectives} must-haves."); return; }
            if (_objectives.Any(x => SameKind(x, o))) { Notify.Show("That one's already on the list."); return; }
            _objectives.Add(o);
            RebuildObjectives();
        }

        /// <summary>Same requirement about the same thing (tag, fabric, colour, accessory or garment).</summary>
        private static bool SameKind(RequirementSpec a, RequirementSpec b) =>
            a.type == b.type && a.tag == b.tag && a.fabric == b.fabric && a.color == b.color &&
            a.accessory == b.accessory && a.garment == b.garment;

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
            Notify.Show("Couldn't think of another kind of must-have. Try a style tag instead.");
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
                measurementPreset = _preset,
                requirements = reqs,
            };
        }

        /// <summary>A picker row whose arrows change one value and then refresh the labels.</summary>
        private static Cycler Picker(Transform parent, string label, Action<int> step, float height = 52) =>
            Theme.Cycle(parent, label, d => { step(d); Sync(); }, 230, height);

        private static void Build()
        {
            if (!Theme.Ready) { Plugin.Log.LogError("Judge menu unavailable: menu templates weren't captured."); return; }
            Close();
            _canvas = Theme.Canvas("DressmakerVersus.JudgeBrief", 90);

            _full = Theme.NewRect("Full", _canvas.transform).gameObject;
            Theme.Stretch((RectTransform)_full.transform);
            Theme.Backdrop(_full.transform, 0.55f);
            // Centred in the space under the status bar.
            var panel = Theme.Panel(_full.transform, $"Round {Match.RoundIndex + 1}: you're the judge",
                new Vector2(1560, PanelHeight), -Theme.StatusBarInset / 2);

            var body = Theme.Column(panel, -1, 14);
            Theme.Text(body, "Tell the others what you're after. They'll find your brief in their sketchbook, but they won't know who wrote it.",
                26, body: true, align: TextAlignmentOptions.Center, fit: true).color = Theme.ButtonInk;

            var columns = Theme.Row(body, 32, TextAnchor.UpperCenter, fill: true);

            // Left: the look, budget and time
            var left = Theme.Column(columns, 690, 10);
            Theme.Text(left, "The look", 36, singleLine: true);
            var look = Theme.Group(left, 4);
            _themeRow = Picker(look, "Occasion", d => _theme = MathUtils.Wrap(_theme + d, 0, _themes.Count - 1));
            _styleRow = Picker(look, "In the style of", d => _style = MathUtils.Wrap(_style + d, -1, _styles.Count - 1), 84);
            _qualityRow = Picker(look, "Minimum quality", d => _quality = Mathf.Clamp(_quality + 5 * d, 0, 100));
            Theme.Text(left, "Budget and time (set by the host)", 36, singleLine: true, fit: true);
            var limits = Theme.Group(left, 4);
            _costRow = Theme.Cycle(limits, "Fabric budget", _ => { }, 230);
            _timeRow = Theme.Cycle(limits, "Sewing time", _ => { }, 230);
            _costRow.Editable = _timeRow.Editable = false;

            // Right: must-haves
            var right = Theme.Column(columns, -1, 10);
            Theme.Text(right, "Must-haves", 36, singleLine: true);
            _objectiveList = Theme.Group(right, 4, fill: true);
            var add = Theme.Group(right, 6);
            _kindRow = Theme.Cycle(add, "Must-have", d => { SetKind(MathUtils.Wrap(_kind + d, 0, MustHaveKinds.All.Length - 1)); Sync(); }, 170, 46);
            _whichRow = Theme.Cycle(add, "Which", d => { _option = MathUtils.Wrap(_option + d, 0, Math.Max(0, _options.Count - 1)); Sync(); }, 170, 46);
            _amountRow = Theme.Cycle(add, "How much", d => { var k = Kind; _amount = Mathf.Clamp(_amount + k.Step * d, k.Min, k.Max); Sync(); }, 170, 46);
            var addRow = Theme.Row(add, 14);
            Theme.Button(addRow, "Add it", () => AddObjective(Kind.Make(_options.Count > 0 ? _options[_option].Key : null, _amount)), 190, 52, 26);
            Theme.Button(addRow, "Surprise me", AddRandomExtra, 220, 52, 26);
            Theme.Button(addRow, "Shuffle it all", () => { RandomizeValues(); Sync(); RebuildObjectives(); }, 230, 52, 26);

            // Footer
            var foot = Theme.Row(body, 24);
            Theme.Button(foot, "Hide", () => SetMinimized(true), 200, 64, 28);
            Theme.Spacer(foot, 1, 0);
            Theme.Button(foot, "Send the brief", SendBrief, 420, 76, 36);

            // Minimized: one button just under the status bar
            var mini = Theme.Button(_canvas.transform, "Back to the brief", () => SetMinimized(false), 300, 60, 28);
            var rt = (RectTransform)mini.transform;
            Theme.Pin(rt, new Vector2(0.5f, 1), new Vector2(0, -Theme.StatusBarInset));
            rt.sizeDelta = new Vector2(300, 60); // not in a layout group, so size it directly
            _mini = mini.gameObject;
            SetMinimized(false);
        }

        private static void SetMinimized(bool minimized)
        {
            _full.SetActive(!minimized);
            _mini.SetActive(minimized);
        }

        /// <summary>Push the current values into the labels. Called from the handlers that change them.</summary>
        private static void Sync()
        {
            if (_canvas == null) return;
            _themeRow.Set(_themeLabels[_theme]);
            _styleRow.Set(_style < 0 ? "Anyone (free choice)" : _styleLabels[_style]);
            _qualityRow.Set(_quality == 0 ? "Any" : _quality.ToString());
            _costRow.Set(SteamLobby.Settings.costCap + " gold");
            _timeRow.Set(Steps.MinutesLabel(SteamLobby.Settings.timeLimitMinutes));
            var kind = Kind;
            _kindRow.Set(kind.Label);
            _whichRow.Set(kind.HasOptions && _options.Count > 0 ? _options[_option].Value : "");
            _whichRow.Editable = kind.HasOptions;
            _amountRow.Set(kind.HasAmount ? kind.Amount(_amount) : "");
            _amountRow.Editable = kind.HasAmount;
        }

        private static void RebuildObjectives()
        {
            if (_canvas == null) return;
            _objectiveList.DestroyChildren();
            if (_objectives.Count == 0)
                Theme.Text(_objectiveList, "No must-haves: anything goes, as long as it suits the occasion.", 26, body: true, fit: true).color = Theme.ButtonInk;
            for (int i = 0; i < _objectives.Count; i++)
            {
                int index = i;
                var row = Theme.Row(_objectiveList, 12);
                Theme.Size(row, -1, 44); // six of these fit the list
                Theme.Size(Theme.Text(row, BriefLoader.Describe(_objectives[i]), 28, singleLine: true, fit: true), -1, 44, 1);
                Theme.Button(row, "Remove", () => { _objectives.RemoveAt(index); RebuildObjectives(); }, 140, 42, 22);
            }
        }

        private static void SendBrief()
        {
            var spec = BuildSpec();
            try { BriefLoader.Build(spec); } // validate before sending
            catch (Exception e) { Notify.Show("Something's off with the brief: " + e.Message, 5f); return; }
            Match.JudgeSendBrief(spec);
        }
    }
}
