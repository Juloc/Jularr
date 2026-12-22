-- A phone of the same account steers an open Jularr TV through the server.
-- One row per TV session: when it last asked for commands (that lists it as open), its switch for phones, and the last state it reported.
CREATE TABLE "PlaybackRemoteTvs" (
    "SessionId" bigint PRIMARY KEY REFERENCES "AccountSessions" ("Id") ON DELETE CASCADE,
    "SessionRevision" bigint NOT NULL,
    "PolledAt" timestamptz NULL,
    "IsAllowed" boolean NOT NULL DEFAULT TRUE,
    "StateRevision" bigint NOT NULL DEFAULT 0 CHECK ("StateRevision" >= 0),
    "Screen" varchar(8) NULL,
    "State" text NULL,
    "ReportedAt" timestamptz NULL
);

-- Key presses and the like live for ten seconds. "Sequence" keeps their order, the id makes a repeated request one command.
CREATE TABLE "PlaybackRemoteCommands" (
    "TargetSessionId" bigint NOT NULL REFERENCES "PlaybackRemoteTvs" ("SessionId") ON DELETE CASCADE,
    "Id" uuid NOT NULL,
    "Sequence" bigint GENERATED ALWAYS AS IDENTITY,
    "ControllerSessionId" bigint NOT NULL REFERENCES "AccountSessions" ("Id") ON DELETE CASCADE,
    "ControllerSessionRevision" bigint NOT NULL,
    "Type" varchar(16) NOT NULL,
    "Key" varchar(16) NULL,
    "PositionMs" bigint NULL CHECK ("PositionMs" BETWEEN 0 AND 864000000),
    "TrackKey" varchar(24) NULL,
    "Text" varchar(200) NULL,
    "ExpiresAt" timestamptz NOT NULL DEFAULT (statement_timestamp() + interval '10 seconds'),
    "DeliveredAt" timestamptz NULL,
    PRIMARY KEY ("TargetSessionId", "Id")
);

CREATE INDEX "IX_PlaybackRemoteCommands_Expiry" ON "PlaybackRemoteCommands" ("ExpiresAt");
CREATE INDEX "IX_PlaybackRemoteCommands_Controller" ON "PlaybackRemoteCommands" ("ControllerSessionId");
