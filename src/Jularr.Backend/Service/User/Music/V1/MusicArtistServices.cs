using System.Globalization;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.MusicBrainz;
using Microsoft.AspNetCore.Http;

namespace Jularr.Backend.Service.User.Music.V1
{
    // What a profile's library shows of its artists: the albums it may see that have a file.
    internal static class MusicArtistSql
    {
        public const string Albums =
            """
            albums AS (
                SELECT DISTINCT
                    credit."PersonId",
                    visible."WorkId",
                    visible."Title"
                FROM
                    "ProfileWorks" AS visible
                    JOIN "WorkPeople" AS credit ON credit."WorkId" = visible."WorkId" AND credit."PersonRoleId" = 9 AND credit."WorkUnitId" IS NULL
                WHERE
                    visible."ProfileId" = @ProfileId
                    AND NOT visible."IsHidden"
                    AND visible."MediaTypeId" = 6
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                        WHERE
                            asset."WorkId" = visible."WorkId"
                    )
            )
            """;

        // The same for one artist (@PersonId), driven by the credits: the library's whole music took half a second in a large catalog. OFFSET 0 keeps the view an index lookup per album.
        public const string AlbumsOfOne =
            """
            albums AS (
                SELECT
                    @PersonId::bigint AS "PersonId",
                    visible."WorkId",
                    visible."Title"
                FROM
                    unnest(ARRAY(
                        SELECT DISTINCT credit."WorkId" FROM "WorkPeople" AS credit WHERE credit."PersonId" = @PersonId AND credit."PersonRoleId" = 9 AND credit."WorkUnitId" IS NULL
                    )) AS credited ("Id")
                    CROSS JOIN LATERAL (
                        SELECT shown."WorkId", shown."Title" FROM "ProfileWorks" AS shown
                        WHERE shown."ProfileId" = @ProfileId AND shown."WorkId" = credited."Id" AND shown."MediaTypeId" = 6 AND NOT shown."IsHidden"
                        OFFSET 0
                    ) AS visible
                WHERE
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                        WHERE
                            asset."WorkId" = visible."WorkId"
                    )
            )
            """;

        // An album's poster: the kept one, else the address its provider names.
        public const string Poster =
            """
            COALESCE(
                (SELECT cover."LocalUrl" FROM "WorkCovers" AS cover WHERE cover."WorkId" = album."WorkId" AND cover."CoverKindId" = 1 AND cover."LocalUrl" IS NOT NULL LIMIT 1),
                (SELECT fact."Value" FROM "WorkMetadataFacts" AS fact WHERE fact."WorkId" = album."WorkId" AND fact."FactKey" = 'Poster' ORDER BY fact."IsManual" DESC LIMIT 1))
            """;

        // A music artist the profile knows of: credited on an album or song it may see, here or only in the catalog, or followed. Needs "person" and @ProfileId.
        public const string Known =
            """
            (EXISTS (
                SELECT
                    1
                FROM
                    "WorkPeople" AS known
                    -- Driven by the person's credits; OFFSET 0 keeps the view from being built for every title of a large catalog.
                    CROSS JOIN LATERAL (
                        SELECT 1 FROM "ProfileWorks" AS shown
                        WHERE shown."ProfileId" = @ProfileId AND shown."WorkId" = known."WorkId" AND shown."MediaTypeId" = 6 AND NOT shown."IsHidden"
                        OFFSET 0
                    ) AS visible
                WHERE
                    known."PersonId" = person."Id"
                    AND known."PersonRoleId" = 9
            ) OR EXISTS (
                SELECT 1 FROM "PersonFollows" AS followed WHERE followed."ProfileId" = @ProfileId AND followed."PersonId" = person."Id" AND followed."PersonRoleId" = 9
            ))
            """;

