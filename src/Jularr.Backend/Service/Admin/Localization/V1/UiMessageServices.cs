using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Localization.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Localization;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Localization;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Localization;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.Localization.V1
{
    [ServiceEndpoint("GET", "/api/v1/admin/localization/messages")]
    public sealed class ReadUiMessagesV1 : AdminService<ReadUiMessagesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<UiMessageDetailsV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadUiMessagesParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ReadUiMessagesParametersV1 parameters, Type resultType) => new("localization.read");
        protected override PageRequest GetPageRequest(ReadUiMessagesParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // Read editable catalog rows.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    message."Id",
                    message."Key",
                    message."EnglishText",
                    message."Description",
                    message."Version",
                    translation."Text",
                    translation."UiTranslationStatusTypeId",
                    translation."Version" AS "TranslationVersion",
                    translation."MessageVersion"
                FROM
                    "UiTranslationMessages" AS message
                LEFT JOIN
                    "UiTranslations" AS translation ON translation."UiTranslationMessageId" = message."Id"
                        AND translation."UiLocaleId" = @UiLocaleId
                WHERE
                    (@Key::text IS NULL OR message."Key" = @Key)
                    AND (@Search::text IS NULL OR message."Key" ILIKE '%' || replace(replace(replace(@Search, '\', '\\'), '%', '\%'), '_', '\_') || '%'
                        OR message."EnglishText" ILIKE '%' || replace(replace(replace(@Search, '\', '\\'), '%', '\%'), '_', '\_') || '%'
                        OR coalesce(translation."Text", '') ILIKE '%' || replace(replace(replace(@Search, '\', '\\'), '%', '\%'), '_', '\_') || '%')
                    -- No usable translation (none, missing or outdated); English is the source and misses nothing.
                    AND (NOT @MissingOnly OR (coalesce(translation."UiTranslationStatusTypeId", 1) NOT IN (2, 3, 4)
                        AND NOT EXISTS (SELECT 1 FROM "UiLocales" AS english WHERE english."Id" = @UiLocaleId AND lower(english."Locale") = 'en')))
                ORDER BY
                    message."Key",
                    message."Id"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new UiMessageFilterData(Parameters.UiLocaleId, Parameters.Search, Parameters.MissingOnly, Parameters.Key));
            sql.Page = Page;

            return await Context.ReadSql.ReadPageAsync<UiMessageDetailsV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/localization/messages/{uiTranslationMessageId:long}/{uiLocaleId:long}")]
    public sealed class ReadUiMessageV1 : AdminService<UiMessageParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UiMessageDetailsV1>()];
        protected override ModuleRequirement GetInstanceModules(UiMessageParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(UiMessageParametersV1 parameters, Type resultType) => new("localization.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Never hide stale translations.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    message."Id",
                    message."Key",
                    message."EnglishText",
                    message."Description",
                    message."Version",
                    translation."Text",
                    translation."UiTranslationStatusTypeId",
                    translation."Version" AS "TranslationVersion",
                    translation."MessageVersion"
                FROM
                    "UiTranslationMessages" AS message
                LEFT JOIN
                    "UiTranslations" AS translation ON translation."UiTranslationMessageId" = message."Id"
                        AND translation."UiLocaleId" = @UiLocaleId
                WHERE
                    message."Id" = @UiTranslationMessageId;
                """;
            sql.Parameters.Add(Parameters);

            return await Context.ReadRequiredAsync<UiMessageDetailsV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/localization/messages/{uiTranslationMessageId:long}/description")]
    public sealed class UpdateUiDescriptionV1 : AdminService<UpdateUiDescriptionParametersV1, UpdateUiDescriptionDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(UpdateUiDescriptionParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(UpdateUiDescriptionParametersV1 parameters, Type resultType) => new("localization.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            // Update database-owned context.
            await Context.UpdateUiDescriptionAsync(new UiDescriptionUpdateData(Parameters.UiTranslationMessageId, Data.MessageVersion, Data.Description), CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/localization/messages/{uiTranslationMessageId:long}/{uiLocaleId:long}/translation")]
    public sealed class SaveUiTranslationV1 : AdminService<UiMessageParametersV1, SaveUiTranslationDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(UiMessageParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(UiMessageParametersV1 parameters, Type resultType) => new("localization.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            // Human edits stay manual.
            var data = new UiTranslationSaveData(Parameters.UiLocaleId, Parameters.UiTranslationMessageId, Data.MessageVersion, Data.Text,
                UiTranslationStatusType.Manual, Data.TranslationVersion);
            await Context.SaveUiTranslationAsync(data, CancellationToken);
            return new UpdateResult(true);
        }
    }
}
