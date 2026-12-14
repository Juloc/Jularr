namespace Jularr.Web;

/// <summary>The start: the connection from BASE_DB (or JULARR_DB, the database of the old host), the default address 127.0.0.1:5180 unless the usual URLS setting names another.</summary>
public static class JularrWebProgram
{
    public static async Task Main(string[] args)
    {
        var connection = JularrWebHost.ResolveConnection(Environment.GetEnvironmentVariable);
        var app = JularrWebHost.Build(args, b =>
        {
            if (connection is not null) b.Configuration["BASE_DB"] = connection;
            if (b.Configuration["urls"] is null) b.WebHost.UseUrls(JularrWebHost.DefaultUrl);
        });
        await JularrWebHost.StartAsync(app);
        await app.WaitForShutdownAsync();
    }
}
