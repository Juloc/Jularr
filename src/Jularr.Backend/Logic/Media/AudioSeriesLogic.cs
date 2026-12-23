using System.Text.Json;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Integrations.Data.MusicBrainz;

namespace Jularr.Backend.Logic.Media
{
    // Followed audio play series: the series as MusicBrainz names it, and its new episodes as proposals.
    internal static class AudioSeriesLogic
    {
        // True while the profile's library has a file of the release group, known by its MusicBrainz id.
        public static string InLibrary(string profile, string releaseGroupId) =>
            $"""
            EXISTS (
                SELECT
                    1
                FROM
                    "WorkExternalIdentities" AS identity
                    JOIN "ProfileWorks" AS visible ON visible."WorkId" = identity."WorkId" AND visible."ProfileId" = {profile} AND NOT visible."IsHidden"
                    JOIN "MediaAssets" AS asset ON asset."WorkId" = identity."WorkId"
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                WHERE
                    identity."Namespace" = 'musicbrainz'
                    AND identity."Value" = {releaseGroupId}
            )
            """;

        // Stores what a read found: the name and exactly these entries.
        public static async Task SaveAudioSeriesAsync(this LogicContext ctx, MusicBrainzSeries series, CancellationToken ct)
        {
            var entries = JsonSerializer.Serialize(series.Entries.Select(entry => new { entry.ReleaseGroupId, entry.Number, entry.Title, entry.FirstReleaseDate }));
            var data = new AudioSeriesData(series.Id, series.Name, entries);
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "AudioSeries" AS series ("MusicBrainzId", "Name")
                VALUES
                    (@MusicBrainzId, @Name)
                ON CONFLICT ("MusicBrainzId") DO UPDATE SET
                    "Name" = excluded."Name",
                    "ReadAt" = now();

                DELETE FROM
                    "AudioSeriesEntries" AS entry
                USING
                    "AudioSeries" AS series
                WHERE
                    entry."SeriesId" = series."Id"
                    AND series."MusicBrainzId" = @MusicBrainzId
                    AND entry."ReleaseGroupId" NOT IN (SELECT item."ReleaseGroupId" FROM jsonb_to_recordset(@Entries::jsonb) AS item ("ReleaseGroupId" text));

                INSERT INTO
                    "AudioSeriesEntries" ("SeriesId", "ReleaseGroupId", "Number", "Title", "FirstReleaseDate")
                SELECT
                    series."Id",
                    item."ReleaseGroupId",
                    item."Number",
                    item."Title",
                    item."FirstReleaseDate"
                FROM
                    "AudioSeries" AS series
                    CROSS JOIN jsonb_to_recordset(@Entries::jsonb) AS item ("ReleaseGroupId" text, "Number" text, "Title" text, "FirstReleaseDate" text)
                WHERE
                    series."MusicBrainzId" = @MusicBrainzId
                ON CONFLICT ("SeriesId", "ReleaseGroupId") DO UPDATE SET
                    "Number" = excluded."Number",
                    "Title" = excluded."Title",
                    "FirstReleaseDate" = excluded."FirstReleaseDate";
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
