using System.Text.Json.Serialization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Data.Fields.Storage;

namespace Jularr.Backend.Data.Logic.Storage
{
    internal sealed class StorageMountProbeData : BaseData
    {
        public StorageMountProbeData(long storageMountId, StorageAvailabilityType storageAvailabilityTypeId, string? diagnosticCode, long? freeBytes, long? totalBytes,
            string? filesystemIdentity = null)
        {
            FilesystemIdentity = filesystemIdentity;
            StorageMountId = storageMountId;
            StorageAvailabilityTypeId = storageAvailabilityTypeId;
            DiagnosticCode = diagnosticCode;
            FreeBytes = freeBytes;
            TotalBytes = totalBytes;
        }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Id))]
        public long StorageMountId { get; }

        [DataField(typeof(StorageMountStateFields), nameof(StorageMountStateFields.StorageAvailabilityTypeId))]
        public StorageAvailabilityType StorageAvailabilityTypeId { get; }

        [DataField(typeof(StorageMountStateFields), nameof(StorageMountStateFields.DiagnosticCode))]
        public string? DiagnosticCode { get; }

        [DataField(typeof(StorageMountStateFields), nameof(StorageMountStateFields.FreeBytes))]
        public long? FreeBytes { get; }

        [DataField(typeof(StorageMountStateFields), nameof(StorageMountStateFields.TotalBytes))]
        public long? TotalBytes { get; }

        // A readable local folder with files; the first one is kept as the confirmed filesystem.
        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.FilesystemIdentity))]
        public string? FilesystemIdentity { get; }
    }

    // A mount the background check looks at again.
    internal sealed class StorageCheckCandidateData : BaseData
    {
        public StorageCheckCandidateData(long storageMountId)
        {
            StorageMountId = storageMountId;
        }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Id))]
        public long StorageMountId { get; }
    }

    internal sealed class StorageCheckFailureData : BaseData
    {
        public StorageCheckFailureData(int failedChecks, string name)
        {
            FailedChecks = failedChecks;
            Name = name;
        }

        [DataField(typeof(StorageMountStateFields), nameof(StorageMountStateFields.FailedChecks))]
        public int FailedChecks { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Name))]
        public string Name { get; }
    }

    internal sealed class StorageSynologyData : BaseData
    {
        public StorageSynologyData(long storageMountId, string? synologyUrl, string? synologyUsername, byte[]? synologyProtectedPassword, string? synologyCertificateSha256)
        {
            SynologyCertificateSha256 = synologyCertificateSha256;
            StorageMountId = storageMountId;
            SynologyUrl = synologyUrl;
            SynologyUsername = synologyUsername;
            SynologyProtectedPassword = synologyProtectedPassword;
        }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Id))]
        public long StorageMountId { get; }

        [DataField(typeof(SynologyFields), nameof(SynologyFields.SynologyUrl))]
        public string? SynologyUrl { get; }

        [DataField(typeof(SynologyFields), nameof(SynologyFields.SynologyUsername))]
        public string? SynologyUsername { get; }

        [JsonIgnore]
        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.ProtectedPassword))]
        public byte[]? SynologyProtectedPassword { get; }

        [DataField(typeof(SynologyFields), nameof(SynologyFields.SynologyCertificateSha256))]
        public string? SynologyCertificateSha256 { get; }
    }

    internal sealed class StorageSynologyCertificateData : BaseData
    {
        public StorageSynologyCertificateData(long storageMountId, string synologyUrl, string synologyCertificateSha256)
        {
            StorageMountId = storageMountId;
            SynologyUrl = synologyUrl;
            SynologyCertificateSha256 = synologyCertificateSha256;
        }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Id))]
        public long StorageMountId { get; }

        // The address the certificate was read from.
        [DataField(typeof(SynologyFields), nameof(SynologyFields.SynologyUrl))]
        public string SynologyUrl { get; }

        [DataField(typeof(SynologyFields), nameof(SynologyFields.SynologyCertificateSha256))]
        public string SynologyCertificateSha256 { get; }
    }
}
