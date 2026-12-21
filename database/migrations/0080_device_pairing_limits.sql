-- Guessing a pairing code: wrong codes count per pairing (after three the pairing ends), and a look-up has its own budget per account apart from approvals.
ALTER TABLE "DevicePairings" ADD COLUMN IF NOT EXISTS "FailedAttempts" integer NOT NULL DEFAULT 0;
ALTER TABLE "DevicePairingAttempts" ADD COLUMN IF NOT EXISTS "IsLookUp" boolean NOT NULL DEFAULT FALSE;
CREATE INDEX IF NOT EXISTS "IX_DevicePairingAttempts_AttemptedAt" ON "DevicePairingAttempts" ("AttemptedAt");
