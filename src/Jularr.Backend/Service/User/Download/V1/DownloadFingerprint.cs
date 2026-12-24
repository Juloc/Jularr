using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Jularr.Backend.Service.User.Download.V1
{
    // The check value of a copy, the same as the phone's OfflineMediaVerifier: SHA-256 over the little-endian length, the first 64 KiB and,
    // for a longer file, the last 64 KiB (never overlapping the first). Cheap for a file on a NAS; it finds a cut or mixed copy.
    internal static class DownloadFingerprint
    {
        public const string Algorithm = "sha256-length-head-tail-64k";
        private const int ChunkBytes = 64 * 1024;

        public static async Task<string> ComputeAsync(Stream file, CancellationToken ct)
        {
            var length = file.Length;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var header = new byte[sizeof(long)];
            BinaryPrimitives.WriteInt64LittleEndian(header, length);
            hash.AppendData(header);

            var buffer = new byte[ChunkBytes];
            await AppendAsync(file, hash, buffer, 0, length, ct);
            if (length > ChunkBytes)
            {
                await AppendAsync(file, hash, buffer, Math.Max(ChunkBytes, length - ChunkBytes), length, ct);
            }

            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }

        private static async Task AppendAsync(Stream file, IncrementalHash hash, byte[] buffer, long offset, long length, CancellationToken ct)
        {
            file.Position = offset;
            var read = await file.ReadAtLeastAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length - offset)), (int)Math.Min(buffer.Length, length - offset), false, ct);
            hash.AppendData(buffer, 0, read);
        }
    }
}
