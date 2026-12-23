using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Logic.Library
{
    internal sealed class MusicReleaseData : BaseData
    {
        public MusicReleaseData(string? releaseId)
        {
            ReleaseId = releaseId;
        }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.AlbumReleaseId))]
        public string? ReleaseId { get; }
    }
}
