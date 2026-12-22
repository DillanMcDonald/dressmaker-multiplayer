using UnityEngine;

namespace DressmakerVersus
{
    /// <summary>Small bits of wording shared by every screen, so counts read the same everywhere.</summary>
    internal static class Words
    {
        public static string Plural(int n, string one, string many = null) => n == 1 ? $"{n} {one}" : $"{n} {many ?? one + "s"}";

        public static string Points(int n) => Plural(n, "point");

        /// <summary>"15 minutes", rounded up so it never promises more time than there is.</summary>
        public static string Minutes(int seconds) => seconds < 60 ? Plural(Mathf.Max(1, seconds), "second") : Plural(Mathf.CeilToInt(seconds / 60f), "minute");

        public static string Ordinal(int n)
        {
            if (n % 100 >= 11 && n % 100 <= 13) return n + "th";
            switch (n % 10) { case 1: return n + "st"; case 2: return n + "nd"; case 3: return n + "rd"; default: return n + "th"; }
        }

        /// <summary>A player's text shown in rich-text labels: tags stripped, length capped.</summary>
        public const int OccasionLength = 120;

        public static string Clean(string s, int max = 40)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            s = s.Replace("<", "").Replace(">", "").Trim();
            return s.Length > max ? s.Substring(0, max) : s;
        }
    }
}
