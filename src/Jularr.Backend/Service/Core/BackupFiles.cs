using System.IO.Compression;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Integrations.Logic.Database;

namespace Jularr.Backend.Service.Core
{
    // One folder per backup: the database dump, the key ring and the schema it belongs to.
    internal static partial class BackupFiles
    {
        public const string DumpName = "database.dump";
        public const string SealedKeysName = "keys.sealed";

        // Base's secret key in a backup: beside the key ring, sealed with it or plain like it.
        public const string BaseKeyName = "base-secret.key";
        private const int KeyIterations = 600_000;
        private static readonly byte[] SealedMagic = "JKR1"u8.ToArray();
        private const string ManifestName = "backup.json";
        private static readonly JsonSerializerOptions ManifestJson = new() { Converters = { new JsonStringEnumConverter() } };

        [GeneratedRegex(@"^jularr-\d{8}-\d{6}(?:\d{7})?\z")]
        private static partial Regex Name();

        public static string SchemaFingerprint => DatabaseBaseline.CurrentFingerprint;

        public static string NewName(DateTime now) => "jularr-" + now.ToString("yyyyMMdd-HHmmssfffffff", CultureInfo.InvariantCulture);

        // The name carries the time; copies to another machine keep it.
        private static DateTime CreatedAt(string name) => DateTime.ParseExact(name["jularr-".Length..], ["yyyyMMdd-HHmmss", "yyyyMMdd-HHmmssfffffff"], CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

        // Dumps and key copies are readable by the Jularr user only.
        public static string CreatePrivate(string path)
        {
            Directory.CreateDirectory(path);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return path;
        }

        public static IReadOnlyList<BackupFolder> List(string root) =>
            [.. Folders(root)
                .Select(folder => (Folder: folder, Manifest: ReadManifest(folder.FullName)))
                .Select(item => new BackupFolder(item.Folder.Name, CreatedAt(item.Folder.Name), item.Folder.EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length),
                    item.Manifest?.SchemaFingerprint == SchemaFingerprint, File.Exists(Path.Combine(item.Folder.FullName, SealedKeysName)), item.Manifest?.Kind ?? BackupKindType.Automatic))
                .OrderByDescending(folder => folder.Name, StringComparer.Ordinal)];

        // Only the name is read; sizes and manifests stay untouched.
        public static DateTime? Newest(string root) => Folders(root).Select(folder => (DateTime?)CreatedAt(folder.Name)).Max();

        // Complete backups this class made.
        private static IEnumerable<DirectoryInfo> Folders(string root) => Directory.Exists(root)
            ? new DirectoryInfo(root).EnumerateDirectories("jularr-*").Where(folder => Name().IsMatch(folder.Name) && File.Exists(Path.Combine(folder.FullName, DumpName)))
            : [];

        // Only names this class created, never a path.
        public static string Resolve(string root, string name) =>
            Name().IsMatch(name) && Directory.Exists(Path.Combine(root, name)) ? Path.Combine(root, name) : throw new KeyNotFoundException("The backup was not found.");

        private static Task WriteManifestAsync(string folder, DateTime createdAt, int schemaVersion, string fingerprint, BackupKindType kind, CancellationToken ct) =>
            File.WriteAllTextAsync(Path.Combine(folder, ManifestName), JsonSerializer.Serialize(new BackupManifest(fingerprint, createdAt, schemaVersion, kind), ManifestJson), ct);

        // The folder backups go to: the Owner's choice, else the deployment's default.
        public static string Folder(string? chosen, BackupOptions options) => string.IsNullOrWhiteSpace(chosen) ? options.Path : chosen;

        // The same options with the Owner's folder.
        public static BackupOptions In(BackupOptions options, string folder) => new() { Path = folder, KeyDirectory = options.KeyDirectory, Passphrase = options.Passphrase, BaseKeyFile = options.BaseKeyFile };