        // A release group of the artist that the library has no file of; one whose album the profile has hidden is not named either.
        public const string Missing =
            """
            NOT EXISTS (
                SELECT
                    1
                FROM
                    "WorkExternalIdentities" AS identity
                    CROSS JOIN LATERAL (
                        SELECT shown."IsHidden" FROM "ProfileWorks" AS shown WHERE shown."ProfileId" = @ProfileId AND shown."WorkId" = identity."WorkId" OFFSET 0
                    ) AS visible
                WHERE
                    identity."Namespace" = 'musicbrainz'
                    AND identity."Value" = release."ReleaseGroupId"
                    AND (visible."IsHidden" OR EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                        WHERE
                            asset."WorkId" = identity."WorkId"
                    ))
            )
            """;

        // Null when there is neither a Wikimedia picture nor an album with a cover.
        public const string PictureUrl =
            "CASE WHEN artist.\"PictureSourceUrl\" IS NOT NULL OR EXISTS (SELECT 1 FROM albums AS album WHERE album.\"PersonId\" = person.\"Id\" AND " + Poster
            + " IS NOT NULL) THEN '/api/v1/music/artists/' || person.\"Id\" || '/picture' END";
    }

    [ServiceEndpoint("GET", "/api/v1/music/artists")]
    public sealed class ReadMusicArtistsV1 : UserService<ReadMusicArtistsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<MusicArtistItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadMusicArtistsParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadMusicArtistsParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadMusicArtistsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                WITH {{MusicArtistSql.Albums}}
                SELECT
                    person."Id",
                    person."Name",
                    artist."ArtistKindId",
                    (SELECT count(*)::integer FROM albums AS own WHERE own."PersonId" = person."Id") AS "AlbumCount",
                    {{MusicArtistSql.PictureUrl}} AS "PictureUrl"
                FROM
                    "People" AS person
                    LEFT JOIN "MusicArtists" AS artist ON artist."PersonId" = person."Id"
                WHERE
                    person."Id" IN (SELECT "PersonId" FROM albums)
                    AND (@Letter::text IS NULL OR CASE WHEN @Letter = '#' THEN person."Name" !~ '^[[:alpha:]]' ELSE upper(left(person."Name", 1)) = upper(@Letter) END)
                    AND (@Query::text IS NULL OR person."Name" ILIKE '%' || replace(replace(replace(@Query, '\', '\\'), '%', '\%'), '_', '\_') || '%')
                ORDER BY
                    lower(person."Name"),
                    person."Id"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new MusicArtistFilterData(Parameters.Letter, Parameters.Query));
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<MusicArtistItemV1>(sql, CancellationToken);
        }
    }

    // The name and the picture of one artist, for a page that shows no more of them (an album).
    public sealed class ReadMusicArtistHeadV1 : UserService<MusicArtistParametersV1>
    {
        internal const string Statement =
            $$"""
            WITH {{MusicArtistSql.AlbumsOfOne}}
            SELECT
                person."Id",
                person."Name",
                artist."ArtistKindId",
                {{MusicArtistSql.PictureUrl}} AS "PictureUrl",
                artist."PicturePageUrl",
                artist."PictureAuthor",
                artist."PictureLicense",
                artist."PictureLicenseUrl",
                -- its discography was never read, and it can be
                artist."PersonId" IS NULL
                    AND EXISTS (SELECT 1 FROM "PersonExternalIdentities" AS remote WHERE remote."PersonId" = person."Id" AND remote."Namespace" = 'musicbrainz') AS "IsUnread"
            FROM
                "People" AS person
                LEFT JOIN "MusicArtists" AS artist ON artist."PersonId" = person."Id"
            WHERE
                person."Id" = @PersonId
                AND {{MusicArtistSql.Known}};
            """;

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<MusicArtistHeadV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicArtistParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicArtistParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement = Statement;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return await Context.ReadSql.ReadOptionalAsync<MusicArtistHeadV1>(sql, CancellationToken) ?? throw new KeyNotFoundException("The artist was not found.");
        }
    }

    // One artist: our albums grouped by kind, newest first, then what MusicBrainz knows that we lack, the same way.
    [ServiceEndpoint("GET", "/api/v1/music/artists/{personId:long}")]
    public sealed class ReadMusicArtistV1 : UserService<MusicArtistParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<MusicArtistV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicArtistParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicArtistParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var head = await ReadAsync(
                ReadMusicArtistHeadV1.Statement, sql => Context.ReadSql.ReadOptionalAsync<MusicArtistHeadV1>(sql, CancellationToken)) ?? throw new KeyNotFoundException("The artist was not found.");

