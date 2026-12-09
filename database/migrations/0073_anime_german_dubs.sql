-- AniList entries of anime with a German dub, from MyDubList (Joelis57/MyDubList, data CC BY 4.0), loaded daily: entries at least two sources
-- (or MyDubList's own curation) name as dubbed. A load replaces all rows at once; a failed or odd download leaves them as they are.
CREATE TABLE "AnimeGermanDubs" (
    "AniListId" integer PRIMARY KEY CHECK ("AniListId" > 0)
);

-- The loaded list: the ETags of its two files (the dub list and its AniList mapping) for the next conditional download, when it was checked and loaded.
CREATE TABLE "AnimeDubSources" (
    "Id" boolean PRIMARY KEY DEFAULT TRUE CHECK ("Id"),
    "ListETag" varchar(200) NULL,
    "MappingETag" varchar(200) NULL,
    "CheckedAt" timestamptz NULL,
    "LoadedAt" timestamptz NULL
);
INSERT INTO "AnimeDubSources" ("Id") VALUES (TRUE);
