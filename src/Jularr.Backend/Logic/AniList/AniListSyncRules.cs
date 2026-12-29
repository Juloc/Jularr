using Jularr.Backend.Data.Enums.Provider;
using System.Globalization;
using Jularr.Backend.Data.Logic.AniList;
using Jularr.Backend.Data.User.AniList.V1;
using Jularr.Integrations.Data.AniList;

namespace Jularr.Backend.Logic.AniList
{
    // How a profile's AniList list and its progress in Jularr meet. Both sides only move forward: what AniList counts as watched or read is taken over,
    // what the profile finished is sent when it is further, and neither takes the other back. The further progress wins when both moved.
    internal static class AniListSyncRules
    {
        public static readonly IReadOnlySet<string> Statuses = new HashSet<string>(["CURRENT", "PLANNING", "COMPLETED", "DROPPED", "PAUSED", "REPEATING"], StringComparer.Ordinal);

        private static readonly TimeSpan BaseBackoff = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan MaximumBackoff = TimeSpan.FromHours(6);

        // Episodes or volumes finished in a row from the first one on; a gap ends the row.
        public static int FinishedInARow(IReadOnlyList<AniListUnitData> units)
        {
            var finished = units.GroupBy(unit => unit.Number).ToDictionary(group => group.Key, group => group.Any(unit => unit.IsCompleted));
            var number = 1;
            while (finished.TryGetValue(number, out var isFinished) && isFinished)
            {
                number++;
            }

            return number - 1;
        }

        // The units AniList counts as done that are not done in Jularr yet; a completed entry covers everything it names.
        public static IReadOnlyList<AniListUnitData> PlanImport(AniListEntryData entry, IReadOnlyList<AniListUnitData> units)
        {
            var reached = entry.Status == "COMPLETED" ? int.MaxValue : entry.IsManga ? entry.ProgressVolumes : entry.Progress;
            return [.. units.Where(unit => !unit.IsCompleted && unit.Number <= reached)];
        }

        // Progress to send, or null when nothing is to be sent: only entries the person tracks (or has planned), only further than AniList has, and only progress made since sending was switched on.
        // The last episode or volume goes too and closes the entry (completed, with the date); more units here than AniList counts send its total.
        public static AniListPush? PlanPush(AniListEntryData entry, IReadOnlyList<AniListUnitData> units, DateTime pushEnabledAt)
        {
            if (entry.Status is not ("CURRENT" or "REPEATING" or "PLANNING"))
            {
                return null;
            }

            var local = FinishedInARow(units);
            var remote = entry.IsManga ? entry.ProgressVolumes : entry.Progress;
            var total = entry.IsManga ? entry.TotalVolumes : entry.TotalCount;
            if (total is { } count)
            {
                local = Math.Min(local, count);
            }

            if (local <= remote)
            {
                return null;
            }

            // The further episodes were finished after sending was switched on.
            var recent = units.Any(unit => unit.IsCompleted && unit.Number > remote && unit.Number <= local && unit.CompletedAt is { } at && at >= pushEnabledAt);
            return recent ? new AniListPush(entry.MediaId, entry.ListEntryId, entry.IsManga, local, entry.Status == "PLANNING", total is { } all && local >= all) : null;
        }

        // The write for a person's own "seen up to N", clamped to the known total: the last episode or volume completes the entry (once), the first progress starts a planned one,
        // and a completed entry set below its total is followed again.
        public static AniListPush PlanSet(WorkAniListEntryData entry, int progress)
        {
            var total = entry.IsManga ? entry.TotalVolumes : entry.TotalCount;
            progress = total is { } count ? Math.Min(progress, count) : progress;
            var completes = total is { } all && progress >= all && entry.Status != "COMPLETED";
            return new AniListPush(entry.MediaId, entry.ListEntryId, entry.IsManga, progress, entry.Status == "PLANNING" && progress > 0, completes, entry.Status == "COMPLETED" && total is { } end && progress < end);
        }