            var albums = await ReadAsync(
                $$"""
                WITH {{MusicArtistSql.AlbumsOfOne}}
                SELECT
                    album."WorkId",
                    album."Title",
                    work."ReleaseYear" AS "Year",
                    COALESCE(facts."AlbumKindId", release."AlbumKindId") AS "AlbumKindId",
                    COALESCE(facts."SecondaryKindIds", release."SecondaryKindIds", '{}') AS "SecondaryKindIds",
                    {{MusicArtistSql.Poster}} AS "PosterUrl"
                FROM
                    albums AS album
                    JOIN "Works" AS work ON work."Id" = album."WorkId"
                    LEFT JOIN "MusicAlbums" AS facts ON facts."WorkId" = album."WorkId"
                    LEFT JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = album."WorkId" AND identity."Namespace" = 'musicbrainz'
                    LEFT JOIN "MusicArtistReleases" AS release ON release."PersonId" = album."PersonId" AND release."ReleaseGroupId" = identity."Value"
                WHERE
                    album."PersonId" = @PersonId
                ORDER BY
                    4 NULLS LAST,
                    5,
                    COALESCE(release."FirstReleaseDate", work."ReleaseYear"::text) DESC NULLS LAST,
                    album."Title",
                    album."WorkId"
                LIMIT 1000;
                """, sql => Context.ReadSql.ReadListAsync<MusicArtistAlbumV1>(sql, CancellationToken));

            // A release group is ours once its album has a file. Beside them stand the artist's albums the catalog knows as titles and the discography does not name (yet).
            var missing = await ReadAsync(
                $$"""
                SELECT
                    missing.*
                FROM
                    (
                        SELECT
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
                                    CROSS JOIN LATERAL (
                                        SELECT 1 FROM "ProfileWorks" AS own WHERE own."ProfileId" = @ProfileId AND own."WorkId" = known."WorkId" AND own."MediaTypeId" = 6 OFFSET 0
                                    ) AS shown
                                WHERE
                                    known."Namespace" = 'musicbrainz'
                                    AND known."Value" = release."ReleaseGroupId"
                                LIMIT 1
                            ) AS "WorkId",
                            '/api/v1/music/artists/' || release."PersonId" || '/missing/' || release."ReleaseGroupId" || '/cover' AS "CoverUrl"
                        FROM
                            "MusicArtistReleases" AS release
                        WHERE
                            release."PersonId" = @PersonId
                            AND {{MusicArtistSql.Missing}}
                        UNION ALL
                        SELECT
                            COALESCE(identity."Value", ''),
                            album."Title",
                            facts."AlbumKindId",
                            COALESCE(facts."SecondaryKindIds", '{}'),
                            work."ReleaseYear"::text,
                            album."WorkId",
                            COALESCE({{MusicArtistSql.Poster}}, '')
                        FROM
                            (
                                SELECT DISTINCT
                                    credit."WorkId"
                                FROM
                                    "WorkPeople" AS credit
                                WHERE
                                    credit."PersonId" = @PersonId
                                    AND credit."PersonRoleId" = 9
                                    AND credit."WorkUnitId" IS NULL
                            ) AS credited
                            CROSS JOIN LATERAL (
                                SELECT shown."WorkId", shown."Title" FROM "ProfileWorks" AS shown
                                WHERE shown."ProfileId" = @ProfileId AND shown."WorkId" = credited."WorkId" AND shown."MediaTypeId" = 6 AND NOT shown."IsHidden"
                                OFFSET 0
                            ) AS album
                            JOIN "Works" AS work ON work."Id" = album."WorkId"
                            LEFT JOIN "MusicAlbums" AS facts ON facts."WorkId" = album."WorkId"
                            LEFT JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = album."WorkId" AND identity."Namespace" = 'musicbrainz'
                        WHERE
                            NOT EXISTS (
                                SELECT 1 FROM "MediaAssets" AS asset JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                                WHERE asset."WorkId" = album."WorkId"
                            )
                            AND NOT EXISTS (SELECT 1 FROM "MusicArtistReleases" AS release WHERE release."PersonId" = @PersonId AND release."ReleaseGroupId" = identity."Value")
                    ) AS missing
                ORDER BY
                    missing."AlbumKindId" NULLS LAST,
                    missing."SecondaryKindIds",
                    missing."FirstReleaseDate" DESC NULLS LAST,
                    missing."Title",
                    missing."ReleaseGroupId"
                LIMIT 1000;
                """, sql => Context.ReadSql.ReadListAsync<MusicArtistReleaseV1>(sql, CancellationToken));

