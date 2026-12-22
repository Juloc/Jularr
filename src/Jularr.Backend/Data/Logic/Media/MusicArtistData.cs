using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Logic.Media
{
    // An artist whose discography is due: the person, its MusicBrainz id.
    internal sealed class MusicArtistDueData(long id, string artistId) : BaseData
    {
        public long Id { get; } = id;
        public string ArtistId { get; } = artistId;
    }

    // What one read found. KeepPicture leaves the stored picture, when Wikimedia could not be read.
    internal sealed class MusicArtistData(long id, ArtistKind? artistKindId, string? pictureSourceUrl, string? picturePageUrl, string? pictureAuthor, string? pictureLicense,
        string? pictureLicenseUrl, bool keepPicture) : BaseData
    {
        [DataField(typeof(PersonFields), nameof(PersonFields.Id))]
        public long Id { get; } = id;

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.ArtistKindId))]
        public ArtistKind? ArtistKindId { get; } = artistKindId;

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.Address))]
        public string? PictureSourceUrl { get; } = pictureSourceUrl;

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.Address))]
        public string? PicturePageUrl { get; } = picturePageUrl;

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.Author))]
        public string? PictureAuthor { get; } = pictureAuthor;

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.License))]
        public string? PictureLicense { get; } = pictureLicense;

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.Address))]
        public string? PictureLicenseUrl { get; } = pictureLicenseUrl;

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.KeepPicture))]
        public bool KeepPicture { get; } = keepPicture;
    }

    internal sealed class MusicArtistReleasesData(long id, string releases) : BaseData
    {
        [DataField(typeof(PersonFields), nameof(PersonFields.Id))]
        public long Id { get; } = id;

        [DataField(typeof(MusicArtistFields), nameof(MusicArtistFields.Releases))]
        public string Releases { get; } = releases;
    }
}