        // What a person's own change writes: only what is different from the entry as last read. As AniList's own editor does it, the last episode completes the entry and a completed one has them all,
        // progress starts a planned one, and a beginning or an end without a date gets today's.
        public static AniListEntryChange PlanEdit(WorkAniListEntryData entry, AniListEntryFields? fields, AniListTypeOptions? options, SaveWorkAniListEntryDataV1 wanted, DateOnly today)
        {
            var total = entry.IsManga ? entry.TotalVolumes : entry.TotalCount;
            var reached = entry.IsManga ? entry.ProgressVolumes : entry.Progress;
            var progress = wanted.Progress is { } asked ? total is { } most ? Math.Min(asked, most) : asked : reached;
            var status = wanted.Status is { } named && Statuses.Contains(named) ? named : entry.Status;
            if (status == entry.Status && progress != reached)
            {
                status = total is { } all && progress >= all ? "COMPLETED" : status == "COMPLETED" || status == "PLANNING" && progress > 0 ? "CURRENT" : status;
            }
            else if (status == "COMPLETED" && status != entry.Status && progress == reached)
            {
                progress = total ?? progress;
            }

            // Dates are only filled in where the entry's own are known to be missing.
            var now = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var started = Day(wanted.Started, fields?.Started);
            var finished = Day(wanted.Finished, fields?.Finished);
            if (entry.Status == "PLANNING" && status is ("CURRENT" or "COMPLETED") && started is { Length: 0 })
            {
                started = now;
            }

            if (status == "COMPLETED" && entry.Status is not ("COMPLETED" or "REPEATING") && finished is { Length: 0 })
            {
                finished = now;
            }

            // A list or a category the person does not have (any more) is not written back.
            var lists = wanted.Lists is { } sent && options is not null ? options.Lists.Where(sent.Contains).ToArray() : null;
            var scores = wanted.CategoryScores is { } given && options is { Categories.Count: > 0 } ? options.Categories.Select((_, i) => Number(given.ElementAtOrDefault(i))).ToArray() : null;
            return new AniListEntryChange(entry.ListEntryId, entry.MediaId, entry.IsManga)
            {
                Status = status != entry.Status ? status : null,
                Progress = progress != reached ? progress : null,
                Score = wanted.Score is { } points && points != entry.Score ? points : null,
                Scores = scores is not null && !scores.SequenceEqual(options!.Categories.Select(name => fields?.Scores.GetValueOrDefault(name) ?? 0)) ? scores : null,
                Started = started != fields?.Started ? started : null,
                Finished = finished != fields?.Finished ? finished : null,
                Repeats = wanted.Repeats is { } again && again != fields?.Repeats ? again : null,
                Notes = wanted.Notes is { } notes && notes != fields?.Notes ? notes : null,
                IsPrivate = wanted.IsPrivate is { } hidden && hidden != fields?.IsPrivate ? hidden : null,
                Lists = lists is not null && !lists.ToHashSet().SetEquals(fields?.Lists ?? []) ? lists : null
            };
        }

        // A title that is not on the list yet, with everything the person named.
        public static AniListEntryChange PlanAdd(AniListAddData title, AniListTypeOptions? options, SaveWorkAniListEntryDataV1 wanted) => new(null, title.MediaId, title.IsManga)
        {
            Status = wanted.Status is { } named && Statuses.Contains(named) ? named : "PLANNING",
            Progress = wanted.Progress,
            Score = wanted.Score,
            Scores = wanted.CategoryScores is { } given && options is { Categories.Count: > 0 } ? [.. options.Categories.Select((_, i) => Number(given.ElementAtOrDefault(i)))] : null,
            Started = wanted.Started is { Length: > 0 } ? wanted.Started : null,
            Finished = wanted.Finished is { Length: > 0 } ? wanted.Finished : null,
            Repeats = wanted.Repeats,
            Notes = wanted.Notes,
            IsPrivate = wanted.IsPrivate,
            Lists = wanted.Lists is { } sent && options is not null ? [.. options.Lists.Where(sent.Contains)] : null
        };

        // A year or a month alone is shown as no day; an empty field is then no wish to take it away.
        private static string? Day(string? wanted, string? known) => wanted is null || wanted.Length == 0 && known is { Length: > 0 and < 10 } ? known : wanted;

        private static decimal Number(string? score) => decimal.TryParse(score, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : 0;

        // The status the entry has after the write.
        public static string StatusAfter(string status, AniListPush push) => push.Completes ? "COMPLETED" : push.StartsTracking || push.Reopens ? "CURRENT" : status;

        // Where the profile's progress stands against the entry: a completed entry counts as everything it names.
        public static AniListSyncStateType StateOf(string status, int remote, int? total, int local)
        {
            var reached = status == "COMPLETED" && total is { } count ? Math.Max(remote, count) : remote;
            return local == reached ? AniListSyncStateType.Synchronized : local > reached ? AniListSyncStateType.LocalAhead : AniListSyncStateType.AniListAhead;
        }

        // Why a difference stays instead of going at the next pass; none while the two agree, and none for what the next pass settles by itself.
        public static AniListSyncProblemType? ProblemOf(AniListSyncStateType state, bool isPushEnabled, bool isExpired, string? failureCode, string? lastError)
        {
            if (state == AniListSyncStateType.Synchronized)
            {
                return null;
            }

            if (isExpired || failureCode == "anilist_authentication_failed")
            {
                return AniListSyncProblemType.SignInNeeded;
            }

            if (failureCode is not null)
            {
                return AniListSyncProblemType.Unreachable;
            }

            if (state != AniListSyncStateType.LocalAhead)
            {
                return null;
            }

            return !isPushEnabled ? AniListSyncProblemType.SendingOff : lastError is not null ? AniListSyncProblemType.SendFailed : null;
        }

        // A failed write waits a minute, then twice as long each time, at most six hours.
        public static TimeSpan RetryDelay(int attempts) =>
            attempts <= 1 ? BaseBackoff : TimeSpan.FromTicks(Math.Min(MaximumBackoff.Ticks, BaseBackoff.Ticks << Math.Min(attempts - 1, 20)));
    }

    // One progress write: the number of episodes (or volumes) finished, whether it starts a planned entry and whether it finishes the entry.
    internal sealed class AniListPush
    {
        public AniListPush(int mediaId, long listEntryId, bool isVolume, int progress, bool startsTracking, bool completes, bool reopens = false)
        {
            MediaId = mediaId;
            ListEntryId = listEntryId;
            IsVolume = isVolume;
            Progress = progress;
            StartsTracking = startsTracking;
            Completes = completes;
            Reopens = reopens;
        }

        public int MediaId { get; }
        public long ListEntryId { get; }
        public bool IsVolume { get; }
        public int Progress { get; }
        public bool StartsTracking { get; }
        public bool Completes { get; }
        public bool Reopens { get; }
    }
}
