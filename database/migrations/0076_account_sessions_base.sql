-- Stage 1.3a of the move onto base: a browser signed in at the base host is also signed in here. Its session row has no token of its own:
-- the proof is the id of the base session ("BaseSessionId", the session id of base's own sessions table, no foreign key into schema "base").
-- Every row has exactly one proof, the token hash of the old sign-in or the base session id. Existing rows keep their hash.
ALTER TABLE "AccountSessions" ADD COLUMN "BaseSessionId" uuid NULL;
ALTER TABLE "AccountSessions" ALTER COLUMN "TokenHash" DROP NOT NULL;
CREATE UNIQUE INDEX "UX_AccountSessions_BaseSessionId" ON "AccountSessions" ("BaseSessionId");
ALTER TABLE "AccountSessions" ADD CONSTRAINT "CK_AccountSessions_Proof" CHECK (("TokenHash" IS NULL) <> ("BaseSessionId" IS NULL));
