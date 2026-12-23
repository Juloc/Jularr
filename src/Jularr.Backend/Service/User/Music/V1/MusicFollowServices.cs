using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Music.V1
{
    // Following an artist, per profile (docs/plans/music.md, A2). Only an artist the profile's library shows can be followed; one already followed stays followed.
    [ServiceEndpoint("GET", "/api/v1/music/artists/{personId:long}/follow")]
    public sealed class ReadMusicFollowV1 : UserService<MusicArtistParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<MusicFollowV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicArtistParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicArtistParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                WITH {{MusicArtistSql.Albums}}
                SELECT
                    person."Id" AS "PersonId",
                    follow."ProfileId" IS NOT NULL AS "IsFollowing",
                    follow."LoadsAtOnceSince" IS NOT NULL AS "LoadsAtOnce",
                    COALESCE(follow."IsAlbumIncluded", TRUE) AS "IncludesAlbums",
                    COALESCE(follow."IsEpIncluded", FALSE) AS "IncludesEps",
                    COALESCE(follow."IsSingleIncluded", FALSE) AS "IncludesSingles",
                    COALESCE(follow."IsLiveIncluded", FALSE) AS "IncludesLive",
                    COALESCE(follow."IsCompilationIncluded", FALSE) AS "IncludesCompilations",
                    follow."FollowedAt"
                FROM
                    "People" AS person
                    LEFT JOIN "PersonFollows" AS follow ON follow."PersonId" = person."Id" AND follow."PersonRoleId" = 9 AND follow."ProfileId" = @ProfileId
                WHERE
                    person."Id" = @PersonId
                    AND (follow."ProfileId" IS NOT NULL OR person."Id" IN (SELECT "PersonId" FROM albums));
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return await Context.ReadSql.ReadOptionalAsync<MusicFollowV1>(sql, CancellationToken) ?? throw new KeyNotFoundException("The artist was not found.");
        }
    }

    // Follows, or changes the switches of a follow. It leads to requests, so it needs the right to request.
    [ServiceEndpoint("PUT", "/api/v1/music/artists/{personId:long}/follow")]
    public sealed class SaveMusicFollowV1 : UserService<MusicArtistParametersV1, SaveMusicFollowDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MusicArtistParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicArtistParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                WITH {{MusicArtistSql.Albums}}
                INSERT INTO
                    "PersonFollows" AS follow ("ProfileId", "PersonId", "PersonRoleId", "AccountId", "IsOwnerSession", "LoadsAtOnceSince", "IsAlbumIncluded", "IsEpIncluded",
                        "IsSingleIncluded", "IsLiveIncluded", "IsCompilationIncluded")
                SELECT
                    @ProfileId,
                    person."Id",
                    @PersonRoleId,
                    @AccountId,
                    @IsOwnerSession,
                    CASE WHEN @LoadsAtOnce THEN now() END,
                    @IncludesAlbums,
                    @IncludesEps,
                    @IncludesSingles,
                    @IncludesLive,
                    @IncludesCompilations
                FROM
                    "People" AS person
                WHERE
                    person."Id" = @PersonId
                    AND (
                        person."Id" IN (SELECT "PersonId" FROM albums)
                        OR EXISTS (SELECT 1 FROM "PersonFollows" AS known WHERE known."ProfileId" = @ProfileId AND known."PersonId" = person."Id" AND known."PersonRoleId" = @PersonRoleId)
                    )
                ON CONFLICT ("ProfileId", "PersonId", "PersonRoleId") DO UPDATE SET
                    "AccountId" = excluded."AccountId",
                    "IsOwnerSession" = excluded."IsOwnerSession",
                    "LoadsAtOnceSince" = CASE WHEN @LoadsAtOnce THEN COALESCE(follow."LoadsAtOnceSince", now()) END,
                    "IsAlbumIncluded" = excluded."IsAlbumIncluded",
                    "IsEpIncluded" = excluded."IsEpIncluded",
                    "IsSingleIncluded" = excluded."IsSingleIncluded",
                    "IsLiveIncluded" = excluded."IsLiveIncluded",
                    "IsCompilationIncluded" = excluded."IsCompilationIncluded";
                """;
            sql.Parameters.Add(new PersonFollowData(Auth.ProfileId!.Value, Parameters.PersonId, PersonRole.Artist, Auth.AccountId!.Value,
                Auth.AccountRoleTypeId == AccountRoleType.Owner, Data));
            if (await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken) == 0)
            {
                throw new KeyNotFoundException("The artist was not found.");
            }

            return new UpdateResult(true);
        }
    }

    // Ends following; the proposals of this artist go with it. Not following is no error.
    [ServiceEndpoint("DELETE", "/api/v1/music/artists/{personId:long}/follow")]
    public sealed class DeleteMusicFollowV1 : UserService<MusicArtistParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MusicArtistParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicArtistParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnDelete()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "PersonFollows" AS follow
                WHERE
                    follow."ProfileId" = @ProfileId
                    AND follow."PersonId" = @PersonId
                    AND follow."PersonRoleId" = @PersonRoleId;
                """;
            sql.Parameters.Add(new PersonFollowKeyData(Auth.ProfileId!.Value, Parameters.PersonId, PersonRole.Artist));
            await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken);
            return new UpdateResult(true);
        }
    }

    // The artists the profile follows, by name.
    [ServiceEndpoint("GET", "/api/v1/music/following")]
    public sealed class ReadMusicFollowingV1 : UserService<MusicFollowPageParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<MusicFollowedArtistV1>>()];
        protected override ModuleRequirement GetInstanceModules(MusicFollowPageParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicFollowPageParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(MusicFollowPageParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                WITH {{MusicArtistSql.Albums}}
                SELECT
                    person."Id" AS "PersonId",
                    person."Name",
                    {{MusicArtistSql.PictureUrl}} AS "PictureUrl",
                    follow."LoadsAtOnceSince" IS NOT NULL AS "LoadsAtOnce",
                    follow."IsAlbumIncluded" AS "IncludesAlbums",
                    follow."IsEpIncluded" AS "IncludesEps",
                    follow."IsSingleIncluded" AS "IncludesSingles",
                    follow."IsLiveIncluded" AS "IncludesLive",
                    follow."IsCompilationIncluded" AS "IncludesCompilations",
                    follow."FollowedAt"
                FROM
                    "PersonFollows" AS follow
                    JOIN "People" AS person ON person."Id" = follow."PersonId"
                    LEFT JOIN "MusicArtists" AS artist ON artist."PersonId" = person."Id"
                WHERE
                    follow."ProfileId" = @ProfileId
                    AND follow."PersonRoleId" = 9
                ORDER BY
                    lower(person."Name"),
                    person."Id"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<MusicFollowedArtistV1>(sql, CancellationToken);
        }
    }
}
