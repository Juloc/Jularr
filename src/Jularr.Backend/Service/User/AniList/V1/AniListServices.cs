using System.Text.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.AniList;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.AniList.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.AniList;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.AniList;
using Jularr.Integrations.Logic.Common;

namespace Jularr.Backend.Service.User.AniList.V1
{
    // The profile's own AniList account, with the Owner's application behind it; the token is never shown.
    [ServiceEndpoint("GET", "/api/v1/anilist")]
    public sealed class ReadAniListConnectionV1 : UserService<AniListParametersV1>
    {
        private readonly AniListAccounts _accounts;

        internal ReadAniListConnectionV1(AniListAccounts accounts)
        {
            _accounts = accounts;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<AniListConnectionV1>()];
        protected override ModuleRequirement GetInstanceModules(AniListParametersV1 parameters) => ModuleRequirement.All("Library", "AniList");
        protected override ServicePermission GetPermission(AniListParametersV1 parameters, Type resultType) => new("profile.self.update");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    coalesce(provider."IsEnabled" AND provider."ExternalId" IS NOT NULL AND provider."ProtectedSecret" IS NOT NULL, FALSE) AS "IsConfigured",
                    provider."ExternalId" AS "ClientId",
                    connection."ProfileId" IS NOT NULL AS "IsConnected",
                    connection."ViewerName",
                    connection."PushEnabledAt" IS NOT NULL AS "IsPushEnabled",
                    coalesce(connection."ExpiresAt" <= now(), FALSE) AS "IsExpired",
                    connection."ConnectedAt",
                    connection."SyncedAt",
                    connection."FailureCode",
                    (SELECT count(*) FROM "AniListEntries" AS entry WHERE entry."ProfileId" = @ProfileId)::integer AS "EntryCount",
                    (SELECT count(DISTINCT covered."MediaId") FROM "AniListEntryUnits" AS covered WHERE covered."ProfileId" = @ProfileId)::integer AS "MatchedCount"
                FROM
                    "Providers" AS provider
                    LEFT JOIN "AniListConnections" AS connection ON connection."ProfileId" = @ProfileId
                WHERE
                    provider."Key" = 'anilist';
                """;
            sql.Parameters.Add(new AniListProfileData(Auth.ProfileId!.Value));
            var row = await Context.ReadSql.ReadRequiredAsync<AniListConnectionRowData>(sql, CancellationToken);
            return new AniListConnectionV1(row.IsConfigured, row.IsConnected, row.ViewerName, row.IsPushEnabled, row.IsExpired, row.ConnectedAt, row.SyncedAt, row.FailureCode, row.EntryCount,
                row.MatchedCount, row.IsConfigured ? _accounts.AuthorizationUrl(row.ClientId) : null);
        }
    }

    // The code AniList's PIN page showed becomes the profile's connection; the first pass reads its list.
    [ServiceEndpoint("POST", "/api/v1/anilist")]
    public sealed class ConnectAniListV1 : UserService<AniListParametersV1, ConnectAniListDataV1>
    {
        private readonly AniListAccounts _accounts;

        internal ConnectAniListV1(AniListAccounts accounts)
        {
            _accounts = accounts;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AniListParametersV1 parameters) => ModuleRequirement.All("Library", "AniList");
        protected override ServicePermission GetPermission(AniListParametersV1 parameters, Type resultType) => new("profile.self.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var connection = await _accounts.ConnectAsync(Context, Auth.ProfileId!.Value, Data.Code, CancellationToken);
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.SaveAniListConnectionAsync(connection, ct);
                return true;
            }, CancellationToken);
            return new UpdateResult(true);
        }
    }

    // Progress in Jularr stays; the connection and the list read from AniList go.
    [ServiceEndpoint("DELETE", "/api/v1/anilist")]
    public sealed class DisconnectAniListV1 : UserService<AniListParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AniListParametersV1 parameters) => ModuleRequirement.All("Library", "AniList");
        protected override ServicePermission GetPermission(AniListParametersV1 parameters, Type resultType) => new("profile.self.update");

        protected override async Task<IServiceOutput> OnDelete()
        {
            await Context.DeleteAniListConnectionAsync(new AniListProfileData(Auth.ProfileId!.Value), CancellationToken);
            return new UpdateResult(true);
        }
    }

    // Whether progress made from now on is sent to AniList.
    [ServiceEndpoint("PUT", "/api/v1/anilist/push")]
    public sealed class UpdateAniListPushV1 : UserService<AniListParametersV1, UpdateAniListPushDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AniListParametersV1 parameters) => ModuleRequirement.All("Library", "AniList");
        protected override ServicePermission GetPermission(AniListParametersV1 parameters, Type resultType) => new("profile.self.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.SaveAniListPushAsync(new AniListPushSaveData(Auth.ProfileId!.Value, Data.IsPushEnabled), CancellationToken);
            return new UpdateResult(true);
        }
    }

    // Where the profile stands with a title on its AniList list; the entry that is being followed stands for a title of several seasons.
    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/anilist")]
    public sealed class ReadWorkAniListV1 : UserService<WorkAniListParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkAniListV1>()];
        protected override ModuleRequirement GetInstanceModules(WorkAniListParametersV1 parameters) => ModuleRequirement.All("Library", "AniList");
        protected override ServicePermission GetPermission(WorkAniListParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead() => await ReadAsync(Context, Auth.ProfileId!.Value, Parameters, CancellationToken);

        // The entry that is asked for; of a whole title one being followed first, then the one changed last. Null when it is not on the list.
        internal static async Task<WorkAniListEntryData?> ReadEntryAsync(LogicContext context, long profileId, WorkAniListParametersV1 parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    entry."ListEntryId",
                    entry."MediaId",
                    entry."IsManga",
                    entry."Status",
                    entry."Progress",
                    entry."ProgressVolumes",
                    entry."TotalCount",
                    entry."TotalVolumes",
                    entry."LastError",
                    connection."PushEnabledAt" IS NOT NULL AS "IsPushEnabled",
                    coalesce(connection."ExpiresAt" <= now(), FALSE) AS "IsExpired",
                    connection."FailureCode",
                    entry."Score"::integer AS "Score",
                    connection."SyncedAt",
                    entry."Fields"::text AS "Fields",
                    connection."Options"::text AS "Options"
                FROM
                    "AniListEntries" AS entry
                    JOIN "AniListConnections" AS connection ON connection."ProfileId" = entry."ProfileId"
                WHERE
                    entry."ProfileId" = @ProfileId
                    AND (@MediaId::integer IS NULL OR entry."MediaId" = @MediaId)
                    AND (
                        -- Asked once for the profile, not again for every entry of its list.
                        entry."MediaId" IN (
                            SELECT
                                covered."MediaId"
                            FROM
                                "AniListEntryUnits" AS covered
                            WHERE
                                covered."ProfileId" = @ProfileId
                                AND covered."WorkId" = @WorkId
                        )
                        OR entry."MediaId"::text IN (
                            SELECT
                                identity."Value"
                            FROM
                                "WorkExternalIdentities" AS identity
                            WHERE
                                identity."WorkId" = @WorkId
                                AND identity."Namespace" = 'anilist'
                            UNION ALL
                            -- A season none of whose episodes is known here yet.
                            SELECT
                                mapped."Value"
                            FROM
                                "WorkUnits" AS season
                                JOIN "WorkUnitExternalIdentities" AS mapped ON mapped."WorkUnitId" = season."Id" AND mapped."Namespace" = 'anilist'
                            WHERE
                                season."WorkId" = @WorkId
                                AND season."WorkUnitTypeId" = 1
                        )
                    )
                ORDER BY
                    entry."Status" IN ('CURRENT', 'REPEATING') DESC,
                    entry."RemoteUpdatedAt" DESC
                LIMIT 1;
                """;
            sql.Parameters.Add(new AniListChoiceData(profileId, parameters.WorkId, parameters.MediaId));
            return await context.ReadSql.ReadOptionalAsync<WorkAniListEntryData>(sql, ct);
        }

