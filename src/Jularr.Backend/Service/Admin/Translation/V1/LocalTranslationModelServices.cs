using System.Net.Http;
using System.Text.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Admin.Translation.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Translation;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Service.Admin.Translation.V1
{
    // Every machine of the order as its last check found it; the first that answered with a model is the one that translates. Reading the page asks no machine
    // and starts no Codex CLI: the translationMachines job checks every thirty seconds, Check now (CheckTranslationMachinesV1) at once.
    [ServiceEndpoint("GET", "/api/v1/admin/translation/models")]
    [SentByItself]
    public sealed class ReadLocalTranslationModelsV1 : AdminService<LocalTranslationModelsParametersV1>
    {
        private readonly LocalTranslationOptions _options;
        private readonly LocalTranslationDownloads _downloads;
        private readonly LocalTranslationMachines _machines;
        private readonly CodexConnection _codex;

        internal ReadLocalTranslationModelsV1(IOptions<LocalTranslationOptions> options, LocalTranslationDownloads downloads, LocalTranslationMachines machines, CodexConnection codex)
        {
            _codex = codex;
            _options = options.Value;
            _downloads = downloads;
            _machines = machines;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<LocalTranslationModelsV1>()];
        protected override ModuleRequirement GetInstanceModules(LocalTranslationModelsParametersV1 parameters) => ModuleRequirement.All("Translation");
        protected override ServicePermission GetPermission(LocalTranslationModelsParametersV1 parameters, Type resultType) => new("instance.settings.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var setup = await TranslationProviders.SetupAsync(Context, CancellationToken);
            var freeBytes = await LocalTranslationMachines.FreeBytesAsync(Context, _options.OperatorVerifiedFreeBytes, CancellationToken);
            var order = _machines.Order(setup.Machines);
            var progress = _downloads.Current();
            var codexChoices = await CodexChoicesAsync();
            if (order.Length == 0) return new LocalTranslationModelsV1(false, OllamaLocalModels.Candidates, [], [], "Configure a local Ollama endpoint.",
                freeBytes, progress.Model, progress.State, progress.Progress, [], progress.Machine, setup.Model, codexChoices);
            var machines = order.Select(Status).ToArray();
            var active = machines.FirstOrDefault(machine => machine.Reachable && machine.Installed.Any(OllamaLocalModels.Supported))
                ?? machines.FirstOrDefault(machine => machine.Reachable);
            // The default model can be any approved model a machine that answers has installed.
            string[] choices = [.. OllamaLocalModels.Candidates.Where(model => machines.Any(machine => machine.Installed.Contains(model, StringComparer.Ordinal)))
                .Select(model => TranslationProviders.Id(OllamaTranslationProvider.ProviderKey, model)), .. codexChoices];
            return new LocalTranslationModelsV1(true, OllamaLocalModels.Candidates, active?.Installed ?? [], active?.Running ?? [],
                active is null ? "Ollama is not responding correctly." : null,
                freeBytes, progress.Model, progress.State, progress.Progress, machines, progress.Machine, setup.Model, choices);
        }

        // The Owner's ChatGPT account as a choice: only the model chosen on the AI page, and only while Codex was connected at the last check.
        private async Task<string[]> CodexChoicesAsync()
        {
            if (!_codex.IsConnected) return [];
            var model = (await CodexSettings.ReadAsync(Context, CancellationToken)).Model ?? _codex.KnownModels.FirstOrDefault();
            return model is null ? [] : [TranslationProviders.Id(CodexTranslationProvider.ProviderKey, model)];
        }

        // A machine as its last check found it; one that rests after a failed block counts as not reachable until its rest is over, one never checked yet
        // answers nothing.
        private LocalTranslationMachineV1 Status(Uri server)
        {
            var state = _machines.StateOf(server);
            var check = _machines.CheckOf(server);
            var reachable = check?.Installed is not null && state.RestingUntil is null;
            return new LocalTranslationMachineV1(server.ToString(), reachable, reachable ? [.. check!.Installed!.Keys] : [], reachable ? check!.Running : [], state.RestingUntil?.UtcDateTime,
                state.Reason, state.FailedAt?.UtcDateTime, check?.CheckedAt.UtcDateTime);
        }
    }

    // Check now: every machine of the order (and Codex) is asked how it is at once, outside any transaction and within a few seconds; the page then shows it.
    [ServiceEndpoint("POST", "/api/v1/admin/translation/machines/check")]
    public sealed class CheckTranslationMachinesV1 : AdminService<LocalTranslationModelsParametersV1, NoData>
    {
        private readonly TranslationProviders _providers;

        internal CheckTranslationMachinesV1(TranslationProviders providers)
        {
            _providers = providers;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(LocalTranslationModelsParametersV1 parameters) => ModuleRequirement.All("Translation");
        protected override ServicePermission GetPermission(LocalTranslationModelsParametersV1 parameters, Type resultType) => new("instance.settings.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var setup = await Context.ExecuteBatchAsync(TranslationProviders.SetupAsync, CancellationToken);
            await _providers.CheckAsync(setup, CancellationToken);
            return new UpdateResult(true);
        }
    }

    // Downloads a model onto one machine of the order, by its place.
    [ServiceEndpoint("POST", "/api/v1/admin/translation/machines/{machine:int}/models/{model}/pull")]
    public sealed class PullLocalTranslationModelV1 : AdminService<LocalTranslationPullParametersV1, NoData>
    {
        private readonly LocalTranslationOptions _options;
        private readonly LocalTranslationDownloads _downloads;
        private readonly LocalTranslationMachines _machines;

        internal PullLocalTranslationModelV1(IOptions<LocalTranslationOptions> options, LocalTranslationDownloads downloads, LocalTranslationMachines machines)
        {
            _options = options.Value;
            _downloads = downloads;
            _machines = machines;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(LocalTranslationPullParametersV1 parameters) => ModuleRequirement.All("Translation");
        protected override ServicePermission GetPermission(LocalTranslationPullParametersV1 parameters, Type resultType) => new("instance.settings.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var order = _machines.Order((await Context.ExecuteBatchAsync(TranslationProviders.SetupAsync, CancellationToken)).Machines);
            if (Parameters.Machine >= order.Length)
                throw new ServiceUnavailableException("translation_local_unavailable");
            if (!OllamaLocalModels.Supported(Parameters.Model))
                throw new DataValidationException(nameof(Parameters.Model), "unknown_model");
            var freeBytes = await Context.ExecuteBatchAsync((ctx, ct) => LocalTranslationMachines.FreeBytesAsync(ctx, _options.OperatorVerifiedFreeBytes, ct), CancellationToken);
            if (freeBytes == 0)
                throw new ServiceUnavailableException("translation_local_space_unverified");
            if (!_downloads.Queue(Parameters.Model, order[Parameters.Machine], freeBytes))
                throw new ServiceUnavailableException("translation_local_busy_or_capacity");
            return new UpdateResult(true);
        }
    }

    // The Owner's order of Ollama machines: private network addresses only, at most eight; empty leaves the configured endpoint alone. The new order is checked
    // right after it is saved.
    [ServiceEndpoint("PUT", "/api/v1/admin/translation/machines")]
    public sealed class SaveTranslationMachinesV1 : AdminService<LocalTranslationModelsParametersV1, TranslationMachinesDataV1>
    {
        private readonly WorkerJobs _jobs;

        internal SaveTranslationMachinesV1(WorkerJobs jobs)
        {
            _jobs = jobs;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(LocalTranslationModelsParametersV1 parameters) => ModuleRequirement.All("Translation");
        protected override ServicePermission GetPermission(LocalTranslationModelsParametersV1 parameters, Type resultType) => new("instance.settings.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var machines = new List<string>();
            foreach (var value in Data.Machines.Select(machine => machine.Trim()).Where(machine => machine.Length > 0))
            {
                // An address without a scheme or port is the usual Ollama one (http, port 11434), as Ollama's own settings show it.
                var typed = value.Contains("://", StringComparison.Ordinal) ? value : "http://" + value;
                if (!Uri.TryCreate(typed, UriKind.Absolute, out var parsed) || parsed.AbsolutePath != "/" || parsed.Query.Length != 0)
                    throw new DataValidationException(nameof(Data.Machines), "translation_machine_invalid");
                var address = OllamaLocalModels.Endpoint(parsed.Scheme + "://" + parsed.Host + ":" + (parsed.IsDefaultPort ? 11434 : parsed.Port) + "/")
                    ?? throw new DataValidationException(nameof(Data.Machines), "translation_machine_invalid");
                if (!machines.Contains(address.ToString(), StringComparer.Ordinal)) machines.Add(address.ToString());
            }

            var sql = new SqlStatement();
            sql.Statement = """UPDATE "InstanceSettings" SET "TranslationMachines" = @Machines WHERE "Id" = 1;""";
            sql.Parameters.Add(new TranslationMachinesDataV1([.. machines]));
            await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken);
            return new UpdateResult(true);
        }

        protected override void OnCommitted() => _jobs.RequestRun("translationMachines");
    }

    // The free space of Ollama's model volume, which only the Owner can know: model downloads are offered up to it; 0 leaves the configured value.
    [ServiceEndpoint("PUT", "/api/v1/admin/translation/free-bytes")]
    public sealed class SaveTranslationFreeBytesV1 : AdminService<LocalTranslationModelsParametersV1, TranslationFreeBytesDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(LocalTranslationModelsParametersV1 parameters) => ModuleRequirement.All("Translation");
        protected override ServicePermission GetPermission(LocalTranslationModelsParametersV1 parameters, Type resultType) => new("instance.settings.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var sql = new SqlStatement();
            sql.Statement = """UPDATE "InstanceSettings" SET "TranslationFreeBytes" = @FreeBytes WHERE "Id" = 1;""";
            sql.Parameters.Add(Data);
            await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken);
            return new UpdateResult(true);
        }
    }

    // The Owner's default model for every server translation (Reader, book job, subtitles): a provider-qualified id of an approved model, or none
    // for the largest installed TranslateGemma as before.
    [ServiceEndpoint("PUT", "/api/v1/admin/translation/model")]
    public sealed class SaveTranslationModelV1 : AdminService<LocalTranslationModelsParametersV1, TranslationModelDataV1>
    {
        private readonly TranslationProviders _providers;

        internal SaveTranslationModelV1(TranslationProviders providers)
        {
            _providers = providers;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(LocalTranslationModelsParametersV1 parameters) => ModuleRequirement.All("Translation");
        protected override ServicePermission GetPermission(LocalTranslationModelsParametersV1 parameters, Type resultType) => new("instance.settings.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            if (Data.Model is not null && _providers.Find(Data.Model) is null)
                throw new DataValidationException(nameof(Data.Model), "unknown_model");

            var sql = new SqlStatement();
            sql.Statement = """UPDATE "InstanceSettings" SET "TranslationModel" = @Model WHERE "Id" = 1;""";
            sql.Parameters.Add(Data);
            await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/translation/models/{model}/benchmark")]
    public sealed class BenchmarkLocalTranslationModelV1 : AdminService<LocalTranslationModelParametersV1, NoData>
    {
        private readonly OllamaLocalModels _models;
        private readonly LocalTranslationMachines _machines;
        private readonly TranslationLanes _lanes;

        internal BenchmarkLocalTranslationModelV1(OllamaLocalModels models, LocalTranslationMachines machines, TranslationLanes lanes)
        {
            _models = models;
            _machines = machines;
            _lanes = lanes;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<LocalTranslationBenchmarkV1>()];
        protected override ModuleRequirement GetInstanceModules(LocalTranslationModelParametersV1 parameters) => ModuleRequirement.All("Translation");
        protected override ServicePermission GetPermission(LocalTranslationModelParametersV1 parameters, Type resultType) => new("instance.settings.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            if (!OllamaLocalModels.Supported(Parameters.Model)) throw new DataValidationException(nameof(Parameters.Model), "unknown_model");
            // The machine that translates now with this model.
            var setup = await Context.ExecuteBatchAsync(TranslationProviders.SetupAsync, CancellationToken);
            var server = (await _machines.ChooseAsync(setup.Machines, CancellationToken, Parameters.Model))?.Server
                ?? throw new ServiceUnavailableException("translation_local_not_installed");
            using var lane = await _lanes.TryEnterAsync(OllamaTranslationProvider.ProviderKey, TimeSpan.Zero, CancellationToken) ?? throw new ServiceUnavailableException("translation_local_busy");
            try
            {
                var samples = new (string Source, string Target, string Text)[]
                {
                    ("id", "de", "Rina pulang ke rumah. Dia membawa sebuah buku, tetapi hujan semakin deras."),
                    ("ja", "de", "雨が強くなった。美咲は窓を閉めて、本を机の上に置いた。"),
                    ("de", "id", "Die Tür war offen, doch niemand wagte es, das dunkle Zimmer zu betreten.")
                };
                var translated = new List<string>();
                var seconds = new List<double>();
                var speed = new List<double>();
                foreach (var sample in samples)
                {
                    var result = await _models.TranslateAsync(server, Parameters.Model, sample.Source, sample.Target, sample.Text, CancellationToken);
                    translated.Add(sample.Source + " → " + sample.Target + ": " + result.Text);
                    seconds.Add(result.Seconds);
                    speed.Add(result.TokensPerSecond);
                }
                return new LocalTranslationBenchmarkV1(Parameters.Model, [.. translated], [.. seconds], [.. speed]);
            }
            catch (Exception exception) when (exception is HttpRequestException or InvalidDataException or JsonException)
            {
                throw new ServiceUnavailableException("translation_local_unavailable", exception);
            }
        }
    }
}
