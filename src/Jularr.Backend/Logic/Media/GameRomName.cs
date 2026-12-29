using System.Text.RegularExpressions;

namespace Jularr.Backend.Logic.Media
{
    // What a dump's or a file's name says about its release, as the No-Intro lists write it: "Name (USA, Europe) (En,De) (Rev 1)".
    internal sealed record GameRelease(string[] Regions, string[] Languages, string? Revision);

    internal static partial class GameRomName
    {
        private static readonly HashSet<string> Regions = ["World", "USA", "Europe", "Japan", "Germany", "France", "Spain", "Italy", "Australia", "Brazil", "Korea", "China", "Asia", "Netherlands", "Sweden", "Canada", "UK"];

        [GeneratedRegex(@"\(([^()]+)\)")]
        private static partial Regex Parentheses();

        [GeneratedRegex(@"^[A-Z][a-z](-[A-Z]{2})?$")]
        private static partial Regex Language();

        // a year is part of a title, not of a release
        [GeneratedRegex(@"^\d{4}$")]
        private static partial Regex Year();

        public static GameRelease Parse(string name)
        {
            var regions = new List<string>();
            var languages = new List<string>();
            var tags = new List<string>();
            foreach (Match match in Parentheses().Matches(name))
            {
                var text = match.Groups[1].Value.Trim();
                var parts = text.Split([',', '+'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && parts.All(Regions.Contains))
                {
                    regions.AddRange(parts.Where(part => !regions.Contains(part)));
                }
                else if (parts.Length > 0 && parts.All(part => Language().IsMatch(part)))
                {
                    languages.AddRange(parts.Where(part => !languages.Contains(part)));
                }
                else if (text.Length > 0 && !Year().IsMatch(text))
                {
                    tags.Add(text);
                }
            }

            var revision = string.Join(", ", tags);
            return new GameRelease([.. regions.Take(20)], [.. languages.Take(40)], revision.Length == 0 ? null : revision[..Math.Min(revision.Length, 100)]);
        }
    }
}
