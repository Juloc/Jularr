using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Integrations.Logic.Media;

namespace Jularr.Backend.Service.User.Music.V1
{
    internal static class MusicLibrarySql
    {
        // The albums the profile's library shows that have a file, not hidden ones. "work" is the Work, "files" its arrival and number of songs.
        public const string Albums =
            """
            "ProfileWorks" AS visible
            JOIN "Works" AS work ON work."Id" = visible."WorkId"
            JOIN LATERAL (
                SELECT
                    min(file."CreatedAt") AS "AddedAt",
                    count(DISTINCT asset."WorkUnitId") FILTER (WHERE asset."MediaAssetTypeId" = 2)::integer AS "SongCount"
                FROM
                    "MediaAssets" AS asset
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                WHERE
                    asset."WorkId" = visible."WorkId"
            ) AS files ON files."AddedAt" IS NOT NULL
            """;

        public const string Visible =
            """
            visible."ProfileId" = @ProfileId
            AND NOT visible."IsHidden"
            AND visible."MediaTypeId" = 6
            """;

        // The artists an album is credited to.
        public const string Credits =
            """
            FROM
                "WorkPeople" AS credit
                JOIN "People" AS person ON person."Id" = credit."PersonId"
            WHERE
                credit."WorkId" = visible."WorkId"
                AND credit."PersonRoleId" = 9
                AND credit."WorkUnitId" IS NULL
                AND credit."WorkEditionId" IS NULL
            """;

        // A text in which % and _ stand for themselves, anywhere in the value and in any case.
        public static string Contains(string value) =>
            value + " ILIKE '%' || replace(replace(replace(@Search, '\\', '\\\\'), '%', '\\%'), '_', '\\_') || '%'";

        // A cover a provider still holds is served through Jularr; the browser never asks a foreign host.
        public static string? Cover(string? url) => url is not null && CoverClient.IsProviderAddress(url) ? CoverPaths.External(url, CoverPaths.ExternalWidths[0]) : url;
    }

