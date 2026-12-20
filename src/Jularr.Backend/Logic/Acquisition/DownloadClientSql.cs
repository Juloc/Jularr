namespace Jularr.Backend.Logic.Acquisition
{
    // The switched-on download clients as the Downloads page and its statistics see them: one row per client, with the connection of SABnzbd and qBittorrent.
    internal static class DownloadClientSql
    {
        public const string ClientCte =
            """
            WITH client AS (
                SELECT
                    connection."Id",
                    connection."Name",
                    kind."DownloadClientKindId",
                    CASE WHEN kind."DownloadClientKindId" IN (2, 3) THEN connection."Id" END AS "ClientConnectionId"
                FROM
                    "AcquisitionConnections" AS connection
                    CROSS JOIN LATERAL (
                        SELECT
                            CASE
                                WHEN connection."AcquisitionConnectionTypeId" = 6 THEN 1
                                WHEN connection."AcquisitionConnectionTypeId" = 2 THEN 2
                                WHEN connection."AcquisitionConnectionTypeId" = 9 THEN 3
                                WHEN connection."AcquisitionConnectionTypeId" = 12 THEN 4
                                ELSE 5
                            END::smallint AS "DownloadClientKindId"
                    ) AS kind
                WHERE
                    connection."IsEnabled"
                    AND connection."AcquisitionConnectionTypeId" IN (2, 3, 4, 5, 6, 9, 11, 12)
            )
            """ + "\n";
    }
}
