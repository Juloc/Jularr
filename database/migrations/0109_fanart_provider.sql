-- fanart.tv gives artist pictures (provider `fanarttv`); nothing is asked of it until the Owner stores his project API key.
INSERT INTO "Providers" ("Key") VALUES ('fanarttv')
ON CONFLICT ("Key") DO NOTHING;
