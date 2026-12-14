// The guard of the database tests (as base's template writes it, TEST-01): a missing database skips on a developer's machine and fails in CI.
namespace Jularr.Web.Tests;

internal static class TestDbGuard
{
    /// <summary>The connection string in <paramref name="variable"/>; skips the test without one, or fails it in CI.</summary>
    public static string Require(string variable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrEmpty(value) && InCi(Environment.GetEnvironmentVariable("CI")))
            Assert.Fail($"{variable} is not set, and in CI a database test never skips (TEST-01).");
        Assert.SkipWhen(string.IsNullOrEmpty(value), $"{variable} is not set (the isolated test server)");
        return value!;
    }

    public static bool InCi(string? ci) => string.Equals(ci, "true", StringComparison.OrdinalIgnoreCase) || ci == "1";
}
