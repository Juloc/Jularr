using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Instance;

namespace Jularr.Backend.Data.Admin.System.V1
{
    public sealed class ReadStreamsNowParametersV1 : BaseParameters
    {
    }

    // What plays right now: sessions that are open and whose player reported in the last minute (it reports every 15 seconds while it plays), and how many of them the server converts.
    public sealed class StreamsNowV1 : BaseResponse
    {
        public StreamsNowV1(long streams, long transcodes)
        {
            Streams = streams;
            Transcodes = transcodes;
        }

        [DataField(typeof(DashboardFields), nameof(DashboardFields.Count))]
        public long Streams { get; }

        // Of Streams, the ones the server transcodes (not direct play or remux).
        [DataField(typeof(DashboardFields), nameof(DashboardFields.Count))]
        public long Transcodes { get; }
    }
}
