-- Discover's stored titles sorted by title read a catalog from its index, as the other orders do (0019).
CREATE INDEX IF NOT EXISTS "IX_Works_CatalogTitle" ON "Works" ("CatalogNamespace", "MediaTypeId", coalesce("MediaSubtypeId", 0), "CanonicalTitle") WHERE "CatalogNamespace" IS NOT NULL;
