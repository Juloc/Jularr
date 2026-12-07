-- The Owner may choose where backups go (Admin > Backup), so they need not live on the same volume as the data they protect. Empty is the default folder.
ALTER TABLE "InstanceSettings"
    ADD COLUMN "BackupPath" varchar(500) NULL CHECK ("BackupPath" LIKE '/%');
