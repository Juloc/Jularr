-- The network traffic of the host (bytes per second since the last sample, all interfaces but loopback) next to the processor and memory samples of the load history.
-- NULL where the host does not tell (not Linux, no /proc/net/dev) and for the first sample after a start.
ALTER TABLE "PerformanceSamples" ADD COLUMN IF NOT EXISTS "NetworkBytesPerSecond" bigint NULL CHECK ("NetworkBytesPerSecond" >= 0);