        internal static AniListEntryFields? FieldsOf(string? json) => json is null ? OutsideCalls.IsClosed ? AniListPreview.Fields : null : JsonSerializer.Deserialize<AniListEntryFields>(json);

        internal static AniListOptions? OptionsOf(string? json) => json is null ? OutsideCalls.IsClosed ? AniListPreview.Options : null : JsonSerializer.Deserialize<AniListOptions>(json);

        internal static AniListTypeOptions? ListOf(AniListOptions? options, bool isManga) => isManga ? options?.Manga : options?.Anime;

        // AniList also takes a year or a month alone; a person's day field cannot show it.
        private static string Whole(string day) => day.Length == 10 ? day : "";

        private static AniListEntryDetailsV1? DetailsOf(WorkAniListEntryData entry)
        {
            if (FieldsOf(entry.Fields) is not { } fields)
            {
                return null;
            }

            var own = ListOf(OptionsOf(entry.Options), entry.IsManga);
            return new AniListEntryDetailsV1(Whole(fields.Started), Whole(fields.Finished), fields.Repeats, fields.Notes, fields.IsPrivate,
                [.. (own?.Categories ?? []).Select(name => new AniListCategoryV1(name, fields.Scores.TryGetValue(name, out var score) && score > 0 ? score : null))],
                [.. (own?.Lists ?? []).Select(name => new AniListOwnListV1(name, fields.Lists.Contains(name)))]);
        }

