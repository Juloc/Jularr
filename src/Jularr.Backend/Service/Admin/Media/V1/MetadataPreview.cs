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
            var kind = subtype is { } sub ? sub.ToString() : mediaType.ToString();
            var found = Endings.Select((ending, index) => new MetadataSearchResultV1("preview", kind + "-" + index.ToString(CultureInfo.InvariantCulture), query + ending,
                index == 1 ? "The Very Long Night of " + query : null, index == 3 ? null : 2024 - index,
                "Eine erfundene Beschreibung für die Vorschau: Jemand sucht etwas, findet etwas anderes und bleibt am Ende doch, weil die Geschichte noch nicht zu Ende erzählt ist.",
                null, mediaType == MediaType.Book ? "Erika Mustermann" : null)).ToList();
            if (mediaType != MediaType.Movie) return found;
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id",
                    work."CanonicalTitle",
                    work."ReleaseYear"::integer AS "ReleaseYear"
                FROM
                    "Works" AS work
                WHERE
                    work."MediaTypeId" = 1
                ORDER BY
                    work."Id"
                LIMIT 1;
                """;
            var here = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadSql.ReadOptionalAsync<PreviewWorkData>(sql, token), ct, mode: SqlAccessMode.ReadOnly);
            if (here is not null) found.Insert(1, new MetadataSearchResultV1("preview", "here", here.CanonicalTitle, null, here.ReleaseYear, null, here.Id));
            return found;
        }

        private sealed record PreviewWorkData(long Id, string CanonicalTitle, int? ReleaseYear);
    }
}
