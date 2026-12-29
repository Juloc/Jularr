using Jularr.Backend.Data.Logic.AniList;
using Jularr.Integrations.Data.AniList;

namespace Jularr.Backend.Logic.AniList
{
    // The preview (JULARR_PREVIEW) reaches no other machine: a change of an entry is answered as AniList would and kept in the copy alone, and who has never been read there gets a made-up set-up, so the whole editor can be tried.
    internal static class AniListPreview
    {
        private static readonly AniListTypeOptions Own = new(["Story", "Characters", "Visuals", "Audio", "Enjoyment"], ["Example list", "Another list"]);

        public static readonly AniListOptions Options = new("POINT_10_DECIMAL", Own, Own);
        public static readonly AniListEntryFields Fields = new("", "", 0, "", false, new Dictionary<string, decimal>(), []);

        public static AniListListEntry Apply(AniListEntryChange change, WorkAniListEntryData? entry, AniListEntryFields? fields, AniListTypeOptions? options, DateTimeOffset now)
        {
            var known = fields ?? Fields;
            var reached = change.Progress ?? (change.IsManga ? entry?.ProgressVolumes : entry?.Progress) ?? 0;
            return new AniListListEntry(change.MediaId, entry?.ListEntryId ?? change.MediaId, change.IsManga, "AniList " + change.MediaId, null, false, null, change.Status ?? entry?.Status ?? "PLANNING",
                change.IsManga ? entry?.Progress ?? 0 : reached, change.IsManga ? reached : 0, change.Score ?? entry?.Score ?? 0, entry?.TotalCount, entry?.TotalVolumes, now)
            {
                Fields = new AniListEntryFields(change.Started ?? known.Started, change.Finished ?? known.Finished, change.Repeats ?? known.Repeats, change.Notes ?? known.Notes, change.IsPrivate ?? known.IsPrivate,
                    change.Scores is { } scores ? (options?.Categories ?? []).Zip(scores).Where(score => score.Second > 0).ToDictionary(score => score.First, score => score.Second) : known.Scores,
                    change.Lists ?? known.Lists)
            };
        }
    }
}