        // A folder the Owner names must exist and take a file; checked when it is saved, so a backup never fails on it later.
        public static bool IsUsable(string folder)
        {
            if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
            {
                return false;
            }

            var probe = Path.Combine(folder, ".jularr-write-check-" + Guid.NewGuid().ToString("N"));
            try
            {
                File.WriteAllBytes(probe, []);
                File.Delete(probe);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        // A folder the Owner chose (not the deployment's default) that is gone or not writable, for example a mount that is missing at start: backing up there
        // would create the path and put the backup in a wrong place. Only the default folder may be created.
        public static bool IsUnusableChoice(string folder, string defaultFolder) =>
            !string.Equals(Path.TrimEndingDirectorySeparator(folder), Path.TrimEndingDirectorySeparator(defaultFolder), StringComparison.Ordinal) && !IsUsable(folder);

        // Startup upgrades and scheduled backups publish the same complete folder format.
        public static async Task CreateAsync(BackupOptions options, PostgresBackupTools tools, DateTime now, int schemaVersion, string fingerprint, BackupKindType kind, CancellationToken ct, bool requiresKeys = false)
        {
            if (!Path.IsPathFullyQualified(options.Path))
            {
                throw new InvalidOperationException("The backup directory must be an absolute persistent path.");
            }

            if (requiresKeys && (options.KeyDirectory is null || !Directory.Exists(options.KeyDirectory) || !Directory.EnumerateFiles(options.KeyDirectory, "*.xml").Any()))
            {
                throw new InvalidDataException("The pre-upgrade backup requires the instance's persistent key ring. No schema changes were applied.");
            }

            var name = NewName(now);
            var partial = Path.Combine(options.Path, name + "-" + Guid.NewGuid().ToString("N") + ".partial");
            CreatePrivate(partial);
            try
            {
                var dump = Path.Combine(partial, DumpName);
                await tools.DumpAsync(dump, ct);
                await using (var file = File.OpenRead(dump))
                {
                    var header = new byte[5];
                    await file.ReadExactlyAsync(header, ct);
                    if (!header.AsSpan().SequenceEqual("PGDMP"u8))
                    {
                        throw new InvalidDataException("The backup tool did not produce a PostgreSQL custom-format dump.");
                    }
                }

                if (options.Passphrase is { Length: > 0 } passphrase)
                {
                    SealKeys(options.KeyDirectory, Path.Combine(partial, SealedKeysName), passphrase, options.BaseKeyFile);
                }
                else
                {
                    CopyKeys(options.KeyDirectory, Path.Combine(partial, "keys"));
                    if (File.Exists(options.BaseKeyFile)) WriteBaseKey(Path.Combine(partial, BaseKeyName), File.ReadAllBytes(options.BaseKeyFile));
                }

                await WriteManifestAsync(partial, now, schemaVersion, fingerprint, kind, ct);
                Directory.Move(partial, Path.Combine(options.Path, name));
            }
            finally
            {
                if (Directory.Exists(partial))
                {
                    Directory.Delete(partial, true);
                }
            }
        }

        // The key ring as one file: a ZIP of its keys, AES-GCM with a key from the passphrase.
        public static void SealKeys(string? from, string file, string passphrase, string? baseKeyFile = null)
        {
            if (from is null || !Directory.Exists(from))
            {
                return;
            }

            using var archive = new MemoryStream();
            using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, true))
            {
                foreach (var key in Directory.EnumerateFiles(from, "*.xml"))
                {
                    zip.CreateEntryFromFile(key, Path.GetFileName(key));
                }

                if (File.Exists(baseKeyFile))
                {
                    zip.CreateEntryFromFile(baseKeyFile, BaseKeyName);
                }
            }

            var plain = archive.ToArray();
            var salt = RandomNumberGenerator.GetBytes(16);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var sealedKeys = new byte[plain.Length];
            var secret = Derive(passphrase, salt);
            try
            {
                using var aes = new AesGcm(secret, tag.Length);
                aes.Encrypt(nonce, plain, sealedKeys, tag);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(secret);
                CryptographicOperations.ZeroMemory(plain);
            }

            File.WriteAllBytes(file, [.. SealedMagic, .. salt, .. nonce, .. tag, .. sealedKeys]);
        }

