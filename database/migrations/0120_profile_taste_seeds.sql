-- "Because you watched X" on Discover: per profile the titles it finished last, each with the titles that go with it in their order. Computed with "For you"
-- by the same job; the ids are a copy of the moment, a title that is gone since is left out when the row is read.
CREATE TABLE IF NOT EXISTS "ProfileTasteSeeds" (
    "ProfileId" bigint NOT NULL REFERENCES "Profiles" ("Id") ON DELETE CASCADE,
    "Place" smallint NOT NULL CHECK ("Place" BETWEEN 1 AND 100),
    "ScopeSlug" varchar(32) NOT NULL,
    "WorkId" bigint NOT NULL REFERENCES "Works" ("Id") ON DELETE CASCADE,
    "WorkIds" bigint[] NOT NULL CHECK (cardinality("WorkIds") BETWEEN 1 AND 200),
    PRIMARY KEY ("ProfileId", "Place")
);
CREATE INDEX IF NOT EXISTS "IX_ProfileTasteSeeds_Work" ON "ProfileTasteSeeds" ("WorkId");

-- Every profile is due again, so the new rows do not wait a day; what is stored stays until then.
DELETE FROM "ProfileTasteRuns";
