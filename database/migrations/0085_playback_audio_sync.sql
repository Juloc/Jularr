-- The audio sync a viewer used last on a file: moved by an offset and played at a tempo (a track a little faster or slower than the picture).
-- The next playback applies it when the player sends none; it goes with its profile or file.
CREATE TABLE IF NOT EXISTS "PlaybackAudioSync" (
    "ProfileId" bigint NOT NULL REFERENCES "Profiles" ("Id") ON DELETE CASCADE,
    "StoredFileId" bigint NOT NULL REFERENCES "StoredFiles" ("Id") ON DELETE CASCADE,
    "AudioOffsetMs" integer NOT NULL CHECK ("AudioOffsetMs" BETWEEN -10000 AND 10000),
    "AudioTempo" numeric(7,6) NOT NULL CHECK ("AudioTempo" BETWEEN 0.90 AND 1.10),
    "UpdatedAt" timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY ("ProfileId", "StoredFileId")
);
CREATE INDEX IF NOT EXISTS "IX_PlaybackAudioSync_StoredFile" ON "PlaybackAudioSync" ("StoredFileId");
