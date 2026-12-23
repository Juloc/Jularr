-- The recording an audiobook wish means (docs/plans/audiobooks.md): 3 a reading, 5 an audio play, NULL either, as every request before.
ALTER TABLE "AcquisitionRequests" ADD COLUMN IF NOT EXISTS "AudioEditionFormatId" smallint NULL CHECK ("AudioEditionFormatId" IS NULL OR "AudioEditionFormatId" IN (3, 5) AND "IsAudiobookWanted");
