using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Provider;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Provider;
using Jularr.Backend.Service.Admin.Provider.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Hardcover;
using Jularr.Integrations.Data.OpenLibrary;
using Jularr.Integrations.Logic.Hardcover;
using Jularr.Integrations.Logic.OpenLibrary;
using Microsoft.AspNetCore.DataProtection;

namespace Jularr.Backend.Service.Admin.Media.V1
{
    // Open Library lookups and imports for books and light novels; Hardcover, where it has a token, names their series.
    internal sealed class BookMetadata(OpenLibraryClient openLibrary, HardcoverClient hardcover, IDataProtectionProvider protection, CoverStore covers)
    {
        public const string Namespace = "openlibrary";

        public static bool Handles(MediaType mediaType) => mediaType == MediaType.Book;

        // Open Library's trending list is global, not regional.
        public async Task<IReadOnlyList<OpenLibraryResult>> ReadTrendingAsync(int page, CancellationToken ct, string period = "weekly")
        {
            try
            {
                return await openLibrary.ReadTrendingAsync(page, ct, period);
            }
            catch (OpenLibraryException exception)
            {
                throw Translate(exception);
            }
        }

        public async Task<IReadOnlyList<OpenLibraryResult>> SearchFilteredAsync(IReadOnlyList<string> subjects, int? yearFrom, int? yearTo, string? language, bool newest, int page,
            CancellationToken ct, IReadOnlyList<string>? excludedSubjects = null)
        {
            try
            {
                return await openLibrary.SearchFilteredAsync(subjects, yearFrom, yearTo, language, newest, page, ct, excludedSubjects);
            }
            catch (OpenLibraryException exception)
            {
                throw Translate(exception);
            }
        }

        public async Task<IReadOnlyList<OpenLibraryResult>> SearchAsync(string query, int? year, CancellationToken ct)
        {
            try
            {
                var results = await openLibrary.SearchAsync(query, 20, ct);
                return year is { } wanted ? [.. results.OrderByDescending(result => result.Year == wanted)] : results;
            }
            catch (OpenLibraryException exception)
            {
                throw Translate(exception);
            }
        }

        public async Task<OpenLibraryWork> ReadAsync(string workId, CancellationToken ct)
        {
            try
            {
                return await openLibrary.ReadWorkAsync(workId, ct);
            }
            catch (OpenLibraryException exception)
            {
                throw Translate(exception);
            }
        }

        public async Task<OpenLibraryWork?> ReadWorkForIsbnAsync(string isbn, CancellationToken ct)
        {
            try
            {
                return await openLibrary.ReadWorkForIsbnAsync(isbn, ct);
            }
            catch (OpenLibraryException exception)
            {
                throw Translate(exception);
            }
        }

        // Edition details are looked up only when an administrator opens the comparison.
        public async Task<IReadOnlyList<OpenLibraryEdition>> ReadEditionsAsync(string workId, CancellationToken ct)
        {
            try
            {
                return await openLibrary.ReadEditionsAsync(workId, ct);
            }
            catch (OpenLibraryException exception)
            {
                throw Translate(exception);
            }
        }

        public async Task<long> ImportAsync(LogicContext context, MediaSubtype? subtype, string workId, CancellationToken ct)
        {
            // Read before the short write batch.
            var entry = await ReadEntryAsync(context, subtype, workId, ct, keepsStored: true);
            var saved = await context.ExecuteBatchAsync(entry.SaveAsync, ct);

            // The cover is kept locally.
            await covers.StoreAsync(context, saved, ct);
            return saved;
        }

