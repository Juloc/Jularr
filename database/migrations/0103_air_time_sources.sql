-- Who gave an episode its broadcast moment: 1 AniList, 2 TVmaze; the lower number is the better source and replaces the other. NULL with a moment is one AniList gave before this column.
ALTER TABLE IF EXISTS "WorkUnits" ADD COLUMN IF NOT EXISTS "ReleasedAtSourceId" smallint NULL CHECK ("ReleasedAtSourceId" IN (1, 2));

-- TVmaze (data CC BY-SA 4.0) is keyless and on unless the Owner switches it off. "SyncFailedAt" is when a provider's last scheduled read failed, "SyncedAt" when it last succeeded.
ALTER TABLE "Providers" ADD COLUMN IF NOT EXISTS "SyncFailedAt" timestamptz NULL;
INSERT INTO "Providers" ("Key") VALUES ('tvmaze') ON CONFLICT ("Key") DO NOTHING;

ALTER TABLE IF EXISTS "WorkExternalIdentities" DROP CONSTRAINT IF EXISTS "WorkExternalIdentities_Namespace_check";
ALTER TABLE IF EXISTS "WorkExternalIdentities" ADD CONSTRAINT "WorkExternalIdentities_Namespace_check"
    CHECK ("Namespace" IN ('tmdb_movie', 'tmdb_tv', 'tvdb', 'imdb', 'plex', 'openlibrary', 'isbn', 'gutenberg', 'anilist', 'musicbrainz', 'igdb', 'syosetu', 'tvmaze'));

ALTER TABLE IF EXISTS "WorkExclusionIdentities" DROP CONSTRAINT IF EXISTS "WorkExclusionIdentities_Namespace_check";
ALTER TABLE IF EXISTS "WorkExclusionIdentities" ADD CONSTRAINT "WorkExclusionIdentities_Namespace_check"
    CHECK ("Namespace" IN ('tmdb_movie', 'tmdb_tv', 'tvdb', 'imdb', 'plex', 'openlibrary', 'isbn', 'gutenberg', 'anilist', 'musicbrainz', 'igdb', 'syosetu', 'tvmaze'));
