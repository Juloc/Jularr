-- Requesting the episodes of followed audio play series (docs/plans/audiobooks.md, following series).

-- An episode requested as an audiobook belongs to its series as a franchise, known by MusicBrainz's series id.
ALTER TABLE "FranchiseExternalIdentities" DROP CONSTRAINT IF EXISTS "FranchiseExternalIdentities_Namespace_check";
ALTER TABLE "FranchiseExternalIdentities" ADD CONSTRAINT "FranchiseExternalIdentities_Namespace_check"
    CHECK ("Namespace" IN ('tmdb', 'hardcover', 'openlibrary', 'musicbrainz'));
