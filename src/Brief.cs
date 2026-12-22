using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Framework;
using Newtonsoft.Json;
using UnityEngine;

namespace DressmakerVersus
{
    /// <summary>What the judge sets for a round. Serialized as brief.json (and later sent over the network).</summary>
    public class BriefSpec
    {
        public string theme;              // QuestBrief name; null/empty = random
        public bool randomize;            // start from the game's own generator, then apply the fields below
        public float difficulty = 0.5f;   // 0..1, used when randomize = true
        public int costCap = 400;         // designer wallet in gold
        public int timeLimitSeconds;      // 0 = no timer
        public int measurementPreset = -1; // index into the game's body presets; -1 = random
        public string characterStyle;     // QuestDefinition name; copies that job's style tag targets
        public List<RequirementSpec> requirements = new List<RequirementSpec>();
    }

    public class RequirementSpec
    {
        public string type;          // Quality, Tag, FabricType, FabricComposition, FabricVariety,
                                     // ColorType, ColorComposition, ColorVariety,
                                     // AccessoryCount, AccessoryVariety, TrimLength, SpecificGarment
        public string tag;
        public string fabric;
        public string color;
        public string accessory;
        public string garment;
        public List<string> allowed;
        public float? min;
        public float? max;
        public float? percent;
    }

    internal static class BriefLoader
    {
        public static string BriefPath => Path.Combine(Plugin.DataDir, "brief.json");

        /// <summary>Themes a brief can use (the game's non-deprecated mail-order premises).</summary>
        public static List<QuestBrief> Themes => QuestBrief.AllQuestBriefs.Where(b => !b.deprecated).ToList();

        /// <summary>Story jobs whose completion requirements define a character's style (tag targets). Demo-build jobs excluded.</summary>
        public static List<QuestDefinition> CharacterStyles => QuestDefinition.AllQuestDefinitions
            .Where(q => q.questGiverCharacter != null
                        && q.completionRequirements.OfType<TagScoreRequirement>().Any()
                        && !q.name.EndsWith("Demo", StringComparison.Ordinal)
                        && !q.name.StartsWith("example", StringComparison.OrdinalIgnoreCase))
            .ToList();

        /// <summary>"Elegant ≥ 75, Goth ≤ 25" for a job's style tag targets.</summary>
        public static string StyleTargets(QuestDefinition q) => string.Join(", ",
            q.completionRequirements.OfType<TagScoreRequirement>().Select(t =>
                $"{t.tag?.name} {(t.comparisonType == ComparisonType.AtMost ? "≤" : "≥")} {t.targetScore}"));

