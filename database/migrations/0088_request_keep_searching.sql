-- "Keep searching daily and tell me": the requester's wish on their request. The wanted search looks for such a title again every day while it finds nothing,
-- and once it is there the requester gets one notice in base's notifications (NoticeSentAt: it was sent).
ALTER TABLE "AcquisitionRequests"
    ADD COLUMN "KeepSearching" boolean NOT NULL DEFAULT FALSE,
    ADD COLUMN "NoticeSentAt" timestamptz NULL;

CREATE INDEX "IX_AcquisitionRequests_Notice" ON "AcquisitionRequests" ("Id")
    WHERE "KeepSearching" AND "NoticeSentAt" IS NULL AND "AcquisitionRequestStatusTypeId" = 6;
