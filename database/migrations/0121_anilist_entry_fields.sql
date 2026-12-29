-- What an AniList entry holds besides status, progress and score (dates, repeats, note, private, category scores, own lists), as last read or saved; null until the next pass has read it.
ALTER TABLE "AniListEntries" ADD COLUMN IF NOT EXISTS "Fields" jsonb NULL CHECK (jsonb_typeof("Fields") = 'object');

-- How the person's AniList is set up: the scale of their scores and, for anime and manga, their score categories and own lists; null until the next pass has read it.
ALTER TABLE "AniListConnections" ADD COLUMN IF NOT EXISTS "Options" jsonb NULL CHECK (jsonb_typeof("Options") = 'object');
