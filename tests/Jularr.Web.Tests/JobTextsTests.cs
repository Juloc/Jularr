using Jularr.Backend.Service.Core;

namespace Jularr.Web.Tests;

// Every worker job needs its name in both web text files: the activity and schedule pages look up "activity.job.<key>", and a missing
// key ends the page with a server error (the discoverTaste job came without one).
public sealed class JobTextsTests
{
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void EveryWorkerJobHasItsName(string language)
    {
        var keys = File.ReadAllLines(Path.Combine(Root(), "src", "Jularr.Web", "Texts", language + ".txt"))
            .Select(line => line.Split(" =", 2)[0].Trim())
            .ToHashSet(StringComparer.Ordinal);
        var missing = WorkerJobs.Definitions.Select(job => "activity.job." + job.Key.ToLowerInvariant()).Where(key => !keys.Contains(key)).ToList();
        Assert.Empty(missing);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Jularr.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Jularr.sln not found above the test folder.");
    }
}
