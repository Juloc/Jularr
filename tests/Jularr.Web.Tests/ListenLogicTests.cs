using System.Diagnostics;

namespace Jularr.Web.Tests;

/// <summary>The pure part of the player (<c>Assets/listen-logic.js</c>: queue, places over the parts, sleep timer, chapter at a place), run with node as base runs its scripts' logic.</summary>
public sealed class ListenLogicTests
{
    [Fact]
    public async Task TheLogicOfThePlayerPassesItsNodeTests()
    {
        var node = new[] { "/usr/bin/node", "/usr/local/bin/node" }.FirstOrDefault(File.Exists);
        Assert.SkipWhen(node is null, "node is not installed");
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "database", "Account.sql"))) root = root.Parent;
        Assert.NotNull(root);

        var folder = Directory.CreateTempSubdirectory("listen-logic-");
        try
        {
            File.Copy(Path.Combine(root.FullName, "src", "Jularr.Web", "Assets", "listen-logic.js"), Path.Combine(folder.FullName, "listen-logic.mjs"));
            var test = Path.Combine(folder.FullName, "listen-logic.test.mjs");
            File.Copy(Path.Combine(root.FullName, "tests", "Jularr.Web.Tests", "js", "listen-logic.test.mjs"), test);
            using var run = Process.Start(new ProcessStartInfo(node!, ["--test", test]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            var output = run.StandardOutput.ReadToEndAsync();
            var errors = run.StandardError.ReadToEndAsync();
            await run.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(run.ExitCode == 0, await output + await errors);
        }
        finally { folder.Delete(true); }
    }
}
