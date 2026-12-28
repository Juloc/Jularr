-- Asking for single seasons or episodes (#1205). A request without "IsPartial" asks for the whole title, as before; one with it asks for the units listed, a chosen season with
-- each of its episodes. "IsAdded" is an episode or season this request switched on, which its withdrawal switches off again.
ALTER TABLE "AcquisitionRequests" ADD COLUMN IF NOT EXISTS "IsPartial" boolean NOT NULL DEFAULT FALSE;
-- The whole title is looked for because of this request; withdrawn, what the partial requests beside it ask for is left.
ALTER TABLE "AcquisitionRequests" ADD COLUMN IF NOT EXISTS "SetsWholeTarget" boolean NOT NULL DEFAULT FALSE CHECK (NOT ("IsPartial" AND "SetsWholeTarget"));

CREATE TABLE IF NOT EXISTS "AcquisitionRequestUnits" (
    "AcquisitionRequestId" bigint NOT NULL REFERENCES "AcquisitionRequests" ("Id") ON DELETE CASCADE,
    "WorkUnitId" bigint NOT NULL REFERENCES "WorkUnits" ("Id") ON DELETE CASCADE,
    "IsAdded" boolean NOT NULL DEFAULT FALSE,
    PRIMARY KEY ("AcquisitionRequestId", "WorkUnitId")
);
CREATE INDEX IF NOT EXISTS "IX_AcquisitionRequestUnits_Unit" ON "AcquisitionRequestUnits" ("WorkUnitId", "AcquisitionRequestId");

-- One running request for the whole of a title, any number for different parts of it.
DROP INDEX IF EXISTS "UX_AcquisitionRequests_ActiveIntent";
CREATE UNIQUE INDEX "UX_AcquisitionRequests_ActiveIntent"
    ON "AcquisitionRequests" ("RequestedByProfileId", "WorkId", "UiLocaleId", "GamePlatformId", "IsEbookWanted", "IsAudiobookWanted") NULLS NOT DISTINCT
    WHERE "AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5) AND "RequestedByProfileId" IS NOT NULL AND NOT "IsPartial";

-- A target that rests because its last request was withdrawn goes on with the next request; one an administrator paused does not.
ALTER TABLE "WantedItems" ADD COLUMN IF NOT EXISTS "IsPausedByWithdrawal" boolean NOT NULL DEFAULT FALSE;
