using BepInEx.Configuration;
using HarmonyLib;

namespace DressmakerVersus
{
    /// <summary>
    /// Repeatable test runs. With Testing.Seed set, the random generator is re-seeded right before each random
    /// pick that decides what's on screen (the brief's defaults, the sketchbook's starting patterns, a new
    /// dress's measurements), from the seed and a per-match counter. A recorded run then replays onto the same
    /// screens, however many other random calls (the cat, particles) happen in between. Off (0) for players.
    /// </summary>
    internal static class TestSeed
    {
        private static ConfigEntry<int> _seed;
        private static ConfigEntry<string> _drop, _sample;
        private static ConfigEntry<int> _podium;
        private static readonly System.Collections.Generic.HashSet<string> _dropped = new System.Collections.Generic.HashSet<string>();
        private static int _picks;

        public static void Bind(ConfigFile config)
        {
            _seed = config.Bind("Testing", "Seed", 0,
                "Nonzero makes briefs and starting patterns repeat exactly, for recorded test runs. Leave 0 to play.");
            _drop = config.Bind("Testing", "DropMessages", "",
                "Lobby messages to pretend were lost, once each per launch (comma-separated, e.g. vote_start,results). Leave empty to play.");
            _sample = config.Bind("Testing", "SampleDress", "",
                "A saved submission folder (with dress.json, result.json and photo.png) to hand in instead of an empty dress. Leave empty to play.");
            _podium = config.Bind("Testing", "FakePlaces", 0,
                "Pretend this many more players finished (final podium) and that best dress was a tie (round results), to see them alone. Display only. Leave 0 to play.");
        }

        /// <summary>Test only: the submission folder to hand in in place of an empty dress, or null.</summary>
        public static string SampleDress =>
            _sample != null && !string.IsNullOrEmpty(_sample.Value) && System.IO.Directory.Exists(_sample.Value) ? _sample.Value : null;

        /// <summary>Test only: extra made-up places to draw on the final podium (and a made-up tie for best dress).</summary>
        public static int FakePlaces => _podium == null ? 0 : UnityEngine.Mathf.Clamp(_podium.Value, 0, 7);

        /// <summary>Test only: lose the first incoming lobby message of each type named in DropMessages.</summary>
        public static bool DropOnce(string type)
        {
            if (_drop == null || string.IsNullOrEmpty(_drop.Value) || type == null || _dropped.Contains(type)) return false;
            foreach (var t in _drop.Value.Split(','))
                if (t.Trim() == type) { _dropped.Add(type); return true; }
            return false;
        }

        public static bool On => _seed != null && _seed.Value != 0;

        /// <summary>A new match starts the sequence over.</summary>
        public static void Reset() => _picks = 0;

        public static void Next(string what)
        {
            if (!On) return;
            UnityEngine.Random.InitState(unchecked(_seed.Value * 7919 + _picks++));
            Plugin.Log.LogInfo($"Test seed: {what} (pick {_picks})");
        }
    }

    [HarmonyPatch(typeof(Sketchbook), nameof(Sketchbook.RandomiseComponents))]
    internal static class SeedSketchbookPatch
    {
        private static void Prefix() { if (VersusProfile.Active) TestSeed.Next("starting patterns"); }
    }

    [HarmonyPatch(typeof(Dress), nameof(Dress.Initialize))]
    internal static class SeedMeasurementsPatch
    {
        private static void Prefix(bool newDress) { if (newDress && VersusProfile.Active) TestSeed.Next("new dress"); }
    }
}
