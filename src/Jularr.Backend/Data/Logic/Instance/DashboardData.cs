using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Instance;

namespace Jularr.Backend.Data.Logic.Instance
{
    // The counts of the Dashboard's tiles.
    internal sealed class DashboardTotalsData : BaseData
    {
        public DashboardTotalsData(long works, long files, long openRequests)
        {
            Works = works;
            Files = files;
            OpenRequests = openRequests;
        }

        [DataField(typeof(DashboardFields), nameof(DashboardFields.Count))]
        public long Works { get; }

        [DataField(typeof(DashboardFields), nameof(DashboardFields.Count))]
        public long Files { get; }

        [DataField(typeof(DashboardFields), nameof(DashboardFields.Count))]
        public long OpenRequests { get; }
    }

    // Open playback sessions that are alive, and the transcoding ones among them.
    internal sealed class StreamTotalsData : BaseData
    {
        public StreamTotalsData(long streams, long transcodes)
        {
            Streams = streams;
            Transcodes = transcodes;
        }

        [DataField(typeof(DashboardFields), nameof(DashboardFields.Count))]
        public long Streams { get; }

        [DataField(typeof(DashboardFields), nameof(DashboardFields.Count))]
        public long Transcodes { get; }
    }
}
