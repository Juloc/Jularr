-- The speed of each download client over the last days for the Downloads overview graphs: one row per client and five minutes holding the sum of the
-- samples taken in that time and how many there were (the average is sum / count). The download worker writes it and deletes rows older than 8 days.
CREATE TABLE IF NOT EXISTS "DownloadSpeedSamples" (
    "ClientKey" varchar(40) NOT NULL,
    "BucketStart" timestamptz NOT NULL,
    "ByteSum" bigint NOT NULL CHECK ("ByteSum" >= 0),
    "SampleCount" integer NOT NULL CHECK ("SampleCount" > 0),
    PRIMARY KEY ("ClientKey", "BucketStart")
);
CREATE INDEX IF NOT EXISTS "IX_DownloadSpeedSamples_BucketStart" ON "DownloadSpeedSamples" ("BucketStart");
