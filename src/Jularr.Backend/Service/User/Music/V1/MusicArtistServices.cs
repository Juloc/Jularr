using System.Globalization;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Media;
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

        // An album's poster: the kept one, else the address its provider names.
        public const string Poster =
            """
            COALESCE(
                (SELECT cover."LocalUrl" FROM "WorkCovers" AS cover WHERE cover."WorkId" = album."WorkId" AND cover."CoverKindId" = 1 AND cover."LocalUrl" IS NOT NULL LIMIT 1),
                (SELECT fact."Value" FROM "WorkMetadataFacts" AS fact WHERE fact."WorkId" = album."WorkId" AND fact."FactKey" = 'Poster' ORDER BY fact."IsManual" DESC LIMIT 1))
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
                $$"""
                WITH {{MusicArtistSql.Albums}}
                SELECT
                    person."Id",
                    person."Name",
                    artist."ArtistKindId",
                    {{MusicArtistSql.PictureUrl}} AS "PictureUrl",
                    artist."PicturePageUrl",
                    artist."PictureAuthor",
                    artist."PictureLicense",
                    artist."PictureLicenseUrl"
                FROM
                    "People" AS person
                    LEFT JOIN "MusicArtists" AS artist ON artist."PersonId" = person."Id"
                WHERE
                    person."Id" = @PersonId
                    AND person."Id" IN (SELECT "PersonId" FROM albums);
                """, sql => Context.ReadSql.ReadOptionalAsync<MusicArtistHeadV1>(sql, CancellationToken)) ?? throw new KeyNotFoundException("The artist was not found.");

            var albums = await ReadAsync(
                $$"""
                WITH {{MusicArtistSql.Albums}}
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

            // A release group is ours once its album has a file; one the profile has hidden is not named either.
            var missing = await ReadAsync(
                $$"""
                SELECT
                    release."ReleaseGroupId",
                    release."Title",
                    release."AlbumKindId",
                    release."SecondaryKindIds",
                    release."FirstReleaseDate"
                FROM
                    "MusicArtistReleases" AS release
                WHERE
                    release."PersonId" = @PersonId
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkExternalIdentities" AS identity
                            JOIN "ProfileWorks" AS visible ON visible."WorkId" = identity."WorkId" AND visible."ProfileId" = @ProfileId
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
                ORDER BY
                    release."AlbumKindId" NULLS LAST,
                    release."SecondaryKindIds",
                    release."FirstReleaseDate" DESC NULLS LAST,
                    release."Title",
                    release."ReleaseGroupId"
                LIMIT 1000;
                """, sql => Context.ReadSql.ReadListAsync<MusicArtistReleaseV1>(sql, CancellationToken));

            return new MusicArtistV1(head, [.. albums.Select(album => album.PosterUrl is { } url && CoverClient.IsProviderAddress(url)
                ? new MusicArtistAlbumV1(album.WorkId, album.Title, album.Year, album.AlbumKindId, album.SecondaryKindIds, CoverPaths.External(url, CoverPaths.ExternalWidths[0]))
                : album)], missing);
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
                WITH {{MusicArtistSql.Albums}}
                SELECT
                    artist."PictureSourceUrl",
                    album."WorkId",
                    cover."ContentType",
                    cover."Version",
                    (SELECT fact."Value" FROM "WorkMetadataFacts" AS fact WHERE fact."WorkId" = album."WorkId" AND fact."FactKey" = 'Poster' ORDER BY fact."IsManual" DESC LIMIT 1) AS "ProviderUrl"
                FROM
                    albums AS album
                    JOIN "Works" AS work ON work."Id" = album."WorkId"
                    LEFT JOIN "MusicArtists" AS artist ON artist."PersonId" = album."PersonId"
                    LEFT JOIN "WorkCovers" AS cover ON cover."WorkId" = album."WorkId" AND cover."CoverKindId" = 1 AND cover."StoredAt" IS NOT NULL
                WHERE
                    album."PersonId" = @PersonId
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

            if (picture is { ContentType: { } contentType, Version: { } version })
            {
                int? width = Parameters.W is { } size ? Math.Min(size, CoverPaths.Widths(CoverKind.Poster)[^1]) : null;
                if (await _covers.FindAsync(picture.WorkId, CoverKind.Poster, null, width, contentType, accepts, CancellationToken) is { } found)
                {
                    Stream content = found.Path is { } path ? File.OpenRead(path) : new MemoryStream(found.Bytes!);
                    var tag = "\"a" + picture.WorkId.ToString(CultureInfo.InvariantCulture) + version + (width?.ToString(CultureInfo.InvariantCulture) ?? "o") + CoverPaths.ETagSuffix(found.ContentType) + "\"";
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

    internal sealed class MusicArtistPictureRowData(string? pictureSourceUrl, long workId, string? contentType, string? version, string? providerUrl) : BaseData
    {
        public string? PictureSourceUrl { get; } = pictureSourceUrl;
        public long WorkId { get; } = workId;
        public string? ContentType { get; } = contentType;
        public string? Version { get; } = version;
        public string? ProviderUrl { get; } = providerUrl;
    }
}
