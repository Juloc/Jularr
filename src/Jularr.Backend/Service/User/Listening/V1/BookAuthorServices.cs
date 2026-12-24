using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Dnb;
using Jularr.Integrations.Logic.Dnb;

namespace Jularr.Backend.Service.User.Listening.V1
{
    // Following book authors for their new audiobooks, per profile (docs/plans/audiobooks.md). Following only proposes; a proposed title can be requested.
    internal static class BookAuthorProvider
    {
        public static async Task<T> AskAsync<T>(Func<Task<T>> ask)
        {
            try
            {
                return await ask();
            }
            catch (DnbException exception)
            {
                throw exception.Failure == DnbFailure.NotFound
                    ? new KeyNotFoundException("The author was not found.")
                    : new ServiceUnavailableException("metadata_unavailable", exception);
            }
        }
    }

    // The authors the DNB knows by this name.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/author-sources")]
    public sealed class SearchAuthorSourcesV1 : UserService<AuthorSourceParametersV1>
    {
        private readonly DnbClient _dnb;

        internal SearchAuthorSourcesV1(DnbClient dnb)
        {
            _dnb = dnb;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<AuthorSourceV1>>()];
        protected override ModuleRequirement GetInstanceModules(AuthorSourceParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(AuthorSourceParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnRead()
        {
            await Context.EndReadAsync(CancellationToken);
            var found = await BookAuthorProvider.AskAsync(() => _dnb.SearchAuthorsAsync(Parameters.Query, CancellationToken));
            return new BaseDataList<AuthorSourceV1>([.. found.Select(author => new AuthorSourceV1(author.GndId, author.Name, author.LifeDates, author.RecordCount))]);
        }
    }

    // Follows an author, or changes the switch. Of an author not stored yet only the first page is read, for the name; the job reads the titles and is woken for it.
    [ServiceEndpoint("PUT", "/api/v1/audiobooks/author-follows/{authorId}")]
    public sealed class SaveAuthorFollowV1 : UserService<AuthorFollowParametersV1, SaveAuthorFollowDataV1>
    {
        private readonly DnbClient _dnb;
        private readonly WorkerJobs _jobs;

        internal SaveAuthorFollowV1(DnbClient dnb, WorkerJobs jobs)
        {
            _dnb = dnb;
            _jobs = jobs;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AuthorFollowParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(AuthorFollowParametersV1 parameters, Type resultType) => new("profile.requests.update");

        // The DNB is asked before the transaction, and only for an author not stored yet.
        protected override async Task<object?> OnPrepareAsync()
        {
            var known = await Context.ExecuteBatchAsync((ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement = """SELECT author."GndId" FROM "BookAuthors" AS author WHERE author."GndId" = @GndId;""";
                sql.Parameters.Add(new BookAuthorKeyData(Parameters.AuthorId));
                return ctx.ReadSql.ReadListAsync<BookAuthorIdData>(sql, ct);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);
            return known.Count > 0 ? null : await BookAuthorProvider.AskAsync(() => _dnb.ReadAuthorAsync(Parameters.AuthorId, CancellationToken, pages: 1));
        }

        protected override async Task<IServiceOutput> OnUpdate()
        {
            if (Prepared is DnbAuthorRecords found)
            {
                await Context.SaveNewBookAuthorAsync(found, CancellationToken);
            }

            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "BookAuthorFollows" AS follow ("ProfileId", "AuthorId", "AccountId", "IsOwnerSession", "LoadsAtOnceSince")
                SELECT
                    @ProfileId,
                    author."Id",
                    @AccountId,
                    @IsOwnerSession,
                    CASE WHEN @LoadsAtOnce THEN now() END
                FROM
                    "BookAuthors" AS author
                WHERE
                    author."GndId" = @GndId
                ON CONFLICT ("ProfileId", "AuthorId") DO UPDATE SET
                    "AccountId" = excluded."AccountId",
                    "IsOwnerSession" = excluded."IsOwnerSession",
                    "LoadsAtOnceSince" = CASE WHEN @LoadsAtOnce THEN COALESCE(follow."LoadsAtOnceSince", now()) END;
                """;
            sql.Parameters.Add(new BookAuthorFollowData(Auth.ProfileId!.Value, Parameters.AuthorId, Auth.AccountId!.Value, Auth.AccountRoleTypeId == AccountRoleType.Owner,
                Data.LoadsAtOnce));
            await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken);
            return new UpdateResult(true);
        }

        protected override void OnCommitted()
        {
            if (Prepared is not null) _jobs.RequestRun("musicArtists");
        }
    }

    // Ends following; the proposals of this author go with it. Not following is no error.
    [ServiceEndpoint("DELETE", "/api/v1/audiobooks/author-follows/{authorId}")]
    public sealed class DeleteAuthorFollowV1 : UserService<AuthorFollowParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AuthorFollowParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(AuthorFollowParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnDelete()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "BookAuthorFollows" AS follow
                USING
                    "BookAuthors" AS author
                WHERE
                    author."Id" = follow."AuthorId"
                    AND author."GndId" = @GndId
                    AND follow."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(new BookAuthorFollowData(Auth.ProfileId!.Value, Parameters.AuthorId, Auth.AccountId!.Value));
            await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken);
            return new UpdateResult(true);
        }
    }

    // The authors the profile follows, by name.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/author-follows")]
    public sealed class ReadAuthorFollowsV1 : UserService<AuthorPageParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<AuthorFollowV1>>()];
        protected override ModuleRequirement GetInstanceModules(AuthorPageParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(AuthorPageParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(AuthorPageParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    author."GndId" AS "AuthorId",
                    author."Name",
                    author."LifeDates",
                    author."PersonId",
                    follow."LoadsAtOnceSince" IS NOT NULL AS "LoadsAtOnce",
                    follow."FollowedAt"
                FROM
                    "BookAuthorFollows" AS follow
                    JOIN "BookAuthors" AS author ON author."Id" = follow."AuthorId"
                WHERE
                    follow."ProfileId" = @ProfileId
                ORDER BY
                    lower(author."Name"),
                    author."Id"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<AuthorFollowV1>(sql, CancellationToken);
        }
    }

    // The profile's proposals, newest title first, without what was put away.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/new-audiobooks")]
    public sealed class ReadNewAudiobooksV1 : UserService<AuthorPageParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<NewAudiobookV1>>()];
        protected override ModuleRequirement GetInstanceModules(AuthorPageParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(AuthorPageParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(AuthorPageParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    item."Id",
                    author."GndId" AS "AuthorId",
                    author."Name" AS "AuthorName",
                    entry."Title",
                    entry."EditionFormatId" AS "Kind",
                    entry."Narrators",
                    entry."FirstReleaseDate",
                    entry."Isbns",
                    item."ProposedAt",
                    entry."Language",
                    {BookAuthorLogic.InLibrary("@ProfileId", "author", "entry")} AS "IsInLibrary",
                    {BookAuthorLogic.Requested("@ProfileId", "author", "entry")} AS "IsRequested"
                FROM
                    "BookAuthorProposals" AS item
                    JOIN "BookAuthors" AS author ON author."Id" = item."AuthorId"
                    JOIN "BookAuthorEntries" AS entry ON entry."AuthorId" = item."AuthorId" AND entry."EditionFormatId" = item."EditionFormatId" AND entry."Language" = item."Language" AND entry."TitleKey" = item."TitleKey"
                WHERE
                    item."ProfileId" = @ProfileId
                    AND item."DismissedAt" IS NULL
                ORDER BY
                    entry."FirstReleaseDate" DESC,
                    item."Id" DESC
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<NewAudiobookV1>(sql, CancellationToken);
        }
    }

    // Requests the audiobook of a proposed title, as any request of the profile goes: its rights, limit and approval. Asked again, it is the same request.
    [ServiceEndpoint("POST", "/api/v1/audiobooks/new-audiobooks/{id:long}/request")]
    public sealed class RequestNewAudiobookV1 : UserService<NewAudiobookParametersV1, NoData>
    {
        private readonly AcquisitionSearchSignal _searchSignal;
        private bool _newlyApproved;

        internal RequestNewAudiobookV1(AcquisitionSearchSignal searchSignal)
        {
            _searchSignal = searchSignal;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CreateRequestResultV1>()];
        protected override ModuleRequirement GetInstanceModules(NewAudiobookParametersV1 parameters) => ModuleRequirement.All("Library", "Requests");
        protected override ServicePermission GetPermission(NewAudiobookParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var data = new BookAuthorRequestData(Auth.ProfileId!.Value, Parameters.Id, Auth.AccountId!.Value, Auth.AccountRoleTypeId == AccountRoleType.Owner);
            var (request, newlyApproved) = await Context.ExecuteBatchAsync((ctx, ct) => ctx.RequestNewAudiobookAsync(data, ct), CancellationToken);
            _newlyApproved = newlyApproved;
            return new CreateRequestResultV1(request.Id);
        }

        protected override void OnCommitted()
        {
            if (_newlyApproved) _searchSignal.RequestSearch();
        }
    }

    // Puts a proposal away for good.
    [ServiceEndpoint("DELETE", "/api/v1/audiobooks/new-audiobooks/{id:long}")]
    public sealed class DismissNewAudiobookV1 : UserService<NewAudiobookParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(NewAudiobookParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(NewAudiobookParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnDelete()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "BookAuthorProposals" AS item
                SET
                    "DismissedAt" = COALESCE(item."DismissedAt", now())
                WHERE
                    item."Id" = @ProposalId
                    AND item."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(new BookAuthorProposalKeyData(Auth.ProfileId!.Value, Parameters.Id));
            if (await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken) == 0)
            {
                throw new KeyNotFoundException("The audiobook was not found.");
            }

            return new UpdateResult(true);
        }
    }
}