        // A wrong passphrase changes nothing. Base's secret key, when the file holds one, is handed back: it goes to its place only with the database it seals.
        public static byte[]? UnsealKeys(string file, string? to, string passphrase)
        {
            // Without a key folder there is nothing to bring back, as with plain copies.
            if (to is null)
            {
                return null;
            }

            var content = File.ReadAllBytes(file);
            if (content.Length < 48 || !content.AsSpan(0, 4).SequenceEqual(SealedMagic))
            {
                throw new CryptographicException("The key ring file is unreadable.");
            }

            var plain = new byte[content.Length - 48];
            var secret = Derive(passphrase, content[4..20]);
            try
            {
                using (var aes = new AesGcm(secret, 16))
                {
                    aes.Decrypt(content.AsSpan(20, 12), content.AsSpan(48), content.AsSpan(32, 16), plain);
                }

                CreatePrivate(to);
                using var zip = new ZipArchive(new MemoryStream(plain), ZipArchiveMode.Read);
                foreach (var entry in zip.Entries.Where(entry => entry.Name == entry.FullName && entry.Name.EndsWith(".xml", StringComparison.Ordinal)))
                {
                    var target = Path.Combine(to, entry.Name);
                    if (!File.Exists(target)) entry.ExtractToFile(target);
                }

                if (zip.GetEntry(BaseKeyName) is not { } sealedBaseKey)
                {
                    return null;
                }

                using var copy = new MemoryStream();
                using (var stream = sealedBaseKey.Open())
                {
                    stream.CopyTo(copy);
                }

                return copy.ToArray();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(secret);
                CryptographicOperations.ZeroMemory(plain);
            }
        }

        private static byte[] Derive(string passphrase, byte[] salt) => Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, KeyIterations, HashAlgorithmName.SHA256, 32);

        // The restored database is sealed with the key of its own time: that key takes the place of a newer one, which is kept beside it.
        public static void RestoreBaseKey(string file, byte[] key)
        {
            if (File.Exists(file))
            {
                if (File.ReadAllBytes(file).AsSpan().SequenceEqual(key))
                {
                    return;
                }

                File.Move(file, file + ".replaced-" + Guid.NewGuid().ToString("N"));
            }

            CreatePrivate(System.IO.Path.GetDirectoryName(file)!);
            WriteBaseKey(file, key);
        }

        private static void WriteBaseKey(string file, byte[] key)
        {
            File.WriteAllBytes(file, key);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        public static void CopyKeys(string? from, string? to)
        {
            if (from is null || to is null || !Directory.Exists(from))
            {
                return;
            }

            CreatePrivate(to);
            foreach (var key in Directory.EnumerateFiles(from, "*.xml").Where(key => !File.Exists(Path.Combine(to, Path.GetFileName(key)))))
            {
                File.Copy(key, Path.Combine(to, Path.GetFileName(key)));
            }
        }

        // Automatic and update backups share the limit and at least the newest of them stays; manual ones stay until a person deletes them.
        // Leftovers of interrupted runs go too.
        public static void Prune(string root, int keep)
        {
            foreach (var old in List(root).Where(folder => folder.Kind != BackupKindType.Manual).Skip(Math.Max(1, keep)))
            {
                Directory.Delete(Path.Combine(root, old.Name), true);
            }

            foreach (var partial in Directory.Exists(root) ? Directory.EnumerateDirectories(root, "jularr-*.partial") : [])
            {
                Directory.Delete(partial, true);
            }
        }

        // Backups made before kinds were recorded count as automatic.
        private static BackupManifest? ReadManifest(string folder)
        {
            try
            {
                return JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(Path.Combine(folder, ManifestName)), ManifestJson);
            }
            catch (Exception exception) when (exception is IOException or JsonException)
            {
                return null;
            }
        }

        private sealed class BackupManifest(string schemaFingerprint, DateTime createdAt, int schemaVersion = 0, BackupKindType? kind = null)
        {
            public string SchemaFingerprint { get; } = schemaFingerprint;
            public DateTime CreatedAt { get; } = createdAt;
            public int SchemaVersion { get; } = schemaVersion;
            public BackupKindType? Kind { get; } = kind;
        }
    }

    internal sealed class BackupFolder(string name, DateTime createdAt, long sizeBytes, bool isCompatible, bool isSealed, BackupKindType kind)
    {
        public string Name { get; } = name;
        public DateTime CreatedAt { get; } = createdAt;
        public long SizeBytes { get; } = sizeBytes;
        public bool IsCompatible { get; } = isCompatible;
        public bool IsSealed { get; } = isSealed;
        public BackupKindType Kind { get; } = kind;
    }
}
