-- Followed book authors are read from Apple's public search too (docs/plans/audiobooks.md). An entry has a language; "de" is what every entry was before. Each source keeps its
-- own date, the entry's date is the earliest of both: the earliest year, within it a month says more than the year alone.
ALTER TABLE "BookAuthors" ADD COLUMN "AppleReadAt" timestamptz NULL, ADD COLUMN "AppleTriedAt" timestamptz NULL;

ALTER TABLE "BookAuthorEntries"
    ADD COLUMN "Language" varchar(2) NOT NULL DEFAULT 'de' CHECK ("Language" ~ '^[a-z]{2}$'),
    ADD COLUMN "FromDnb" boolean NOT NULL DEFAULT TRUE,
    ADD COLUMN "FromApple" boolean NOT NULL DEFAULT FALSE,
    ADD COLUMN "DnbDate" varchar(7) NULL,
    ADD COLUMN "AppleDate" varchar(7) NULL;

UPDATE "BookAuthorEntries" SET "DnbDate" = "FirstReleaseDate";

ALTER TABLE "BookAuthorEntries"
    ALTER COLUMN "FromDnb" SET DEFAULT FALSE,
    DROP COLUMN "FirstReleaseDate",
    DROP CONSTRAINT "BookAuthorEntries_pkey",
    ADD PRIMARY KEY ("AuthorId", "EditionFormatId", "Language", "TitleKey");

ALTER TABLE "BookAuthorEntries" ADD COLUMN "FirstReleaseDate" varchar(7) GENERATED ALWAYS AS (
    CASE WHEN left("DnbDate", 4) = left("AppleDate", 4) AND length("DnbDate") <> length("AppleDate") THEN GREATEST("DnbDate", "AppleDate") ELSE LEAST("DnbDate", "AppleDate") END
) STORED;

ALTER TABLE "BookAuthorProposals" ADD COLUMN "Language" varchar(2) NOT NULL DEFAULT 'de' CHECK ("Language" ~ '^[a-z]{2}$');

-- The one unique constraint there was, whatever its shortened name.
DO $$
DECLARE
    old_name text;
BEGIN
    SELECT conname INTO old_name FROM pg_constraint WHERE conrelid = '"BookAuthorProposals"'::regclass AND contype = 'u';
    EXECUTE format('ALTER TABLE "BookAuthorProposals" DROP CONSTRAINT %I', old_name);
END $$;

ALTER TABLE "BookAuthorProposals" ADD CONSTRAINT "UQ_BookAuthorProposals_Title" UNIQUE ("ProfileId", "AuthorId", "EditionFormatId", "Language", "TitleKey");
