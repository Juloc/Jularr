using System.Text;
using Jularr.Integrations.Data.Igdb;

namespace Jularr.Backend.Logic.Media
{
    // Which of IGDB's games a game named by its file is: the clear one, else the proposals a person chooses from.
    internal static class GameMatching
    {
        public const int Proposals = 5;

        // Titles compare like GameRomMatching.Key, with accents folded and "&" read as "and". Only Latin accents go; other scripts keep their marks.
        public static string Key(string title)
        {
            var letters = title.Replace("&", " and ", StringComparison.Ordinal).Normalize(NormalizationForm.FormD)
                .Where(letter => letter is < '\u0300' or > '\u036f').ToArray();
            return GameRomMatching.Key(new string(letters).Normalize(NormalizationForm.FormC));
        }

        // Clear is the only candidate on one of the game's platforms with its name, else, with none of that name, the only one with it as an alternative name.
        // A game without a known platform takes none by itself. Without a clear one the proposals are the candidates on its platforms, without a known
        // platform those whose name holds the title; equal names first, then IGDB's order.
        public static GameMatch Decide(string title, IReadOnlyCollection<int> platforms, IReadOnlyList<IgdbGame> candidates)
        {
            var key = Key(title);
            if (key.Length == 0)
            {
                return new GameMatch(null, []);
            }

            bool Named(IgdbGame candidate) => Key(candidate.Name) == key;
            bool AlsoNamed(IgdbGame candidate) => candidate.AlternativeNames.Any(name => Key(name) == key);
            var fitting = candidates.Where(candidate => platforms.Count > 0
                ? candidate.Platforms.Any(platform => platforms.Contains(platform.Id))
                : candidate.AlternativeNames.Prepend(candidate.Name).Any(name => Key(name).Contains(key, StringComparison.Ordinal))).ToArray();
            if (platforms.Count > 0)
            {
                var clear = fitting.Where(Named).ToArray();
                if (clear.Length == 0)
                {
                    clear = [.. fitting.Where(AlsoNamed)];
                }

                if (clear.Length == 1)
                {
                    return new GameMatch(clear[0], []);
                }
            }

            return new GameMatch(null, [.. fitting.OrderByDescending(candidate => Named(candidate) || AlsoNamed(candidate)).Take(Proposals)]);
        }
    }

    internal sealed record GameMatch(IgdbGame? Clear, IReadOnlyList<IgdbGame> Proposed);
}