            var own = albums.Count(album => album.AlbumKindId == AlbumKind.Album && album.SecondaryKindIds.Length == 0);
            var all = own + missing.Count(release => release.AlbumKindId == AlbumKind.Album && release.SecondaryKindIds.Length == 0);
            return new MusicArtistV1(head, [.. albums.Select(album => album.PosterUrl is { } url && CoverClient.IsProviderAddress(url)
                ? new MusicArtistAlbumV1(album.WorkId, album.Title, album.Year, album.AlbumKindId, album.SecondaryKindIds, CoverPaths.External(url, CoverPaths.ExternalWidths[0]))
                : album)], [.. missing.Select(release => CoverClient.IsProviderAddress(release.CoverUrl)
                ? new MusicArtistReleaseV1(release.ReleaseGroupId, release.Title, release.AlbumKindId, release.SecondaryKindIds, release.FirstReleaseDate, release.WorkId,
                    CoverPaths.External(release.CoverUrl, CoverPaths.ExternalWidths[0]))
                : release)], own, all);
        }

        private Task<T> ReadAsync<T>(string statement, Func<SqlStatement, Task<T>> read)
        {
            var sql = new SqlStatement();
            sql.Statement = statement;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return read(sql);
        }
    }

    // The artist's songs with a file that the profile has played most, the most played first (the artist page). Nothing played: an empty list.
    public sealed class ReadArtistTopSongsV1 : UserService<MusicArtistParametersV1>
    {
        public const int Limit = 5;

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<SongV1>>()];
        protected override ModuleRequirement GetInstanceModules(MusicArtistParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicArtistParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement = MusicQueueLogic.Songs(
                $"""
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
                    AND EXISTS ({MusicQueueLogic.PresentFile})
                GROUP BY
                    unit."Id"
                ORDER BY
                    "Place"
                LIMIT {Limit}
                """);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Parameters.Add(Parameters);
            var rows = await Context.ReadSql.ReadListAsync<SongRowData>(sql, CancellationToken);
            return new BaseDataList<SongV1>([.. rows.Select(MusicQueueLogic.Song)]);
        }
    }

    // The Cover Art Archive's cover of an album the library lacks, fetched by Jularr. Only for a release group Jularr stored itself: the address is never the caller's.
    [ServiceEndpoint("GET", "/api/v1/music/artists/{personId:long}/missing/{releaseGroupId}/cover")]
    public sealed class ReadMissingAlbumCoverV1 : UserService<MusicMissingAlbumParametersV1>
    {
        private readonly CoverStore _covers;
        private readonly IHttpContextAccessor _http;

        internal ReadMissingAlbumCoverV1(CoverStore covers, IHttpContextAccessor http)
        {
            _covers = covers;
            _http = http;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkCoverFileV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicMissingAlbumParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicMissingAlbumParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var album = await MusicMissingAlbum.ReadAsync(Context, Parameters, Auth.ProfileId!.Value, CancellationToken);
            var settings = await Context.ReadCoverCacheSettingsAsync(CancellationToken);
            await Context.EndReadAsync(CancellationToken);
            var accepts = CoverPaths.Accepts(_http.HttpContext?.Request.Headers.Accept.ToString());
            var found = await _covers.ReadExternalAsync(MusicBrainzClient.CoverUrl(album.ReleaseGroupId), Parameters.W, accepts, settings.FormatId, settings.MaximumMegabytes > 0,
                CancellationToken, remembersMissing: true);
            Stream content = found.Path is { } path ? File.OpenRead(path) : new MemoryStream(found.Bytes!);
            return new WorkCoverFileV1(content, found.ContentType, found.ETag, found.LastModified, false, TimeSpan.FromDays(7));
        }
    }

    // The title of an album the library lacks, made as Discover makes the albums it shows, so the page can open and request it. Asked again, it is the same title.
    [ServiceEndpoint("POST", "/api/v1/music/artists/{personId:long}/missing/{releaseGroupId}/work")]
    public sealed class OpenMissingAlbumV1 : UserService<MusicMissingAlbumParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<MusicAlbumWorkV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicMissingAlbumParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicMissingAlbumParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            await DiscoverQueries.RequireCatalogTypeAsync(Context, MediaType.Music, null, Auth.ProfileId!.Value, CancellationToken);
            var album = await Context.ExecuteBatchAsync((ctx, ct) => MusicMissingAlbum.ReadAsync(ctx, Parameters, Auth.ProfileId!.Value, ct), CancellationToken,
                mode: SqlAccessMode.ReadOnly);
            var released = album.FirstReleaseDate is { Length: >= 4 } date && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year)
                && year is >= 1800 and <= 2200 ? year : (int?)null;
            var result = new MetadataSearchResultV1(MusicMetadata.Namespace, album.ReleaseGroupId, album.Title, null, released,
                null, null, album.ArtistName, MusicBrainzClient.CoverUrl(album.ReleaseGroupId));
            await Context.ExecuteBatchAsync(async (ctx, ct) => { await ctx.RequireReleaseGroupNotBookAsync(album.ReleaseGroupId, ct); return true; }, CancellationToken,
                mode: SqlAccessMode.ReadOnly);
            var works = await MetadataCatalog.KeepAsync(Context, MediaType.Music, null, [result], CancellationToken);
            return new MusicAlbumWorkV1(works.Single().WorkId!.Value);
        }
    }

    internal sealed record MusicMissingAlbumRowData(string ReleaseGroupId, string Title, string? FirstReleaseDate, string ArtistName);

    internal static class MusicMissingAlbum
    {
        // The missing album of an artist the profile's library shows, else not found.
        public static async Task<MusicMissingAlbumRowData> ReadAsync(LogicContext context, MusicMissingAlbumParametersV1 parameters, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    release."ReleaseGroupId",
                    release."Title",
                    release."FirstReleaseDate",
                    person."Name" AS "ArtistName"
                FROM
                    "MusicArtistReleases" AS release
                    JOIN "People" AS person ON person."Id" = release."PersonId"
                WHERE
                    release."PersonId" = @PersonId
                    AND release."ReleaseGroupId" = @ReleaseGroupId
                    AND {{MusicArtistSql.Known}}
                    AND {{MusicArtistSql.Missing}};
                """;
            sql.Parameters.Add(parameters);
            sql.Parameters.Add(new ProfileParameters(profileId));
            return await context.ReadSql.ReadOptionalAsync<MusicMissingAlbumRowData>(sql, ct) ?? throw new KeyNotFoundException("The album was not found.");
        }
    }

    // The artist's Wikimedia picture from the cover cache; without one, or when it cannot be fetched, the cover of the newest album the library has.
    [ServiceEndpoint("GET", "/api/v1/music/artists/{personId:long}/picture")]
    public sealed class ReadMusicArtistPictureV1 : UserService<MusicArtistPictureParametersV1>
    {
        private readonly CoverStore _covers;
        private readonly IHttpContextAccessor _http;

        internal ReadMusicArtistPictureV1(CoverStore covers, IHttpContextAccessor http)
        {
            _covers = covers;
            _http = http;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkCoverFileV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicArtistPictureParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicArtistPictureParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            if (Parameters.W is { } wanted && !CoverPaths.ExternalWidths.Contains(wanted))
            {
                throw new KeyNotFoundException("The picture was not found.");
            }

            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                WITH {{MusicArtistSql.AlbumsOfOne}}
                SELECT
                    artist."PictureSourceUrl",
                    album."WorkId",
                    cover."ContentType",
                    cover."Version",
                    (SELECT fact."Value" FROM "WorkMetadataFacts" AS fact WHERE fact."WorkId" = album."WorkId" AND fact."FactKey" = 'Poster' ORDER BY fact."IsManual" DESC LIMIT 1) AS "ProviderUrl"
                FROM
                    "People" AS person
                    LEFT JOIN albums AS album ON album."PersonId" = person."Id"
                    LEFT JOIN "Works" AS work ON work."Id" = album."WorkId"
                    LEFT JOIN "MusicArtists" AS artist ON artist."PersonId" = person."Id"
                    LEFT JOIN "WorkCovers" AS cover ON cover."WorkId" = album."WorkId" AND cover."CoverKindId" = 1 AND cover."StoredAt" IS NOT NULL
                WHERE
                    person."Id" = @PersonId
                    AND (album."WorkId" IS NOT NULL OR artist."PictureSourceUrl" IS NOT NULL AND {{MusicArtistSql.Known}})
                ORDER BY
                    {{MusicArtistSql.Poster}} IS NULL,
                    work."ReleaseYear" DESC NULLS LAST,
                    album."WorkId" DESC
                LIMIT 1;
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            var picture = await Context.ReadSql.ReadOptionalAsync<MusicArtistPictureRowData>(sql, CancellationToken) ?? throw new KeyNotFoundException("The picture was not found.");
            var settings = await Context.ReadCoverCacheSettingsAsync(CancellationToken);
            await Context.EndReadAsync(CancellationToken);
            var accepts = CoverPaths.Accepts(_http.HttpContext?.Request.Headers.Accept.ToString());
            var keeps = settings.MaximumMegabytes > 0;

            if (picture.PictureSourceUrl is { } source)
            {
                try
                {
                    return Answer(await _covers.ReadExternalAsync(source, Parameters.W, accepts, settings.FormatId, keeps, CancellationToken));
                }
                catch (KeyNotFoundException)
                {
                    // The album's cover stands in.
                }
            }

            if (picture is { WorkId: { } album, ContentType: { } contentType, Version: { } version })
            {
                int? width = Parameters.W is { } size ? Math.Min(size, CoverPaths.Widths(CoverKind.Poster)[^1]) : null;
                if (await _covers.FindAsync(album, CoverKind.Poster, null, width, contentType, accepts, CancellationToken) is { } found)
                {
                    Stream content = found.Path is { } path ? File.OpenRead(path) : new MemoryStream(found.Bytes!);
                    var tag = "\"a" + album.ToString(CultureInfo.InvariantCulture) + version + (width?.ToString(CultureInfo.InvariantCulture) ?? "o") + CoverPaths.ETagSuffix(found.ContentType) + "\"";
                    return new WorkCoverFileV1(content, found.ContentType, tag, found.LastModified, false, TimeSpan.FromDays(1));
                }
            }

            return picture.ProviderUrl is { } url && CoverClient.IsProviderAddress(url)
                ? Answer(await _covers.ReadExternalAsync(url, Parameters.W, accepts, settings.FormatId, keeps, CancellationToken))
                : throw new KeyNotFoundException("The picture was not found.");
        }

        private static WorkCoverFileV1 Answer(ExternalCoverFile found)
        {
            Stream content = found.Path is { } path ? File.OpenRead(path) : new MemoryStream(found.Bytes!);
            return new WorkCoverFileV1(content, found.ContentType, found.ETag, found.LastModified, false, TimeSpan.FromDays(1));
        }
    }

    // The list's own narrowing; the page numbers reach the statement with the page itself.
    internal sealed class MusicArtistFilterData(string? letter, string? query) : BaseData
    {
        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.Letter))]
        public string? Letter { get; } = letter;

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.Query))]
        public string? Query { get; } = query;
    }

    internal sealed class MusicArtistPictureRowData(string? pictureSourceUrl, long? workId, string? contentType, string? version, string? providerUrl) : BaseData
    {
        public string? PictureSourceUrl { get; } = pictureSourceUrl;
        public long? WorkId { get; } = workId;
        public string? ContentType { get; } = contentType;
        public string? Version { get; } = version;
        public string? ProviderUrl { get; } = providerUrl;
    }
}
