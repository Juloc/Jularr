using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Integrations.Data.MusicBrainz;
using Jularr.Integrations.Logic.MusicBrainz;

namespace Jularr.Backend.Logic.Media
{
    // Followed audio play series: the series as MusicBrainz names it, and its new episodes as proposals.
    internal static partial class AudioSeriesLogic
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

        // True while the profile has a request for the episode's audiobook that still counts: rejected (7) and withdrawn (9) do not.
        public static string Requested(string profile, string releaseGroupId) =>
            $"""
            EXISTS (
                SELECT
                    1
                FROM
                    "WorkExternalIdentities" AS identity
                    JOIN "AcquisitionRequests" AS asked ON asked."WorkId" = identity."WorkId" AND asked."IsAudiobookWanted" AND asked."AcquisitionRequestStatusTypeId" NOT IN (7, 9)
                WHERE
                    identity."Namespace" = 'musicbrainz'
                    AND identity."Value" = {releaseGroupId}
                    AND asked."RequestedByProfileId" = {profile}
            )
            """;

        // Requests the audiobook of a proposed episode of the profile: its Work, then the request with the profile's rights, limit and approval. All or nothing.
        public static async Task<(AcquisitionRequestData Request, bool NewlyApproved)> RequestEpisodeAsync(this LogicContext ctx, AudioSeriesEpisodeRequestData data,
            CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    item."ReleaseGroupId",
                    entry."Title",
                    entry."Number",
                    entry."FirstReleaseDate",
                    series."MusicBrainzId" AS "SeriesId",
                    series."Name" AS "SeriesName",
                    profile."UiLocaleId"
                FROM
                    "AudioSeriesProposals" AS item
                    JOIN "AudioSeries" AS series ON series."Id" = item."SeriesId"
                    JOIN "AudioSeriesEntries" AS entry ON entry."SeriesId" = item."SeriesId" AND entry."ReleaseGroupId" = item."ReleaseGroupId"
                    JOIN "Profiles" AS profile ON profile."Id" = item."ProfileId"
                WHERE
                    item."Id" = @ProposalId
                    AND item."ProfileId" = @ProfileId
                    AND item."DismissedAt" IS NULL;
                """;
            sql.Parameters.Add(data);
            var episode = await ctx.ReadSql.ReadOptionalAsync<AudioSeriesEpisodeData>(sql, ct) ?? throw new KeyNotFoundException("The episode was not found.");
            var workId = await ctx.SaveEpisodeWorkAsync(episode, ct);
            await ctx.RequireWorkNotExcludedAsync(workId, ct);
            return await ctx.CreateAcquisitionRequestAsync(new AcquisitionRequestCreationData(workId, data.ProfileId, data.AccountId, episode.UiLocaleId, null, null, data.IsOwner,
                isEbookWanted: false, isAudiobookWanted: true), ct);
        }

        // An episode requested as an audiobook is a plain book, known by the release group's id; asked again, or by another profile, it is the same Work. A release group the
        // library already holds as an album stays an album.
        private static async Task<long> SaveEpisodeWorkAsync(this LogicContext ctx, AudioSeriesEpisodeData episode, CancellationToken ct)
        {
            var key = new AudioSeriesKeyData(episode.ReleaseGroupId);
            var sql = new SqlStatement();
            // The lock of the MusicBrainz catalog: a title never becomes two Works.
            sql.Statement = "SELECT pg_advisory_xact_lock(hashtextextended('catalog-works:musicbrainz', 0));";
            await ctx.Sql.ExecuteScalarAsync(sql, ct);

            if (await ctx.ReadReleaseGroupWorkAsync(key, ct) is { } known)
            {
                return known.IsPlainBook ? known.WorkId : throw new DataValidationException(nameof(AudioSeriesProposalKeyData.ProposalId), "in_use");
            }

            var year = episode.FirstReleaseDate is { Length: >= 4 } date && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                && parsed is >= 1800 and <= 2200 ? parsed : (int?)null;
            sql = new SqlStatement();
            sql.Statement =
                """
                WITH created AS (
                    INSERT INTO
                        "Works" ("MediaTypeId", "CanonicalTitle", "ReleaseYear", "ImageUrl")
                    VALUES
                        (3, @CanonicalTitle, @ReleaseYear, @CoverUrl)
                    RETURNING
                        "Id"
                )
                INSERT INTO
                    "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT
                    created."Id",
                    'musicbrainz',
                    @MusicBrainzId
                FROM
                    created
                RETURNING
                    "WorkId" AS "Id";
                """;
            sql.Parameters.Add(new AudioSeriesEpisodeWorkData(episode.ReleaseGroupId, TextLimit.Cut(episode.Title, 500)!, year, MusicBrainzClient.CoverUrl(episode.ReleaseGroupId)));
            var workId = (await ctx.ReadRequiredAsync<WorkIdData>(sql, ct)).Id;

            // Its series and place in it, as books have them; no place for a number that is none ("12a", "1-3").
            var position = episode.Number is { } number && PlainNumber().IsMatch(number) ? decimal.Parse(number, CultureInfo.InvariantCulture) : (decimal?)null;
            await ctx.SaveWorkFranchiseAsync(new WorkFranchiseData(workId, "musicbrainz", episode.SeriesId, episode.SeriesName, position), ct);
            return workId;
        }

        // The Work that holds a release group, if any.
        private static Task<AudioSeriesWorkData?> ReadReleaseGroupWorkAsync(this LogicContext ctx, AudioSeriesKeyData releaseGroup, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    identity."WorkId",
                    work."MediaTypeId" = 3 AND work."MediaSubtypeId" IS NULL AS "IsPlainBook"
                FROM
                    "WorkExternalIdentities" AS identity
                    JOIN "Works" AS work ON work."Id" = identity."WorkId"
                WHERE
                    identity."Namespace" = 'musicbrainz'
                    AND identity."Value" = @MusicBrainzId;
                """;
            sql.Parameters.Add(releaseGroup);
            return ctx.ReadSql.ReadOptionalAsync<AudioSeriesWorkData>(sql, ct);
        }

