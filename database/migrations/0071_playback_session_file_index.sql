-- Trickplay is made only for videos played lately and removed from those not played for a while; both ask by stored file.
CREATE INDEX "IX_PlaybackSessions_StoredFile" ON "PlaybackSessions" ("StoredFileId", "StartedAt" DESC);
