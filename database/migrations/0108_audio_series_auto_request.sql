-- Requesting the episodes of followed audio play series (docs/plans/audiobooks.md, following series).

-- An episode requested as an audiobook belongs to its series as a franchise, known by MusicBrainz's series id.
ALTER TABLE "FranchiseExternalIdentities" DROP CONSTRAINT IF EXISTS "FranchiseExternalIdentities_Namespace_check";
ALTER TABLE "FranchiseExternalIdentities" ADD CONSTRAINT "FranchiseExternalIdentities_Namespace_check"
    CHECK ("Namespace" IN ('tmdb', 'hardcover', 'openlibrary', 'musicbrainz'));

-- The switch of a follow, as for artists: LoadsAtOnceSince is empty while new episodes are only proposed; episodes proposed from that moment on are requested at once, as the
-- account that switched it on. LoadTriedAt keeps a proposal from being asked for twice.
ALTER TABLE "AudioSeriesFollows" ADD COLUMN IF NOT EXISTS "IsOwnerSession" boolean NOT NULL DEFAULT FALSE;
ALTER TABLE "AudioSeriesFollows" ADD COLUMN IF NOT EXISTS "LoadsAtOnceSince" timestamptz NULL;
ALTER TABLE "AudioSeriesProposals" ADD COLUMN IF NOT EXISTS "LoadTriedAt" timestamptz NULL;
