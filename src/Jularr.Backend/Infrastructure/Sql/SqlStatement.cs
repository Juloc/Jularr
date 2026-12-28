using Jularr.Backend.Data;

namespace Jularr.Backend.Infrastructure.Sql
{
    internal sealed class SqlStatement
    {
        public string Statement { get; set; } = string.Empty;
        public List<object> Parameters { get; } = [];
        public PageRequest? Page { get; set; }

        // Avoid compilation overhead for short reads; scoped to the operation's transaction.
        public bool DisableJit { get; set; }

        // The statement has one good plan whatever its values are (a profile, a page, a few ids), so the server keeps the first plan of the prepared statement instead of planning the first five
        // uses on every connection anew. Never for a statement whose best plan depends on a value, such as a search. It holds for the rest of the transaction.
        public bool KeepsPlan { get; set; }

        // A known long statement's own server limit instead of its lane's; the next statement without one returns to the lane's.
        public TimeSpan? StatementTimeout { get; set; }
    }
}
