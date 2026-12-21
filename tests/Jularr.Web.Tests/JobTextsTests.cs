using Jularr.Backend.Service.Core;

namespace Jularr.Web.Tests;

// Every worker job needs its name and its line in both web text files: Activity and Schedule look up "activity.job.<key>" and
// "schedule.about.<key>", and a missing key ends the page with a server error (the discoverTaste job came without both).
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
        var missing = WorkerJobs.Definitions.SelectMany(job => new[] { "activity.job.", "schedule.about." }.Select(prefix => prefix + job.Key.ToLowerInvariant())).Where(key => !keys.Contains(key)).ToList();
        Assert.Empty(missing);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Jularr.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Jularr.sln not found above the test folder.");
    }
}
