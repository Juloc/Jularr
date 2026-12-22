using Jularr.Backend.Data.Admin.System.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Instance;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.System.V1
{
    // The Administration's "Streams now" figure: open playback sessions seen within the last minute, and the transcoding ones among them (PlaybackModeTypeId 3).
    [ServiceEndpoint("GET", "/api/v1/admin/system/streams")]
    public sealed class ReadStreamsNowV1 : AdminService<ReadStreamsNowParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<StreamsNowV1>()];
        protected override ModuleRequirement GetInstanceModules(ReadStreamsNowParametersV1 parameters) => ModuleRequirement.All("Playback");
        protected override ServicePermission GetPermission(ReadStreamsNowParametersV1 parameters, Type resultType) => new("instance.settings.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    count(*) AS "Streams",
                    count(*) FILTER (WHERE session."PlaybackModeTypeId" = 3) AS "Transcodes"
                FROM
                    "PlaybackSessions" AS session
                WHERE
                    session."EndedAt" IS NULL
                    AND session."LastSeenAt" > now() - interval '60 seconds';
                """;
            var totals = await Context.ReadSql.ReadRequiredAsync<StreamTotalsData>(sql, CancellationToken);
            return new StreamsNowV1(totals.Streams, totals.Transcodes);
        }
    }
}
