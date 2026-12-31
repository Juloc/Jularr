using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Npgsql;

namespace Jularr.E2E.Tests
{
    // A fresh Jularr on loopback: its own empty database, which the built web host fills with its baselines when it starts, as a new installation does.
    internal sealed class JularrInstance : IAsyncDisposable
    {
        private readonly string _adminConnection;
        private readonly string _database = "jularr_e2e_" + Guid.NewGuid().ToString("N");
        private readonly string _storage = Directory.CreateTempSubdirectory("jularr-e2e-").FullName;

        // Keys outlive a restart, so sign-ins do too.
        private readonly string _data = Directory.CreateTempSubdirectory("jularr-e2e-data-").FullName;
        private Process? _process;
        private bool _created;

        private readonly IReadOnlyDictionary<string, string> _settings;

        private JularrInstance(string adminConnection, IReadOnlyDictionary<string, string> settings)
        {
            _adminConnection = adminConnection;
            _settings = settings;
            Address = new Uri("http://127.0.0.1:" + FreePort().ToString(System.Globalization.CultureInfo.InvariantCulture) + "/");
        }

        public Uri Address { get; }

        // The instance started last; tests run one after the other.
        public static JularrInstance? Latest { get; private set; }

        // Folders the test fills, removed with the instance.
        public string Storage => _storage;

        // The repository holding this test project.
        public static string Repository { get; } = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

        // Settings are configuration keys such as "Providers:Tmdb". beforeStart prepares the empty database (an earlier schema, say); whileStarting
        // runs after the host process has started and before the instance counts as ready, for what the start itself shows (the update page).
        public static async Task<JularrInstance> StartAsync(IReadOnlyDictionary<string, string>? settings = null, Func<string, Task>? beforeStart = null, Func<JularrInstance, Task>? whileStarting = null)
        {
            var admin = Environment.GetEnvironmentVariable("JULARR_TEST_DB");
            if (string.IsNullOrWhiteSpace(admin))
            {
                Unavailable("JULARR_TEST_DB is not configured.");
            }

            // Whatever was set up before a failure is taken down again.
            var instance = new JularrInstance(admin!, settings ?? new Dictionary<string, string>());
            try
            {
                await instance.CreateDatabaseAsync();
                if (beforeStart is not null)
                {
                    await beforeStart(instance.ConnectionString);
                }

                instance.StartHost();
                if (whileStarting is not null)
                {
                    await whileStarting(instance);
                }

                await instance.WaitUntilReadyAsync();
                Latest = instance;
                return instance;
            }
            catch
            {
                await instance.DisposeAsync();
                throw;
            }
        }

        // Locally a missing prerequisite skips the browser tests; in CI it fails them.
        public static void Unavailable(string reason)
        {
            if (Environment.GetEnvironmentVariable("CI") is not null)
            {
                Assert.Fail(reason);
            }

            Assert.Inconclusive(reason);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await StopHostAsync();

                if (_created)
                {
                    await using var connection = new NpgsqlConnection(_adminConnection);
                    await connection.OpenAsync();
                    await using var drop = new NpgsqlCommand("DROP DATABASE IF EXISTS \"" + _database + "\" WITH (FORCE)", connection);
                    await drop.ExecuteNonQueryAsync();
                }
            }
            finally
            {
                foreach (var folder in new[] { _storage, _data })
                {
                    try
                    {
                        Directory.Delete(folder, true);
                    }
                    catch (IOException exception)
                    {
                        Evidence.Log("[test] " + folder + " stays: " + exception.Message);
                    }
                }
            }
        }

        // Stops the host as a crash would and starts it again on the same database.
        public async Task RestartAsync()
        {
            await StopHostAsync();
            StartHost();
            await WaitUntilReadyAsync();
        }

        // Stops the host as docker stop does (SIGTERM, then a kill after the limit) and tells its exit code and how long it took.
        public async Task<(int ExitCode, TimeSpan Took)> StopGracefullyAsync(TimeSpan limit)
        {
            var process = _process ?? throw new InvalidOperationException("The host is not running.");
            var clock = Stopwatch.StartNew();
            using (var signal = Process.Start("kill", ["-TERM", process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)])!)
            {
                await signal.WaitForExitAsync();
            }

