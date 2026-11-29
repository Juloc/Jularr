-- The filesystem a local path or Docker volume showed while it held files. Another one later means the NAS behind the folder is gone;
-- saving the connection forgets it.
ALTER TABLE "StorageMounts" ADD COLUMN IF NOT EXISTS "FilesystemIdentity" varchar(128) NULL CHECK (length("FilesystemIdentity") > 0);