        public static void EnsureExampleBrief()
        {
            if (File.Exists(BriefPath)) return;
            var example = new BriefSpec
            {
                theme = null,
                costCap = 400,
                timeLimitSeconds = 0,
                requirements = new List<RequirementSpec>
                {
                    new RequirementSpec { type = "Quality", min = 70 },
                    new RequirementSpec { type = "Tag", tag = "Elegant", min = 75 },
                    new RequirementSpec { type = "Tag", tag = "Goth", max = 25 },
                    new RequirementSpec { type = "FabricVariety", min = 2 },
                }
            };
            File.WriteAllText(BriefPath, JsonConvert.SerializeObject(example, Formatting.Indented,
                new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
        }

        public static BriefSpec Load()
        {
            return JsonConvert.DeserializeObject<BriefSpec>(File.ReadAllText(BriefPath));
        }

        public static QuestState Build(BriefSpec spec)
        {
            var quest = new QuestState { questDefinition = QuestDefinition.MailOrderQuest, budget = 0 };
            var reqs = new List<QuestRequirement>();

            if (spec.randomize)
            {
                var gen = QuestGenerator.GenerateQuest(Mathf.Clamp01(spec.difficulty));
                quest.questBrief = gen.questBrief;
                quest.measurementPreset = gen.measurementPreset;
                reqs.AddRange(gen.additionalRequirements.Select(h => h.questRequirement));
            }

            if (!string.IsNullOrEmpty(spec.theme))
                quest.questBrief = FindByName(QuestBrief.AllQuestBriefs, spec.theme, b => b.PrettyNameUnlocalizedEnglishDefault);
            if (quest.questBrief == null)
                quest.questBrief = Themes.ChooseRandom();

            var presets = QuestGenerationRules.Instance.measurementPresets;
            if (spec.measurementPreset >= 0 && spec.measurementPreset < presets.Count)
                quest.measurementPreset = presets[spec.measurementPreset].Clone();
            if (quest.measurementPreset == null)
                quest.measurementPreset = presets.ChooseRandom().Clone();

            if (!string.IsNullOrEmpty(spec.characterStyle))
            {
                var def = FindByName(QuestDefinition.AllQuestDefinitions, spec.characterStyle, d => d.PrettyNameUnlocalizedEnglishDefault);
                foreach (var t in def.completionRequirements.OfType<TagScoreRequirement>())
                    reqs.Add(new TagScoreRequirement { tag = t.tag, comparisonType = t.comparisonType, targetScore = t.targetScore });
            }

            foreach (var r in spec.requirements ?? new List<RequirementSpec>())
                reqs.Add(BuildRequirement(r));

            quest.additionalRequirements = reqs.Select(r => new AdditionalQuestRequirementHolder(r)).ToList();
            return quest;
        }

        /// <summary>The game's own wording for an objective, e.g. "Elegant: at least 75".</summary>
        public static string Describe(RequirementSpec r)
        {
            try { return BuildRequirement(r).GetSketchbookDisplayString(); }
            catch (Exception e) { return $"{r.type}: {e.Message}"; }
        }

        /// <summary>A brief generated by the game's own mail-order generator, converted to a sendable spec.</summary>
        public static BriefSpec Random(float difficulty)
        {
            var gen = QuestGenerator.GenerateQuest(Mathf.Clamp01(difficulty));
            return new BriefSpec
            {
                theme = gen.questBrief != null ? gen.questBrief.name : null,
                measurementPreset = UnityEngine.Random.Range(0, QuestGenerationRules.Instance.measurementPresets.Count),
                requirements = gen.additionalRequirements.Select(h => ToSpec(h.questRequirement)).Where(s => s != null).ToList(),
            };
        }

        public static RequirementSpec ToSpec(QuestRequirement q)
        {
            switch (q)
            {
                case QualityRequirement r:
                    return r.comparison == ComparisonType.AtMost
                        ? new RequirementSpec { type = "Quality", max = r.threshold }
                        : new RequirementSpec { type = "Quality", min = r.threshold };
                case TagScoreRequirement r:
                    return r.comparisonType == ComparisonType.AtMost
                        ? new RequirementSpec { type = "Tag", tag = r.tag.name, max = r.targetScore }
                        : new RequirementSpec { type = "Tag", tag = r.tag.name, min = r.targetScore };
                case FabricTypeRequirement r:
                    return new RequirementSpec { type = "FabricType", allowed = r.allowedTypes.Select(t => t.name).ToList() };
                case FabricCompositionRequirement r:
                    return new RequirementSpec { type = "FabricComposition", fabric = r.fabricType.name, percent = r.minimumPercentage };
                case FabricVarietyRequirement r:
                    return new RequirementSpec { type = "FabricVariety", min = r.minimumDistinctFabrics };
                case ColorTypeRequirement r:
                    return new RequirementSpec { type = "ColorType", allowed = r.allowedTypes.Select(t => t.ToString()).ToList() };
                case ColorCompositionRequirement r:
                    return new RequirementSpec { type = "ColorComposition", color = r.colorType.ToString(), percent = r.minimumPercentage };
                case ColorVarietyRequirement r:
                    return new RequirementSpec { type = "ColorVariety", min = r.minimumDistinctColors };
                case AccessoryCountRequirement r:
                    return new RequirementSpec { type = "AccessoryCount", accessory = r.requiredType.name, min = r.minimumCount };
                case AccessoryVarietyRequirement r:
                    return new RequirementSpec { type = "AccessoryVariety", min = r.minimumDistinctAccessories };
                case TrimLengthRequirement r:
                    return new RequirementSpec { type = "TrimLength", accessory = r.requiredType.name, min = r.minimumLengthCm };
                case SpecificGarmentRequirement r:
                    return new RequirementSpec { type = "SpecificGarment", garment = r.requiredGarment.name };
                default:
                    Plugin.Log.LogWarning("Cannot convert requirement " + q.GetType().Name);
                    return null;
            }
        }

        internal static QuestRequirement BuildRequirement(RequirementSpec r)
        {
            switch ((r.type ?? "").ToLowerInvariant())
            {
                case "quality":
                    return r.max.HasValue
                        ? new QualityRequirement { comparison = ComparisonType.AtMost, threshold = r.max.Value }
                        : new QualityRequirement { comparison = ComparisonType.AtLeast, threshold = Need(r.min, r) };
                case "tag":
                    var tag = FindByName(ItemTag.AllItemTags, r.tag, null);
                    return r.max.HasValue
                        ? new TagScoreRequirement { tag = tag, comparisonType = ComparisonType.AtMost, targetScore = r.max.Value }
                        : new TagScoreRequirement { tag = tag, comparisonType = ComparisonType.AtLeast, targetScore = Need(r.min, r) };
                case "fabrictype":
                    return new FabricTypeRequirement { allowedTypes = NeedList(r).Select(n => FindByName(FabricType.AllFabricTypes, n, null)).ToList() };
                case "fabriccomposition":
                    return new FabricCompositionRequirement { fabricType = FindByName(FabricType.AllFabricTypes, r.fabric, null), minimumPercentage = Need(r.percent ?? r.min, r) };
                case "fabricvariety":
                    return new FabricVarietyRequirement { minimumDistinctFabrics = (int)Need(r.min, r) };
                case "colortype":
                    return new ColorTypeRequirement { allowedTypes = NeedList(r).Select(ParseColor).ToList() };
                case "colorcomposition":
                    return new ColorCompositionRequirement { colorType = ParseColor(r.color), minimumPercentage = Need(r.percent ?? r.min, r) };
                case "colorvariety":
                    return new ColorVarietyRequirement { minimumDistinctColors = (int)Need(r.min, r) };
                case "accessorycount":
                    return new AccessoryCountRequirement { requiredType = FindByName(AccessoryType.AllAccessoryTypes, r.accessory, null), minimumCount = (int)Need(r.min, r) };
                case "accessoryvariety":
                    return new AccessoryVarietyRequirement { minimumDistinctAccessories = (int)Need(r.min, r) };
                case "trimlength":
                    return new TrimLengthRequirement { requiredType = FindByName(AccessoryType.AllAccessoryTypes, r.accessory ?? "Trim", null), minimumLengthCm = (int)Need(r.min, r) };
                case "specificgarment":
                    var garment = PlayerProgress.Current.unlockedPatterns.FirstOrDefault(g => Eq(g.name, r.garment))
                                  ?? throw new BriefException($"Unknown garment '{r.garment}' (see catalog.txt)");
                    return new SpecificGarmentRequirement { requiredGarment = garment };
                default:
                    throw new BriefException($"Unknown requirement type '{r.type}'");
            }
        }

        private static float Need(float? v, RequirementSpec r) =>
            v ?? throw new BriefException($"Requirement '{r.type}' needs a value (min/max/percent)");

        private static List<string> NeedList(RequirementSpec r) =>
            r.allowed != null && r.allowed.Count > 0 ? r.allowed : throw new BriefException($"Requirement '{r.type}' needs 'allowed'");

        private static ColorType ParseColor(string s) =>
            Enum.TryParse<ColorType>(s, true, out var c) ? c : throw new BriefException($"Unknown color '{s}' (see catalog.txt)");

        private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static T FindByName<T>(IEnumerable<T> items, string name, Func<T, string> altName) where T : ScriptableEnum
        {
            var found = items.FirstOrDefault(i => Eq(i.name, name) || (altName != null && Eq(altName(i), name)));
            if (found == null)
                throw new BriefException($"Unknown {typeof(T).Name} '{name}' (see catalog.txt)");
            return found;
        }
    }

    internal class BriefException : Exception
    {
        public BriefException(string msg) : base(msg) { }
    }
}
