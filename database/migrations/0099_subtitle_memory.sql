-- What a viewer set for subtitles. The timing of one track of one file, and the track chosen for a whole work (a series included), remembered as
-- language, forced and styled so that it fits the next episode. Both go with their profile, file or work.
CREATE TABLE IF NOT EXISTS "PlaybackSubtitleSync" (
    "ProfileId" bigint NOT NULL REFERENCES "Profiles" ("Id") ON DELETE CASCADE,
    "StoredFileId" bigint NOT NULL REFERENCES "StoredFiles" ("Id") ON DELETE CASCADE,
    "TrackKey" varchar(24) NOT NULL,
    "OffsetMs" integer NOT NULL CHECK ("OffsetMs" BETWEEN -600000 AND 600000),
    "Tempo" numeric(7,6) NOT NULL CHECK ("Tempo" BETWEEN 0.90 AND 1.10),
    "UpdatedAt" timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY ("ProfileId", "StoredFileId", "TrackKey")
);
CREATE INDEX IF NOT EXISTS "IX_PlaybackSubtitleSync_StoredFile" ON "PlaybackSubtitleSync" ("StoredFileId");

CREATE TABLE IF NOT EXISTS "PlaybackSubtitleChoice" (
    "ProfileId" bigint NOT NULL REFERENCES "Profiles" ("Id") ON DELETE CASCADE,
    "WorkId" bigint NOT NULL REFERENCES "Works" ("Id") ON DELETE CASCADE,
    "IsShown" boolean NOT NULL,
    "Language" varchar(8),
    "IsForced" boolean NOT NULL,
    "IsStyled" boolean NOT NULL,
    "HasSecond" boolean NOT NULL,
    "SecondLanguage" varchar(8),
    "SecondIsForced" boolean NOT NULL,
    "SecondIsStyled" boolean NOT NULL,
    "UpdatedAt" timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY ("ProfileId", "WorkId")
);
CREATE INDEX IF NOT EXISTS "IX_PlaybackSubtitleChoice_Work" ON "PlaybackSubtitleChoice" ("WorkId");
