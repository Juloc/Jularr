-- A qBittorrent download client has a download category and a folder mapping like SABnzbd. The check allowed both for SABnzbd only.
DO $$
DECLARE
    constraint_name text;
BEGIN
    FOR constraint_name IN
        SELECT check_constraint.conname
        FROM pg_constraint AS check_constraint
        WHERE check_constraint.conrelid = '"AcquisitionConnections"'::regclass
          AND check_constraint.contype = 'c'
          AND pg_get_constraintdef(check_constraint.oid) LIKE '%"DownloadCategory" IS NULL%'
    LOOP
        EXECUTE format('ALTER TABLE "AcquisitionConnections" DROP CONSTRAINT %I', constraint_name);
    END LOOP;
END $$;
ALTER TABLE "AcquisitionConnections" ADD CONSTRAINT "AcquisitionConnections_TypeDownload_check"
    CHECK ("AcquisitionConnectionTypeId" IN (2, 9) OR ("DownloadCategory" IS NULL AND "RemotePath" IS NULL AND "DownloadStorageMountId" IS NULL AND "RemovesCompleted"));
