using Jularr.Backend.Data.Enums.Sql;

namespace Jularr.Backend.Infrastructure.Sql
{
    internal sealed class LogicContext
    {
        private readonly SqlContext _sql;
        private Func<LogicContext, SqlAccessMode, CancellationToken, Task>? _transactionalAccessCheck;

        internal LogicContext(SqlContext sql)
        {
            _sql = sql;
        }

        public SqlContext.SqlLogicCommands Sql => _sql.RequireLogicSql();
        public SqlContext.SqlReadCommands ReadSql => _sql.ReadSql;

        public void AnnounceAfterCommit(IEnumerable<long> notificationIds) => _sql.AnnounceAfterCommit(notificationIds);

        public Task<T> ReadRequiredAsync<T>(SqlStatement sql, CancellationToken cancellationToken = default) where T : class =>
            _sql.LogicReads.ReadRequiredAsync<T>(sql, cancellationToken);

        public Task<T?> ReadOptionalAsync<T>(SqlStatement sql, CancellationToken cancellationToken = default) where T : class =>
            _sql.LogicReads.ReadOptionalAsync<T>(sql, cancellationToken);

        // A read service that has read everything gives its connection back before slow work outside the database; SQL afterwards throws.
        public Task EndReadAsync(CancellationToken cancellationToken = default) => _sql.EndReadAsync(cancellationToken);

        public Task<int> ExecuteAsyncForAffectedRows(SqlStatement sql, CancellationToken cancellationToken = default) =>
            _sql.RequireLogicSql().ExecuteAsync(sql, cancellationToken);

        internal void SetTransactionalAccessCheck(Func<LogicContext, SqlAccessMode, CancellationToken, Task> check)
        {
            ArgumentNullException.ThrowIfNull(check);

            if (_transactionalAccessCheck is not null)
            {
                throw new InvalidOperationException("The verified transactional gate cannot be replaced.");
            }

            _transactionalAccessCheck = check;
        }

        // A server-owned job adds its immutable requesting account as a second
        // transaction gate. This cannot replace the centrally verified ServiceGate.
        internal void AddTransactionalGuard(Func<LogicContext, CancellationToken, Task> check)
        {
            var verified = _transactionalAccessCheck ?? throw new InvalidOperationException("The primary service gate has not been installed.");
            _transactionalAccessCheck = async (ctx, mode, token) =>
            {
                await verified(ctx, mode, token);
                // The owner guard acquires FOR SHARE locks to close permission
                // revocation races. Provider metadata lookups use read-only
                // transactions and cannot acquire these locks; the worker
                // checks ownership before provider I/O and every write batch.
                if (mode == SqlAccessMode.ReadWrite) await check(ctx, token);
            };
        }

        // Each batch rechecks access.
        public Task<TResult> ExecuteBatchAsync<TResult>(Func<LogicContext, CancellationToken, Task<TResult>> action, CancellationToken cancellationToken = default, SqlAccessMode mode = SqlAccessMode.ReadWrite)
        {
            ArgumentNullException.ThrowIfNull(action);

            if (_transactionalAccessCheck is null)
            {
                throw new InvalidOperationException("Short Execute batches require a centrally verified transactional gate.");
            }

            return _sql.RunShortBatchAsync(
                mode,
                token => action(this, token),
                token => _transactionalAccessCheck(this, mode, token),
                cancellationToken);
        }
    }
}
