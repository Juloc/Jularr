using Jularr.Backend.Data.Enums.Instance;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Instance;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Account;
using Jularr.Backend.Logic.Instance;

namespace Jularr.Backend.Service.Core
{
    // Where Jularr's own setup stands, read without a person: base's guided setup in Jularr.Web asks it for the live checks of its steps (they run as the system, with no account),
    // and its first step makes the first owner's account for the base person who did base's first setup. The services of the setup pages stay the backend's own.
    public sealed class JularrSetupState
    {
        private static readonly string[] Modules = ["Library", "Acquisition", "Requests"];

        private readonly SqlDatabase _database;

        internal JularrSetupState(SqlDatabase database)
        {
            _database = database;
        }

        /// <summary>The state of the setup and every open check (the same checks the old wizard showed), and which of the modules the steps depend on are on.</summary>
        public async Task<SetupSnapshot> ReadAsync(CancellationToken ct)
        {
            await using var transaction = new SqlContext(_database);
            await transaction.BeginAsync(SqlAccessMode.ReadOnly, cancellationToken: ct);
            var ctx = new LogicContext(transaction);
            var state = await ctx.ReadSetupStateAsync(ct);
            var checks = await ctx.ReadSetupChecksAsync(ct);
            var modules = await ctx.ReadModuleStatesAsync(new InstanceModuleParameters(Modules), ct);
            await transaction.CommitAsync(ct);
            return new SetupSnapshot(state.IsCompleted, state.SetupStepTypeId, state.SetupStartTypeId,
                [.. checks.Select(check => new SetupCheck(check.CheckKey, check.IsBlocking))], [.. modules.Where(module => module.IsEnabled).Select(module => module.Key)]);
        }

        /// <summary>The first owner of a fresh installation: the base person gets the owner's account and the mapping, once, while no account exists. Null when an owner exists already.</summary>
        public async Task<long?> CreateFirstOwnerAsync(Guid baseUserId, string name, CancellationToken ct)
        {
            await using var transaction = new SqlContext(_database);
            await transaction.BeginAsync(SqlAccessMode.ReadWrite, cancellationToken: ct);
            var id = await new LogicContext(transaction).CreateFirstOwnerOfPersonAsync(baseUserId, name, ct);
            await transaction.CommitAsync(ct);
            return id;
        }
    }

    /// <summary>One check of the setup: its key (for example <c>storage</c>, <c>library.type.Movie</c>, <c>indexer.failing</c>) and whether it blocks the finish.</summary>
    public sealed record SetupCheck(string Key, bool Blocks)
    {
        /// <summary>Something that is there but does not work, as against something still missing.</summary>
        public bool IsAttention => Key.EndsWith(".unavailable", StringComparison.Ordinal) || Key.EndsWith(".failing", StringComparison.Ordinal);
    }

    public sealed record SetupSnapshot(bool IsCompleted, SetupStepType Step, SetupStartType Start, IReadOnlyList<SetupCheck> Checks, IReadOnlyList<string> EnabledModules)
    {
        /// <summary>The start was chosen (the old wizard moved past its first step then).</summary>
        public bool StartChosen => IsCompleted || Step > SetupStepType.Begin;

        public bool HasModule(string key) => EnabledModules.Contains(key);

        /// <summary>Whether something is still missing for these check keys (a key or a key prefix followed by a dot); what is there but does not work does not count.</summary>
        public bool Missing(params string[] keys) => Checks.Any(check => !check.IsAttention && keys.Any(key => check.Key == key || check.Key.StartsWith(key + ".", StringComparison.Ordinal)));
    }
}
