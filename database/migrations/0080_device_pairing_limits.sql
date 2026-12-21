-- Guessing a pairing code: wrong codes count per pairing (after three the pairing ends) and a look-up counts only toward the cap of all accounts.
ALTER TABLE "DevicePairings" ADD COLUMN IF NOT EXISTS "FailedAttempts" integer NOT NULL DEFAULT 0;
ALTER TABLE "DevicePairingAttempts" ALTER COLUMN "AccountId" DROP NOT NULL;
CREATE INDEX IF NOT EXISTS "IX_DevicePairingAttempts_AttemptedAt" ON "DevicePairingAttempts" ("AttemptedAt");
