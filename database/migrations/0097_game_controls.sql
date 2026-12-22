-- The keys and gamepad buttons a profile changed for a system of the browser's emulator (not for one game): "button=name" entries, only what differs from the emulator's default.
CREATE TABLE "GameControls" (
    "ProfileId" bigint NOT NULL REFERENCES "Profiles" ("Id") ON DELETE CASCADE,
    "Emulator" varchar(32) NOT NULL,
    "Keyboard" text[] NOT NULL CHECK (cardinality("Keyboard") <= 20),
    "Gamepad" text[] NOT NULL CHECK (cardinality("Gamepad") <= 20),
    "UpdatedAt" timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY ("ProfileId", "Emulator")
);