        // Where the profile stands with the title now; the read and the progress it sets answer with it.
        internal static async Task<WorkAniListV1> ReadAsync(LogicContext context, long profileId, WorkAniListParametersV1 parameters, CancellationToken ct)
        {
            var parts = await context.ReadAniListPartsAsync(new AniListWorkPartsData(profileId, parameters.WorkId), ct);
            if (parameters.MediaId is null && parameters.SeasonNumber is { } season && parts.Count > 0)
            {
                // The entry of the season: of two halves the one being followed, else the last one begun.
                var part = parts.Where(one => one.SeasonNumber == season).OrderByDescending(one => one.Status is "CURRENT" or "REPEATING").ThenByDescending(one => one.Status is not null).ThenByDescending(one => one.Progress > 0 ? one.EpisodeOffset : 0).FirstOrDefault();
                if (part is null)
                {
                    return new WorkAniListV1(await IsConnectedAsync(context, profileId, ct), false, null, false, 0, null, 0, null) { Parts = parts };
                }

                parameters = new WorkAniListParametersV1(parameters.WorkId, part.MediaId);
            }

            return await ReadChosenAsync(context, profileId, parameters, parts, ct);
        }

        private static async Task<bool> IsConnectedAsync(LogicContext context, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    EXISTS (SELECT 1 FROM "AniListConnections" AS connection WHERE connection."ProfileId" = @ProfileId) AS "IsConnected";
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            return (await context.ReadSql.ReadRequiredAsync<AniListFlagData>(sql, ct)).IsConnected;
        }

