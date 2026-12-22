using Base.Accounts;

namespace Jularr.Web;

/// <summary>The wiring: base calls this after a change of a person; the logic does the work.</summary>
public sealed class PersonChangedHook(PersonChangeLogic logic) : IPersonChanged
{
    public Task ChangedAsync(PersonChange change, CancellationToken ct) => logic.ApplyAsync(change, ct);
}
