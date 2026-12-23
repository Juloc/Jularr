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

        // Proposes every entry that is out and not out before the profile followed (the rule of the artists). Once per profile and episode.
        public static async Task ProposeNewEpisodesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                INSERT INTO
                    "AudioSeriesProposals" ("ProfileId", "SeriesId", "ReleaseGroupId")
                SELECT
                    follow."ProfileId",
                    follow."SeriesId",
                    entry."ReleaseGroupId"
                FROM
                    "AudioSeriesFollows" AS follow
                    JOIN "AudioSeriesEntries" AS entry ON entry."SeriesId" = follow."SeriesId"
                WHERE
                    {FollowedReleaseLogic.OutSinceFollowing("entry.\"FirstReleaseDate\"", "follow.\"FollowedAt\"")}
                ON CONFLICT ("ProfileId", "ReleaseGroupId") DO NOTHING;
                """;
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Proposed episodes not told about yet, without those the library has, while the notifications module is on. A profile whose account has no base person is not
        // listed. The series stands where the artist of a release does.
        public static Task<IReadOnlyList<FollowedReleaseNoticeData>> ReadDueEpisodeNoticesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    item."Id",
                    item."ProfileId",
                    who."BaseUserId",
                    entry."Title",
                    series."Name" AS "ArtistName",
                    locale."Locale"
                FROM
                    "AudioSeriesProposals" AS item
                    JOIN "AudioSeriesFollows" AS follow ON follow."ProfileId" = item."ProfileId" AND follow."SeriesId" = item."SeriesId"
                    JOIN "AccountBaseUsers" AS who ON who."AccountId" = follow."AccountId"
                    JOIN "Profiles" AS profile ON profile."Id" = item."ProfileId"
                    JOIN "UiLocales" AS locale ON locale."Id" = profile."UiLocaleId"
                    JOIN "AudioSeries" AS series ON series."Id" = item."SeriesId"
                    JOIN "AudioSeriesEntries" AS entry ON entry."SeriesId" = item."SeriesId" AND entry."ReleaseGroupId" = item."ReleaseGroupId"
                    JOIN "InstanceModules" AS module ON module."Key" = 'Notifications' AND module."IsEnabled"
                WHERE
                    item."NotifiedAt" IS NULL
                    AND item."DismissedAt" IS NULL
                    AND NOT {InLibrary("item.\"ProfileId\"", "item.\"ReleaseGroupId\"")}
                ORDER BY
                    item."ProfileId",
                    item."Id"
                LIMIT 200;
                """;
            return ctx.ReadSql.ReadListAsync<FollowedReleaseNoticeData>(sql, ct);
        }

        public static async Task MarkEpisodeNoticesSentAsync(this LogicContext ctx, AudioSeriesProposalListData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """UPDATE "AudioSeriesProposals" AS item SET "NotifiedAt" = now() WHERE item."Id" = ANY(@ProposalIds);""";
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
