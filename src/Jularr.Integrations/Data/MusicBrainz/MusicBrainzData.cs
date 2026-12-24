using Jularr.Integrations.Data.Common;

namespace Jularr.Integrations.Data.MusicBrainz
{
    internal enum MusicBrainzFailure : byte
    {
        Unavailable,
        NotFound,
        RateLimited,
        InvalidResponse
    }

    internal sealed class MusicBrainzException : Exception
    {
        public MusicBrainzException(MusicBrainzFailure failure, string message, Exception? innerException = null) : base(message, innerException)
        {
            Failure = failure;
        }

        public MusicBrainzFailure Failure { get; }
    }

    // A release group is the album a listener means, across its editions.
    internal sealed class MusicBrainzAlbum
    {
        public MusicBrainzAlbum(string id, string title, string artist, int? year, string? primaryType)
        {
            Id = id;
            Title = title;
            Artist = artist;
            Year = year;
            PrimaryType = primaryType;
        }

        public string Id { get; }
        public string Title { get; }
        public string Artist { get; }
        public int? Year { get; }
        public string? PrimaryType { get; }

        // "2019", "2019-05" or "2019-05-03", as precise as MusicBrainz knows it.
        public string? FirstReleaseDate { get; init; }

        // The credited people with their ids at this provider.
        public IReadOnlyList<ProviderPerson> People { get; init; } = [];

        // "Live", "Compilation" and so on; null when the answer says nothing about them.
        public IReadOnlyList<string>? SecondaryTypes { get; init; }

        // The most voted genres, as MusicBrainz writes them; only a read of the album asks for them.
        public IReadOnlyList<string> Genres { get; init; } = [];
    }

    // What MusicBrainz says about an artist itself: "Person", "Group" and so on, and its Wikidata entry.
    internal sealed record MusicBrainzArtist(string? Type, string? WikidataId);

    internal sealed record MusicBrainzSeriesMatch(string Id, string Name, string? Disambiguation);

    internal sealed record MusicBrainzSeries(string Id, string Name, IReadOnlyList<MusicBrainzSeriesEntry> Entries);

    // One release group of a series. The number is the source's text ("243", "1.5"); the date may name only a month or a year.
    internal sealed record MusicBrainzSeriesEntry(string ReleaseGroupId, string? Number, string Title, string? FirstReleaseDate, IReadOnlyList<string> SecondaryTypes);

    internal sealed class MusicBrainzTrack
    {
        public MusicBrainzTrack(int number, string title)
        {
            Number = number;
            Title = title;
        }

        // Position across all discs of the edition.
        public int Number { get; }
        public string Title { get; }

        // The disc (medium) it lies on.
        public int Disc { get; init; } = 1;

        public string? RecordingId { get; init; }
        public long? DurationMs { get; init; }

        // The track's own artists where they differ from the album's.
        public IReadOnlyList<ProviderPerson> People { get; init; } = [];
    }

    // One official release of a release group with its songs; Format names its media, "2x CD".
    internal sealed record MusicBrainzEdition(string Id, string Title, string? Disambiguation, string? Format, string? Country, string? Date, IReadOnlyList<MusicBrainzTrack> Tracks);

    internal sealed class MusicBrainzAlbumDetails
    {
        public MusicBrainzAlbumDetails(MusicBrainzAlbum album, IReadOnlyList<MusicBrainzTrack> tracks)
        {
            Album = album;
            Tracks = tracks;
        }

        public MusicBrainzAlbum Album { get; }
        public IReadOnlyList<MusicBrainzTrack> Tracks { get; }

        // The edition the tracks are from, and the release group MusicBrainz says it belongs to.
        public string? ReleaseId { get; init; }
        public string? ReleaseGroupId { get; init; }
    }
}
