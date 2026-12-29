-- A game named by its file is looked up at IGDB; its matches and proposals are kept like the AniList ones.
ALTER TABLE "WorkIdentityMatches" DROP CONSTRAINT "WorkIdentityMatches_Namespace_check";
ALTER TABLE "WorkIdentityMatches" ADD CONSTRAINT "WorkIdentityMatches_Namespace_check" CHECK ("Namespace" IN ('anilist', 'igdb'));
