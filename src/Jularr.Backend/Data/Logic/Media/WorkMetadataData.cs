using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Localization;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Provider;

namespace Jularr.Backend.Data.Logic.Media
{
    internal sealed class WorkRematchData : BaseData
    {
        public WorkRematchData(long id, string @namespace, string value, string canonicalTitle, int? releaseYear, long version)
        {
            Id = id;
            Namespace = @namespace;
            Value = value;
            CanonicalTitle = canonicalTitle;
            ReleaseYear = releaseYear;
            Version = version;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Namespace))]
        public string Namespace { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ExternalId))]
        public string Value { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string CanonicalTitle { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear))]
        public int? ReleaseYear { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Version))]
        public long Version { get; }
    }

    internal sealed class WorkMetadataData : BaseData
    {
        public WorkMetadataData(MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string @namespace, string value, string canonicalTitle, string? originalTitle, int? releaseYear, string externalIdentities,
            string units, string facts, string providerKey, DateOnly? releasedOn)
        {
            ReleasedOn = releasedOn;
            ProviderKey = providerKey;
            Facts = facts;
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            Namespace = @namespace;
            Value = value;
            CanonicalTitle = canonicalTitle;
            OriginalTitle = originalTitle;
            ReleaseYear = releaseYear;
            ExternalIdentities = externalIdentities;
            Units = units;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        // A provider classification never clears an existing or manual one.
        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Namespace))]
        public string Namespace { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Value))]
        public string Value { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string CanonicalTitle { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.OriginalTitle))]
        public string? OriginalTitle { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear))]
        public int? ReleaseYear { get; }

        // The provider's date wins; none keeps the stored one.
        [DataField(typeof(WorkFields), nameof(WorkFields.ReleasedOn))]
        public DateOnly? ReleasedOn { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ExternalIdentities))]
        public string ExternalIdentities { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Units))]
        public string Units { get; }

        // JSON rows of Key, Value and whether the value is in the instance language.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Facts))]
        public string Facts { get; }

        // Titles and facts belong to this provider.
        [DataField(typeof(ProviderFields), nameof(ProviderFields.Key))]
        public string ProviderKey { get; }

        // JSON rows of Language, Region, Title and Overview in other languages; each enabled language takes its best match.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Translations))]
        public string Translations { get; init; } = "[]";

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.OriginalLanguage))]
        public string? OriginalLanguage { get; init; }

        // The translated titles stored before stay: this read has none to replace them with.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.KeepsEditions))]
        public bool KeepsEditions { get; init; }

        // The subtype the provider's data suggests (Japanese animation as Anime); it names the subtype of a new title only, a refresh never changes one.
        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? ClassifiedSubtypeId { get; init; }
    }

    // A movie's length; a provider that knows none keeps the stored one.
    internal sealed class WorkRuntimeData : BaseData
    {
        public WorkRuntimeData(long id, int? runtimeMinutes)
        {
            Id = id;
            RuntimeMinutes = runtimeMinutes;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.RuntimeMinutes))]
        public int? RuntimeMinutes { get; }
    }

    // An album's kind as MusicBrainz names it; what it does not say keeps the stored value.
    internal sealed class MusicAlbumFactsData : BaseData
    {
        public MusicAlbumFactsData(long id, AlbumKind? albumKindId, AlbumSecondaryKind[]? secondaryKindIds, string? releaseId = null)
        {
            ReleaseId = releaseId;
            Id = id;
            AlbumKindId = albumKindId;
            SecondaryKindIds = secondaryKindIds;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.AlbumKindId))]
        public AlbumKind? AlbumKindId { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.AlbumSecondaryKindIds))]
        public AlbumSecondaryKind[]? SecondaryKindIds { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.AlbumReleaseId))]
        public string? ReleaseId { get; }
    }

    // A rating on a scale of ten and its number of votes; a catalog that gives none now keeps the stored one.
    internal sealed class WorkRatingData : BaseData
    {
        public WorkRatingData(long id, decimal? rating, int? votes)
        {
            Id = id;
            Rating = rating;
            Votes = votes;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Rating))]
        public decimal? Rating { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Votes))]
        public int? Votes { get; }
    }

    // A book's catalog editions, found again by language and format.
    internal sealed class WorkEditionsData : BaseData
    {
        public WorkEditionsData(long id, string editions)
        {
            Id = id;
            Editions = editions;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

        // JSON rows of LanguageCode, EditionFormatId, Title, Publisher, ReleaseYear and Identities (Namespace, Value).
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Editions))]
        public string Editions { get; }
    }

    // The provider's people of a Work, replacing what its last import stored.
    internal sealed class WorkPeopleData : BaseData
    {
        public WorkPeopleData(long id, string @namespace, string people)
        {
            Id = id;
            Namespace = @namespace;
            People = people;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

        // The provider whose person ids these are.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.PersonNamespace))]
        public string Namespace { get; }

        // JSON rows of ExternalId, Name, ImageUrl, PersonRoleId, Position, Credit and, for a unit, WorkUnitTypeId, ParentNumber and Number.        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.People))]
        public string People { get; }

        // The people stored for editions stay: this read knows none of them.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.KeepsEditions))]
        public bool KeepsEditions { get; init; }
    }

    // People a provider credits, by its ids: JSON rows of ExternalId, Name and ImageUrl and, once looked up, the TmdbId and ImdbId other catalogs know them by.
    internal sealed class ProviderPeopleData : BaseData
    {
        public ProviderPeopleData(string @namespace, string people)
        {
            Namespace = @namespace;
            People = people;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.PersonNamespace))]
        public string Namespace { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.People))]
        public string People { get; }
    }

    internal sealed class ProviderPersonIdData : BaseData
    {
        public ProviderPersonIdData(string externalId)
        {
            ExternalId = externalId;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ExternalId))]
        public string ExternalId { get; }
    }

    internal sealed class WorkIdentityCandidateData : BaseData
    {
        public WorkIdentityCandidateData(long id, MediaType mediaTypeId)
        {
            Id = id;
            MediaTypeId = mediaTypeId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }
    }

    internal sealed class WorkIdentityData : BaseData
    {
        public WorkIdentityData(string @namespace, string value, long workId)
        {
            Namespace = @namespace;
            Value = value;
            WorkId = workId;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Namespace))]
        public string Namespace { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Value))]
        public string Value { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }
    }

    // A provider entry that is a Work, with the poster Jularr keeps for it when the entry is the Work's own.
    internal sealed class WorkIdentityPosterData : BaseData
    {
        public WorkIdentityPosterData(string @namespace, string value, long workId, string? posterUrl)
        {
            Namespace = @namespace;
            Value = value;
            WorkId = workId;
            PosterUrl = posterUrl;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Namespace))]
        public string Namespace { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Value))]
        public string Value { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? PosterUrl { get; }
    }

    internal sealed class MetadataLanguageData : BaseData
    {
        public MetadataLanguageData(string locale)
        {
            Locale = locale;
        }

        [DataField(typeof(UiLocaleFields), nameof(UiLocaleFields.Locale))]
        public string Locale { get; }
    }

    // The series' own TheTVDB id (folder, nfo) next to the TMDB series it was verified with and, if the folder names one, its IMDb id.
    internal sealed class WorkTvdbCorrectionData : BaseData
    {
        public WorkTvdbCorrectionData(string tmdbTvId, string? imdbId, string tvdbId)
        {
            TmdbTvId = tmdbTvId;
            ImdbId = imdbId;
            TvdbId = tvdbId;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Value))]
        public string TmdbTvId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Value), false)]
        public string? ImdbId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Value))]
        public string TvdbId { get; }
    }

    internal sealed class WorkIdentityProbeData : BaseData
    {
        public WorkIdentityProbeData(string @namespace, string value)
        {
            Namespace = @namespace;
            Value = value;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Namespace))]
        public string Namespace { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Value))]
        public string Value { get; }
    }

    // The TheTVDB id a Work holds next to TMDB's id of the same series.
    internal sealed class SeriesIdentityLinkData : BaseData
    {
        public SeriesIdentityLinkData(string tmdbValue, string tvdbValue)
        {
            TmdbValue = tmdbValue;
            TvdbValue = tvdbValue;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Value))]
        public string TmdbValue { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Value))]
        public string TvdbValue { get; }
    }

    // JSON rows of Namespace and Value.
    internal sealed class WorkIdentityLookupData : BaseData
    {
        public WorkIdentityLookupData(string values)
        {
            Values = values;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ExternalIdentities))]
        public string Values { get; }
    }

    // The Works a Discover list names.
    internal sealed class DiscoverWorksData : BaseData
    {
        public DiscoverWorksData(long[] workIds)
        {
            WorkIds = workIds;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Ids))]
        public long[] WorkIds { get; }
    }

    // What a Discover card of a Work the profile may see shows of its library state.
    internal sealed class DiscoverCardStateData : BaseData
    {
        public DiscoverCardStateData(long workId, MediaStateType mediaStateTypeId, string? plexUrl, string? posterUrl, string? backdropUrl, CatalogFormat? catalogFormatId)
        {
            WorkId = workId;
            CatalogFormatId = catalogFormatId;
            MediaStateTypeId = mediaStateTypeId;
            PlexUrl = plexUrl;
            PosterUrl = posterUrl;
            BackdropUrl = backdropUrl;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.MediaStateTypeId))]
        public MediaStateType MediaStateTypeId { get; }

        [DataField(typeof(PlexFields), nameof(PlexFields.Url))]
        public string? PlexUrl { get; }

        // The images Jularr keeps for the Work; the provider's own stay in use until then.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? PosterUrl { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? BackdropUrl { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CatalogFormatId))]
        public CatalogFormat? CatalogFormatId { get; }
    }

    internal sealed class LibraryFilterData : BaseData
    {
        public LibraryFilterData(MediaType? mediaTypeId, MediaSubtype? mediaSubtypeId, string? query, LibrarySortType librarySortTypeId = LibrarySortType.RecentlyAdded)
        {
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            Query = query;
            LibrarySortTypeId = librarySortTypeId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId), false)]
        public MediaType? MediaTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId), false)]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Query), false)]
        public string? Query { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.LibrarySortTypeId))]
        public LibrarySortType LibrarySortTypeId { get; }
    }

    // What the library's page is narrowed to; the order is part of the statement.
    internal sealed class LibraryPageFilterData : BaseData
    {
        public LibraryPageFilterData(MediaType[] mediaTypeIds, MediaSubtype[] mediaSubtypeIds, int? releaseYearFrom, int? releaseYearTo, string? query,
            LibraryAvailabilityType[] availabilityTypeIds, ProgressStateType? progressStateId)
        {
            MediaTypeIds = mediaTypeIds;
            MediaSubtypeIds = mediaSubtypeIds;
            ReleaseYearFrom = releaseYearFrom;
            ReleaseYearTo = releaseYearTo;
            Query = query;
            AvailabilityTypeIds = availabilityTypeIds;
            ProgressStateId = progressStateId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear), false)]
        public int? ReleaseYearFrom { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear), false)]
        public int? ReleaseYearTo { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Query), false)]
        public string? Query { get; }

        [DataField(typeof(LibraryFilterFields), nameof(LibraryFilterFields.AvailabilityTypeIds))]
        public LibraryAvailabilityType[] AvailabilityTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ProgressStateId), false)]
        public ProgressStateType? ProgressStateId { get; }
    }

    // What a list of cards is narrowed to by the facts of its titles; empty or null narrows nothing.
    internal sealed class WorkFactFilterData : BaseData
    {
        public WorkFactFilterData(string[] genres, string[] excludedGenres, string[] audioLanguages, string[] subtitleLanguages, decimal? minimumRating)
        {
            Genres = genres;
            ExcludedGenres = excludedGenres;
            AudioLanguages = audioLanguages;
            SubtitleLanguages = subtitleLanguages;
            MinimumRating = minimumRating;
        }

        [DataField(typeof(LibraryFilterFields), nameof(LibraryFilterFields.Genres))]
        public string[] Genres { get; }

        [DataField(typeof(LibraryFilterFields), nameof(LibraryFilterFields.Genres))]
        public string[] ExcludedGenres { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] AudioLanguages { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] SubtitleLanguages { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Rating), false)]
        public decimal? MinimumRating { get; }
    }

    // What a profile's personal list is narrowed to and how it is ordered; no scope lists every type.
    internal sealed class WorkListFilterData : BaseData
    {
        public WorkListFilterData(MediaType[] mediaTypeIds, MediaSubtype[] mediaSubtypeIds, int? releaseYearFrom, int? releaseYearTo, ProgressStateType? progressStateId, LibrarySortType? librarySortTypeId,
            string? query = null)
        {
            ProgressStateId = progressStateId;
            Query = query;
            MediaTypeIds = mediaTypeIds;
            MediaSubtypeIds = mediaSubtypeIds;
            ReleaseYearFrom = releaseYearFrom;
            ReleaseYearTo = releaseYearTo;
            LibrarySortTypeId = librarySortTypeId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear), false)]
        public int? ReleaseYearFrom { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear), false)]
        public int? ReleaseYearTo { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ProgressStateId), false)]
        public ProgressStateType? ProgressStateId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.LibrarySortTypeId), false)]
        public LibrarySortType? LibrarySortTypeId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Query), false)]
        public string? Query { get; }
    }

    // The provider's series of a Work and the Work's place in it, or none.
    internal sealed class WorkFranchiseData : BaseData
    {
        public WorkFranchiseData(long workId, string? @namespace, string? externalId, string? name, decimal? position)
        {
            WorkId = workId;
            Namespace = @namespace;
            ExternalId = externalId;
            Name = name;
            Position = position;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(FranchiseFields), nameof(FranchiseFields.Namespace), false)]
        public string? Namespace { get; }

        [DataField(typeof(FranchiseFields), nameof(FranchiseFields.ExternalId), false)]
        public string? ExternalId { get; }

        [DataField(typeof(FranchiseFields), nameof(FranchiseFields.Name), false)]
        public string? Name { get; }

        [DataField(typeof(FranchiseFields), nameof(FranchiseFields.Position), false)]
        public decimal? Position { get; }
    }

    // An administrator's series of a Work by name, or none to leave it to the providers.
    internal sealed class WorkFranchiseChoiceData : BaseData
    {
        public WorkFranchiseChoiceData(long workId, string? name, decimal? position)
        {
            WorkId = workId;
            Name = name;
            Position = position;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(FranchiseFields), nameof(FranchiseFields.Name), false)]
        public string? Name { get; }

        [DataField(typeof(FranchiseFields), nameof(FranchiseFields.Position), false)]
        public decimal? Position { get; }
    }
}
