using System;
using System.Collections.Generic;
using System.Linq;
using DressmakerVersus.Net;
using Framework;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DressmakerVersus
{
    /// <summary>This round's setter writes the brief: occasion, a character's style and must-haves. Budget and time are the lobby's.</summary>
    internal static class BriefWindow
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
        private static Image _portrait;
        private const float PortraitSize = 72;

        private const float PanelHeight = 900;

        /// <summary>Open, or hidden to the button under the status bar.</summary>
        public static bool IsOpen => _canvas != null;

        public static void Open()
        {
            _themes = BriefLoader.Themes;
            _styles = BriefLoader.CharacterStyles;
            _themeLabels = _themes.Select(t => t.PrettyName).ToArray();
            _styleLabels = _styles.Select(q => $"{BriefLoader.StyleName(q)}  ({BriefLoader.StyleTargets(q)})").ToArray();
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
            TestSeed.Next("extra must-have");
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

        /// <summary>A small round frame between the style picker's left arrow and its label, for the character's face.</summary>
        private static Image PortraitFrame(Cycler row)
        {
            var raw = Theme.RoundedPicture(row.Value.transform.parent, null, PortraitSize);
            raw.enabled = false; // the frame's own picture slot; the sprite goes in an Image beside it, under the same mask
            Theme.HolderOf(raw).SetSiblingIndex(row.Value.transform.GetSiblingIndex());
            var img = new GameObject("Portrait", typeof(RectTransform)).AddComponent<Image>();
            img.transform.SetParent(raw.transform.parent, false);
            img.raycastTarget = false;
            return img;
        }

        /// <summary>
        /// The character's face, cropped like the sketchbook's client rolodex: its portrait Image, scaled down to this
        /// frame, with the character's own rolodex offset and scale. Without a sketchbook, the top of the sprite.
        /// </summary>
        private static void ShowPortrait(CharacterDefinition character)
        {
            if (_portrait == null) return;
            var holder = _portrait.GetComponentInParent<Mask>(true).transform.parent;
            bool show = character != null && character.sprite != null;
            holder.gameObject.SetActive(show);
            if (!show) return;

            _portrait.sprite = character.sprite;
            var rt = _portrait.rectTransform;
            var game = SingletonBehaviour<Sketchbook>.HasInstance
                ? Traverse.Create(SingletonBehaviour<Sketchbook>.Instance).Field("portrait").GetValue<Image>() : null;
            var frame = game != null ? game.transform.parent as RectTransform : null;
            if (frame != null && frame.rect.width > 1 && frame.rect.height > 1)
            {
                // A copy of the rolodex frame, scaled to fit ours, with the portrait laid out in it as the game does.
                var g = game.rectTransform;
                float k = PortraitSize / Mathf.Min(frame.rect.width, frame.rect.height);
                var box = (RectTransform)rt.parent;
                if (box.name != "Rolodex")
                {
                    box = (RectTransform)new GameObject("Rolodex", typeof(RectTransform)).transform;
                    box.SetParent(rt.parent, false);
                    rt.SetParent(box, false);
                }
                box.anchorMin = box.anchorMax = box.pivot = new Vector2(0.5f, 1f); // the rolodex card is tall: keep its top, the face
                box.sizeDelta = frame.rect.size * k;
                box.anchoredPosition = Vector2.zero;
                rt.anchorMin = g.anchorMin;
                rt.anchorMax = g.anchorMax;
                rt.pivot = g.pivot;
                rt.sizeDelta = g.sizeDelta * k;
                rt.anchoredPosition = character.rolodexPortraitPosition * k;
                rt.localScale = Vector3.one * character.rolodexPortraitScale;
                _portrait.preserveAspect = game.preserveAspect;
                Plugin.Log.LogInfo($"Portrait {character.name}: frame {frame.rect.size}, image anchors {g.anchorMin}-{g.anchorMax} " +
                                   $"pivot {g.pivot} size {g.sizeDelta}, at {character.rolodexPortraitPosition} x{character.rolodexPortraitScale}");
            }
            else
            {
                // Full-body art: show it wide and pinned at the top, so the head fills the frame.
                float w = PortraitSize * 2.2f, aspect = character.sprite.rect.height / Mathf.Max(1f, character.sprite.rect.width);
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
                rt.sizeDelta = new Vector2(w, w * aspect);
                rt.anchoredPosition = new Vector2(0, PortraitSize * 0.1f);
                rt.localScale = Vector3.one;
            }
        }

        private static void Build()
        {
            if (!Theme.Ready) { Plugin.Log.LogError("Brief menu unavailable: menu templates weren't captured."); return; }
            Close();
            _canvas = Theme.Canvas("DressmakerVersus.Brief", 90);

            _full = Theme.NewRect("Full", _canvas.transform).gameObject;
            Theme.Stretch((RectTransform)_full.transform);
            Theme.Backdrop(_full.transform, 0.55f);
            // Centred in the space under the status bar.
            var panel = Theme.Panel(_full.transform, "Set the brief",
                new Vector2(1560, PanelHeight), -Theme.StatusBarInset / 2);

            var body = Theme.Column(panel, -1, 14);
            Theme.Text(body, "Tell everyone what you're after. You'll sew to it too, and at the end you'll all vote on the dresses.",
                26, body: true, align: TextAlignmentOptions.Center, fit: true).color = Theme.ButtonInk;

            var columns = Theme.Row(body, 32, TextAnchor.UpperCenter, fill: true);

            // Left: the look, budget and time
            var left = Theme.Column(columns, 690, 10);
            Theme.Text(left, "The look", 36, singleLine: true);
            var look = Theme.Group(left, 4);
            _themeRow = Picker(look, "Occasion", d => _theme = MathUtils.Wrap(_theme + d, 0, _themes.Count - 1));
            _styleRow = Picker(look, "In the style of", d => _style = MathUtils.Wrap(_style + d, -1, _styles.Count - 1), 84);
            _portrait = PortraitFrame(_styleRow);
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
            ShowPortrait(_style < 0 ? null : _styles[_style].questGiverCharacter);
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
            Plugin.Log.LogInfo("Brief: send pressed.");
            var spec = BuildSpec();
            try { BriefLoader.Build(spec); } // validate before sending
            catch (Exception e) { Notify.Show("Something's off with the brief: " + e.Message, 5f); return; }
            Match.SendBrief(spec);
        }
    }
}
