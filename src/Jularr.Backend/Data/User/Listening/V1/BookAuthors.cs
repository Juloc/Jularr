using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.User.Listening.V1
{
    public sealed class AuthorSourceParametersV1 : BaseParameters
    {
        public AuthorSourceParametersV1(string query)
        {
            Query = query;
        }

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.Query))]
        public string Query { get; }
    }

    // An author the DNB knows. AuthorId is the GND id and goes into the follow; life dates and record count tell people of the same name apart.
    public sealed class AuthorSourceV1(string authorId, string name, string? lifeDates, int recordCount) : BaseResponse
    {
        public string AuthorId { get; } = authorId;
        public string Name { get; } = name;
        public string? LifeDates { get; } = lifeDates;
        public int RecordCount { get; } = recordCount;
    }

    public sealed class AuthorFollowParametersV1 : BaseParameters
    {
        public AuthorFollowParametersV1(string authorId)
        {
            AuthorId = authorId;
        }

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.GndId))]
        public string AuthorId { get; }
    }

    public sealed class AuthorPageParametersV1 : BaseParameters
    {
        public AuthorPageParametersV1(int page = 1, int pageSize = 48)
        {
            Page = page;
            PageSize = pageSize;
        }

        public int Page { get; }
        public int PageSize { get; }
    }

    // LoadsAtOnce: titles proposed from now on are requested as audiobooks at once.
    public sealed class SaveAuthorFollowDataV1 : BaseData
    {
        public SaveAuthorFollowDataV1(bool loadsAtOnce = false)
        {
            LoadsAtOnce = loadsAtOnce;
        }

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.Switch))]
        public bool LoadsAtOnce { get; }
    }

    // PersonId is the library's author of the same name, if there is one.
    public sealed class AuthorFollowV1(string authorId, string name, string? lifeDates, long? personId, bool loadsAtOnce, DateTime followedAt) : BaseResponse
    {
        public string AuthorId { get; } = authorId;
        public string Name { get; } = name;
        public string? LifeDates { get; } = lifeDates;
        public long? PersonId { get; } = personId;
        public bool LoadsAtOnce { get; } = loadsAtOnce;
        public DateTime FollowedAt { get; } = followedAt;
    }

    public sealed class NewAudiobookParametersV1 : BaseParameters
    {
        public NewAudiobookParametersV1(long id)
        {
            Id = id;
        }

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.ProposalId))]
        public long Id { get; }
    }

    // A new audiobook or audio play of a followed author. FirstReleaseDate is "yyyy-MM" or "yyyy"; IsInLibrary says an audio file of it is there, IsRequested that the profile asked for the book's audiobook in that Language ("de" or "en").
    public sealed class NewAudiobookV1(long id, string authorId, string authorName, string title, EditionFormat kind, string[] narrators, string? firstReleaseDate, string[] isbns,
        DateTime proposedAt, string language, bool isInLibrary, bool isRequested) : BaseResponse
    {
        public long Id { get; } = id;
        public string AuthorId { get; } = authorId;
        public string AuthorName { get; } = authorName;
        public string Title { get; } = title;
        public EditionFormat Kind { get; } = kind;
        public string[] Narrators { get; } = narrators;
        public string? FirstReleaseDate { get; } = firstReleaseDate;
        public string[] Isbns { get; } = isbns;
        public DateTime ProposedAt { get; } = proposedAt;
        public string Language { get; } = language;
        public bool IsInLibrary { get; } = isInLibrary;
        public bool IsRequested { get; } = isRequested;
    }
}
