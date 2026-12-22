-- The exact moment an episode is broadcast, where a source names it (AniList's schedule for anime); NULL while only the day in "ReleasedOn" is known. The calendar shows it in the reader's time zone.
ALTER TABLE "WorkUnits" ADD COLUMN IF NOT EXISTS "ReleasedAt" timestamptz NULL;