        // A release group that is an audiobook here is not requested or imported as an album.
        public static async Task RequireReleaseGroupNotBookAsync(this LogicContext ctx, string releaseGroupId, CancellationToken ct)
        {
            if (await ctx.ReadReleaseGroupWorkAsync(new AudioSeriesKeyData(releaseGroupId), ct) is { IsPlainBook: true })
            {
                throw new KeyNotFoundException("The release is an audiobook.");
            }
        }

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

        // Proposals to request at once: proposed since the switch is on, not tried yet, without what the library has or the profile asked for, while requests are on and the
        // account that switched it on may still act for the profile.
        public static Task<IReadOnlyList<AudioSeriesLoadData>> ReadDueEpisodeLoadsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    item."Id",
                    item."ProfileId",
                    follow."AccountId",
                    follow."IsOwnerSession" AND account."AccountRoleTypeId" = 1 AS "IsOwner"
                FROM
                    "AudioSeriesProposals" AS item
                    JOIN "AudioSeriesFollows" AS follow ON follow."ProfileId" = item."ProfileId" AND follow."SeriesId" = item."SeriesId"
                    JOIN "Accounts" AS account ON account."Id" = follow."AccountId" AND account."IsEnabled"
                    JOIN "AccountProfiles" AS member ON member."AccountId" = follow."AccountId" AND member."ProfileId" = item."ProfileId"
                    JOIN "AudioSeriesEntries" AS entry ON entry."SeriesId" = item."SeriesId" AND entry."ReleaseGroupId" = item."ReleaseGroupId"
                    JOIN "InstanceModules" AS module ON module."Key" = 'Requests' AND module."IsEnabled"
                WHERE
                    item."LoadTriedAt" IS NULL
                    AND item."DismissedAt" IS NULL
                    AND follow."LoadsAtOnceSince" <= item."ProposedAt"
                    AND NOT {InLibrary("item.\"ProfileId\"", "item.\"ReleaseGroupId\"")}
                    AND NOT {Requested("item.\"ProfileId\"", "item.\"ReleaseGroupId\"")}
                ORDER BY
                    item."Id"
                LIMIT 5;
                """;
            return ctx.ReadSql.ReadListAsync<AudioSeriesLoadData>(sql, ct);
        }

        public static async Task MarkEpisodeLoadTriedAsync(this LogicContext ctx, AudioSeriesProposalListData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """UPDATE "AudioSeriesProposals" AS item SET "LoadTriedAt" = now() WHERE item."Id" = ANY(@ProposalIds);""";
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task MarkEpisodeNoticesSentAsync(this LogicContext ctx, AudioSeriesProposalListData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """UPDATE "AudioSeriesProposals" AS item SET "NotifiedAt" = now() WHERE item."Id" = ANY(@ProposalIds);""";
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        [GeneratedRegex(@"^[0-9]{1,4}(?:\.[0-9]{1,2})?$")]
        private static partial Regex PlainNumber();
    }
}
