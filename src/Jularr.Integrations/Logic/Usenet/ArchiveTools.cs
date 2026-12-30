using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Jularr.Integrations.Logic.Usenet
{
    // The approved par2 and 7-Zip programs repair and unpack downloads; no shell, bounded run time.
    internal sealed class ArchiveTools
    {
        // Without a known password a placeholder makes protected archives fail instead of waiting for input.
        private const string PlaceholderPassword = "jularr";
        private static readonly TimeSpan MaximumRun = TimeSpan.FromHours(2);

        public string? Par2Path { get; set; }
        public string? SevenZipPath { get; set; }
        public bool CanRepair => !string.IsNullOrWhiteSpace(Par2Path);
        public bool CanExtract => !string.IsNullOrWhiteSpace(SevenZipPath);

        public async Task<long?> ReadExtractionSizeAsync(string archive, string? password, CancellationToken ct) =>
            await ListAsync(archive, password, ct) is { IsSafe: true } listing ? listing.Bytes : null;

        // What an archive says it holds, read before anything is unpacked; null when it cannot be listed.
        public async Task<ArchiveListing?> ListAsync(string archive, string? password, CancellationToken ct)
        {
            if (!CanExtract) return null;
            long bytes = 0;
            var files = 0;
            var isSafe = true;
            var exit = await RunAsync(SevenZipPath!, ["l", "-slt", "-ba", "-p" + (password ?? PlaceholderPassword), "--", archive], Path.GetDirectoryName(archive)!, ct, null, async (stream, token) =>
            {
                using var reader = new StreamReader(stream);
                while (await reader.ReadLineAsync(token) is { } line)
                {
                    if (LeadsOut(line)) isSafe = false;
                    if (!line.StartsWith("Size = ", StringComparison.Ordinal)) continue;
                    files++;
                    if (!long.TryParse(line.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size > long.MaxValue - bytes)
                    {
                        throw new IOException("The archive contains an invalid expanded size.");
                    }

                    bytes += size;
                }
            });
            return exit == 0 && files > 0 ? new ArchiveListing(bytes, files, isSafe) : null;
        }

        // A link of any kind, or a name outside the folder it is unpacked to: with a link an archive can write through it to any place Jularr may write.
        internal static bool LeadsOut(string line)
        {
            var at = line.IndexOf(" = ", StringComparison.Ordinal);
            if (at < 0) return false;
            var value = line[(at + 3)..];
            return line[..at] switch
            {
                "Path" => value.StartsWith('/') || value.StartsWith('\\') || value is [_, ':', ..] || value.Split('/', '\\').Contains(".."),
                "Symbolic Link" or "Hard Link" => value.Length > 0,
                // the letters of Windows (L: a reparse point), then the mode of Unix (l: a symbolic link)
                "Attributes" => value.Split(' ') is var parts && (parts[0].Contains('L') || parts.Skip(1).Any(mode => mode.StartsWith('l'))),
                "Mode" => value.StartsWith('l'),
                _ => false
            };
        }

        public async Task<bool> RepairAsync(string par2File, CancellationToken ct, Action? checkStorage = null) =>
            CanRepair && await RunAsync(Par2Path!, ["r", "-q", "--", par2File], Path.GetDirectoryName(par2File)!, ct, checkStorage) == 0;

        // An archive with a link or a name that leads out of the folder is not unpacked at all: what it writes meanwhile cannot be taken back.
        public async Task<bool> ExtractAsync(string archive, string destination, string? password, CancellationToken ct, Action? checkStorage = null) =>
            await ListAsync(archive, password, ct) is { IsSafe: true } && await RunAsync(SevenZipPath!, ["x", "-y", "-p" + (password ?? PlaceholderPassword), "-o" + destination, "--", archive], destination, ct, checkStorage) == 0;

        private static async Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, string directory, CancellationToken ct, Action? checkStorage,
            Func<Stream, CancellationToken, Task>? readOutput = null)
        {
            checkStorage?.Invoke();
            var start = new ProcessStartInfo(executable)
            {
                WorkingDirectory = directory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            Process process;
            try
            {
                process = Process.Start(start) ?? throw new InvalidOperationException("The program did not start.");
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
            {
                return -1;
            }

            using var owned = process;
            process.StandardInput.Close();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(MaximumRun);
            Task? output = null;
            Task? errors = null;
            try
            {
                // Output is drained so the program never blocks on a full pipe.
                output = readOutput is null ? process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token) : readOutput(process.StandardOutput.BaseStream, timeout.Token);
                errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                var exited = process.WaitForExitAsync(timeout.Token);
                if (checkStorage is not null)
                {
                    while (!exited.IsCompleted)
                    {
                        checkStorage();
                        if (output.IsFaulted) await output;
                        await Task.WhenAny(exited, Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token));
                        timeout.Token.ThrowIfCancellationRequested();
                    }
                }

                if (readOutput is not null)
                {
                    // A failed listing parser must not leave a child blocked on stdout.
                    var first = await Task.WhenAny(exited, output);
                    if (first == output) await output;
                }

                await exited;
                await Task.WhenAll(output, errors);
                checkStorage?.Invoke();
                return process.ExitCode;
            }
            catch (OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                return -1;
            }
            finally
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
                if (output is not null && errors is not null)
                {
                    // Observe drains even when a storage check stops the child.
                    await Task.WhenAll(output, errors).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }
            }
        }
    }

    internal sealed record ArchiveListing(long Bytes, int Files, bool IsSafe);
}
