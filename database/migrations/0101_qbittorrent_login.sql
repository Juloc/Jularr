-- A qBittorrent download client signs in with a user name and a password and has no API key. The checks allowed neither login field for it and demanded a key,
-- so saving such a connection failed.
DO $$
DECLARE
    constraint_name text;
BEGIN
    FOR constraint_name IN
        SELECT check_constraint.conname
        FROM pg_constraint AS check_constraint
        WHERE check_constraint.conrelid = '"AcquisitionConnections"'::regclass
          AND check_constraint.contype = 'c'
          AND (pg_get_constraintdef(check_constraint.oid) LIKE '%"Username" IS NULL%'
               OR pg_get_constraintdef(check_constraint.oid) LIKE '%"ProtectedPassword" IS NULL%')
    LOOP
        EXECUTE format('ALTER TABLE "AcquisitionConnections" DROP CONSTRAINT %I', constraint_name);
    END LOOP;
END $$;
ALTER TABLE "AcquisitionConnections" ADD CONSTRAINT "AcquisitionConnections_TypeUsername_check"
    CHECK ("AcquisitionConnectionTypeId" IN (4, 6, 7, 9) OR "Username" IS NULL);
ALTER TABLE "AcquisitionConnections" ADD CONSTRAINT "AcquisitionConnections_TypePassword_check"
    CHECK ("AcquisitionConnectionTypeId" IN (7, 9) OR "ProtectedPassword" IS NULL);
ALTER TABLE "AcquisitionConnections" DROP CONSTRAINT "AcquisitionConnections_TypeKey_check";
ALTER TABLE "AcquisitionConnections" ADD CONSTRAINT "AcquisitionConnections_TypeKey_check"
    CHECK ("AcquisitionConnectionTypeId" IN (1, 3, 4, 5, 6, 9, 10, 11, 12) OR "ProtectedApiKey" IS NOT NULL);
