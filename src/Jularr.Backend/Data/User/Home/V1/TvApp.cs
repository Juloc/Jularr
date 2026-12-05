using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.User.Home.V1
{
    public sealed class TvAppParametersV1 : BaseParameters
    {
    }

    /// <summary>What this server expects of the TV app: an older app shows "update needed" on its home screen.</summary>
    public sealed class TvAppV1 : BaseResponse
    {
        public TvAppV1(string minimumVersion)
        {
            MinimumVersion = minimumVersion;
        }

        [DataField(typeof(TvHomeRowFields), nameof(TvHomeRowFields.Version))]
        public string MinimumVersion { get; }
    }
}
