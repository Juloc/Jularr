using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Notification;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Localization;
using Jularr.Backend.Data.Logic.Notification;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Notification;

namespace Jularr.Backend.Logic.Acquisition
{
    internal static class AcquisitionRequestLogic
    {
        public static async Task<(AcquisitionRequestData Request, bool NewlyApproved)> CreateAcquisitionRequestAsync(this LogicContext ctx, AcquisitionRequestCreationData data, CancellationToken ct)
        {
            // Lock an enabled language.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    locale."Id"
                FROM
                    "UiLocales" AS locale
                WHERE
                    locale."Id" = @UiLocaleId
                    AND locale."IsEnabled"
                FOR SHARE OF
                    locale;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ReadOptionalAsync<UiLocaleData>(sql, ct) is null)
            {
                throw new DataValidationException(nameof(data.UiLocaleId), "unknown_reference");
            }

            // Only Works the profile may open; a game names one of its platforms, nothing else names one.
            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."MediaTypeId" = 7 AS "IsGame",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkPlatforms" AS listed
                        WHERE
                            listed."WorkId" = work."Id"
                            AND listed."GamePlatformId" = @GamePlatformId
                    ) AS "IsPlatformListed",
                    work."MediaTypeId" = 3 AND work."MediaSubtypeId" IS NULL AS "IsPlainBook"
                FROM
                    "ProfileWorks" AS visible
                    JOIN "Works" AS work ON work."Id" = visible."WorkId"
                WHERE
                    visible."ProfileId" = @RequestedByProfileId
                    AND work."Id" = @WorkId;
                """;
            sql.Parameters.Add(data);
            var work = await ctx.ReadOptionalAsync<RequestPlatformCheckData>(sql, ct) ?? throw new KeyNotFoundException("The requested work was not found.");

            // A game is requested for one of its platforms; other media name none.
            if (work.IsGame && data.GamePlatformId is null)
            {
                throw new DataValidationException(nameof(data.GamePlatformId), "required");
            }

            if (work.IsGame != work.IsPlatformListed)
            {
                throw new DataValidationException(nameof(data.GamePlatformId), "unknown_reference");
            }

            if (data.IsAudiobookWanted && !work.IsPlainBook)
            {
                throw new DataValidationException(nameof(CreateRequestDataV1.BookWantTypeId), "invalid_value");
            }

            if (data.IsPartial)
            {
                await ctx.LockRequestAccountAsync(data, ct);
            }

            // What a running request already asks for is not asked twice: a request for both beside one for the e-book is one for the audiobook.
            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    request."Id",
                    request."IsEbookWanted",
                    request."IsAudiobookWanted"
                FROM
                    "AcquisitionRequests" AS request
                WHERE
                    request."RequestedByProfileId" = @RequestedByProfileId
                    AND request."WorkId" = @WorkId
                    AND request."UiLocaleId" = @UiLocaleId
                    AND request."GamePlatformId" IS NOT DISTINCT FROM @GamePlatformId
                    AND request."AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5)
                    AND NOT request."IsPartial"
                ORDER BY
                    request."Id";
                """;
            sql.Parameters.Add(data);
            var running = await ctx.ReadSql.ReadListAsync<ActiveRequestKindData>(sql, ct);
            var asksEbook = data.IsEbookWanted && !running.Any(item => item.IsEbookWanted);
            var asksAudiobook = data.IsAudiobookWanted && !running.Any(item => item.IsAudiobookWanted);
            if (!asksEbook && !asksAudiobook)
            {
                var same = running.First(item => data.IsEbookWanted && item.IsEbookWanted || data.IsAudiobookWanted && item.IsAudiobookWanted);
                return (new AcquisitionRequestData(same.Id, data.WorkId, data.GamePlatformId), false);
            }

            // Seasons and episodes one of the profile's partial requests has already are left out.
            var units = data.IsPartial ? await ctx.ReadOpenRequestUnitsAsync(data, ct) : null;
            if (units is { Length: 0 })
            {
                return (await ctx.ReadRequestOfUnitsAsync(data, ct), false);
            }

            data = new AcquisitionRequestCreationData(data.WorkId, data.RequestedByProfileId, data.RequestedByAccountId, data.UiLocaleId, data.GamePlatformId, data.AcquisitionProfileId,
                data.IsOwner, asksEbook, asksAudiobook, data.ContentLanguage, asksAudiobook ? data.AudioEditionFormatId : null, units);

