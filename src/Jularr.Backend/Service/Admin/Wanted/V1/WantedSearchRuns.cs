using System.Globalization;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Admin.Wanted.V1
{
    // One source of a manual search: still asked, answered (with its releases) or failed (with the key of the reason, when it gave one).
    public sealed record WantedSearchAnswer(long Id, string Name, bool IsAsked, bool HasFailed, int ReleaseCount, string? ErrorKey);

    // A manual search as it stands now: its sources, every release found so far (the profile's order over all sources, best first), the usual pace of the Usenet downloads and when it began.
    public sealed record WantedSearchState(string Id, long WantedItemId, IReadOnlyList<WantedSearchAnswer> Sources, IReadOnlyList<WantedReleaseCandidateV1> Releases, long? UsenetBytesPerSecond,
        DateTimeOffset StartedAt, TimeSpan Duration)
    {
        public bool IsRunning => Sources.Any(source => source.IsAsked);
    }

    // The manual searches of the last minutes. A search asks all its sources at once, each on its own and without a request waiting for it, so a page shows what is there after every answer (Changed names the
    // search). The same place is not asked again within the lifetime unless somebody wants it: every question counts against a source's limit. Only names of a search that a page began are known here;
    // who may see one is decided by the service that lists the sources, which every page calls first.
    public sealed class WantedSearchRuns
    {
        private readonly KeptRuns<Run> _runs;
        private readonly TimeProvider _time;

        public WantedSearchRuns(IServiceScopeFactory scopes, TimeProvider time, ILogger<WantedSearchRuns> logger)
        {
            _time = time;
            _runs = new KeptRuns<Run>(scopes, time, logger, TimeSpan.FromMinutes(15), name => Changed?.Invoke(name));
        }

        // The search of this name has something new.
        public event Action<string>? Changed;

        // The name of the search of a place: the target, a season or volume, an episode. Letters, digits and dashes.
        public static string NameOf(long wantedItemId, int? parentUnitNumber, int? unitNumber) =>
            string.Join('-', new[] { wantedItemId.ToString(CultureInfo.InvariantCulture), parentUnitNumber?.ToString(CultureInfo.InvariantCulture) ?? "x", unitNumber?.ToString(CultureInfo.InvariantCulture) ?? "x" });

        public static bool IsName(string text) => text.Length <= 60 && text.Split('-') is [var item, var parent, var unit] && IsNumber(item) && (parent == "x" || IsNumber(parent)) && (unit == "x" || IsNumber(unit));

        private static bool IsNumber(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);

        // The search of the place that ran last, or a new one when there is none, it is too old or a new one is wanted.
        public WantedSearchState Start(long wantedItemId, int? parentUnitNumber, int? unitNumber, IReadOnlyList<WantedSearchSourceV1> sources, bool again = false)
        {
            var name = NameOf(wantedItemId, parentUnitNumber, unitNumber);
            return _runs.Start(name, again, now => new Run(name, wantedItemId, parentUnitNumber, unitNumber, sources, now), [.. sources.Select(source => source.Id)], (services, run, sourceId) =>
                services.GetRequiredService<SearchWantedSourceV1>().ExecuteAsync<UpdateResult>(new WantedItemParametersV1(run.WantedItemId),
                    new SearchWantedDataV1(run.ParentUnitNumber, run.UnitNumber, null, sourceId), CancellationToken.None)).Read();
        }

        internal bool Answer(string name, long sourceId, WantedTargetData target, UnitScope? scope, WantedSearchResult result, long? usenetBytesPerSecond)
        {
            if (_runs.Find(name) is not { } run) return false;
            run.Add(sourceId, target, scope, result, usenetBytesPerSecond, _time.GetUtcNow());
            Changed?.Invoke(name);
            return true;
        }

        private sealed class Run : IKeptRun
        {
            private readonly object _gate = new();
            private readonly Dictionary<long, WantedSearchAnswer> _answers;
            private readonly long[] _order;
            private readonly Dictionary<string, ReleaseOffer> _offers = new(StringComparer.Ordinal);
            private WantedTargetData? _target;
            private UnitScope? _scope;
            private long? _pace;
            private DateTimeOffset _last;
            private IReadOnlyList<WantedReleaseCandidateV1>? _releases = [];

            public Run(string name, long wantedItemId, int? parentUnitNumber, int? unitNumber, IReadOnlyList<WantedSearchSourceV1> sources, DateTimeOffset now)
            {
                (Name, WantedItemId, ParentUnitNumber, UnitNumber, StartedAt, _last) = (name, wantedItemId, parentUnitNumber, unitNumber, now, now);
                _order = [.. sources.Select(source => source.Id)];
                _answers = sources.ToDictionary(source => source.Id, source => new WantedSearchAnswer(source.Id, source.Name, true, false, 0, null));
            }

            public string Name { get; }
            public long WantedItemId { get; }
            public int? ParentUnitNumber { get; }
            public int? UnitNumber { get; }
            public DateTimeOffset StartedAt { get; }
            public bool IsRunning { get { lock (_gate) return _answers.Values.Any(answer => answer.IsAsked); } }

            public void Add(long sourceId, WantedTargetData target, UnitScope? scope, WantedSearchResult result, long? pace, DateTimeOffset now)
            {
                lock (_gate)
                {
                    if (!_answers.TryGetValue(sourceId, out var answer) || !answer.IsAsked) return;
                    _answers[sourceId] = answer with { IsAsked = false, HasFailed = result.IndexersUnavailable, ReleaseCount = result.Offers.Count, ErrorKey = result.ErrorKey };
                    (_target, _scope, _pace, _last) = (target, scope, pace, now);
                    foreach (var (id, offer) in result.Offers)
                    {
                        _offers[id] = _offers.TryGetValue(id, out var known) ? AcquisitionSelectionLogic.Merge(known, offer) : offer;
                    }

                    if (result.Offers.Count > 0) _releases = null;
                }
            }

            public bool Fail(long sourceId, DateTimeOffset now)
            {
                lock (_gate)
                {
                    if (!_answers.TryGetValue(sourceId, out var answer) || !answer.IsAsked) return false;
                    _answers[sourceId] = answer with { IsAsked = false, HasFailed = true };
                    _last = now;
                    return true;
                }
            }

            // The choice is made over the releases of all sources, so the first is what the automatic search would take.
            public WantedSearchState Read()
            {
                lock (_gate)
                {
                    _releases ??= SearchWantedV1.Candidates(AcquisitionSelectionLogic.Select(AcquisitionSelectionLogic.ReadProfile(_target!), _target!,
                        AcquisitionSelectionLogic.GetKind(_target!.MediaTypeId, _target.MediaSubtypeId, _target.IsAudiobook), _scope, _offers.Values, null, automatic: false), _offers);
                    return new WantedSearchState(Name, WantedItemId, [.. _order.Select(id => _answers[id])], _releases, _pace, StartedAt, _last - StartedAt);
                }
            }
        }
    }
}
