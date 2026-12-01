-- An open Jularr TV app asks for launches every few seconds; that ask is what lists it as a target for "Play on TV".
CREATE TABLE "PlaybackLaunchTargets" (
    "SessionId" bigint PRIMARY KEY REFERENCES "AccountSessions" ("Id") ON DELETE CASCADE,
    "SessionRevision" bigint NOT NULL,
    "PolledAt" timestamptz NOT NULL
);

-- A phone asks one TV to play one asset. The TV takes it once, starts its own playback session and links it back;
-- the link makes the phone that TV's remote without a QR code (same account and profile).
CREATE TABLE "PlaybackLaunches" (
    "Id" uuid PRIMARY KEY,
    "TargetSessionId" bigint NOT NULL REFERENCES "AccountSessions" ("Id") ON DELETE CASCADE,
    "ControllerSessionId" bigint NOT NULL REFERENCES "AccountSessions" ("Id") ON DELETE CASCADE,
    "ControllerSessionRevision" bigint NOT NULL,
    "ProfileId" bigint NOT NULL REFERENCES "Profiles" ("Id") ON DELETE CASCADE,
    "MediaAssetId" bigint NOT NULL REFERENCES "MediaAssets" ("Id") ON DELETE CASCADE,
    "CreatedAt" timestamptz NOT NULL DEFAULT statement_timestamp(),
    "ExpiresAt" timestamptz NOT NULL DEFAULT (statement_timestamp() + interval '30 seconds'),
    "DeliveredAt" timestamptz NULL,
    "CompanionGrantId" uuid NULL REFERENCES "PlaybackCompanionGrants" ("Id") ON DELETE SET NULL,
    CHECK ("TargetSessionId" <> "ControllerSessionId")
);

CREATE INDEX "IX_PlaybackLaunches_Next" ON "PlaybackLaunches" ("TargetSessionId", "CreatedAt") WHERE "DeliveredAt" IS NULL;
CREATE INDEX "IX_PlaybackLaunches_Controller" ON "PlaybackLaunches" ("ControllerSessionId");