            // Repeated submissions share intent; new ones follow the account's request rule.
            var policy = await ctx.ReadRequestPolicyAsync(data, ct);
            if (policy.ActiveRequestId is null)
            {
                if (policy.IsBlocked)
                {
                    throw new DataValidationException(nameof(data.WorkId), "request_media_blocked");
                }

                if (!policy.IsProfileAllowed)
                {
                    throw new DataValidationException(nameof(data.AcquisitionProfileId), "unknown_reference");
                }

                if (policy.RequestLimit is { } limit && policy.RecentCount >= limit)
                {
                    throw new DataValidationException(nameof(data.WorkId), "request_limit");
                }
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO "AcquisitionRequests" (
                    "WorkId",
                    "RequestedByProfileId",
                    "RequestedByAccountId",
                    "UiLocaleId",
                    "GamePlatformId",
                    "AcquisitionProfileId",
                    "IsEbookWanted",
                    "IsAudiobookWanted",
                    "AudioEditionFormatId",
                    "IsPartial",
                    "ContentLanguage"
                )
                VALUES (
                    @WorkId,
                    @RequestedByProfileId,
                    @RequestedByAccountId,
                    @UiLocaleId,
                    @GamePlatformId,
                    @AcquisitionProfileId,
                    @IsEbookWanted,
                    @IsAudiobookWanted,
                    @AudioEditionFormatId,
                    @IsPartial,
                    -- A film or series is searched in the requester's audio language first, where they chose one.
                    COALESCE(@ContentLanguage, (
                        SELECT
                            preference."AudioLanguage"
                        FROM
                            "ProfilePlaybackPreferences" AS preference
                            JOIN "Works" AS work ON work."Id" = @WorkId AND work."MediaTypeId" IN (1, 2)
                        WHERE
                            preference."ProfileId" = @RequestedByProfileId
                    ))
                )
                ON CONFLICT ("RequestedByProfileId", "WorkId", "UiLocaleId", "GamePlatformId", "IsEbookWanted", "IsAudiobookWanted")
                    WHERE "AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5) AND "RequestedByProfileId" IS NOT NULL AND NOT "IsPartial"
                DO UPDATE SET
                    "WorkId" = EXCLUDED."WorkId"
                RETURNING
                    "Id",
                    "WorkId",
                    "GamePlatformId";
                """;
            sql.Parameters.Add(data);
            var request = await ctx.ReadRequiredAsync<AcquisitionRequestData>(sql, ct);
            if (units is not null)
            {
                await ctx.RecordRequestUnitsAsync(new RequestUnitsData(request.Id, units), ct);
            }

            // The Owner and automatic rules approve the new request at once, through the same transition as moderation.
            var newlyApproved = policy.ActiveRequestId is null && (data.IsOwner || policy.IsAutomaticApproval);
            if (newlyApproved)
            {
                await ctx.UpdateAcquisitionRequestAsync(new AcquisitionRequestUpdateData(request.Id, AcquisitionRequestStatusType.Approved, 1, data.RequestedByAccountId), ct);
            }

            return (request, newlyApproved);
        }

        public static async Task UpdateAcquisitionRequestAsync(this LogicContext ctx, AcquisitionRequestUpdateData data, CancellationToken ct)
        {
            // Only explicit moderation transitions.
            if (data.AcquisitionRequestStatusTypeId is not (AcquisitionRequestStatusType.Approved or AcquisitionRequestStatusType.Rejected))
            {
                throw new DataValidationException(nameof(data.AcquisitionRequestStatusTypeId), "invalid_transition");
            }

            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AcquisitionRequests" AS request
                SET
                    "AcquisitionRequestStatusTypeId" = @AcquisitionRequestStatusTypeId,
                    "DecidedByAccountId" = @ActorAccountId,
                    "DecidedAt" = now(),
                    "UpdatedAt" = now(),
                    "Version" = request."Version" + 1
                WHERE
                    request."Id" = @Id
                    AND request."Version" = @Version
                    AND request."AcquisitionRequestStatusTypeId" = 1
                RETURNING
                    request."Id",
                    request."WorkId",
                    request."GamePlatformId";
                """;
            sql.Parameters.Add(data);
            var request = await ctx.ReadOptionalAsync<AcquisitionRequestData>(sql, ct)
                ?? throw new DataValidationException(nameof(data.Version), "invalid_transition");

            // Approval and target are atomic.
            if (data.AcquisitionRequestStatusTypeId == AcquisitionRequestStatusType.Approved)
            {
                var wasWanted = await ctx.IsTitleWantedAsync(request, ct);
                await ctx.RecordRequestTargetAsync(request, ct);
                await ctx.ApplyRequestUnitsAsync(request, wasWanted, ct);
            }

            await ctx.NotifyRequestAsync(new RequestNotificationData(request.Id,
                data.AcquisitionRequestStatusTypeId == AcquisitionRequestStatusType.Approved ? NotificationType.RequestApproved : NotificationType.RequestRejected, data.ActorAccountId), ct);
        }

