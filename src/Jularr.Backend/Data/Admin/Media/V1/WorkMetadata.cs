using System.Globalization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Admin.Media.V1
{
    public sealed class SearchMetadataParametersV1 : BaseParameters
    {
    }

    public sealed class SearchMetadataDataV1 : BaseData
    {
        public SearchMetadataDataV1(MediaType mediaTypeId, string query, int? releaseYear = null, MediaSubtype? mediaSubtypeId = null)
        {
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            Query = query;
            ReleaseYear = releaseYear;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Query))]
        public string Query { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear))]
        public int? ReleaseYear { get; }

        public override void Validate()
        {
            base.Validate();

            if (!MediaSubtypes.Fits(MediaTypeId, MediaSubtypeId))
            {
                throw new DataValidationException(nameof(MediaSubtypeId), "unknown_catalog_value");
            }
        }
    }

    // Another provider entry for a Work matched to the wrong one; title and year come from the chosen result.
    public sealed class RematchWorkDataV1 : BaseData
    {
        public RematchWorkDataV1(string @namespace, string externalId, string title, int? releaseYear, long version)
        {
            Namespace = @namespace;
            ExternalId = externalId;
            Title = title;
            ReleaseYear = releaseYear;
            Version = version;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Namespace))]
        public string Namespace { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ExternalId))]
        public string ExternalId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear))]
        public int? ReleaseYear { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Version))]
        public long Version { get; }
    }

    // How many units of one kind a new match would delete.
    public sealed class RematchLossV1 : BaseResponse
    {
        public RematchLossV1(WorkUnitType workUnitTypeId, int count)
        {
            WorkUnitTypeId = workUnitTypeId;
            Count = count;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitTypeId))]
        public WorkUnitType WorkUnitTypeId { get; }

        [DataField(typeof(MediaImportFields), nameof(MediaImportFields.Count))]
        public int Count { get; }
    }

    public sealed class MetadataSearchResultV1 : BaseResponse
    {
        public MetadataSearchResultV1(string @namespace, string externalId, string title, string? originalTitle, int? releaseYear, string? overview, long? workId, string? author = null,
            string? posterUrl = null)
        {
            PosterUrl = posterUrl;
            Namespace = @namespace;
            ExternalId = externalId;
            Author = author;
            Title = title;
            OriginalTitle = originalTitle;
            ReleaseYear = releaseYear;
            Overview = overview;
            WorkId = workId;
        }

        // The provider: tmdb_movie, tvdb, openlibrary, anilist, musicbrainz or igdb.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Namespace))]
        public string Namespace { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ExternalId))]
        public string ExternalId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Author))]
        public string? Author { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.OriginalTitle))]
        public string? OriginalTitle { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear))]
        public int? ReleaseYear { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Overview))]
        public string? Overview { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? PosterUrl { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id), false)]
        public long? WorkId { get; }
    }

    public sealed class ImportMetadataWorkDataV1 : BaseData
    {
        public ImportMetadataWorkDataV1(MediaType mediaTypeId, string externalId, MediaSubtype? mediaSubtypeId = null, string? @namespace = null, bool monitor = false, bool searchNow = false)
        {
            Monitor = monitor;
            SearchNow = searchNow;
            Namespace = @namespace;
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            ExternalId = externalId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ExternalId))]
        public string ExternalId { get; }

        // Books name their provider; without one Open Library is meant.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Namespace), false)]
        public string? Namespace { get; }

        // Like adding in Sonarr: the title is monitored, and searched now or by the feed and the later searches. Games are monitored per platform and stay unmonitored here.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Monitor), false)]
        public bool Monitor { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.SearchNow), false)]
        public bool SearchNow { get; }

        public override void Validate()
        {
            // TMDB, AniList and IGDB ids are numbers; books use Open Library ids, albums MusicBrainz ids.
            base.Validate();
            if (!MediaSubtypes.Fits(MediaTypeId, MediaSubtypeId))
            {
                throw new DataValidationException(nameof(MediaSubtypeId), "unknown_catalog_value");
            }

            if (MediaTypeId is MediaType.Movie or MediaType.Series && !int.TryParse(ExternalId, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                throw new DataValidationException(nameof(ExternalId), "invalid_type");
            }
        }
    }
}
