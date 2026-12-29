using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Game.V1
{
    // Unfinished: without finished games and the ones the profile took out of its continue rows.
    public sealed class RecentGamesParametersV1 : BaseParameters
    {
        public RecentGamesParametersV1(bool unfinished = false, int limit = 20)
        {
            Unfinished = unfinished;
            Limit = limit;
        }

        [DataField(typeof(GameFields), nameof(GameFields.IsFinished))]
        public bool Unfinished { get; }

        [DataField(typeof(GameFields), nameof(GameFields.RecentLimit))]
        public int Limit { get; }
    }

    // A game the profile has played: the file to go on with and the newest save state of that file's save set.
    public sealed class RecentGameV1 : BaseResponse
    {
        public RecentGameV1(long workId, string title, long mediaAssetId, string? system, long playedMs, DateTime playedAt, bool isFinished, long? stateEntryId, bool? hasStatePicture)
        {
            WorkId = workId;
            Title = title;
            MediaAssetId = mediaAssetId;
            System = system;
            PlayedMs = playedMs;
            PlayedAt = playedAt;
            IsFinished = isFinished;
            StateEntryId = stateEntryId;
            HasStatePicture = hasStatePicture;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        // The platform's name.
        [DataField(typeof(GamePlatformFields), nameof(GamePlatformFields.Name), false)]
        public string? System { get; }

        [DataField(typeof(GameFields), nameof(GameFields.PlayedMs))]
        public long PlayedMs { get; }

        [DataField(typeof(GameFields), nameof(GameFields.UpdatedAt))]
        public DateTime PlayedAt { get; }

        [DataField(typeof(GameFields), nameof(GameFields.IsFinished))]
        public bool IsFinished { get; }

        [DataField(typeof(GameFields), nameof(GameFields.EntryId), false)]
        public long? StateEntryId { get; }

        // Null without a save state.
        [DataField(typeof(GameFields), nameof(GameFields.HasPicture), false)]
        public bool? HasStatePicture { get; }
    }

    public sealed class GameSessionsParametersV1 : BaseParameters
    {
        public GameSessionsParametersV1(long workId, int page = 1, int pageSize = 50)
        {
            WorkId = workId;
            Page = page;
            PageSize = pageSize;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        public int Page { get; }
        public int PageSize { get; }
    }

    // One sitting of the profile with a game.
    public sealed class GameSessionV1 : BaseResponse
    {
        public GameSessionV1(DateTime startedAt, long playedMs, string? system)
        {
            StartedAt = startedAt;
            PlayedMs = playedMs;
            System = system;
        }

        [DataField(typeof(GameFields), nameof(GameFields.CreatedAt))]
        public DateTime StartedAt { get; }

        [DataField(typeof(GameFields), nameof(GameFields.PlayedMs))]
        public long PlayedMs { get; }

        [DataField(typeof(GamePlatformFields), nameof(GamePlatformFields.Name), false)]
        public string? System { get; }
    }
}
