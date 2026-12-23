using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.MusicBrainz;
using Jularr.Integrations.Logic.MusicBrainz;

namespace Jularr.Backend.Service.Admin.Media.V1
{
    // MusicBrainz lookups and imports: an album is the Work, its tracks are the units.
    internal sealed class MusicMetadata(MusicBrainzClient musicBrainz, CoverStore covers)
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

        public async Task<MusicBrainzAlbumDetails> ReadAsync(string id, CancellationToken ct)
        {
            try
            {
                return await musicBrainz.ReadAsync(id, ct);
            }
            catch (MusicBrainzException exception)
            {
                throw Translate(exception);
            }
        }

        public async Task<long> ImportAsync(LogicContext context, string id, CancellationToken ct)
        {
            // Read before the short write batch.
            var details = await ReadAsync(id, ct);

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
            var saved = await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                var workId = await ctx.SaveWorkMetadataAsync(data, token);
                await ctx.SaveWorkPeopleAsync(WorkPeopleLogic.Data(workId, Namespace, people), token);
                await ctx.SaveMusicAlbumAsync(new MusicAlbumFactsData(workId, Kind(album.PrimaryType), album.SecondaryTypes?.Select(SecondaryKind).Distinct().ToArray()), token);
                return workId;
            }, ct);

            // The cover is kept locally.
            await covers.StoreAsync(context, saved, ct);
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
