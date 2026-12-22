using System;
using System.Collections.Generic;
using System.Linq;

namespace DressmakerVersus
{
    /// <summary>One thing the setter can ask for, the way the game's own requirements allow it.</summary>
    internal sealed class MustHaveKind
    {
        public string Label;
        /// <summary>(name the brief uses, name shown) pairs to choose from; null when there's nothing to pick.</summary>
        public Func<List<KeyValuePair<string, string>>> Options;
        public int Min, Max, Step, Default;
        /// <summary>Shows the amount; null when the kind has no amount.</summary>
        public Func<int, string> Amount;
        public Func<string, int, RequirementSpec> Make;

        public bool HasOptions => Options != null;
        public bool HasAmount => Amount != null;
    }

    internal static class MustHaveKinds
    {
        private static List<KeyValuePair<string, string>> Pairs<T>(IEnumerable<T> items, Func<T, string> id, Func<T, string> shown) =>
            items.Select(i => new KeyValuePair<string, string>(id(i), shown(i))).ToList();

        private static List<KeyValuePair<string, string>> Tags() => Pairs(ItemTag.AllItemTags, t => t.name, t => t.PrettyName);
        private static List<KeyValuePair<string, string>> Fabrics() => Pairs(FabricType.AllFabricTypes, f => f.name, f => f.PrettyName);
        private static List<KeyValuePair<string, string>> Colours() =>
            Pairs((ColorType[])Enum.GetValues(typeof(ColorType)), c => c.ToString(), c => c.ToString());
        private static List<KeyValuePair<string, string>> Accessories() =>
            Pairs(AccessoryType.AllAccessoryTypes, a => a.name, a => a.PrettyName);
        private static List<KeyValuePair<string, string>> Garments() =>
            Pairs(PlayerProgress.Current.unlockedPatterns.GroupBy(g => g.name).Select(g => g.First()), g => g.name, g => g.PrettyName);

        // The game's requirement types. Only style tags (and quality, its own row) can be "at most".
        public static readonly MustHaveKind[] All =
        {
            new MustHaveKind { Label = "Style, at least", Options = Tags, Min = 5, Max = 150, Step = 5, Default = 50,
                Amount = v => "at least " + v, Make = (o, v) => new RequirementSpec { type = "Tag", tag = o, min = v } },
            new MustHaveKind { Label = "Style, at most", Options = Tags, Min = 0, Max = 150, Step = 5, Default = 20,
                Amount = v => "at most " + v, Make = (o, v) => new RequirementSpec { type = "Tag", tag = o, max = v } },
            new MustHaveKind { Label = "Fabric share", Options = Fabrics, Min = 5, Max = 100, Step = 5, Default = 50,
                Amount = v => v + "%", Make = (o, v) => new RequirementSpec { type = "FabricComposition", fabric = o, percent = v } },
            new MustHaveKind { Label = "Only one fabric", Options = Fabrics,
                Make = (o, v) => new RequirementSpec { type = "FabricType", allowed = new List<string> { o } } },
            new MustHaveKind { Label = "Fabric variety", Min = 2, Max = 6, Step = 1, Default = 3,
                Amount = v => v + " kinds", Make = (o, v) => new RequirementSpec { type = "FabricVariety", min = v } },
            new MustHaveKind { Label = "Colour share", Options = Colours, Min = 5, Max = 100, Step = 5, Default = 25,
                Amount = v => v + "%", Make = (o, v) => new RequirementSpec { type = "ColorComposition", color = o, percent = v } },
            new MustHaveKind { Label = "Only one colour", Options = Colours,
                Make = (o, v) => new RequirementSpec { type = "ColorType", allowed = new List<string> { o } } },
            new MustHaveKind { Label = "Colour variety", Min = 2, Max = 8, Step = 1, Default = 3,
                Amount = v => v + " colours", Make = (o, v) => new RequirementSpec { type = "ColorVariety", min = v } },
            new MustHaveKind { Label = "Accessories", Options = Accessories, Min = 1, Max = 10, Step = 1, Default = 2,
                Amount = v => "at least " + v, Make = (o, v) => new RequirementSpec { type = "AccessoryCount", accessory = o, min = v } },
            new MustHaveKind { Label = "Accessory variety", Min = 2, Max = 8, Step = 1, Default = 3,
                Amount = v => v + " kinds", Make = (o, v) => new RequirementSpec { type = "AccessoryVariety", min = v } },
            new MustHaveKind { Label = "Trim length", Min = 10, Max = 300, Step = 10, Default = 50,
                Amount = v => v + " cm", Make = (o, v) => new RequirementSpec { type = "TrimLength", accessory = "Trim", min = v } },
            new MustHaveKind { Label = "Garment", Options = Garments,
                Make = (o, v) => new RequirementSpec { type = "SpecificGarment", garment = o } },
        };
    }
}
