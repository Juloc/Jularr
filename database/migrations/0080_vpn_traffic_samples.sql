-- What moved through each VPN profile's tunnel over the last days for the Downloads overview graphs: one row per profile and five minutes holding the bytes
-- received and sent in that time (what moved in the bucket, not the counters of the tunnel). The download worker adds to it and deletes rows older than 8 days.
CREATE TABLE IF NOT EXISTS "VpnTrafficSamples" (
    "VpnProfileId" bigint NOT NULL REFERENCES "VpnProfiles" ("Id") ON DELETE CASCADE,
    "BucketStart" timestamptz NOT NULL,
    "ReceivedBytes" bigint NOT NULL CHECK ("ReceivedBytes" >= 0),
    "SentBytes" bigint NOT NULL CHECK ("SentBytes" >= 0),
    PRIMARY KEY ("VpnProfileId", "BucketStart")
);
CREATE INDEX IF NOT EXISTS "IX_VpnTrafficSamples_BucketStart" ON "VpnTrafficSamples" ("BucketStart");
