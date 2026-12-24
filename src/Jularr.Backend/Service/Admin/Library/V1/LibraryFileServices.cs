using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Operation;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Operation;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Options;
using OperationKind = Jularr.Backend.Data.Enums.Operation.OperationType;

namespace Jularr.Backend.Service.Admin.Library.V1
{
    [ServiceEndpoint("GET", "/api/v1/admin/library/files")]
    public sealed class ReadLibraryFilesV1 : AdminService<ReadLibraryFilesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<LibraryFileDetailsV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadLibraryFilesParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadLibraryFilesParametersV1 parameters, Type resultType) => new("media.read");
        protected override PageRequest GetPageRequest(ReadLibraryFilesParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // Subtitles follow their media file.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    file."LibraryRootId",
                    root."Name" AS "LibraryRootName",
                    root."MediaTypeId",
                    root."MediaSubtypeId",
                    file."RelativePath",
                    file."SizeBytes",
                    file."MissingSince",
                    file."MediaAssetId",
                    work."Id" AS "WorkId",
                    work."CanonicalTitle" AS "WorkTitle",
                    (SELECT rom."Name" FROM "GameRoms" AS rom WHERE rom."Sha1" = file."Sha1" ORDER BY rom."GameRomCatalogId" LIMIT 1) AS "RomName",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssetSiblings" AS sibling
                            JOIN "StoredFiles" AS present ON present."MediaAssetId" = sibling."SiblingMediaAssetId" AND present."MissingSince" IS NULL AND NOT present."IsSubtitle"
                        WHERE
                            sibling."MediaAssetId" = asset."Id"
                    ) AS "HasOtherVersions",
                    coalesce(asset."IsProtected", FALSE) AS "IsProtected"
                FROM
                    "StoredFiles" AS file
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                    LEFT JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId"
                    LEFT JOIN "Works" AS work ON work."Id" = asset."WorkId"
                WHERE
                    (@LibraryRootId::bigint IS NULL OR file."LibraryRootId" = @LibraryRootId)
                    AND (NOT @OnlyUnmatched OR (file."MediaAssetId" IS NULL AND NOT (root."MediaTypeId" = 7 AND coalesce(file."PartNumber", 1) > 1)))
                    AND NOT file."IsSubtitle"
                    AND (@Presence = 0 OR (@Presence = 1) = (file."MissingSince" IS NULL))
                    AND (cardinality(@LibraryRootIds::bigint[]) = 0 OR file."LibraryRootId" = ANY(@LibraryRootIds::bigint[]))
                    AND (cardinality(@LibraryFileStateTypeIds::smallint[]) = 0
                        OR 1 = ANY(@LibraryFileStateTypeIds::smallint[]) AND file."MissingSince" IS NULL
                        OR 2 = ANY(@LibraryFileStateTypeIds::smallint[]) AND file."MissingSince" IS NOT NULL
                        OR 3 = ANY(@LibraryFileStateTypeIds::smallint[]) AND file."MediaAssetId" IS NULL)
                    AND (@Search::varchar IS NULL OR file."RelativePath" ILIKE '%' || replace(replace(replace(@Search, '\', '\\'), '%', '\%'), '_', '\_') || '%'
                        OR work."CanonicalTitle" ILIKE '%' || replace(replace(replace(@Search, '\', '\\'), '%', '\%'), '_', '\_') || '%')
                ORDER BY
                    file."LibraryRootId",
                    file."RelativePath"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new LibraryFileFilterData(Parameters.LibraryRootId, Parameters.OnlyUnmatched, Parameters.Search, Parameters.Presence, Parameters.LibraryRootIds,
                Parameters.LibraryFileStateTypeIds));
            sql.Page = Page;
            var rows = await Context.ReadSql.ReadPageAsync<LibraryFileRowData>(sql, CancellationToken);

            // Suggest identity from the verified dump, else from the path.
            var paths = rows.Items.ToDictionary(row => row.Id, row => row.RomName is { } rom
                ? new MediaPathInfo(GameRomMatching.Title(rom), null, null, null, null)
                : MediaPathParser.Parse(row.RelativePath, row.MediaTypeId));
            var titles = paths.Values.Select(path => Limit(path.Title).ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToArray();
            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    lower(title."Title") AS "Title",
                    work."MediaTypeId",
                    min(work."Id") AS "WorkId"
                FROM
                    "WorkTitles" AS title
                    JOIN "Works" AS work ON work."Id" = title."WorkId"
                WHERE
                    lower(title."Title") = ANY(@Titles)
                GROUP BY
                    lower(title."Title"),
                    work."MediaTypeId"
                HAVING
                    count(DISTINCT work."Id") = 1;
                """;
            sql.Parameters.Add(new WorkTitleLookupData(titles));
            var matches = titles.Length == 0 ? [] : await Context.ReadSql.ReadListAsync<WorkTitleMatchData>(sql, CancellationToken);

            var items = rows.Items.Select(row =>
            {
                var path = paths[row.Id];
                var title = Limit(path.Title);
                var match = matches.FirstOrDefault(item => item.MediaTypeId == row.MediaTypeId && item.Title == title.ToLowerInvariant());
                return new LibraryFileDetailsV1(row.Id, row.LibraryRootId, row.LibraryRootName, row.MediaTypeId, row.RelativePath, row.SizeBytes, row.MissingSince, row.MediaAssetId,
                    row.WorkId, row.WorkTitle, title, match?.WorkId, path.WorkUnitTypeId, path.UnitNumber, path.ParentUnitNumber, row.HasOtherVersions, row.IsProtected, row.MediaSubtypeId);
            }).ToArray();
            return new PageResult<LibraryFileDetailsV1>(items, Page);
        }

        private static string Limit(string title) => title.Length > 500 ? title[..500] : title;
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/library/files/{storedFileId:long}/assignment")]
    public sealed class AssignLibraryFileV1 : AdminService<StoredFileParametersV1, AssignLibraryFileDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<AssignLibraryFileResultV1>()];
        protected override ModuleRequirement GetInstanceModules(StoredFileParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(StoredFileParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var data = new StoredFileAssignmentData(Parameters.StoredFileId, Data.WorkId, Data.Title, Data.WorkUnitTypeId, Data.UnitNumber, Data.ParentUnitNumber, Data.GamePlatformId,
                true);
            var asset = await Context.AssignStoredFileAsync(data, CancellationToken);
            await Context.QueueGameSetScanAsync(Parameters.StoredFileId, CancellationToken);
            await Context.RequestLibraryRenamePlanAsync(CancellationToken);
            await Context.RecordActivityAsync(new ActivityEventData(ActivityEventType.ManualImport, storedFileId: Parameters.StoredFileId, accountId: Auth.AccountId), CancellationToken);
            return new AssignLibraryFileResultV1(asset.Id);
        }
    }

    // The catalog entry is read from its provider first; the file then joins the Work it becomes.
    [ServiceEndpoint("POST", "/api/v1/admin/library/files/{storedFileId:long}/identification")]
    public sealed class IdentifyLibraryFileV1 : AdminService<StoredFileParametersV1, IdentifyLibraryFileDataV1>
    {
        private readonly MetadataCatalog _catalog;

        internal IdentifyLibraryFileV1(MetadataCatalog catalog)
        {
            _catalog = catalog;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<AssignLibraryFileResultV1>()];
        protected override ModuleRequirement GetInstanceModules(StoredFileParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(StoredFileParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // The library of the file names the catalog.
            var root = await Context.ExecuteBatchAsync((ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        root."MediaTypeId",
                        root."MediaSubtypeId"
                    FROM
                        "StoredFiles" AS file
                        JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                    WHERE
                        file."Id" = @StoredFileId;
                    """;
                sql.Parameters.Add(new StoredFileParameters(Parameters.StoredFileId));
                return ctx.ReadSql.ReadRequiredAsync<StoredFileRootData>(sql, ct);
            }, CancellationToken);
            var workId = await _catalog.ImportAsync(Context, root.MediaTypeId, root.MediaSubtypeId, Data.Namespace, Data.ExternalId, CancellationToken);

            // The file joins the Work.
            var data = new StoredFileAssignmentData(Parameters.StoredFileId, workId, null, Data.WorkUnitTypeId, Data.UnitNumber, Data.ParentUnitNumber, null, true);
            var asset = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var assigned = await ctx.AssignStoredFileAsync(data, ct);
                await ctx.QueueGameSetScanAsync(Parameters.StoredFileId, ct);
                await ctx.RequestLibraryRenamePlanAsync(ct);
                await ctx.RecordActivityAsync(new ActivityEventData(ActivityEventType.ManualImport, storedFileId: Parameters.StoredFileId, accountId: Auth.AccountId), ct);
                return assigned;
            }, CancellationToken);
            return new AssignLibraryFileResultV1(asset.Id);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/library/files/facts")]
    public sealed class UpdateLibraryFileFactsV1 : AdminService<UpdateLibraryFileFactsParametersV1, UpdateLibraryFileFactsDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateLibraryFileFactsResultV1>()];
        protected override ModuleRequirement GetInstanceModules(UpdateLibraryFileFactsParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(UpdateLibraryFileFactsParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            // Quality and languages may be part of a file's name.
            var updated = await Context.UpdateStoredFileFactsAsync(Data, CancellationToken);
            await Context.RequestLibraryRenamePlanAsync(CancellationToken);
            return new UpdateLibraryFileFactsResultV1(updated);
        }
    }

    [ServiceEndpoint("DELETE", "/api/v1/admin/library/files/{storedFileId:long}/assignment")]
    public sealed class UnassignLibraryFileV1 : AdminService<StoredFileParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(StoredFileParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(StoredFileParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnDelete()
        {
            await Context.UnassignStoredFileAsync(new StoredFileParameters(Parameters.StoredFileId), CancellationToken);
            await Context.RequestLibraryRenamePlanAsync(CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/library/roots/{libraryRootId:long}/scans")]
    public sealed class QueueLibraryScanV1 : AdminService<LibraryRootParametersV1, NoData>
    {
        private readonly WorkSignals _signals;

        internal QueueLibraryScanV1(WorkSignals signals)
        {
            _signals = signals;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<QueueLibraryScanResultV1>()];
        protected override ModuleRequirement GetInstanceModules(LibraryRootParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(LibraryRootParametersV1 parameters, Type resultType) => new("storage.update");

        protected override async Task<IServiceOutput> OnCreate()
        {
            // The background worker performs storage I/O.
            var data = new OperationCreationData(OperationKind.LibraryScan, Parameters.LibraryRootId, Auth.AccountId);
            return new QueueLibraryScanResultV1(await Context.QueueLibraryScanAsync(data, CancellationToken));
        }

        protected override void OnCommitted() => _signals.Scans.Notify();
    }

    [ServiceEndpoint("GET", "/api/v1/admin/library/renames")]
    public sealed class ReadLibraryRenamesV1 : AdminService<ReadLibraryRenamesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<LibraryRenamePlanV1>()];
        protected override ModuleRequirement GetInstanceModules(ReadLibraryRenamesParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadLibraryRenamesParametersV1 parameters, Type resultType) => new("storage.read");
        protected override PageRequest GetPageRequest(ReadLibraryRenamesParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // The plan of all libraries is the one the worker kept (one page of it, with its time); before its first build it is empty and has no time.
            if (Parameters.WorkId is null)
            {
                var (plan, page) = await Context.ReadLibraryRenamePlanPageAsync(Page, CancellationToken);
                return new LibraryRenamePlanV1(new BaseDataList<LibraryRenameV1>(page.Items), plan?.Fingerprint ?? LibraryRenameLogic.Fingerprint([]), plan?.RenameCount ?? 0, plan?.BuiltAt);
            }

            // One title's part is planned now; the whole plan is fingerprinted, one page is shown.
            var renames = LibraryRenameLogic.PlanFor(await Context.ReadLibraryRenameFilesAsync(Parameters.WorkId, CancellationToken), await Context.ReadNamingPatternsAsync(CancellationToken), Parameters.WorkId);
            var items = renames.Skip((Page.Page - 1) * Page.PageSize).Take(Page.PageSize)
                .Select(rename => new LibraryRenameV1(rename.StoredFileId, rename.LibraryRootName, rename.RelativePath, rename.TargetPath));
            return new LibraryRenamePlanV1(new BaseDataList<LibraryRenameV1>(items), LibraryRenameLogic.Fingerprint(renames), renames.Count);
        }
    }

    // The Owner asks for the plan of all libraries as the files are now; the tab shows it at once.
    [ServiceEndpoint("POST", "/api/v1/admin/library/renames/plan")]
    public sealed class BuildLibraryRenamePlanV1 : AdminService<LibraryRenamesParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<LibraryRenamePlanBuiltV1>()];
        protected override ModuleRequirement GetInstanceModules(LibraryRenamesParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(LibraryRenamesParametersV1 parameters, Type resultType) => new("storage.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var plan = await Context.ExecuteBatchAsync((ctx, ct) => ctx.PlanLibraryRenamesAsync(ct), CancellationToken, mode: SqlAccessMode.ReadOnly);
            await Context.ExecuteBatchAsync((ctx, ct) => ctx.SaveLibraryRenamePlanAsync(plan, ct), CancellationToken);
            return new LibraryRenamePlanBuiltV1(plan.BuiltAt, plan.Renames.Count);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/library/renames")]
    public sealed class ApplyLibraryRenamesV1 : AdminService<LibraryRenamesParametersV1, ApplyLibraryRenamesDataV1>
    {
        private readonly StorageAccess _storage;

        internal ApplyLibraryRenamesV1(StorageAccess storage)
        {
            _storage = storage;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<ApplyLibraryRenamesResultV1>()];
        protected override ModuleRequirement GetInstanceModules(LibraryRenamesParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(LibraryRenamesParametersV1 parameters, Type resultType) => new("storage.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var (whole, planned, roots) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                // The plan of all libraries is planned anew as it is kept, so it replaces the kept one once the files have moved.
                var whole = Data.WorkId is null ? await ctx.PlanLibraryRenamesAsync(ct) : null;
                var plan = whole?.Renames ?? LibraryRenameLogic.PlanFor(await ctx.ReadLibraryRenameFilesAsync(Data.WorkId, ct), await ctx.ReadNamingPatternsAsync(ct), Data.WorkId);
                var locations = new List<LibraryRootLocationData>();
                foreach (var rootId in plan.Select(rename => rename.LibraryRootId).Distinct())
                {
                    if (await ctx.ReadLibraryRootLocationAsync(new LibraryRootParameters(rootId), ct) is { } location)
                    {
                        locations.Add(location);
                    }
                }

                return (whole, plan, locations);
            }, CancellationToken);
            if (LibraryRenameLogic.Fingerprint(planned) != Data.Fingerprint)
            {
                // The tab showed an older plan: it now shows this one.
                if (whole is not null)
                {
                    await Context.ExecuteBatchAsync((ctx, ct) => ctx.SaveLibraryRenamePlanAsync(whole, ct), CancellationToken);
                }

                throw new DataValidationException(nameof(ApplyLibraryRenamesDataV1.Fingerprint), "library_rename_changed");
            }

            // The fingerprint was checked against the whole plan; the unticked files are then left out of what moves.
            var left = Data.ExcludedStoredFileIds?.ToHashSet();
            IReadOnlyList<LibraryRenameData> renames = left is { Count: > 0 } ? planned.Where(rename => !left.Contains(rename.StoredFileId)).ToList() : planned;

            var renamed = 0;
            var folders = new List<(StorageFiles Files, string Root, string Folder)>();
            foreach (var root in roots)
            {
                if (await OpenAsync(root) is not { } files)
                {
                    continue;
                }

                // The media file moves first; its subtitles only follow it.
                foreach (var group in renames.Where(rename => rename.LibraryRootId == root.Id).GroupBy(rename => rename.MediaStoredFileId))
                {
                    foreach (var rename in group)
                    {
                        if (!await MoveAsync(files, root.RelativePath, rename, folders))
                        {
                            break;
                        }

                        renamed++;
                    }
                }
            }

            // Folders a rename emptied or created in vain go, never the library root.
            foreach (var (files, root, folder) in folders.OrderByDescending(item => item.Folder.Length))
            {
                try
                {
                    await files.DeleteEmptyFoldersAsync(folder, root, CancellationToken);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NasMountException)
                {
                    // Left for the next rename.
                }
            }

            // The moved files change the plan of all libraries: the whole one is planned again at once, a title's part asks the worker for it.
            if (whole is not null)
            {
                var plan = await Context.ExecuteBatchAsync((ctx, ct) => ctx.PlanLibraryRenamesAsync(ct), CancellationToken.None, mode: SqlAccessMode.ReadOnly);
                await Context.ExecuteBatchAsync((ctx, ct) => ctx.SaveLibraryRenamePlanAsync(plan, ct), CancellationToken.None);
            }
            else if (renamed > 0)
            {
                await Context.ExecuteBatchAsync((ctx, ct) => ctx.RequestLibraryRenamePlanAsync(ct), CancellationToken.None);
            }

            return new ApplyLibraryRenamesResultV1(renamed, renames.Count - renamed);
        }

        // The library's connection; null while it cannot be reached.
        private async Task<StorageFiles?> OpenAsync(LibraryRootLocationData root)
        {
            try
            {
                var mount = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadStorageMountAsync(root.StorageMountId, ct), CancellationToken);
                var files = _storage.Open(mount);
                return await files.GetAsync(root.RelativePath, CancellationToken) is { IsDirectory: true } ? files : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NasMountException)
            {
                return null;
            }
        }

        // Move first, then record; a file whose record fails moves back.
        private async Task<bool> MoveAsync(StorageFiles files, string root, LibraryRenameData rename, List<(StorageFiles Files, string Root, string Folder)> folders)
        {
            var source = StoragePath.Combine(root, rename.RelativePath);
            var destination = StoragePath.Combine(root, rename.TargetPath);
            try
            {
                folders.Add((files, root, StoragePath.Parent(source)));
                folders.Add((files, root, StoragePath.Parent(destination)));
                if (!await files.MoveAsync(source, destination, CancellationToken))
                {
                    return false;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NasMountException)
            {
                return false;
            }

            // A moved file is recorded even when the request ends meanwhile.
            bool recorded;
            try
            {
                recorded = await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    // The history names the media file's old place; its subtitles follow it silently.
                    var renamed = await ctx.RenameStoredFileAsync(rename, ct);
                    if (renamed && rename.StoredFileId == rename.MediaStoredFileId)
                    {
                        await ctx.RecordActivityAsync(new ActivityEventData(ActivityEventType.FileRenamed, storedFileId: rename.StoredFileId, accountId: Auth.AccountId,
                            previousPath: rename.RelativePath), ct);
                    }

                    return renamed;
                }, CancellationToken.None);
            }
            catch
            {
                await files.MoveAsync(destination, source, CancellationToken.None);
                throw;
            }

            if (!recorded)
            {
                await files.MoveAsync(destination, source, CancellationToken.None);
            }

            return recorded;
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/library/naming")]
    public sealed class ReadNamingPatternsV1 : AdminService<ReadNamingPatternsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<NamingPatternV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadNamingPatternsParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadNamingPatternsParametersV1 parameters, Type resultType) => new("storage.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    pattern."MediaTypeId",
                    pattern."MediaSubtypeId",
                    pattern."Pattern",
                    pattern."DailyFile",
                    pattern."Version"
                FROM
                    "NamingPatterns" AS pattern
                ORDER BY
                    pattern."MediaTypeId",
                    pattern."MediaSubtypeId" NULLS FIRST;
                """;
            var rules = (await Context.ReadNamingSettingsAsync(CancellationToken)).ToDictionary(settings => settings.MediaTypeId,
                settings => new NamingRules(settings.ReplacesIllegalCharacters, settings.ColonReplacementId, settings.CustomColonReplacement, settings.SpecialsFolder, settings.RenamesFiles, settings.MultiEpisodeStyleId));
            return new BaseDataList<NamingPatternV1>([.. (await Context.ReadSql.ReadListAsync<NamingPatternSaveData>(sql, CancellationToken)).Select(row =>
            {
                var (folder, file) = NamingPattern.Split(row.Pattern);
                return new NamingPatternV1(row.MediaTypeId, row.MediaSubtypeId, folder, file, NamingPattern.Example(row.MediaTypeId, row.Pattern, row.MediaSubtypeId, rules: rules.GetValueOrDefault(row.MediaTypeId)), row.Version, row.DailyFile);
            })]);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/library/naming/preview")]
    public sealed class ReadNamingPreviewV1 : AdminService<NamingPreviewParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<NamingPreviewV1>()];
        protected override ModuleRequirement GetInstanceModules(NamingPreviewParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(NamingPreviewParametersV1 parameters, Type resultType) => new("storage.read");

        // The same rules as the save, so a pattern that shows an example is one that saves.
        protected override Task<IServiceOutput> OnRead()
        {
            var folder = string.IsNullOrEmpty(Parameters.SeasonFolder) ? Parameters.Folder : NamingPattern.Join(Parameters.Folder, Parameters.SeasonFolder);
            var pattern = NamingPattern.Join(folder, Parameters.File);
            var rules = new NamingRules(Parameters.ReplacesIllegalCharacters, Parameters.ColonReplacementId, Parameters.CustomColonReplacement, Parameters.SpecialsFolder,
                Parameters.RenamesFiles, Parameters.MultiEpisodeStyleId);
            try
            {
                NamingPattern.Validate(Parameters.MediaTypeId, pattern, nameof(Parameters.File));
                NamingPattern.ValidateRules(rules);
                NamingPattern.ValidateDaily(Parameters.MediaTypeId, Parameters.MediaSubtypeId, folder, Parameters.DailyFile, nameof(Parameters.DailyFile));
            }
            catch (DataValidationException exception)
            {
                return Task.FromResult<IServiceOutput>(new NamingPreviewV1(null, exception.Code));
            }

            var series = Parameters.MediaTypeId == MediaType.Series;
            return Task.FromResult<IServiceOutput>(new NamingPreviewV1(NamingPattern.Example(Parameters.MediaTypeId, pattern, Parameters.MediaSubtypeId, rules: rules), null,
                series ? NamingPattern.Example(MediaType.Series, pattern, Parameters.MediaSubtypeId, multiple: true, rules: rules) : null,
                series && Parameters.DailyFile is { } dailyFile ? NamingPattern.Example(MediaType.Series, NamingPattern.Join(folder, dailyFile), rules: rules) : null,
                series ? NamingPattern.Example(MediaType.Series, pattern, Parameters.MediaSubtypeId, rules: rules, specials: true) : null));
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/library/naming/{mediaTypeId}")]
    public sealed class UpdateNamingPatternV1 : AdminService<NamingPatternParametersV1, UpdateNamingPatternDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(NamingPatternParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(NamingPatternParametersV1 parameters, Type resultType) => new("storage.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.SaveNamingPatternAsync(new NamingPatternSaveData(Parameters.MediaTypeId, null, NamingPattern.Join(string.IsNullOrEmpty(Data.SeasonFolder) ? Data.Folder : NamingPattern.Join(Data.Folder, Data.SeasonFolder), Data.File), Data.Version, Data.DailyFile), CancellationToken);
            await Context.RequestLibraryRenamePlanAsync(CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/library/naming/{mediaTypeId}/{mediaSubtypeId}")]
    public sealed class UpdateNamingSubtypePatternV1 : AdminService<NamingSubtypePatternParametersV1, UpdateNamingPatternDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(NamingSubtypePatternParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(NamingSubtypePatternParametersV1 parameters, Type resultType) => new("storage.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.SaveNamingPatternAsync(new NamingPatternSaveData(Parameters.MediaTypeId, Parameters.MediaSubtypeId, NamingPattern.Join(string.IsNullOrEmpty(Data.SeasonFolder) ? Data.Folder : NamingPattern.Join(Data.Folder, Data.SeasonFolder), Data.File), Data.Version, Data.DailyFile), CancellationToken);
            await Context.RequestLibraryRenamePlanAsync(CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/library/naming/settings")]
    public sealed class ReadNamingSettingsV1 : AdminService<ReadNamingSettingsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<NamingSettingsV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadNamingSettingsParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadNamingSettingsParametersV1 parameters, Type resultType) => new("storage.read");

        protected override async Task<IServiceOutput> OnRead() => new BaseDataList<NamingSettingsV1>([.. (await Context.ReadNamingSettingsAsync(CancellationToken)).Select(settings =>
            new NamingSettingsV1(settings.MediaTypeId, settings.ReplacesIllegalCharacters, settings.ColonReplacementId, settings.CustomColonReplacement, settings.SpecialsFolder, settings.Version, settings.RenamesFiles, settings.MultiEpisodeStyleId))]);
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/library/naming/{mediaTypeId}/settings")]
    public sealed class UpdateNamingSettingsV1 : AdminService<NamingSettingsParametersV1, UpdateNamingSettingsDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(NamingSettingsParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(NamingSettingsParametersV1 parameters, Type resultType) => new("storage.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.SaveNamingSettingsAsync(new NamingSettingsData(Parameters.MediaTypeId, Data.ReplacesIllegalCharacters, Data.ColonReplacementId, Data.CustomColonReplacement,
                Data.SpecialsFolder, Data.Version, Data.RenamesFiles, Data.MultiEpisodeStyleId), CancellationToken);
            await Context.RequestLibraryRenamePlanAsync(CancellationToken);
            return new UpdateResult(true);
        }
    }
}
