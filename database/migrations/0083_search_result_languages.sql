-- What the last answered search of a target asked for and which languages its releases of the title had: a request's state ("not found, but there in ...")
-- is read from these, never by searching again. NULL: no search has answered yet.
ALTER TABLE "WantedItems"
    ADD COLUMN "SearchedLanguages" varchar(3)[] NULL,
    ADD COLUMN "FoundLanguages" varchar(3)[] NULL;