        // The requester asks for their own running request again in another language: the same request and target, searched anew.
        public static async Task<bool> ChangeRequestLanguageAsync(this LogicContext ctx, AcquisitionRequestLanguageData data, CancellationToken ct)
        {
            // Another person's request reads as missing; a finished, rejected or withdrawn one is not searched any more.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    request."AcquisitionRequestStatusTypeId",
                    work."MediaTypeId" IN (1, 2, 3) AS "HasLanguage",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "RequestTargets" AS target
                            JOIN "WantedItemLanguageChains" AS own ON own."WantedItemId" = target."WantedItemId"
                        WHERE
                            target."AcquisitionRequestId" = request."Id"
                    ) AS "IsLanguageFixed"
                FROM
                    "AcquisitionRequests" AS request
                    JOIN "Works" AS work ON work."Id" = request."WorkId"
                WHERE
                    request."Id" = @Id
                    AND request."RequestedByProfileId" = @RequestedByProfileId
                FOR UPDATE OF
                    request;
                """;
            sql.Parameters.Add(data);
            var current = await ctx.ReadOptionalAsync<AcquisitionRequestLanguageStateData>(sql, ct) ?? throw new KeyNotFoundException("The request was not found.");
            if (current.AcquisitionRequestStatusTypeId is not (AcquisitionRequestStatusType.Open or AcquisitionRequestStatusType.Approved or AcquisitionRequestStatusType.Searching
                or AcquisitionRequestStatusType.Downloading or AcquisitionRequestStatusType.Importing))
            {
                throw new DataValidationException(nameof(data.Id), "invalid_transition");
            }

            // Music and games are not searched by language; a title an administrator gave its own languages keeps them.
            if (!current.HasLanguage || current.IsLanguageFixed)
            {
                throw new DataValidationException(nameof(data.Language), "invalid_transition");
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AcquisitionRequests" AS request
                SET
                    "ContentLanguage" = @Language,
                    "UpdatedAt" = now(),
                    "Version" = request."Version" + 1
                WHERE
                    request."Id" = @Id;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // The target is due now; what the last search saw was asked in the other language.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "NextSearchAt" = NULL,
                    "LastOutcomeKey" = NULL,
                    "SearchedLanguages" = NULL,
                    "FoundLanguages" = NULL
                FROM
                    "RequestTargets" AS target
                WHERE
                    target."AcquisitionRequestId" = @Id
                    AND wanted."Id" = target."WantedItemId"
                    AND NOT wanted."IsPaused";
                """;
            sql.Parameters.Add(data);
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct) > 0;
        }

        // "Keep searching and tell me" on the requester's own running request; switched on, the title is due now.
        public static async Task<bool> SetRequestKeepSearchingAsync(this LogicContext ctx, AcquisitionRequestKeepData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    request."AcquisitionRequestStatusTypeId"
                FROM
                    "AcquisitionRequests" AS request
                WHERE
                    request."Id" = @Id
                    AND request."RequestedByProfileId" = @RequestedByProfileId
                FOR UPDATE OF
                    request;
                """;
            sql.Parameters.Add(data);
            var current = await ctx.ReadOptionalAsync<AcquisitionRequestStateData>(sql, ct) ?? throw new KeyNotFoundException("The request was not found.");
            if (current.AcquisitionRequestStatusTypeId is not (AcquisitionRequestStatusType.Open or AcquisitionRequestStatusType.Approved or AcquisitionRequestStatusType.Searching
                or AcquisitionRequestStatusType.Downloading or AcquisitionRequestStatusType.Importing))
            {
                throw new DataValidationException(nameof(data.Id), "invalid_transition");
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AcquisitionRequests" AS request
                SET
                    "KeepSearching" = @KeepSearching,
                    "UpdatedAt" = now(),
                    "Version" = request."Version" + 1
                WHERE
                    request."Id" = @Id;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            if (!data.KeepSearching)
            {
                return false;
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "NextSearchAt" = NULL
                FROM
                    "RequestTargets" AS target
                WHERE
                    target."AcquisitionRequestId" = @Id
                    AND wanted."Id" = target."WantedItemId"
                    AND NOT wanted."IsPaused";
                """;
            sql.Parameters.Add(data);
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct) > 0;
        }

        // The requesters of kept requests that are there now, not yet told. A person without a base account is not listed.
        public static Task<IReadOnlyList<RequestNoticeData>> ReadDueRequestNoticesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    request."Id",
                    person."BaseUserId",
                    work."CanonicalTitle",
                    locale."Locale",
                    (EXISTS (
                        SELECT
                            1
                        FROM
                            "Notifications" AS told
                        WHERE
                            told."ProfileId" = request."RequestedByProfileId"
                            AND told."WorkId" = request."WorkId"
                            AND told."NotificationTypeId" = 3
                            AND told."CreatedAt" >= request."CreatedAt"
                    ) OR EXISTS (
                        SELECT
                            1
                        FROM
                            "MutedNotificationTypes" AS muted
                        WHERE
                            muted."ProfileId" = request."RequestedByProfileId"
                            AND muted."NotificationTypeId" = 3
                    )) AS "IsTold"
                FROM
                    "AcquisitionRequests" AS request
                    JOIN "AccountBaseUsers" AS person ON person."AccountId" = request."RequestedByAccountId"
                    JOIN "Works" AS work ON work."Id" = request."WorkId"
                    JOIN "UiLocales" AS locale ON locale."Id" = request."UiLocaleId"
                WHERE
                    request."KeepSearching"
                    AND request."NoticeSentAt" IS NULL
                    AND request."AcquisitionRequestStatusTypeId" = 6
                ORDER BY
                    request."Id"
                LIMIT 20;
                """;
            return ctx.ReadSql.ReadListAsync<RequestNoticeData>(sql, ct);
        }

        public static async Task MarkRequestNoticeSentAsync(this LogicContext ctx, RequestNoticeData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """UPDATE "AcquisitionRequests" AS request SET "NoticeSentAt" = now() WHERE request."Id" = @Id;""";
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task WithdrawAcquisitionRequestAsync(this LogicContext ctx, AcquisitionRequestWithdrawData data, CancellationToken ct)
        {
            // Only the requester's own request; another person's reads as missing.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    request."AcquisitionRequestStatusTypeId"
                FROM
                    "AcquisitionRequests" AS request
                WHERE
                    request."Id" = @Id
                    AND request."RequestedByProfileId" = @RequestedByProfileId
                FOR UPDATE OF
                    request;
                """;
            sql.Parameters.Add(data);
            var current = await ctx.ReadOptionalAsync<AcquisitionRequestStateData>(sql, ct) ?? throw new KeyNotFoundException("The request was not found.");

            // Until it is imported; afterwards only an administrator changes it.
            if (current.AcquisitionRequestStatusTypeId is not (AcquisitionRequestStatusType.Open or AcquisitionRequestStatusType.Approved or AcquisitionRequestStatusType.Searching
                or AcquisitionRequestStatusType.Downloading or AcquisitionRequestStatusType.Importing))
            {
                throw new DataValidationException(nameof(data.Id), "invalid_transition");
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AcquisitionRequests" AS request
                SET
                    "AcquisitionRequestStatusTypeId" = 9,
                    "UpdatedAt" = now(),
                    "Version" = request."Version" + 1
                WHERE
                    request."Id" = @Id
                RETURNING
                    request."Id",
                    request."WorkId",
                    request."GamePlatformId";
                """;
            sql.Parameters.Add(data);
            var withdrawn = await ctx.ReadRequiredAsync<AcquisitionRequestData>(sql, ct);
            await ctx.RevertRequestUnitsAsync(withdrawn, ct);

            // A target nobody else waits for and that never imported anything stops searching; running downloads stay with the administrator.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "IsPaused" = TRUE,
                    "IsPausedByWithdrawal" = TRUE,
                    "UpdatedAt" = now(),
                    "Version" = wanted."Version" + 1
                FROM
                    "RequestTargets" AS target
                WHERE
                    target."AcquisitionRequestId" = @Id
                    AND wanted."Id" = target."WantedItemId"
                    AND NOT wanted."IsPaused"
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "RequestTargets" AS other
                            JOIN "AcquisitionRequests" AS otherRequest ON otherRequest."Id" = other."AcquisitionRequestId"
                        WHERE
                            other."WantedItemId" = wanted."Id"
                            AND other."AcquisitionRequestId" <> @Id
                            AND otherRequest."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionReleases" AS release
                        WHERE
                            release."WantedItemId" = wanted."Id"
                            AND release."AcquisitionReleaseStatusTypeId" = 2
                    );
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
