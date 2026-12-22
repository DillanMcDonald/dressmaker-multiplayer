using System;
using System.Collections.Generic;
using System.Linq;
using Framework;
using UnityEngine;

namespace DressmakerVersus
{
    /// <summary>What the setter sets for a round. Sent to every player as JSON.</summary>
    public class BriefSpec
    {
        public string theme;              // QuestBrief name; null/empty = random
        public bool randomize;            // start from the game's own generator, then apply the fields below
        public float difficulty = 0.5f;   // 0..1, used when randomize = true
        public int costCap = 400;         // each player's wallet in gold
        public int timeLimitSeconds;      // 0 = no timer
        public int measurementPreset = -1; // index into the game's body presets; -1 = random
        public string occasion;           // the setter's own words; shown instead of the theme's when set
        public string client;             // CharacterDefinition name: who walks up with the brief; null = nobody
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
        /// <summary>Themes a brief can use (the game's non-deprecated mail-order premises).</summary>
        public static List<QuestBrief> Themes => QuestBrief.AllQuestBriefs.Where(b => !b.deprecated).ToList();

        /// <summary>The story's customers, once each (those who give real jobs and have a portrait), by name.</summary>
        public static List<CharacterDefinition> Clients => QuestDefinition.AllQuestDefinitions
            .Where(q => q.questGiverCharacter != null && q.questGiverCharacter.sprite != null
                        && !q.name.EndsWith("Demo", StringComparison.Ordinal)
                        && !q.name.StartsWith("example", StringComparison.OrdinalIgnoreCase))
            .Select(q => q.questGiverCharacter)
            .Distinct()
            .OrderBy(c => c.PrettyName)
            .ToList();

        /// <summary>
        /// The styles a client is known for: the tags their story jobs most often ask for at least some of,
        /// e.g. "Elegant, Romantic, Glamour". Words only; the setter picks any numbers as must-haves.
        /// </summary>
        public static string Styles(CharacterDefinition client, int most = 3) =>
            string.Join(", ", StyleTags(client, most).Select(t => t.PrettyName));

        /// <summary>The style tags a client asks for most across their jobs, most characteristic first.</summary>
        public static List<ItemTag> StyleTags(CharacterDefinition client, int most = 3) =>
            QuestDefinition.AllQuestDefinitions
                .Where(q => q.questGiverCharacter == client)
                .SelectMany(q => q.completionRequirements.OfType<TagScoreRequirement>())
                .Where(t => t.tag != null && t.comparisonType != ComparisonType.AtMost)
                .GroupBy(t => t.tag)
                .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(t => t.targetScore))
                .Take(most)
                .Select(g => g.Key)
                .ToList();

        public static CharacterDefinition ClientOf(string name) =>
            string.IsNullOrEmpty(name) ? null : CharacterDefinition.AllCharacterDefinitions.FirstOrDefault(c => c != null && c.name == name);

        /// <summary>What the brief says it's for: the setter's own words, else the game's theme line.</summary>
        public static string OccasionOf(BriefSpec spec, QuestBrief theme = null)
        {
            if (!string.IsNullOrWhiteSpace(spec?.occasion)) return spec.occasion;
            theme = theme ?? ThemeOf(spec);
            return theme != null ? theme.PrettyName : "";
        }

        /// <summary>The brief's theme or style by name (as Build resolves them), or null.</summary>
        public static QuestBrief ThemeOf(BriefSpec spec) =>
            spec == null ? null : TryFindByName(QuestBrief.AllQuestBriefs, spec.theme, b => b.PrettyNameUnlocalizedEnglishDefault);

        public static QuestState Build(BriefSpec spec)
        {
            var quest = new QuestState { questDefinition = QuestDefinition.MailOrderQuest, budget = 0 };
            var reqs = new List<QuestRequirement>();

            if (spec.randomize)
            {
                TestSeed.Next("brief");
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

            foreach (var r in spec.requirements ?? new List<RequirementSpec>())
                reqs.Add(BuildRequirement(r));

            quest.additionalRequirements = reqs.Select(r => new AdditionalQuestRequirementHolder(r)).ToList();
            // The sketchbook's title: whose job it is, not the game's "Mail order commission".
            var client = ClientOf(spec.client);
            quest.customName = client != null ? $"{client.PrettyName}'s commission" : "Commission";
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
            TestSeed.Next("brief");
            var gen = QuestGenerator.GenerateQuest(Mathf.Clamp01(difficulty));
            return new BriefSpec
            {
                theme = gen.questBrief != null ? gen.questBrief.name : null,
                measurementPreset = UnityEngine.Random.Range(0, QuestGenerationRules.Instance.measurementPresets.Count),
                requirements = gen.additionalRequirements.Select(h => ToSpec(h.questRequirement)).Where(s => s != null).ToList(),
            };
        }

        /// <summary>
        /// A random brief written for this client: the game's generator picks the theme, quality and extra
        /// must-have; the style must-haves become the client's own styles. Stricter briefs ask for more of them
        /// (the same total style points the generator would ask for: 25 easygoing to 175 fussy).
        /// </summary>
        public static BriefSpec RandomFor(CharacterDefinition client, float difficulty)
        {
            var spec = Random(difficulty);
            var styles = StyleTags(client);
            if (styles.Count == 0) return spec;
            difficulty = Mathf.Clamp01(difficulty);
            float total = (int)Mathf.Lerp(25f, 175f, difficulty) / 5 * 5;
            int count = Mathf.Clamp(Mathf.CeilToInt(total / 60f), 1, styles.Count);
            var picked = styles.Take(Mathf.Min(styles.Count, count + 1)).ToList().Shuffled().Take(count).ToList();
            var rules = QuestGenerationRules.Instance;
            float each = Mathf.Max(25f, (int)(total / count) / 5 * 5);

            var themes = Themes.Where(b => !picked.Any(b.Excludes)).ToList();
            if (themes.Count > 0 && Themes.FirstOrDefault(b => b.name == spec.theme) is QuestBrief t && picked.Any(t.Excludes))
                spec.theme = themes.ChooseRandom().name;

            // The client's styles replace the generator's; an "at most" on one of them would contradict it.
            spec.requirements.RemoveAll(r => r.type == "Tag" && (r.min != null || picked.Any(p => p.name == r.tag)));
            spec.requirements.InsertRange(spec.requirements.Count(r => r.type == "Quality"), picked.Select(tag =>
                {
                    float max = rules.GetTagMaxReq(tag);
                    return new RequirementSpec { type = "Tag", tag = tag.name, min = max > 0f ? Mathf.Min(each, max) : each };
                }));
            return spec;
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
                                  ?? throw new BriefException($"Unknown garment '{r.garment}'");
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
            Enum.TryParse<ColorType>(s, true, out var c) ? c : throw new BriefException($"Unknown color '{s}'");

        private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static T FindByName<T>(IEnumerable<T> items, string name, Func<T, string> altName) where T : ScriptableEnum =>
            TryFindByName(items, name, altName) ?? throw new BriefException($"Unknown {typeof(T).Name} '{name}'");

        private static T TryFindByName<T>(IEnumerable<T> items, string name, Func<T, string> altName) where T : ScriptableEnum =>
            string.IsNullOrEmpty(name) ? null : items.FirstOrDefault(i => Eq(i.name, name) || (altName != null && Eq(altName(i), name)));
    }

    internal class BriefException : Exception
    {
        public BriefException(string msg) : base(msg) { }
    }
}
