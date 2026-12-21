-- "For you" is computed by a background job and only read by Discover: one row per profile that says when it was computed,
-- the shelves it holds (a row for the profile's liked genres, then one per favourite genre; per Discover scope) and their titles in order.
CREATE TABLE IF NOT EXISTS "ProfileTasteRuns" (
    "ProfileId" bigint NOT NULL PRIMARY KEY REFERENCES "Profiles" ("Id") ON DELETE CASCADE,
    "ComputedAt" timestamptz NOT NULL
);

CREATE TABLE IF NOT EXISTS "ProfileTasteShelves" (
    "ProfileId" bigint NOT NULL REFERENCES "Profiles" ("Id") ON DELETE CASCADE,
    "ScopeSlug" varchar(32) NOT NULL,
    "GenreRank" smallint NOT NULL CHECK ("GenreRank" BETWEEN 0 AND 9),
    "GenreId" smallint NOT NULL CHECK ("GenreId" >= 0),
    PRIMARY KEY ("ProfileId", "ScopeSlug", "GenreRank")
);

CREATE TABLE IF NOT EXISTS "ProfileTasteTitles" (
    "ProfileId" bigint NOT NULL,
    "ScopeSlug" varchar(32) NOT NULL,
    "GenreRank" smallint NOT NULL,
    "Place" smallint NOT NULL CHECK ("Place" BETWEEN 1 AND 200),
    "WorkId" bigint NOT NULL REFERENCES "Works" ("Id") ON DELETE CASCADE,
    PRIMARY KEY ("ProfileId", "ScopeSlug", "GenreRank", "Place"),
    FOREIGN KEY ("ProfileId", "ScopeSlug", "GenreRank") REFERENCES "ProfileTasteShelves" ("ProfileId", "ScopeSlug", "GenreRank") ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS "IX_ProfileTasteTitles_Work" ON "ProfileTasteTitles" ("WorkId");
