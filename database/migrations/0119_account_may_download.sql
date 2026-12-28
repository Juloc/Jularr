-- Downloads for on the go (docs/plans/downloads.md): every account may keep films and episodes on a device unless an administrator switches it off.
ALTER TABLE "Accounts" ADD COLUMN IF NOT EXISTS "MayDownload" boolean NOT NULL DEFAULT TRUE;
