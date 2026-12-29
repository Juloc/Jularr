using System.Security.Cryptography;
using System.Text;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Admin.Media.V1
{
    // One thing a title search asks: a kind of title at its catalog. Kind is the word the pages use for it.
    public sealed record MetadataQuestion(int Id, string Kind, MediaType MediaTypeId, MediaSubtype? MediaSubtypeId, string ProviderKey);

    // How a catalog stands in a search: still asked, answered, without an answer, or not asked because it has no key or is switched off.
    public enum MetadataAnswerStatus { Asked, Answered, Failed, NotSetUp, Off }

    public sealed record MetadataProviderAnswer(string Key, MetadataAnswerStatus Status, int Count);

    // One found title. Key names it in its search, for the door that adds it; IsAdded says that this search added it, Note (a text key) why the last try did not.
    public sealed record MetadataHit(long Key, MetadataQuestion Question, MetadataSearchResultV1 Result, bool IsAdded, string? Note = null)
    {
        public long? WorkId => Result.WorkId;
    }

    // A title search as it stands now: its catalogs and every title found so far, an exact title first, then in the order of each catalog, the catalogs mixed by rank.
    public sealed record MetadataSearchState(string Id, IReadOnlyList<MetadataProviderAnswer> Providers, IReadOnlyList<MetadataHit> Hits, DateTimeOffset StartedAt)
    {
        public bool IsRunning => Providers.Any(provider => provider.Status == MetadataAnswerStatus.Asked);
        public bool HasFailed => Providers.Any(provider => provider.Status == MetadataAnswerStatus.Failed);
    }

    // The title searches of the last minutes. A search asks every kind at its catalog, each on its own and without a request waiting for it, so a slow catalog holds up nobody (Changed names the search after
    // every answer). Only names of a search that a page began are known here; who may search is decided by the service that lists the catalogs, which every page calls first.
    public sealed class MetadataSearchRuns
    {
        // Anime is a series at TheTVDB, so a search of every kind does not ask for it a second time.
        public const string AllKinds = "all";
        public static readonly IReadOnlyList<MetadataQuestion> Questions =
        [
            new(1, "movie", MediaType.Movie, null, "tmdb"), new(2, "series", MediaType.Series, null, "tvdb"), new(3, "anime", MediaType.Series, MediaSubtype.Anime, "tvdb"),
            new(4, "manga", MediaType.Book, MediaSubtype.Manga, "anilist"), new(5, "lightnovel", MediaType.Book, MediaSubtype.LightNovel, "anilist"), new(6, "book", MediaType.Book, null, "openlibrary"),
            new(7, "music", MediaType.Music, null, "musicbrainz"), new(8, "game", MediaType.Game, null, "igdb"),
        ];

        // The catalogs that answer only with a key of the instance.
        private static readonly string[] Keyed = ["tmdb", "tvdb", "igdb"];

        private readonly KeptRuns<Run> _runs;
        private readonly TimeProvider _time;
        private long _lastKey;

        public MetadataSearchRuns(IServiceScopeFactory scopes, TimeProvider time, ILogger<MetadataSearchRuns> logger)
        {
            _time = time;
            _runs = new KeptRuns<Run>(scopes, time, logger, TimeSpan.FromMinutes(5), name => Changed?.Invoke(name));
        }

        // The search of this name has something new.
        public event Action<string>? Changed;

        // Whether a title of this type can be matched to an entry of this catalog by hand, as RematchWorkV1 decides it.
        public static bool CanRematch(MediaType mediaType, string catalog) => WorkMetadataLogic.CanRematch(mediaType, catalog);

        public static bool IsName(string text) => text.Length == 32 && text.All(x => x is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

        public static IReadOnlyList<MetadataQuestion> QuestionsOf(string kind) => [.. Questions.Where(question => kind == AllKinds ? question.Kind != "anime" : question.Kind == kind)];

        // The search of these words that ran last, or a new one when there is none, it is too old or a failed catalog is asked again.
        public MetadataSearchState Start(string kind, string query, IReadOnlyList<ProviderDetailsV1> providers, bool again = false)
        {
            var questions = QuestionsOf(kind);
            var stands = questions.Select(question => question.ProviderKey).Distinct().ToDictionary(key => key, key => StandOf(key, providers));
            var name = NameOf(kind, query, stands);
            var asked = questions.Where(question => stands[question.ProviderKey] == MetadataAnswerStatus.Asked).Select(question => (long)question.Id).ToArray();
            return _runs.Start(name, again && _runs.Find(name)?.Read().HasFailed == true, now => new Run(name, query, questions, stands, now), asked, AskAsync).Read();
        }

        // Asks one catalog of a kept search again, only what it did not answer; the search as it stands then, or null when it is too old.
        public MetadataSearchState? AskAgain(string name, string providerKey)
        {
            if (_runs.Find(name) is not { } run) return null;
            _runs.Ask(run, run.Reopen(providerKey), AskAsync);
            return run.Read();
        }

        private async Task AskAsync(IServiceProvider services, Run run, long id)
        {
            var question = Questions.First(known => known.Id == id);
            var found = await services.GetRequiredService<SearchMetadataQuestionV1>().ExecuteAsync<BaseDataList<MetadataSearchResultV1>>(new SearchMetadataParametersV1(),
                new SearchMetadataDataV1(question.MediaTypeId, run.Query, null, question.MediaSubtypeId), CancellationToken.None);
            run.Add(question, [.. found], () => Interlocked.Increment(ref _lastKey), _time.GetUtcNow());
            Changed?.Invoke(run.Name);
        }

        // A found title of a kept search, or null when the search is too old or never found it.
        public MetadataHit? FindHit(string name, long key) => _runs.Find(name)?.Read().Hits.FirstOrDefault(hit => hit.Key == key);

        // Takes the title for adding: false while somebody else adds it, or once it is here.
        public bool TryBeginAdd(string name, long key) => _runs.Find(name)?.TryBeginAdd(key) == true;

        // Ends an adding: with the Work it became, or with the text key of why there is none.
        public void EndAdd(string name, long key, long? workId, string? note) => _runs.Find(name)?.EndAdd(key, workId, note);

        private static MetadataAnswerStatus StandOf(string key, IReadOnlyList<ProviderDetailsV1> providers)
        {
            var provider = providers.FirstOrDefault(known => known.Key == key);
            if (provider is { IsEnabled: false }) return MetadataAnswerStatus.Off;
            return Keyed.Contains(key) && provider is not { HasSecret: true } ? MetadataAnswerStatus.NotSetUp : MetadataAnswerStatus.Asked;
        }

        // A catalog that was set up meanwhile gives the same words another search.
        private static string NameOf(string kind, string query, IReadOnlyDictionary<string, MetadataAnswerStatus> stands) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', [kind, query.ToUpperInvariant(), .. stands.Select(stand => stand.Key + stand.Value)]))))[..32];

        private sealed class Run : IKeptRun
        {
            private readonly object _gate = new();
            private readonly IReadOnlyList<MetadataQuestion> _questions;
            private readonly IReadOnlyDictionary<string, MetadataAnswerStatus> _stands;
            private readonly Dictionary<long, (MetadataAnswerStatus Status, List<(int Rank, MetadataHit Hit)> Hits)> _answers;
            private readonly HashSet<long> _adding = [];

            public Run(string name, string query, IReadOnlyList<MetadataQuestion> questions, IReadOnlyDictionary<string, MetadataAnswerStatus> stands, DateTimeOffset now)
            {
                (Name, Query, _questions, _stands, StartedAt) = (name, query, questions, stands, now);
                _answers = questions.ToDictionary(question => (long)question.Id, question => (stands[question.ProviderKey], new List<(int, MetadataHit)>()));
            }

            public string Name { get; }
            public string Query { get; }
            public DateTimeOffset StartedAt { get; }
            public bool IsRunning { get { lock (_gate) return _answers.Values.Any(answer => answer.Status == MetadataAnswerStatus.Asked); } }

            public void Add(MetadataQuestion question, IReadOnlyList<MetadataSearchResultV1> found, Func<long> newKey, DateTimeOffset now)
            {
                lock (_gate)
                {
                    if (_answers[question.Id] is not { Status: MetadataAnswerStatus.Asked } answer) return;
                    answer.Hits.AddRange(found.Select((result, rank) => (rank, new MetadataHit(newKey(), question, result, false))));
                    _answers[question.Id] = (MetadataAnswerStatus.Answered, answer.Hits);
                }
            }

            public bool Fail(long question, DateTimeOffset now)
            {
                lock (_gate)
                {
                    if (_answers[question] is not { Status: MetadataAnswerStatus.Asked } answer) return false;
                    _answers[question] = (MetadataAnswerStatus.Failed, answer.Hits);
                    return true;
                }
            }

            // The questions of a catalog that got no answer are open again.
            public long[] Reopen(string providerKey)
            {
                lock (_gate)
                {
                    var failed = _questions.Where(question => question.ProviderKey == providerKey && _answers[question.Id].Status == MetadataAnswerStatus.Failed).Select(question => (long)question.Id).ToArray();
                    foreach (var id in failed) _answers[id] = (MetadataAnswerStatus.Asked, _answers[id].Hits);
                    return failed;
                }
            }

            public bool TryBeginAdd(long key)
            {
                lock (_gate) return _answers.Values.SelectMany(answer => answer.Hits).Any(item => item.Hit.Key == key && item.Hit.WorkId is null) && _adding.Add(key);
            }

            public void EndAdd(long key, long? workId, string? note)
            {
                lock (_gate)
                {
                    _adding.Remove(key);
                    if (workId is not { } work)
                    {
                        foreach (var answer in _answers.Values)
                        {
                            var at = answer.Hits.FindIndex(item => item.Hit.Key == key);
                            if (at >= 0) answer.Hits[at] = (answer.Hits[at].Rank, answer.Hits[at].Hit with { Note = note });
                        }

                        return;
                    }

                    var added = _answers.Values.SelectMany(answer => answer.Hits).First(item => item.Hit.Key == key).Hit.Result;
                    // the same catalog entry, however it was found
                    foreach (var answer in _answers.Values)
                    {
                        for (var i = 0; i < answer.Hits.Count; i++)
                        {
                            var (rank, hit) = answer.Hits[i];
                            var result = hit.Result;
                            if (result.Namespace != added.Namespace || result.ExternalId != added.ExternalId) continue;
                            answer.Hits[i] = (rank, hit with
                            {
                                IsAdded = true,
                                Note = null,
                                Result = new MetadataSearchResultV1(result.Namespace, result.ExternalId, result.Title, result.OriginalTitle, result.ReleaseYear, result.Overview, work, result.Author, result.PosterUrl),
                            });
                        }
                    }
                }
            }

            public MetadataSearchState Read()
            {
                lock (_gate)
                {
                    var providers = _questions.GroupBy(question => question.ProviderKey).Select(group =>
                    {
                        var answers = group.Select(question => _answers[question.Id]).ToArray();
                        var status = _stands[group.Key] != MetadataAnswerStatus.Asked ? _stands[group.Key]
                            : answers.Any(answer => answer.Status == MetadataAnswerStatus.Asked) ? MetadataAnswerStatus.Asked
                            : answers.Any(answer => answer.Status == MetadataAnswerStatus.Failed) ? MetadataAnswerStatus.Failed : MetadataAnswerStatus.Answered;
                        return new MetadataProviderAnswer(group.Key, status, answers.Sum(answer => answer.Hits.Count));
                    }).ToArray();
                    var words = Query.Trim();
                    var hits = _questions.SelectMany((question, order) => _answers[question.Id].Hits.Select(item => (item.Rank, order, item.Hit)))
                        .OrderBy(item => string.Equals(item.Hit.Result.Title.Trim(), words, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(item.Hit.Result.OriginalTitle?.Trim(), words, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                        .ThenBy(item => item.Rank).ThenBy(item => item.order)
                        .Select(item => item.Hit).DistinctBy(hit => (hit.Result.Namespace, hit.Result.ExternalId)).ToArray();
                    return new MetadataSearchState(Name, providers, hits, StartedAt);
                }
            }
        }
    }

    // The catalogs a title search can ask, with what the pages say of one that is not asked (switched off, no key).
    [ServiceEndpoint("GET", "/api/v1/admin/metadata/providers")]
    public sealed class ReadMetadataSearchProvidersV1 : AdminService<SearchMetadataParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<ProviderDetailsV1>>()];
        protected override ModuleRequirement GetInstanceModules(SearchMetadataParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(SearchMetadataParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The preview asks no catalog; one of them stands there as not set up.
            if (OutsideCalls.IsClosed) return new BaseDataList<ProviderDetailsV1>(MetadataPreview.Providers);
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    provider."Id",
                    provider."Key",
                    provider."IsEnabled",
                    provider."ProtectedSecret" IS NOT NULL AS "HasSecret",
                    provider."UseVpn"
                FROM
                    "Providers" AS provider
                ORDER BY
                    provider."Id"
                LIMIT 100;
                """;
            return new BaseDataList<ProviderDetailsV1>(await Context.ReadSql.ReadListAsync<ProviderDetailsV1>(sql, CancellationToken));
        }
    }

    // One kind of a title search that a page follows (MetadataSearchRuns): asked by the server on its own.
    public sealed class SearchMetadataQuestionV1 : SystemService<SearchMetadataParametersV1, SearchMetadataDataV1>
    {
        private readonly MetadataCatalog _catalog;

        internal SearchMetadataQuestionV1(MetadataCatalog catalog)
        {
            _catalog = catalog;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<MetadataSearchResultV1>>()];
        protected override ModuleRequirement GetInstanceModules(SearchMetadataParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(SearchMetadataParametersV1 parameters, Type resultType) => new("system.operations");

        protected override async Task<IServiceOutput> OnExecute() => new BaseDataList<MetadataSearchResultV1>(OutsideCalls.IsClosed
            ? await MetadataPreview.AnswerAsync(Context, Data.MediaTypeId, Data.MediaSubtypeId, Data.Query, CancellationToken)
            : await _catalog.SearchAsync(Context, Data.MediaTypeId, Data.MediaSubtypeId, Data.Query, Data.ReleaseYear, CancellationToken));
    }
}