        // A book as Open Library has it now, nothing stored yet.
        // keepsStored: a refresh keeps what a failed read would otherwise take away; a new match must not keep the old book's.
        public async Task<MetadataEntry> ReadEntryAsync(LogicContext context, MediaSubtype? subtype, string workId, CancellationToken ct, bool keepsStored = false)
        {
            var work = await ReadAsync(workId, ct);

            var facts = new[]
            {
                new { Key = "Overview", Value = TextLimit.Cut(work.Description, 4000), Localized = false },
                new { Key = "Poster", Value = OpenLibraryClient.CoverUrl(work.CoverId), Localized = false }
            }.Where(fact => !string.IsNullOrWhiteSpace(fact.Value));
            var data = new WorkMetadataData(MediaType.Book, subtype, Namespace, work.WorkId, TextLimit.Cut(work.Title, 500)!, null, work.Year is >= 1800 and <= 2200 ? work.Year : null, "[]", "[]",
                JsonSerializer.Serialize(facts), Namespace, null);
            // Editions are a bonus: without them the book is still the book.
            IReadOnlyList<OpenLibraryEdition> found;
            var editionsFailed = false;
            try
            {
                found = await openLibrary.ReadEditionsAsync(workId, ct);
            }
            catch (OpenLibraryException)
            {
                found = [];
                editionsFailed = true;
            }

            var keepsEditions = keepsStored && editionsFailed;

            var editions = WorkEditionLogic.Choose(found);
            data = new WorkMetadataData(data.MediaTypeId, data.MediaSubtypeId, data.Namespace, data.Value, data.CanonicalTitle, data.OriginalTitle, data.ReleaseYear, data.ExternalIdentities,
                data.Units, data.Facts, data.ProviderKey, data.ReleasedOn)
            {
                KeepsEditions = keepsEditions,
                Translations = JsonSerializer.Serialize(editions.Where(item => item.Edition.Title is not null && item.Language.Length == 2)
                    .Select(item => new { item.Language, Region = (string?)null, item.Edition.Title, Overview = (string?)null })),
                OriginalLanguage = found.Where(edition => edition.Language is not null).OrderBy(edition => edition.Year ?? int.MaxValue)
                    .Select(edition => LanguageCodes.ToTwoLetter(edition.Language)).FirstOrDefault(code => code is { Length: 2 })
            };
            var (series, seriesFailed) = await ReadSeriesAsync(context, found, ct);
            // Without an answer, "no series" says nothing about the book.
            var keepsSeries = keepsEditions || keepsStored && seriesFailed && series is null;
            var people = WorkPeopleLogic.Rows(work.People)
                .Concat(editions.SelectMany(item => WorkPeopleLogic.Rows(item.Edition.People, editionLanguage: item.Language, editionFormat: item.Format))).ToArray();
            return new MetadataEntry(data.Units, [], async (ctx, token) =>
            {
                var savedId = await ctx.SaveWorkMetadataAsync(data, token);
                if (!keepsEditions) await ctx.SaveWorkEditionsAsync(WorkEditionLogic.Data(savedId, editions), token);
                if (!keepsSeries) await ctx.SaveWorkFranchiseAsync(new WorkFranchiseData(savedId, series?.Namespace, series?.ExternalId, series?.Name, series?.Position), token);
                var credits = WorkPeopleLogic.Data(savedId, Namespace, people);
                await ctx.SaveWorkPeopleAsync(new WorkPeopleData(credits.Id, credits.Namespace, credits.People) { KeepsEditions = keepsEditions }, token);
                return savedId;
            });
        }

        private async Task<((string Namespace, string ExternalId, string Name, decimal? Position)? Series, bool Failed)> ReadSeriesAsync(LogicContext context,
            IReadOnlyList<OpenLibraryEdition> editions, CancellationToken ct)
        {
            var failed = false;
            if (await ConnectHardcoverAsync(context, ct) is { } connection)
            {
                try
                {
                    if ((await hardcover.ReadSeriesAsync(connection, [.. editions.SelectMany(edition => edition.Isbns).Distinct(StringComparer.Ordinal)], ct)).FirstOrDefault() is { } found)
                    {
                        return (("hardcover", found.Id.ToString(CultureInfo.InvariantCulture), TextLimit.Cut(found.Name, 300)!, found.Position), false);
                    }
                }
                catch (HardcoverException)
                {
                    // Open Library's series text stays.
                    failed = true;
                }
            }

            // Open Library's series text also names publishers' lines ("Penguin Classics"); only a numbered one is a series.
            return (editions.SelectMany(edition => edition.Series).Select(FranchiseLogic.ReadSeries).OfType<(string Name, decimal? Position)>()
                .Where(item => item.Position is not null).Select(item => ((string Namespace, string ExternalId, string Name, decimal? Position)?)("openlibrary",
                    FranchiseLogic.SeriesKey(item.Name), TextLimit.Cut(item.Name, 300)!, item.Position)).FirstOrDefault(), failed);
        }

        // Hardcover takes part once its token is stored and it is switched on.
        private async Task<HardcoverConnection?> ConnectHardcoverAsync(LogicContext context, CancellationToken ct)
        {
            var credential = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadProviderCredentialAsync(new ProviderParameters("hardcover"), token), ct);
            if (credential is not { IsEnabled: true, ProtectedSecret: { } secret })
            {
                return null;
            }

            byte[] clear;
            try
            {
                clear = protection.CreateProtector(SaveProviderSecretV1.ProtectorPurpose).Unprotect(secret);
            }
            catch (CryptographicException)
            {
                return null;
            }

            try
            {
                return new HardcoverConnection(Encoding.UTF8.GetString(clear));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clear);
            }
        }

        private static Exception Translate(OpenLibraryException exception) => exception.Failure switch
        {
            OpenLibraryFailure.NotFound => new KeyNotFoundException("Open Library does not know this work."),
            OpenLibraryFailure.RateLimited => new ServiceUnavailableException("metadata_rate_limited"),
            _ => new ServiceUnavailableException("metadata_unavailable")
        };
    }
}
