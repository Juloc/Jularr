using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Music.V1
{
    // DRAFT: needs a service. The artist page draft's "most played": the artist's songs with a file in the order of the profile's counted plays, five of them. No address; only the draft page reads it.
    public sealed class ReadArtistTopSongsDraftV1 : UserService<MusicArtistParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<SongV1>>()];
        protected override ModuleRequirement GetInstanceModules(MusicArtistParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicArtistParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement = MusicQueueLogic.Songs(
                """
                SELECT
                    unit."Id" AS "WorkUnitId",
                    0::bigint AS "ItemId",
                    row_number() OVER (ORDER BY count(*) DESC, max(play."PlayedAt") DESC, unit."Id") AS "Place"
                FROM
                    "MusicPlays" AS play
                    JOIN "WorkUnits" AS unit ON unit."Id" = play."WorkUnitId"
                    JOIN "ProfileWorks" AS visible ON visible."ProfileId" = @ProfileId AND visible."WorkId" = unit."WorkId" AND NOT visible."IsHidden"
                WHERE
                    play."ProfileId" = @ProfileId
                    AND EXISTS (SELECT 1 FROM "WorkPeople" AS credit WHERE credit."WorkId" = unit."WorkId" AND credit."PersonId" = @PersonId AND credit."PersonRoleId" = 9 AND credit."WorkUnitId" IS NULL)
                    AND EXISTS (SELECT 1 FROM "MediaAssets" AS asset JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL WHERE asset."WorkUnitId" = unit."Id")
                GROUP BY
                    unit."Id"
                ORDER BY
                    "Place"
                LIMIT 5
                """);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Parameters.Add(Parameters);
            var rows = await Context.ReadSql.ReadListAsync<SongRowData>(sql, CancellationToken);
            return new BaseDataList<SongV1>([.. rows.Select(MusicQueueLogic.Song)]);
        }
    }
}
