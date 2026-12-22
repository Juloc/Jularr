-- When the library scan read an audio file's tags and saved it as part of an audiobook or found no book for it; a changed file loses it, so an unchanged library reads no tags again.
ALTER TABLE "StoredFiles" ADD COLUMN IF NOT EXISTS "TagsCheckedAt" timestamptz NULL;
