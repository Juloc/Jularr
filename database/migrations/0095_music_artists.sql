-- What an artist's page shows (docs/plans/music.md, slice B3): the person's kind and picture, and the discography as MusicBrainz names it.

-- Kind: 1 person, 2 group, 3 other. The picture is Wikimedia's address with what a page has to name beside it. ReadAt is the last time MusicBrainz was asked.
CREATE TABLE IF NOT EXISTS "MusicArtists" (
    "PersonId" bigint NOT NULL PRIMARY KEY REFERENCES "People" ("Id") ON DELETE CASCADE,
    "ArtistKindId" smallint NULL CHECK ("ArtistKindId" BETWEEN 1 AND 3),
    "PictureSourceUrl" varchar(500) NULL CHECK ("PictureSourceUrl" ~ '^https://'),
    "PicturePageUrl" varchar(500) NULL CHECK ("PicturePageUrl" ~ '^https://'),
    "PictureAuthor" varchar(300) NULL,
    "PictureLicense" varchar(100) NULL,
    "PictureLicenseUrl" varchar(500) NULL CHECK ("PictureLicenseUrl" ~ '^https?://'),
    "ReadAt" timestamptz NOT NULL DEFAULT now()
);

-- One row per release group of an artist. Which of them the library has follows from the album's MusicBrainz id, so it is read and never stored.
-- Kinds as in "MusicAlbums". The date is as precise as MusicBrainz knows it: year, month or day.
CREATE TABLE IF NOT EXISTS "MusicArtistReleases" (
    "PersonId" bigint NOT NULL REFERENCES "MusicArtists" ("PersonId") ON DELETE CASCADE,
    "ReleaseGroupId" varchar(36) NOT NULL CHECK ("ReleaseGroupId" ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'),
    "Title" varchar(500) NOT NULL,
    "AlbumKindId" smallint NULL CHECK ("AlbumKindId" BETWEEN 1 AND 5),
    "SecondaryKindIds" smallint[] NOT NULL DEFAULT '{}' CHECK ("SecondaryKindIds" <@ ARRAY[1, 2, 3, 4, 5]::smallint[]),
    "FirstReleaseDate" varchar(10) NULL CHECK ("FirstReleaseDate" ~ '^[0-9]{4}(-[0-9]{2}){0,2}$'),
    PRIMARY KEY ("PersonId", "ReleaseGroupId")
);
