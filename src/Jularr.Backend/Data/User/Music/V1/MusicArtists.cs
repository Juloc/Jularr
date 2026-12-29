using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.User.Music.V1
{
    // The artists by name; Letter is a first letter, "#" for names that start with none.
    public sealed class ReadMusicArtistsParametersV1 : BaseParameters
    {
        public ReadMusicArtistsParametersV1(int page = 1, int pageSize = 48, string? letter = null, string? query = null)
        {
            Page = page;
            PageSize = pageSize;
            Letter = letter;
            Query = query;
        }

        public int Page { get; }
        public int PageSize { get; }

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.Letter))]
        public string? Letter { get; }

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.Query))]
        public string? Query { get; }
    }

    public sealed class MusicArtistParametersV1 : BaseParameters
    {
        public MusicArtistParametersV1(long personId)
        {
            PersonId = personId;
        }

        [DataField(typeof(PersonFields), nameof(PersonFields.Id))]
        public long PersonId { get; }
    }

    public sealed class MusicArtistPictureParametersV1 : BaseParameters
    {
        public MusicArtistPictureParametersV1(long personId, int? w = null)
        {
            PersonId = personId;
            W = w;
        }

        [DataField(typeof(PersonFields), nameof(PersonFields.Id))]
        public long PersonId { get; }

        [DataField(typeof(CoverCacheFields), nameof(CoverCacheFields.Width))]
        public int? W { get; }
    }

    public sealed class MusicArtistItemV1(long id, string name, ArtistKind? artistKindId, int albumCount, string? pictureUrl) : BaseResponse
    {
        public long Id { get; } = id;
        public string Name { get; } = name;
        public ArtistKind? ArtistKindId { get; } = artistKindId;
        public int AlbumCount { get; } = albumCount;
        public string? PictureUrl { get; } = pictureUrl;
    }

    // An album the library has of this artist.
    public sealed class MusicArtistAlbumV1(long workId, string title, int? year, AlbumKind? albumKindId, AlbumSecondaryKind[] secondaryKindIds, string? posterUrl) : BaseResponse
    {
        public long WorkId { get; } = workId;
        public string Title { get; } = title;
        public int? Year { get; } = year;
        public AlbumKind? AlbumKindId { get; } = albumKindId;
        public AlbumSecondaryKind[] SecondaryKindIds { get; } = secondaryKindIds;
        public string? PosterUrl { get; } = posterUrl;
    }

    // A release group MusicBrainz names that the library has no file of. WorkId is its title in Jularr, when there is one yet; CoverUrl answers 404 without a cover.
    public sealed class MusicArtistReleaseV1(string releaseGroupId, string title, AlbumKind? albumKindId, AlbumSecondaryKind[] secondaryKindIds, string? firstReleaseDate, long? workId,
        string coverUrl) : BaseResponse
    {
        public string ReleaseGroupId { get; } = releaseGroupId;
        public string Title { get; } = title;
        public AlbumKind? AlbumKindId { get; } = albumKindId;
        public AlbumSecondaryKind[] SecondaryKindIds { get; } = secondaryKindIds;
        public string? FirstReleaseDate { get; } = firstReleaseDate;
        public long? WorkId { get; } = workId;
        public string CoverUrl { get; } = coverUrl;
    }

    public sealed class MusicMissingAlbumParametersV1 : BaseParameters
    {
        public MusicMissingAlbumParametersV1(long personId, string releaseGroupId, int? w = null)
        {
            PersonId = personId;
            ReleaseGroupId = releaseGroupId;
            W = w;
        }

        [DataField(typeof(PersonFields), nameof(PersonFields.Id))]
        public long PersonId { get; }

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.ReleaseGroupId))]
        public string ReleaseGroupId { get; }

        [DataField(typeof(CoverCacheFields), nameof(CoverCacheFields.Width))]
        public int? W { get; }
    }

    public sealed class MusicAlbumWorkV1(long workId) : BaseResponse
    {
        public long WorkId { get; } = workId;
    }

    // The artist itself; the author and licence belong to a Wikimedia picture and are empty for an album's cover.
    public sealed class MusicArtistHeadV1(long id, string name, ArtistKind? artistKindId, string? pictureUrl, string? picturePageUrl, string? pictureAuthor, string? pictureLicense,
        string? pictureLicenseUrl, bool isUnread = false) : BaseResponse
    {
        public long Id { get; } = id;
        public string Name { get; } = name;
        public ArtistKind? ArtistKindId { get; } = artistKindId;
        public string? PictureUrl { get; } = pictureUrl;
        public string? PicturePageUrl { get; } = picturePageUrl;
        public string? PictureAuthor { get; } = pictureAuthor;
        public string? PictureLicense { get; } = pictureLicense;
        public string? PictureLicenseUrl { get; } = pictureLicenseUrl;

        // Its discography was never read from MusicBrainz, and it has an id there to read it by.
        public bool IsUnread { get; } = isUnread;
    }

    // OwnAlbumCount of AllAlbumCount: albums proper (no EP, single, live record or compilation), ours of those we have and those we lack.
    public sealed class MusicArtistV1(MusicArtistHeadV1 artist, IReadOnlyList<MusicArtistAlbumV1> albums, IReadOnlyList<MusicArtistReleaseV1> missing, int ownAlbumCount,
        int allAlbumCount) : BaseResponse
    {
        public int OwnAlbumCount { get; } = ownAlbumCount;
        public int AllAlbumCount { get; } = allAlbumCount;
        public MusicArtistHeadV1 Artist { get; } = artist;
        public IReadOnlyList<MusicArtistAlbumV1> Albums { get; } = albums;
        public IReadOnlyList<MusicArtistReleaseV1> Missing { get; } = missing;
    }
}
