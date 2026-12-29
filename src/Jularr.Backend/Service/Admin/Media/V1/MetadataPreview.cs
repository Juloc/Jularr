using System.Globalization;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.Media.V1
{
    // The preview (JULARR_PREVIEW) asks no catalog: each kind answers a title search with made-up titles after a moment, so the window can be tried. Games have no key there and music never answers;
    // the films answer also with one title of the library. None of the made-up titles can be added.
    internal static class MetadataPreview
    {
        public static IReadOnlyList<ProviderDetailsV1> Providers { get; } =
            [.. new[] { "tmdb", "tvdb", "anilist", "openlibrary", "musicbrainz", "igdb" }.Select((key, index) => new ProviderDetailsV1(index + 1, key, true, key != "igdb"))];

        // What a made-up entry holds, for the question before a new match: a first season of thirteen episodes and two volumes.
        public static string Units { get; } = "[" + string.Join(',', new[] { "{\"Season\":1}" }
            .Concat(Enumerable.Range(1, 13).Select(episode => "{\"Season\":1,\"Episode\":" + episode.ToString(CultureInfo.InvariantCulture) + "}"))
            .Concat(["{\"Volume\":1}", "{\"Volume\":2}"])) + "]";

        // What a made-up title says after the words that were typed.
        private static readonly string[] Endings =
        [
            "", " und die sehr lange Reise durch die Nacht, die niemand mehr vergessen wird (Erweiterte Fassung)", ": Das Erbe der Nordküste", " 2", " – Rückkehr nach Hause"
        ];

        public static async Task<IReadOnlyList<MetadataSearchResultV1>> AnswerAsync(LogicContext context, MediaType mediaType, MediaSubtype? subtype, string query, CancellationToken ct)
        {
            // Each kind takes its own time, between 0.7 and 4 seconds.
            await Task.Delay(700 + ((int)mediaType * 977 + (int)(subtype ?? 0) * 1409) % 3300, ct);
            if (mediaType == MediaType.Music) throw new ServiceUnavailableException("metadata_unavailable");
            var catalog = mediaType switch { MediaType.Movie => "tmdb_movie", MediaType.Series => "tvdb", MediaType.Game => "igdb", _ => subtype is null ? "openlibrary" : "anilist" };
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id",
                    work."CanonicalTitle",
                    work."ReleaseYear"::integer AS "ReleaseYear",
                    work."MediaTypeId"::integer AS "MediaTypeId",
                    cover."LocalUrl" AS "PosterUrl"
                FROM
                    "Works" AS work
                    JOIN "WorkCovers" AS cover ON cover."WorkId" = work."Id" AND cover."CoverKindId" = 1 AND cover."StoredAt" IS NOT NULL
                ORDER BY
                    work."MediaTypeId" <> 1,
                    work."Id"
                LIMIT 4;
                """;
            var library = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadSql.ReadListAsync<PreviewWorkData>(sql, token), ct, mode: SqlAccessMode.ReadOnly);
            // Every second title has a picture, the cover of a title of the library, so both rows can be judged; each kind begins elsewhere.
            var shift = (int)mediaType + (int)(subtype ?? 0);
            var found = Endings.Select((ending, index) => new MetadataSearchResultV1(catalog, Id(catalog, shift * 10 + index), query + ending,
                index == 1 ? "The Very Long Night of " + query : null, index == 3 ? null : 2024 - index,
                "Eine erfundene Beschreibung für die Vorschau: Jemand sucht etwas, findet etwas anderes und bleibt am Ende doch, weil die Geschichte noch nicht zu Ende erzählt ist.",
                null, mediaType == MediaType.Book ? "Erika Mustermann" : null, (index + shift) % 2 == 0 && library.Count > 0 ? library[(index / 2 + shift) % library.Count].PosterUrl : null)).ToList();
            // one title of the library among the films
            if (mediaType == MediaType.Movie && library.FirstOrDefault(work => work.MediaTypeId == (int)MediaType.Movie) is { } here)
            {
                found.Insert(1, new MetadataSearchResultV1(catalog, Id(catalog, 999), here.CanonicalTitle, null, here.ReleaseYear, null, here.Id, null, here.PosterUrl));
            }

            return found;
        }

        // An id in the shape the catalog's own are, so the way to its page shows as it will.
        private static string Id(string catalog, int number) => catalog == "openlibrary" ? "OL99" + number.ToString("000000", CultureInfo.InvariantCulture) + "W"
            : (99_000_000 + number).ToString(CultureInfo.InvariantCulture);

        private sealed record PreviewWorkData(long Id, string CanonicalTitle, int? ReleaseYear, int MediaTypeId, string PosterUrl);
    }
}
