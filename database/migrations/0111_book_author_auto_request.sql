-- A followed author that loads at once (docs/plans/audiobooks.md, following authors): LoadTriedAt keeps a proposal from being asked for twice.
ALTER TABLE "BookAuthorProposals" ADD COLUMN IF NOT EXISTS "LoadTriedAt" timestamptz NULL;
