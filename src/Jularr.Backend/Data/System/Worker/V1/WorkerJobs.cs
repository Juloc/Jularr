using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Worker;
using Jularr.Backend.Data.Fields.Worker;

namespace Jularr.Backend.Data.System.Worker.V1
{
    public sealed class LoadWorkerJobsParametersV1 : BaseParameters
    {
    }

    public sealed class TakeOverWorkerJobsParametersV1 : BaseParameters
    {
    }

    // What the worker process takes over from the database for one job.
    public sealed class WorkerJobTakeOverV1 : BaseData
    {
        public WorkerJobTakeOverV1(string key, bool isPaused, bool? pausesWhileUsedChoice, bool isRunRequested)
        {
            Key = key;
            IsPaused = isPaused;
            PausesWhileUsedChoice = pausesWhileUsedChoice;
            IsRunRequested = isRunRequested;
        }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.Key))]
        public string Key { get; }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.IsPaused))]
        public bool IsPaused { get; }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.PausesWhileUsedChoice))]
        public bool? PausesWhileUsedChoice { get; }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.IsRunRequested))]
        public bool IsRunRequested { get; }
    }

    public sealed class WorkerJobParametersV1 : BaseParameters
    {
        public WorkerJobParametersV1(string key)
        {
            Key = key;
        }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.Key))]
        public string Key { get; }
    }

    // One finished pass of a job as the worker reports it.
    public sealed class RecordWorkerJobDataV1 : BaseData
    {
        public RecordWorkerJobDataV1(DateTime? startedAt, DateTime finishedAt, WorkerJobResultType resultTypeId, string? errorKey, DateTime? nextRunAt, string? errorDetail = null)
        {
            ErrorDetail = errorDetail;
            StartedAt = startedAt;
            FinishedAt = finishedAt;
            ResultTypeId = resultTypeId;
            ErrorKey = errorKey;
            NextRunAt = nextRunAt;
        }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.StartedAt))]
        public DateTime? StartedAt { get; }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.FinishedAt))]
        public DateTime FinishedAt { get; }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.ResultTypeId))]
        public WorkerJobResultType ResultTypeId { get; }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.ErrorKey))]
        public string? ErrorKey { get; }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.ErrorDetail))]
        public string? ErrorDetail { get; }

        [DataField(typeof(WorkerJobFields), nameof(WorkerJobFields.NextRunAt))]
        public DateTime? NextRunAt { get; }
    }
}
