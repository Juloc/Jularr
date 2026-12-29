-- The best-rated shelves (discover feeds 2 and 9): read in order instead of sorting a whole catalog. 300 is ExternalWorkLogic.TopVotes.
CREATE INDEX IF NOT EXISTS "IX_Works_CatalogTop" ON "Works" ("CatalogNamespace", "MediaTypeId", coalesce("MediaSubtypeId", 0), "Rating" DESC NULLS LAST, "Votes" DESC, "Id")
    WHERE "CatalogNamespace" IS NOT NULL AND "Votes" >= 300;