    [ServiceEndpoint("GET", "/api/v1/music/albums")]
    public sealed class ReadMusicAlbumsV1 : UserService<ReadMusicAlbumsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<MusicAlbumItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadMusicAlbumsParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadMusicAlbumsParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadMusicAlbumsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // The same order for the page taken inside and for the answer; "album" holds the columns it names.
            var order = Parameters.Order switch
            {
                MusicAlbumOrder.Title => """lower(album."Title"), album."WorkId" """,
                MusicAlbumOrder.Artist => """lower(album."ArtistNames"[1]) NULLS LAST, album."Year" NULLS LAST, lower(album."Title"), album."WorkId" """,
                MusicAlbumOrder.Year => """album."Year" DESC NULLS LAST, lower(album."Title"), album."WorkId" """,
                _ => """album."AddedAt" DESC, album."WorkId" DESC"""
            };
            var search = Parameters.Search is { Length: > 0 }
                ? $"""AND ({MusicLibrarySql.Contains("""visible."Title" """)} OR EXISTS (SELECT 1 {MusicLibrarySql.Credits} AND {MusicLibrarySql.Contains("""person."Name" """)}))"""
                : "";
            var genre = Parameters.Genre is { Length: > 0 } ? $"""AND EXISTS (SELECT 1 FROM ({WorkCardFilters.Genres}) AS genres WHERE genres."Genre" = @Genre)""" : "";
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                WITH library AS (
                    SELECT
                        visible."WorkId",
                        visible."Title",
                        work."ReleaseYear"::integer AS "Year",
                        files."AddedAt",
                        files."SongCount",
                        ARRAY(SELECT person."Id" {MusicLibrarySql.Credits} ORDER BY credit."Position") AS "ArtistIds",
                        ARRAY(SELECT person."Name" {MusicLibrarySql.Credits} ORDER BY credit."Position") AS "ArtistNames"
                    FROM
                        {MusicLibrarySql.Albums}
                    WHERE
                        {MusicLibrarySql.Visible}
                        {search}
                        {genre}
                ), page AS (
                    SELECT
                        *
                    FROM
                        library AS album
                    ORDER BY
                        {order}
                    LIMIT @PageSize
                    OFFSET @Offset
                )
                SELECT
                    album."WorkId",
                    album."Title",
                    album."ArtistIds",
                    album."ArtistNames",
                    album."Year",
                    facts."AlbumKindId",
                    {MusicArtistSql.Poster} AS "CoverUrl",
                    album."SongCount"
                FROM
                    page AS album
                    LEFT JOIN "MusicAlbums" AS facts ON facts."WorkId" = album."WorkId"
                ORDER BY
                    {order};
                """;
            sql.Parameters.Add(new MusicAlbumFilterData(Parameters.Search, Parameters.Genre));
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Page = Page;
            var rows = (await Context.ReadSql.ReadPageAsync<MusicAlbumRowData>(sql, CancellationToken)).Items;
            return new PageResult<MusicAlbumItemV1>([.. rows.Select(row => new MusicAlbumItemV1(row.WorkId, row.Title,
                [.. row.ArtistIds.Zip(row.ArtistNames, (id, name) => new MusicArtistRefV1(id, name))], row.Year, row.AlbumKindId, MusicLibrarySql.Cover(row.CoverUrl), row.SongCount))], Page);
        }
    }

    // The genres of the library's albums, the most used first.
    [ServiceEndpoint("GET", "/api/v1/music/albums/genres")]
    public sealed class ReadMusicGenresV1 : UserService<MusicParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<MusicGenreV1>>()];
        protected override ModuleRequirement GetInstanceModules(MusicParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    genres."Genre",
                    count(DISTINCT work."Id")::integer AS "Count"
                FROM
                    {MusicLibrarySql.Albums}
                    CROSS JOIN LATERAL ({WorkCardFilters.Genres}) AS genres
                WHERE
                    {MusicLibrarySql.Visible}
                GROUP BY
                    genres."Genre"
                ORDER BY
                    "Count" DESC,
                    genres."Genre"
                LIMIT 1000;
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<MusicGenreV1>([.. await Context.ReadSql.ReadListAsync<MusicGenreV1>(sql, CancellationToken)]);
        }
    }

    // The songs with a file of the library's albums. The page is taken before the songs are read in full.
    [ServiceEndpoint("GET", "/api/v1/music/songs")]
    public sealed class ReadMusicSongsV1 : UserService<ReadMusicSongsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<SongV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadMusicSongsParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadMusicSongsParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadMusicSongsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement = MusicQueueLogic.Songs(Wanted(Parameters.Order, Parameters.Search is { Length: > 0 }));
            sql.Parameters.Add(new MusicAlbumFilterData(Parameters.Search, null));
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Page = Page;
            var rows = (await Context.ReadSql.ReadPageAsync<SongRowData>(sql, CancellationToken)).Items;
            return new PageResult<SongV1>([.. rows.Select(row => MusicQueueLogic.Song(row with { CoverUrl = MusicLibrarySql.Cover(row.CoverUrl) }))], Page);
        }

        // The songs of one page, as MusicQueueLogic.Songs takes them.
        internal static string Wanted(MusicSongOrder order, bool searched)
        {
            var sorted = order switch
            {
                MusicSongOrder.Artist => """lower(album."Artists") NULLS LAST, lower(album."Title"), album."WorkId", unit."DiscNumber" NULLS FIRST, unit."Number", unit."Id" """,
                MusicSongOrder.Album => """lower(album."Title"), album."WorkId", unit."DiscNumber" NULLS FIRST, unit."Number", unit."Id" """,
                MusicSongOrder.Newest => """present."AddedAt" DESC, album."WorkId" DESC, unit."DiscNumber" NULLS FIRST, unit."Number", unit."Id" """,
                _ => """lower(unit."Title") NULLS LAST, unit."Id" """
            };
            var search = searched
                ? $"""AND ({MusicLibrarySql.Contains("""unit."Title" """)} OR {MusicLibrarySql.Contains("""album."Title" """)} OR {MusicLibrarySql.Contains("""album."Artists" """)})"""
                : "";
            return $"""
                WITH album AS MATERIALIZED (
                    SELECT
                        visible."WorkId",
                        visible."Title",
                        nullif(array_to_string(ARRAY(SELECT person."Name" {MusicLibrarySql.Credits} ORDER BY credit."Position"), ', '), '') AS "Artists"
                    FROM
                        "ProfileWorks" AS visible
                    WHERE
                        {MusicLibrarySql.Visible}
                ), present AS MATERIALIZED (
                    -- Every song with a file in one pass; asking for each song alone is slow with many of them.
                    SELECT
                        asset."WorkUnitId",
                        min(file."CreatedAt") AS "AddedAt"
                    FROM
                        "MediaAssets" AS asset
                        JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                    WHERE
                        asset."MediaAssetTypeId" = 2
                        AND asset."WorkUnitId" IS NOT NULL
                    GROUP BY
                        asset."WorkUnitId"
                )
                SELECT
                    unit."Id" AS "WorkUnitId",
                    0::bigint AS "ItemId",
                    row_number() OVER (ORDER BY {sorted}) AS "Place"
                FROM
                    present
                    JOIN "WorkUnits" AS unit ON unit."Id" = present."WorkUnitId" AND unit."WorkUnitTypeId" = 5
                    JOIN album ON album."WorkId" = unit."WorkId"
                WHERE
                    TRUE
                    {search}
                ORDER BY
                    "Place"
                LIMIT @PageSize
                OFFSET @Offset
                """;
        }
    }

    internal sealed class MusicAlbumFilterData(string? search, string? genre) : BaseData
    {
        [DataField(typeof(MusicLibraryFields), nameof(MusicLibraryFields.Search))]
        public string? Search { get; } = search;

        [DataField(typeof(MusicLibraryFields), nameof(MusicLibraryFields.Genre))]
        public string? Genre { get; } = genre;
    }

    internal sealed record MusicAlbumRowData(long WorkId, string Title, long[] ArtistIds, string[] ArtistNames, int? Year, AlbumKind? AlbumKindId, string? CoverUrl, int SongCount);
}
