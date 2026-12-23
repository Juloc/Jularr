-- The edition (MusicBrainz release) whose tracklist an album follows (docs/plans/music.md, slice A1). None yet: the next read of the album takes the earliest official one.
ALTER TABLE "MusicAlbums" ADD COLUMN IF NOT EXISTS "ReleaseId" varchar(36) NULL CHECK ("ReleaseId" ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$');
