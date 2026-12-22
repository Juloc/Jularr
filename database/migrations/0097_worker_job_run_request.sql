-- "Run now" pressed in a process without workers waits here until the worker process takes it over.
ALTER TABLE "WorkerJobs" ADD COLUMN IF NOT EXISTS "RunRequestedAt" timestamptz NULL;
