-- As Sonarr's "Redownload failed": a finished download whose files' quality the profile does not allow is failed, its release blocked and its target searched again.
ALTER TABLE "InstanceSettings" ADD COLUMN IF NOT EXISTS "RedownloadFailed" boolean NOT NULL DEFAULT TRUE;
