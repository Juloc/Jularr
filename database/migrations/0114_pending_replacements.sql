-- A newly imported video is compared with the earlier versions only once its tracks are read (ReplacementLogic): it waits here until then.
CREATE TABLE IF NOT EXISTS "PendingReplacements" (
    "MediaAssetId" bigint PRIMARY KEY REFERENCES "MediaAssets" ("Id") ON DELETE CASCADE
);