            using var timeout = new CancellationTokenSource(limit);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                await StopHostAsync();
                throw new TimeoutException("The host did not stop within " + limit + ".");
            }

            var took = clock.Elapsed;
            var exitCode = process.ExitCode;
            process.Dispose();
            _process = null;
            return (exitCode, took);
        }

        // Starts the host again on the same database after it stopped.
        public async Task StartAgainAsync()
        {
            StartHost();
            await WaitUntilReadyAsync();
        }

        // Ends every connection to the instance's database, as a PostgreSQL restart does, and counts them.
        public async Task<long> DropConnectionsAsync()
        {
            await using var connection = new NpgsqlConnection(_adminConnection);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = @database AND pid <> pg_backend_pid()", connection);
            command.Parameters.AddWithValue("database", _database);
            return (long)(await command.ExecuteScalarAsync())!;
        }

        public async Task RunSqlAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }

        // Present inventory for page tests that seed titles directly without running a library scan.
        public Task SeedLibraryFilesAsync() => RunSqlAsync("""
            DO $$ DECLARE mount bigint;
            BEGIN
                INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly")
                VALUES ('Page fixtures', 3, '/page-test-library', FALSE) RETURNING "Id" INTO mount;
                INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath")
                SELECT 'Type ' || "MediaTypeId", "MediaTypeId", mount, 'type-' || "MediaTypeId" FROM "Works" GROUP BY "MediaTypeId";
                INSERT INTO "WorkEditions" ("WorkId") SELECT "Id" FROM "Works";
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "WorkId", "WorkId", "Id" FROM "WorkEditions";
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId")
                SELECT "Id", "Id", "Id", CASE WHEN "MediaTypeId" = 3 THEN 3 ELSE 1 END FROM "Works";
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                SELECT root."Id", asset."Id" || CASE WHEN asset."MediaAssetTypeId" = 3 THEN '.epub' ELSE '.mkv' END,
                    100, now(), now(), asset."Id"
                FROM "MediaAssets" AS asset
                    JOIN "Works" AS work ON work."Id" = asset."WorkId"
                    JOIN "LibraryRoots" AS root ON root."MediaTypeId" = work."MediaTypeId" AND root."StorageMountId" = mount;
            END $$;
            """);

        public async Task<object?> ScalarAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            return await command.ExecuteScalarAsync();
        }

        private async Task StopHostAsync()
        {
            if (_process is null)
            {
                return;
            }

            try
            {
                _process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }

            await _process.WaitForExitAsync();
            _process.Dispose();
            _process = null;
        }

        // The test's own connections close at once; the host pools its connections as in production.
        internal string ConnectionString => new NpgsqlConnectionStringBuilder(_adminConnection) { Database = _database, Pooling = false }.ConnectionString;

        private string HostConnectionString => new NpgsqlConnectionStringBuilder(_adminConnection) { Database = _database }.ConnectionString;

        private async Task CreateDatabaseAsync()
        {
            await using (var connection = new NpgsqlConnection(_adminConnection))
            {
                await connection.OpenAsync();
                await using var create = new NpgsqlCommand("CREATE DATABASE \"" + _database + "\"", connection);
                await create.ExecuteNonQueryAsync();
                _created = true;
            }
        }

        // The host is the build next to this project's, in the same configuration.
        private void StartHost()
        {
            var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
            var frontend = Path.Combine(Repository, "src", "Jularr.Frontend");
            var start = new ProcessStartInfo("dotnet", [Path.Combine(frontend, "bin", configuration, "net10.0", "Jularr.Frontend.dll")])
            {
                WorkingDirectory = frontend,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.Environment["ASPNETCORE_URLS"] = Address.ToString().TrimEnd('/');
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
            start.Environment["JULARR_DB"] = HostConnectionString;
            start.Environment["Storage__MountRoot"] = _storage;
            start.Environment["Storage__RequireMountPoint"] = "false";
            start.Environment["DataPath"] = _data;
            start.Environment["BASE_SETUP_CODE"] = Owner.SetupCode;

            // The providers that need no key would otherwise be asked on the internet by the catalog worker and fill the Works with real titles
            // (colliding with the ids and counts a test seeds); a test points them at its fakes with its settings.
            foreach (var provider in new[] { "AniList", "MusicBrainz", "OpenLibrary", "AnimeMappings", "Libretro" })
            {
                start.Environment["Providers__" + provider] = "http://127.0.0.1:1/";
            }

            foreach (var (key, value) in _settings)
            {
                start.Environment[key.Replace(":", "__", StringComparison.Ordinal)] = value;
            }

            _process = Process.Start(start) ?? throw new InvalidOperationException("The Jularr host did not start.");
            _process.OutputDataReceived += (_, line) => Output(line.Data);
            _process.ErrorDataReceived += (_, line) => Output(line.Data);
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        private async Task WaitUntilReadyAsync()
        {
            using var http = new HttpClient { BaseAddress = Address, Timeout = TimeSpan.FromSeconds(5) };
            Exception? last = null;
            for (var attempt = 0; attempt < 120; attempt++)
            {
                if (_process!.HasExited)
                {
                    throw new InvalidOperationException("The Jularr host stopped with exit code " + _process.ExitCode + ".");
                }

                // Refused or slow answers are expected while the host starts.
                try
                {
                    using var response = await http.GetAsync("api/v1/auth");
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        return;
                    }

                    last = new HttpRequestException("HTTP " + (int)response.StatusCode);
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
                {
                    last = exception;
                }

                await Task.Delay(500);
            }

            throw new TimeoutException("The Jularr host did not answer within a minute.", last);
        }

        private static int FreePort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        // Host output joins the evidence, so a failure shows the server side too.
        private static void Output(string? line)
        {
            if (line is not null)
            {
                Evidence.Log("[jularr] " + line);
            }
        }
    }
}
