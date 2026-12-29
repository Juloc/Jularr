using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Provider;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Provider;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Admin.Provider.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Acquisition.V1;
using Jularr.Integrations.Data.MusicBrainz;
using Jularr.Integrations.Logic.Apple;
using Jularr.Integrations.Logic.Dnb;
using Jularr.Integrations.Logic.Fanart;
using Jularr.Integrations.Logic.MusicBrainz;
using Jularr.Integrations.Logic.Wikimedia;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.System.Media.V1
{
    // Kind, discography and picture of the artists whose albums the library has files of and of the followed ones, a few per pass, each again after 30 days and a followed
    // one after a day; then the new releases of followed artists are proposed. The followed audio play series and book authors are read in the same run (AudioSeriesPass, BookAuthorPass).
    // True while more are due.
    // The picture is fanart.tv's when the Owner stored a key, else Wikimedia's. MusicBrainz's own pace applies. "Various Artists" and MusicBrainz's other stand-ins are no artist and are never asked about.
    public sealed class RefreshMusicArtistsV1 : SystemService<CoverParametersV1, NoData>
    {
        private const int PassSize = 3;
        private readonly MusicBrainzClient _musicBrainz;
        private readonly MusicArtistReader _reader;
        private readonly FollowedReleaseDelivery _delivery;
        private readonly DnbClient _dnb;
        private readonly AppleBooksClient _apple;

        internal RefreshMusicArtistsV1(MusicBrainzClient musicBrainz, WikimediaClient wikimedia, FanartClient fanart, IDataProtectionProvider protection, MetadataCatalog catalog,
            BaseNotices notices, AcquisitionSearchSignal searchSignal, ILogger<RefreshMusicArtistsV1> logger, DnbClient dnb, AppleBooksClient apple)
        {
            _apple = apple;
            _reader = new MusicArtistReader(musicBrainz, wikimedia, fanart, protection);
            _musicBrainz = musicBrainz;
            _dnb = dnb;
            _delivery = new FollowedReleaseDelivery(catalog, notices, searchSignal, logger);
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(CoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(CoverParametersV1 parameters, Type resultType) => new("system.media");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var due = await Context.ExecuteBatchAsync((ctx, ct) =>
            {
                // The ids are MusicBrainz's "Various Artists", "[unknown]", "[anonymous]" and "[no artist]".
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        person."Id",
                        min(identity."Value") AS "ArtistId"
                    FROM
                        "People" AS person
                        JOIN "PersonExternalIdentities" AS identity ON identity."PersonId" = person."Id" AND identity."Namespace" = 'musicbrainz'
                        LEFT JOIN "MusicArtists" AS artist ON artist."PersonId" = person."Id"
                    WHERE
                        (artist."PersonId" IS NULL OR artist."ReadAt" < now() - CASE
                            WHEN EXISTS (SELECT 1 FROM "PersonFollows" AS follow WHERE follow."PersonId" = person."Id" AND follow."PersonRoleId" = 9) THEN interval '1 day'
                            ELSE interval '30 days'
                        END)
                        AND lower(person."Name") NOT IN ('various artists', '[unknown]', '[anonymous]', '[no artist]', '[traditional]')
                        AND identity."Value" NOT IN ('89ad4ac3-39f7-470e-963a-56509c546377', '125ec42a-7229-4250-afc5-e057484327fe',
                            'f731ccc4-e22a-43af-a747-64213329e088', 'eec63d3c-3b81-4ad4-b1e4-7c147d4d2b61')
                        AND (
                            EXISTS (SELECT 1 FROM "PersonFollows" AS follow WHERE follow."PersonId" = person."Id" AND follow."PersonRoleId" = 9)
                            OR EXISTS (
                                SELECT
                                    1
                                FROM
                                    "WorkPeople" AS credit
                                    JOIN "Works" AS work ON work."Id" = credit."WorkId" AND work."MediaTypeId" = 6
                                    JOIN "MediaAssets" AS asset ON asset."WorkId" = work."Id"
                                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                                WHERE
                                    credit."PersonId" = person."Id"
                                    AND credit."PersonRoleId" = 9
                                    AND credit."WorkUnitId" IS NULL
                            )
                        )
                    GROUP BY
                        person."Id",
                        artist."ReadAt"
                    ORDER BY
                        artist."ReadAt" NULLS FIRST,
                        person."Id"
                    LIMIT 4;
                    """;
                return ctx.ReadSql.ReadListAsync<MusicArtistDueData>(sql, ct);
            }, CancellationToken);

            var fanartKey = due.Count > 0 ? await _reader.ReadFanartKeyAsync(Context, CancellationToken) : null;
            var isAway = false;
            foreach (var artist in due.Take(PassSize))
            {
                try
                {
                    await _reader.RefreshAsync(Context, artist, fanartKey, CancellationToken);
                }
                catch (MusicBrainzException exception) when (exception.Failure is MusicBrainzFailure.NotFound or MusicBrainzFailure.InvalidResponse)
                {
                    // Nothing to read for this one; it rests like the others and keeps what it has.
                    await _reader.SaveAsync(Context, new MusicArtistData(artist.Id, null, null, null, null, null, null, true), null, CancellationToken);
                }
                catch (MusicBrainzException)
                {
                    // MusicBrainz is away or limits us: the next pass asks again.
                    isAway = true;
                    break;
                }
            }

            // Also when nothing was read: a release with a date ahead becomes due on its day.
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.ProposeFollowedReleasesAsync(ct);
                return true;
            }, CancellationToken);
            await _delivery.NotifyAsync(Context, CancellationToken);
            await _delivery.LoadAsync(Context, CancellationToken);

            // Followed audio play series go with this job; MusicBrainz is not asked again once it was away.
            var moreSeries = await new AudioSeriesPass(_musicBrainz, _delivery).RunAsync(Context, isAway, CancellationToken);
            // Followed book authors too; the DNB and Apple have their own pace and outages.
            var moreAuthors = await new BookAuthorPass(_dnb, _apple, _delivery).RunAsync(Context, CancellationToken);
            return new UpdateResult(!isAway && (due.Count > PassSize || moreSeries) || moreAuthors);
        }
    }

    // The discography of one artist whose page was opened and never read (ArtistReadRuns). An answer of MusicBrainz that says nothing counts as read; one that does not answer is an error.
    public sealed class ReadMusicArtistNowV1 : SystemService<MusicArtistParametersV1, NoData>
    {
        private readonly MusicArtistReader _reader;

        internal ReadMusicArtistNowV1(MusicBrainzClient musicBrainz, WikimediaClient wikimedia, FanartClient fanart, IDataProtectionProvider protection)
        {
            _reader = new MusicArtistReader(musicBrainz, wikimedia, fanart, protection);
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MusicArtistParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicArtistParametersV1 parameters, Type resultType) => new("system.media");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var artist = await Context.ExecuteBatchAsync((ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        identity."PersonId" AS "Id",
                        identity."Value" AS "ArtistId"
                    FROM
                        "PersonExternalIdentities" AS identity
                    WHERE
                        identity."PersonId" = @PersonId
                        AND identity."Namespace" = 'musicbrainz'
                    ORDER BY
                        identity."Value"
                    LIMIT 1;
                    """;
                sql.Parameters.Add(Parameters);
                return ctx.ReadSql.ReadOptionalAsync<MusicArtistDueData>(sql, ct);
            }, CancellationToken);
            if (artist is null)
            {
                return new UpdateResult(false);
            }

            var fanartKey = await _reader.ReadFanartKeyAsync(Context, CancellationToken);
            try
            {
                await _reader.RefreshAsync(Context, artist, fanartKey, CancellationToken);
            }
            catch (MusicBrainzException exception) when (exception.Failure is MusicBrainzFailure.NotFound or MusicBrainzFailure.InvalidResponse)
            {
                await _reader.SaveAsync(Context, new MusicArtistData(artist.Id, null, null, null, null, null, null, true), null, CancellationToken);
            }

            return new UpdateResult(true);
        }
    }

    // What one read of an artist is: kind, discography and picture, asked and kept.
    internal sealed class MusicArtistReader
    {
        private readonly MusicBrainzClient _musicBrainz;
        private readonly WikimediaClient _wikimedia;
        private readonly FanartClient _fanart;
        private readonly IDataProtector _protector;

        public MusicArtistReader(MusicBrainzClient musicBrainz, WikimediaClient wikimedia, FanartClient fanart, IDataProtectionProvider protection)
        {
            _musicBrainz = musicBrainz;
            _wikimedia = wikimedia;
            _fanart = fanart;
            _protector = protection.CreateProtector(SaveProviderSecretV1.ProtectorPurpose);
        }

        // fanart.tv takes part once its key is stored and it is switched on.
        public async Task<string?> ReadFanartKeyAsync(LogicContext context, CancellationToken ct)
        {
            var credential = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadProviderCredentialAsync(new ProviderParameters("fanarttv"), token), ct);
            if (credential is not { IsEnabled: true, ProtectedSecret: { } secret })
            {
                return null;
            }

            try
            {
                var clear = _protector.Unprotect(secret);
                try
                {
                    return Encoding.UTF8.GetString(clear).Trim();
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(clear);
                }
            }
            catch (CryptographicException)
            {
                return null;
            }
        }

        public async Task RefreshAsync(LogicContext context, MusicArtistDueData artist, string? fanartKey, CancellationToken ct)
        {
            var about = await _musicBrainz.ReadArtistAsync(artist.ArtistId, ct);
            var albums = await _musicBrainz.ReadDiscographyAsync(artist.ArtistId, ct);

            FanartPicture? fanart = null;
            WikimediaPicture? picture = null;
            var keepPicture = false;
            if (fanartKey is not null)
            {
                try
                {
                    fanart = await _fanart.ReadArtistPictureAsync(fanartKey, artist.ArtistId, ct);
                }
                catch (FanartException)
                {
                    // Refused or away: the health check says so, and a stored picture stays.
                    keepPicture = true;
                }
            }

            if (fanart is null && about.WikidataId is { } entity)
            {
                try
                {
                    picture = await _wikimedia.ReadPictureAsync(entity, ct);
                }
                catch (WikimediaException)
                {
                    keepPicture = true;
                }
            }

            var releases = albums.DistinctBy(album => album.Id).Select(album => new
            {
                ReleaseGroupId = album.Id,
                album.Title,
                AlbumKindId = (int?)MusicMetadata.Kind(album.PrimaryType),
                SecondaryKindIds = (album.SecondaryTypes ?? []).Select(type => (int)MusicMetadata.SecondaryKind(type)).Distinct().Order().ToArray(),
                album.FirstReleaseDate
            });
            await SaveAsync(context, new MusicArtistData(artist.Id, Kind(about.Type), fanart?.Url ?? picture?.Url, fanart?.PageUrl ?? picture?.PageUrl, picture?.Author, picture?.License, picture?.LicenseUrl, keepPicture),
                JsonSerializer.Serialize(releases), ct);
        }

        private static ArtistKind? Kind(string? type) => type switch
        {
            null => null,
            "Person" => ArtistKind.Person,
            "Group" or "Orchestra" or "Choir" => ArtistKind.Group,
            _ => ArtistKind.Other
        };

        // Without releases the stored discography stays. A source that could not be read keeps the stored picture; where there is none, the other source's is taken.
        public Task SaveAsync(LogicContext context, MusicArtistData data, string? releases, CancellationToken cancellationToken) => context.ExecuteBatchAsync(async (ctx, ct) =>
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "MusicArtists" AS artist ("PersonId", "ArtistKindId", "PictureSourceUrl", "PicturePageUrl", "PictureAuthor", "PictureLicense", "PictureLicenseUrl")
                VALUES
                    (@Id, @ArtistKindId, @PictureSourceUrl, @PicturePageUrl, @PictureAuthor, @PictureLicense, @PictureLicenseUrl)
                ON CONFLICT ("PersonId") DO UPDATE SET
                    "ArtistKindId" = COALESCE(excluded."ArtistKindId", artist."ArtistKindId"),
                    "PictureSourceUrl" = CASE WHEN @KeepPicture AND (artist."PictureSourceUrl" IS NOT NULL OR excluded."PictureSourceUrl" IS NULL) THEN artist."PictureSourceUrl" ELSE excluded."PictureSourceUrl" END,
                    "PicturePageUrl" = CASE WHEN @KeepPicture AND (artist."PictureSourceUrl" IS NOT NULL OR excluded."PictureSourceUrl" IS NULL) THEN artist."PicturePageUrl" ELSE excluded."PicturePageUrl" END,
                    "PictureAuthor" = CASE WHEN @KeepPicture AND (artist."PictureSourceUrl" IS NOT NULL OR excluded."PictureSourceUrl" IS NULL) THEN artist."PictureAuthor" ELSE excluded."PictureAuthor" END,
                    "PictureLicense" = CASE WHEN @KeepPicture AND (artist."PictureSourceUrl" IS NOT NULL OR excluded."PictureSourceUrl" IS NULL) THEN artist."PictureLicense" ELSE excluded."PictureLicense" END,
                    "PictureLicenseUrl" = CASE WHEN @KeepPicture AND (artist."PictureSourceUrl" IS NOT NULL OR excluded."PictureSourceUrl" IS NULL) THEN artist."PictureLicenseUrl" ELSE excluded."PictureLicenseUrl" END,
                    "ReadAt" = now();
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            if (releases is null)
            {
                return true;
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "MusicArtistReleases" AS release
                WHERE
                    release."PersonId" = @Id
                    AND release."ReleaseGroupId" NOT IN (SELECT item."ReleaseGroupId" FROM jsonb_to_recordset(@Releases::jsonb) AS item ("ReleaseGroupId" text));

                INSERT INTO
                    "MusicArtistReleases" ("PersonId", "ReleaseGroupId", "Title", "AlbumKindId", "SecondaryKindIds", "FirstReleaseDate")
                SELECT
                    @Id,
                    item."ReleaseGroupId",
                    item."Title",
                    item."AlbumKindId",
                    item."SecondaryKindIds",
                    item."FirstReleaseDate"
                FROM
                    jsonb_to_recordset(@Releases::jsonb) AS item ("ReleaseGroupId" text, "Title" text, "AlbumKindId" smallint, "SecondaryKindIds" smallint[], "FirstReleaseDate" text)
                ON CONFLICT ("PersonId", "ReleaseGroupId") DO UPDATE SET
                    "Title" = excluded."Title",
                    "AlbumKindId" = excluded."AlbumKindId",
                    "SecondaryKindIds" = excluded."SecondaryKindIds",
                    "FirstReleaseDate" = excluded."FirstReleaseDate";
                """;
            sql.Parameters.Add(new MusicArtistReleasesData(data.Id, releases));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return true;
        }, cancellationToken);
    }
}
