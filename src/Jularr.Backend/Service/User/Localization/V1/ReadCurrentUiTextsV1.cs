using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.Public.Localization.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Localization.V1;

namespace Jularr.Backend.Service.User.Localization.V1
{
    /// <summary>
    /// The texts in the language of the signed-in profile. The TV app asks with prefix "tv." at start, so a text changed on the server
    /// shows on the TV with no app update; it keeps its own English texts only for an old or unreachable server.
    /// </summary>
    [ServiceEndpoint("GET", "/api/v1/localization/texts/current")]
    public sealed class ReadCurrentUiTextsV1 : UserService<ReadCurrentUiTextsParametersV1>
    {
        private readonly UiLocalizationCache _cache;

        internal ReadCurrentUiTextsV1(UiLocalizationCache cache)
        {
            _cache = cache;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<ReadUiTextsResultV1>()];
        protected override ModuleRequirement GetInstanceModules(ReadCurrentUiTextsParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ReadCurrentUiTextsParametersV1 parameters, Type resultType) => new("profile.self.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var pack = await ReadForProfileAsync(Context, _cache, Auth.ProfileId ?? throw new KeyNotFoundException("Choose a profile first."), CancellationToken);
            if (Parameters.Prefix is not { } prefix)
            {
                return pack;
            }

            return new ReadUiTextsResultV1(pack.UiLocaleId, pack.Locale, pack.IsRightToLeft, pack.Version,
                pack.Texts.Where(text => text.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(StringComparer.Ordinal));
        }

        /// <summary>The whole language pack of a profile's language, from the shared cache.</summary>
        internal static async Task<ReadUiTextsResultV1> ReadForProfileAsync(LogicContext context, UiLocalizationCache cache, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    profile."UiLocaleId"
                FROM
                    "Profiles" AS profile
                WHERE
                    profile."Id" = @ProfileId;
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            var locale = await context.ReadSql.ReadRequiredAsync<ProfileUiLocaleData>(sql, ct);
            return await cache.GetOrLoadAsync(locale.UiLocaleId,
                () => context.ReadRequiredAsync<ReadUiTextsResultV1>(ReadUiTextsV1.Statement(locale.UiLocaleId), ct), ct);
        }
    }
}