        private static async Task<WorkAniListV1> ReadChosenAsync(LogicContext context, long profileId, WorkAniListParametersV1 parameters, IReadOnlyList<WorkAniListPartV1> parts, CancellationToken ct)
        {
            var entry = await ReadEntryAsync(context, profileId, parameters, ct);
            if (entry is null)
            {
                // Not on the list, or no account at all.
                var isConnected = await IsConnectedAsync(context, profileId, ct);
                var title = isConnected ? await context.ReadAniListAddAsync(new AniListChoiceData(profileId, parameters.WorkId, parameters.MediaId), ct) : null;
                return new WorkAniListV1(isConnected, false, null, title?.IsManga ?? false, 0, null, 0, null, null, title?.MediaId) { Parts = parts };
            }

            // What the profile finished here, in a row from the first episode or volume.
            var units = new SqlStatement();
            units.Statement =
                """
                SELECT
                    covered."MediaId",
                    covered."WorkId",
                    covered."WorkUnitId",
                    covered."Number",
                    coalesce(progress."IsCompleted", FALSE) AS "IsCompleted",
                    progress."CompletedAt",
                    entry."IsManga" AS "IsVolume"
                FROM
                    "AniListEntryUnits" AS covered
                    JOIN "AniListEntries" AS entry ON entry."ProfileId" = covered."ProfileId" AND entry."MediaId" = covered."MediaId"
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = covered."WorkUnitId"
                    LEFT JOIN "MediaProgress" AS progress ON progress."ProfileId" = covered."ProfileId"
                        AND progress."WorkId" = covered."WorkId"
                        AND progress."WorkUnitId" IS NOT DISTINCT FROM covered."WorkUnitId"
                WHERE
                    covered."ProfileId" = @ProfileId
                    AND covered."MediaId" = @MediaId
                    AND (
                        unit."Id" IS NULL
                        OR unit."ReleasedOn" IS NULL
                        OR unit."ReleasedOn" <= current_date
                        OR EXISTS (SELECT 1 FROM "MediaAssets" AS asset WHERE asset."WorkUnitId" = unit."Id")
                    )
                ORDER BY
                    covered."Number";
                """;
            units.Parameters.Add(new ProfileParameters(profileId));
            units.Parameters.Add(new AniListMediaData(entry.MediaId));
            var covered = await context.ReadSql.ReadListAsync<AniListUnitData>(units, ct);
            var local = AniListSyncRules.FinishedInARow(covered);
            var remote = entry.IsManga ? entry.ProgressVolumes : entry.Progress;
            var total = entry.IsManga ? entry.TotalVolumes : entry.TotalCount;

            // A title without a unit here has nothing to compare.
            if (covered.Count == 0)
            {
                return new WorkAniListV1(true, true, entry.Status, entry.IsManga, remote, total, 0, null, null, entry.MediaId, entry.Score, entry.SyncedAt) { ScoreFormat = OptionsOf(entry.Options)?.ScoreFormat, Details = DetailsOf(entry), Parts = parts };
            }

            var state = AniListSyncRules.StateOf(entry.Status, remote, total, local);
            return new WorkAniListV1(true, true, entry.Status, entry.IsManga, remote, total, local, state,
                AniListSyncRules.ProblemOf(state, entry.IsPushEnabled, entry.IsExpired, entry.FailureCode, entry.LastError), entry.MediaId, entry.Score, entry.SyncedAt) { ScoreFormat = OptionsOf(entry.Options)?.ScoreFormat, Details = DetailsOf(entry), Parts = parts };
        }
    }

    // A person sets "seen up to episode or volume N" for a title: AniList takes it first and at once, then Jularr follows in one batch (units up to N watched, later ones unwatched).
    // A refusal by AniList leaves Jularr as it was; no transaction is held open while AniList answers.
    [ServiceEndpoint("POST", "/api/v1/works/{workId:long}/anilist/progress")]
    public sealed class SetWorkAniListProgressV1 : UserService<WorkAniListParametersV1, SetWorkAniListProgressDataV1>
    {
        private readonly AniListAccounts _accounts;

        internal SetWorkAniListProgressV1(AniListAccounts accounts)
        {
            _accounts = accounts;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkAniListV1>()];
        protected override ModuleRequirement GetInstanceModules(WorkAniListParametersV1 parameters) => ModuleRequirement.All("Library", "AniList");
        protected override ServicePermission GetPermission(WorkAniListParametersV1 parameters, Type resultType) => new("profile.self.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var profileId = Auth.ProfileId!.Value;
            var entry = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.RequireAniListWorkAsync(new ProfileParameters(profileId), Parameters.WorkId, ct);
                return await ReadWorkAniListV1.ReadEntryAsync(ctx, profileId, Parameters, ct);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly) ?? throw new KeyNotFoundException("The title is not on the AniList list.");
            var push = AniListSyncRules.PlanSet(entry, Data.Progress);
            var saved = await _accounts.SetProgressAsync(Context, profileId, push, CancellationToken);
            await ApplyAsync(Context, profileId, entry.MediaId, push.Progress, new AniListSetData(profileId, entry.MediaId, saved.Progress, saved.ProgressVolumes, AniListSyncRules.StatusAfter(entry.Status, push), saved.UpdatedAt.UtcDateTime, "[]"), CancellationToken);
            return await Context.ExecuteBatchAsync((ctx, ct) => ReadWorkAniListV1.ReadAsync(ctx, profileId, Parameters, ct), CancellationToken, mode: SqlAccessMode.ReadOnly);
        }

        // The same number becomes true here: what comes before it is watched, what comes after it no longer.
        internal static async Task ApplyAsync(LogicContext context, long profileId, int mediaId, int progress, AniListSetData set, CancellationToken cancellationToken)
        {
            var ids = JsonSerializer.Serialize(new[] { mediaId });
            var units = await context.ExecuteBatchAsync((ctx, ct) => ctx.ReadAniListUnitsAsync(new AniListUnitsReadData(profileId, ids), ct), cancellationToken, mode: SqlAccessMode.ReadOnly);
            var watched = JsonSerializer.Serialize(units.Where(unit => !unit.IsCompleted && unit.Number <= progress).Select(unit => new { unit.WorkId, unit.WorkUnitId, unit.IsVolume }));
            var undone = JsonSerializer.Serialize(units.Where(unit => unit.IsCompleted && unit.Number > progress).Select(unit => new { unit.WorkId, unit.WorkUnitId }));
            await context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.ApplyAniListImportAsync(new AniListImportData(profileId, watched, ids), ct);
                await ctx.SetAniListProgressAsync(new AniListSetData(profileId, mediaId, set.Progress, set.ProgressVolumes, set.Status, set.UpdatedAt, undone), ct);
                return true;
            }, cancellationToken);
        }
    }

    // A person's own change of a title's entry, written to AniList at once and then here; a title that is not on the list is put on it. AniList refuses or is down: nothing changes.
    [ServiceEndpoint("POST", "/api/v1/works/{workId:long}/anilist/entry")]
    public sealed class SaveWorkAniListEntryV1 : UserService<WorkAniListParametersV1, SaveWorkAniListEntryDataV1>
    {
        private readonly AniListAccounts _accounts;
        private readonly TimeProvider _time;

        internal SaveWorkAniListEntryV1(AniListAccounts accounts, TimeProvider time)
        {
            _accounts = accounts;
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkAniListV1>()];
        protected override ModuleRequirement GetInstanceModules(WorkAniListParametersV1 parameters) => ModuleRequirement.All("Library", "AniList");
        protected override ServicePermission GetPermission(WorkAniListParametersV1 parameters, Type resultType) => new("profile.self.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var profileId = Auth.ProfileId!.Value;
            var profile = new ProfileParameters(profileId);
            var (entry, title) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.RequireAniListWorkAsync(profile, Parameters.WorkId, ct);
                var listed = await ReadWorkAniListV1.ReadEntryAsync(ctx, profileId, Parameters, ct);
                return (listed, listed is null ? await ctx.ReadAniListAddAsync(new AniListChoiceData(profileId, Parameters.WorkId, Parameters.MediaId), ct) : null);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);
            if (entry is null && title is null)
            {
                throw new KeyNotFoundException("AniList does not know the title.");
            }

            var isManga = entry?.IsManga ?? title!.IsManga;
            var options = ReadWorkAniListV1.ListOf(ReadWorkAniListV1.OptionsOf(entry is null ? title!.Options : entry.Options), isManga);
            var fields = entry is null ? null : ReadWorkAniListV1.FieldsOf(entry.Fields);
            var change = entry is null ? AniListSyncRules.PlanAdd(title!, options, Data)
                : AniListSyncRules.PlanEdit(entry, fields, options, Data, DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime));
            if (!change.IsEmpty)
            {
                var saved = await _accounts.SaveEntryAsync(Context, profileId, change, entry, fields, options, CancellationToken);
                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await ctx.SaveAniListEntriesAsync(new AniListEntriesSaveData(profileId, AniListAccounts.Rows([saved]), isWhole: false), ct);
                    return true;
                }, CancellationToken);
                if (change.Progress is not null)
                {
                    await SetWorkAniListProgressV1.ApplyAsync(Context, profileId, saved.MediaId, isManga ? saved.ProgressVolumes : saved.Progress,
                        new AniListSetData(profileId, saved.MediaId, saved.Progress, saved.ProgressVolumes, saved.Status, saved.UpdatedAt.UtcDateTime, "[]"), CancellationToken);
                }
            }

            return await Context.ExecuteBatchAsync((ctx, ct) => ReadWorkAniListV1.ReadAsync(ctx, profileId, Parameters, ct), CancellationToken, mode: SqlAccessMode.ReadOnly);
        }
    }

    // The title leaves the person's AniList list; what they watched or read here stays.
    [ServiceEndpoint("POST", "/api/v1/works/{workId:long}/anilist/remove")]
    public sealed class DeleteWorkAniListEntryV1 : UserService<WorkAniListParametersV1, NoData>
    {
        private readonly AniListAccounts _accounts;

        internal DeleteWorkAniListEntryV1(AniListAccounts accounts)
        {
            _accounts = accounts;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(WorkAniListParametersV1 parameters) => ModuleRequirement.All("Library", "AniList");
        protected override ServicePermission GetPermission(WorkAniListParametersV1 parameters, Type resultType) => new("profile.self.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var profileId = Auth.ProfileId!.Value;
            var entry = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.RequireAniListWorkAsync(new ProfileParameters(profileId), Parameters.WorkId, ct);
                return await ReadWorkAniListV1.ReadEntryAsync(ctx, profileId, Parameters, ct);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly) ?? throw new KeyNotFoundException("The title is not on the AniList list.");
            await _accounts.DeleteEntryAsync(Context, profileId, entry.ListEntryId, CancellationToken);
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.DeleteAniListEntryAsync(new AniListProfileData(profileId), new AniListMediaData(entry.MediaId), ct);
                return true;
            }, CancellationToken);
            return new UpdateResult(true);
        }
    }

    // How many entries of the profile's list sit in each status.
    [ServiceEndpoint("GET", "/api/v1/anilist/lists")]
    public sealed class ReadAniListListsV1 : UserService<AniListParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<AniListStatusCountV1>>()];
        protected override ModuleRequirement GetInstanceModules(AniListParametersV1 parameters) => ModuleRequirement.All("Library", "AniList");
        protected override ServicePermission GetPermission(AniListParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    entry."Status",
                    count(*)::integer AS "Count"
                FROM
                    "AniListEntries" AS entry
                WHERE
                    entry."ProfileId" = @ProfileId
                GROUP BY
                    entry."Status";
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<AniListStatusCountV1>(await Context.ReadSql.ReadListAsync<AniListStatusCountV1>(sql, CancellationToken));
        }
    }

    // One page of the profile's list in one status, the entries of a library title with its Work.
    [ServiceEndpoint("GET", "/api/v1/anilist/lists/{status}")]
    public sealed class ReadAniListEntriesV1 : UserService<AniListEntriesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<AniListEntryV1>>()];
        protected override ModuleRequirement GetInstanceModules(AniListEntriesParametersV1 parameters) => ModuleRequirement.All("Library", "AniList");
        protected override ServicePermission GetPermission(AniListEntriesParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(AniListEntriesParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    entry."MediaId",
                    coalesce(covered."WorkId", linked."WorkId") AS "WorkId",
                    covered."WorkId" IS NOT NULL AS "IsInLibrary",
                    entry."Title",
                    entry."CoverUrl",
                    entry."IsManga",
                    entry."Status",
                    entry."Progress",
                    entry."TotalCount" AS "Total"
                FROM
                    (
                        SELECT
                            page."ProfileId",
                            page."MediaId",
                            page."Title",
                            page."CoverUrl",
                            page."IsManga",
                            page."Status",
                            page."Progress",
                            page."TotalCount",
                            page."RemoteUpdatedAt"
                        FROM
                            "AniListEntries" AS page
                        WHERE
                            page."ProfileId" = @ProfileId
                            AND page."Status" = @Status
                        ORDER BY
                            page."RemoteUpdatedAt" DESC,
                            page."MediaId"
                        LIMIT @PageSize
                        OFFSET @Offset
                    ) AS entry
                    -- The profile's view of the Works is checked for the few Works found, never built for every Work (OFFSET 0 keeps it parameterized).
                    CROSS JOIN LATERAL (
                        SELECT
                            min(unit."WorkId") AS "WorkId"
                        FROM
                            "AniListEntryUnits" AS unit
                        WHERE
                            unit."ProfileId" = entry."ProfileId"
                            AND unit."MediaId" = entry."MediaId"
                            AND EXISTS (
                                SELECT
                                    1
                                FROM
                                    "ProfileWorks" AS visible
                                WHERE
                                    visible."ProfileId" = unit."ProfileId"
                                    AND visible."WorkId" = unit."WorkId"
                                OFFSET 0
                            )
                    ) AS covered
                    LEFT JOIN LATERAL (
                        SELECT
                            min(identity."WorkId") AS "WorkId"
                        FROM
                            "WorkExternalIdentities" AS identity
                        WHERE
                            covered."WorkId" IS NULL
                            AND identity."Namespace" = 'anilist'
                            AND identity."Value" = entry."MediaId"::text
                            AND EXISTS (
                                SELECT
                                    1
                                FROM
                                    "ProfileWorks" AS visible
                                WHERE
                                    visible."ProfileId" = entry."ProfileId"
                                    AND visible."WorkId" = identity."WorkId"
                                OFFSET 0
                            )
                    ) AS linked ON TRUE
                ORDER BY
                    entry."RemoteUpdatedAt" DESC,
                    entry."MediaId";
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Parameters.Add(new AniListStatusData(Parameters.Status));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<AniListEntryV1>(sql, CancellationToken);
        }
    }
}
