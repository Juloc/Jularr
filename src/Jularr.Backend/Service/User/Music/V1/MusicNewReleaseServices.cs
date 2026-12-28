using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Music.V1
{
    // The profile's proposals, newest release first: without what the library has meanwhile, what the profile requested and what it put away.
    [ServiceEndpoint("GET", "/api/v1/music/new-releases")]
    public sealed class ReadMusicNewReleasesV1 : UserService<MusicFollowPageParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<MusicNewReleaseV1>>()];
        protected override ModuleRequirement GetInstanceModules(MusicFollowPageParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicFollowPageParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(MusicFollowPageParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    item."Id",
                    item."PersonId",
                    person."Name" AS "ArtistName",
                    release."ReleaseGroupId",
                    release."Title",
                    release."AlbumKindId",
                    release."SecondaryKindIds",
                    release."FirstReleaseDate",
                    (
                        SELECT
                            known."WorkId"
                        FROM
                            "WorkExternalIdentities" AS known
                            JOIN "ProfileWorks" AS shown ON shown."WorkId" = known."WorkId" AND shown."ProfileId" = @ProfileId AND shown."MediaTypeId" = 6
                        WHERE
                            known."Namespace" = 'musicbrainz'
                            AND known."Value" = release."ReleaseGroupId"
                        LIMIT 1
                    ) AS "WorkId",
                    '/api/v1/music/artists/' || item."PersonId" || '/missing/' || release."ReleaseGroupId" || '/cover' AS "CoverUrl",
                    item."ProposedAt"
                FROM
                    "FollowedReleases" AS item
                    JOIN "MusicArtistReleases" AS release ON release."PersonId" = item."PersonId" AND release."ReleaseGroupId" = item."ReleaseKey"
                    JOIN "People" AS person ON person."Id" = item."PersonId"
                WHERE
                    item."ProfileId" = @ProfileId
                    AND item."PersonRoleId" = 9
                    AND item."DismissedAt" IS NULL
                    AND {{FollowedReleaseLogic.Open("@ProfileId")}}
                ORDER BY
                    release."FirstReleaseDate" DESC,
                    item."Id" DESC
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<MusicNewReleaseV1>(sql, CancellationToken);
        }
    }

    // Puts a proposal away for good.
    [ServiceEndpoint("DELETE", "/api/v1/music/new-releases/{releaseId:long}")]
    public sealed class DismissMusicNewReleaseV1 : UserService<MusicNewReleaseParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MusicNewReleaseParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicNewReleaseParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnDelete()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "FollowedReleases" AS item
                SET
                    "DismissedAt" = COALESCE(item."DismissedAt", now())
                WHERE
                    item."Id" = @ReleaseId
                    AND item."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(new FollowedReleaseKeyData(Auth.ProfileId!.Value, Parameters.ReleaseId));
            if (await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken) == 0)
            {
                throw new KeyNotFoundException("The release was not found.");
            }

            return new UpdateResult(true);
        }
    }
}
