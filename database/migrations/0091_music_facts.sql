-- What MusicBrainz knows about an album and its songs (docs/plans/music.md, slice B2): a song's length and recording id, an album's kind.

-- A recording lies on several albums, so its id is not unique.
ALTER TABLE "WorkUnits" ADD COLUMN IF NOT EXISTS "DurationMs" bigint NULL CHECK ("DurationMs" > 0);
ALTER TABLE "WorkUnits" ADD COLUMN IF NOT EXISTS "RecordingId" varchar(36) NULL CHECK ("RecordingId" ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$');
CREATE INDEX IF NOT EXISTS "IX_WorkUnits_Recording" ON "WorkUnits" ("RecordingId") WHERE "RecordingId" IS NOT NULL;

-- One row per album once its facts were read. Kind: 1 album, 2 EP, 3 single, 4 broadcast, 5 other. Secondary kinds: 1 live, 2 compilation, 3 soundtrack, 4 remix, 5 other.
CREATE TABLE IF NOT EXISTS "MusicAlbums" (
    "WorkId" bigint NOT NULL PRIMARY KEY REFERENCES "Works" ("Id") ON DELETE CASCADE,
    "AlbumKindId" smallint NULL CHECK ("AlbumKindId" BETWEEN 1 AND 5),
    "SecondaryKindIds" smallint[] NOT NULL DEFAULT '{}' CHECK ("SecondaryKindIds" <@ ARRAY[1, 2, 3, 4, 5]::smallint[])
);
