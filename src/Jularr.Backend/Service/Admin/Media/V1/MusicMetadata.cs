using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.MusicBrainz;
using Jularr.Integrations.Logic.MusicBrainz;
using Microsoft.Extensions.Caching.Memory;

namespace Jularr.Backend.Service.Admin.Media.V1
{
    // MusicBrainz lookups and imports: an album is the Work, its tracks are the units.
    internal sealed class MusicMetadata(MusicBrainzClient musicBrainz, CoverStore covers, IMemoryCache cache)
    {
        public const string Namespace = "musicbrainz";

        public static bool Handles(MediaType mediaType) => mediaType == MediaType.Music;

        public async Task<IReadOnlyList<MusicBrainzAlbum>> SearchAsync(string query, int? year, CancellationToken ct)
        {
            try
            {
                var results = await musicBrainz.SearchAsync(query, ct);
                return year is { } wanted ? [.. results.OrderByDescending(result => result.Year == wanted)] : results;
            }
            catch (MusicBrainzException exception)
            {
                throw Translate(exception);
            }
        }

        public async Task<IReadOnlyList<MusicBrainzAlbum>> DiscoverAsync(IReadOnlyList<string> tags, int? yearFrom, int? yearTo, int page, CancellationToken ct, IReadOnlyList<string>? excludedTags = null)
        {
            try
            {
                return await musicBrainz.DiscoverAsync(tags, yearFrom, yearTo, page, ct, excludedTags);
            }
            catch (MusicBrainzException exception)
            {
                throw Translate(exception);
            }
        }

        // MusicBrainz's new albums of the last weeks, ListenBrainz's most played of the month.
        public async Task<IReadOnlyList<MusicBrainzAlbum>> ReadFeedAsync(bool newest, DateOnly today, int page, CancellationToken ct)
        {
            try
            {
                return newest ? await musicBrainz.ReadNewAlbumsAsync(today.AddDays(-60), today, page, ct) : await musicBrainz.ReadPopularAlbumsAsync(page, ct);
            }
            catch (MusicBrainzException exception)
            {
                throw Translate(exception);
            }
        }

        public async Task<MusicBrainzAlbumDetails> ReadAsync(string id, CancellationToken ct, string? releaseId = null)
        {
            try
            {
                return await musicBrainz.ReadAsync(id, ct, releaseId);
            }
            catch (MusicBrainzException exception)
            {
                throw Translate(exception);
            }
        }

        // The editions of an album stay for an hour; a failure is never kept and never an empty list.
        public async Task<IReadOnlyList<MusicBrainzEdition>> ReadEditionsAsync(string releaseGroupId, CancellationToken ct)
        {
            var key = "musicbrainz.editions." + releaseGroupId;
            if (cache.TryGetValue(key, out IReadOnlyList<MusicBrainzEdition>? kept))
            {
                return kept!;
            }

            try
            {
                var editions = await musicBrainz.ReadEditionsAsync(releaseGroupId, ct);
                return cache.Set(key, editions, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1), Size = 1 });
            }
            catch (MusicBrainzException exception)
            {
                throw Translate(exception);
            }
        }

        public async Task<long> ImportAsync(LogicContext context, string id, CancellationToken ct)
        {
            // Read before the short write batch; an album keeps following its edition.
            var entry = await ReadEntryAsync(context, id, ct);
            var saved = await context.ExecuteBatchAsync(entry.SaveAsync, ct);

            // The cover is kept locally.
            await covers.StoreAsync(context, saved, ct);
            return saved;
        }

        // An album as MusicBrainz has it now, in the edition it has here, nothing stored yet.
        public async Task<MetadataEntry> ReadEntryAsync(LogicContext context, string id, CancellationToken ct)
        {
            var chosen = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadMusicReleaseAsync(new MusicAlbumLookupData([id]), token), ct);
            MusicBrainzAlbumDetails details;
            var isGone = false;
            try
            {
                details = await ReadAsync(id, ct, chosen?.ReleaseId);
            }
            catch (KeyNotFoundException) when (chosen is not null)
            {
                // MusicBrainz no longer has that edition: the album takes the earliest official one.
                details = await ReadAsync(id, ct);
                isGone = true;
            }

            return new MetadataEntry("[]", Songs(details), async (ctx, token) =>
            {
                if (isGone && details.Tracks.Count > 0)
                {
                    await ctx.MoveToEditionAsync(new WorkIdData(chosen!.WorkId), Songs(details), token);
                }

                return await SaveAsync(ctx, details, token);
            });
        }

        public static MusicSongData[] Songs(MusicBrainzAlbumDetails details) =>
            [.. details.Tracks.Select(track => new MusicSongData(track.Number, track.Disc, track.Title, track.RecordingId, track.DurationMs))];

        // The album with its songs, people and facts as the edition read names them.
        public static async Task<long> SaveAsync(LogicContext ctx, MusicBrainzAlbumDetails details, CancellationToken ct)
        {
            var album = details.Album;
            var facts = new[]
            {
                new { Key = "Poster", Value = MusicBrainzClient.CoverUrl(album.Id), Localized = false },
                // Genre names as MusicBrainz writes them, in no instance language.
                new { Key = "Genres", Value = string.Join(", ", album.Genres), Localized = false }
            }.Where(fact => !string.IsNullOrWhiteSpace(fact.Value));
            var tracks = details.Tracks.Select(track => new { Track = track.Number, track.Title, Disc = track.Disc, track.DurationMs, track.RecordingId });
            var data = new WorkMetadataData(MediaType.Music, null, Namespace, album.Id, album.Title, null, album.Year is >= 1800 and <= 2200 ? album.Year : null, "[]", JsonSerializer.Serialize(tracks),
                JsonSerializer.Serialize(facts), Namespace, null);

            // The album's artists, and a track's own where they differ.
            var people = WorkPeopleLogic.Rows(album.People)
                .Concat(details.Tracks.SelectMany(track => WorkPeopleLogic.Rows(track.People, WorkUnitType.Track, null, track.Number))).ToArray();
            var saved = await ctx.SaveWorkMetadataAsync(data, ct);
            await ctx.SaveWorkPeopleAsync(WorkPeopleLogic.Data(saved, Namespace, people), ct);
            await ctx.SaveMusicAlbumAsync(new MusicAlbumFactsData(saved, Kind(album.PrimaryType), album.SecondaryTypes?.Select(SecondaryKind).Distinct().ToArray(), details.ReleaseId), ct);
            return saved;
        }

        internal static AlbumKind? Kind(string? primaryType) => primaryType switch
        {
            null => null,
            "Album" => AlbumKind.Album,
            "EP" => AlbumKind.Ep,
            "Single" => AlbumKind.Single,
            "Broadcast" => AlbumKind.Broadcast,
            _ => AlbumKind.Other
        };

        internal static AlbumSecondaryKind SecondaryKind(string type) => type switch
        {
            "Live" => AlbumSecondaryKind.Live,
            "Compilation" => AlbumSecondaryKind.Compilation,
            "Soundtrack" => AlbumSecondaryKind.Soundtrack,
            "Remix" => AlbumSecondaryKind.Remix,
            _ => AlbumSecondaryKind.Other
        };

        private static Exception Translate(MusicBrainzException exception) => exception.Failure switch
        {
            MusicBrainzFailure.NotFound => new KeyNotFoundException("MusicBrainz does not know this album."),
            MusicBrainzFailure.RateLimited => new ServiceUnavailableException("metadata_rate_limited"),
            _ => new ServiceUnavailableException("metadata_unavailable")
        };
    }
}
