-- Profiles go (owner's decision of 2026-12-14): every account keeps exactly one hidden profile, its main profile; there is no profile
-- choice, no PIN and no Profiles module. History, rules, shelves and the reader and player settings stay on the main profile. Every other
-- profile is deleted with its data (what the schema cascades goes with it, the rest is removed below). The runner has backed up before this.

-- The main profile of an account: the one it already named as its main profile (PwaMainProfileId) when that is still linked to it, otherwise
-- as the module-off view chose it and as 0009 set it: its own profile first, then the oldest.
CREATE TEMPORARY TABLE "ProfilesGoMain" AS
SELECT DISTINCT ON (link."AccountId")
    link."AccountId",
    link."ProfileId"
FROM
    "AccountProfiles" AS link
    JOIN "Profiles" AS profile ON profile."Id" = link."ProfileId"
    JOIN "Accounts" AS account ON account."Id" = link."AccountId"
ORDER BY
    link."AccountId",
    (account."PwaMainProfileId" = link."ProfileId") DESC,
    (profile."OwnerAccountId" = link."AccountId") DESC,
    profile."Id";

UPDATE "Accounts" AS account
SET "PwaMainProfileId" = main."ProfileId"
FROM "ProfilesGoMain" AS main
WHERE main."AccountId" = account."Id" AND account."PwaMainProfileId" IS DISTINCT FROM main."ProfileId";

-- A session always carries the main profile (sessions that had none yet, or a shared or other profile, are moved to it).
UPDATE "AccountSessions" AS session
SET "ActiveProfileId" = main."ProfileId"
FROM "ProfilesGoMain" AS main
WHERE main."AccountId" = session."AccountId" AND session."ActiveProfileId" IS DISTINCT FROM main."ProfileId";

-- A pairing keeps the account that approved it and moves to that account's main profile.
UPDATE "DevicePairings" AS pairing
SET "ApprovedProfileId" = main."ProfileId"
FROM "ProfilesGoMain" AS main
WHERE main."AccountId" = pairing."ApprovedAccountId" AND pairing."ApprovedProfileId" IS DISTINCT FROM main."ProfileId";

-- A profile that stays only because another account has it as its main profile gets that account as its owner when its old owner
-- no longer has it as main.
UPDATE "Profiles" AS profile
SET "OwnerAccountId" = (SELECT min(main."AccountId") FROM "ProfilesGoMain" AS main WHERE main."ProfileId" = profile."Id")
WHERE profile."Id" IN (SELECT main."ProfileId" FROM "ProfilesGoMain" AS main)
  AND NOT EXISTS (SELECT 1 FROM "ProfilesGoMain" AS main WHERE main."AccountId" = profile."OwnerAccountId" AND main."ProfileId" = profile."Id");

-- Requests still waiting from a profile that goes are cancelled (as when a profile was deleted before); the others stay, without a profile.
UPDATE "AcquisitionRequests" AS request
SET "AcquisitionRequestStatusTypeId" = 9, "UpdatedAt" = now(), "Version" = request."Version" + 1
WHERE request."AcquisitionRequestStatusTypeId" = 1
  AND request."RequestedByProfileId" IS NOT NULL
  AND request."RequestedByProfileId" NOT IN (SELECT main."ProfileId" FROM "ProfilesGoMain" AS main);

-- Open sign-in flows started from a profile that goes (the challenge row expires by itself).
DELETE FROM "AccountExternalAuthFlows" AS flow
WHERE flow."StartedProfileId" NOT IN (SELECT main."ProfileId" FROM "ProfilesGoMain" AS main);

-- The links that are no account's main profile, then the profiles nobody has as main profile (their rows cascade).
DELETE FROM "AccountProfiles" AS link
WHERE NOT EXISTS (SELECT 1 FROM "ProfilesGoMain" AS main WHERE main."AccountId" = link."AccountId" AND main."ProfileId" = link."ProfileId");

DELETE FROM "Profiles" AS profile
WHERE profile."Id" NOT IN (SELECT main."ProfileId" FROM "ProfilesGoMain" AS main);

DROP TABLE "ProfilesGoMain";

-- The deferred owner check runs now, so the table can be altered in this transaction.
SET CONSTRAINTS ALL IMMEDIATE;

-- No PIN (its check constraints go with the columns) and no module-dependent profile view.
DROP VIEW "SelectableProfiles";
ALTER TABLE "Profiles"
    DROP COLUMN "PinHash",
    DROP COLUMN "PinLength",
    DROP COLUMN "PinFailedCount",
    DROP COLUMN "PinLockedUntil";

-- No Profiles module.
DELETE FROM "InstanceModules" WHERE "Key" = 'Profiles';
ALTER TABLE "InstanceModules" DROP CONSTRAINT "InstanceModules_Key_check";
ALTER TABLE "InstanceModules" ADD CONSTRAINT "InstanceModules_Key_check"
    CHECK ("Key" IN ('Library', 'Requests', 'Acquisition', 'Playback', 'Reading', 'Emulation', 'Notifications',
        'Collections', 'Calendar', 'Statistics', 'UnitGroups', 'HomeLayout', 'Trickplay', 'Franchises', 'Diagnostics',
        'Subtitles', 'Uploads', 'ProgressSync', 'AniList', 'Devices', 'Registration', 'Translation', 'Ocr', 'SmartPdf',
        'DiscoverCache', 'LocalDiscovery', 'Browser', 'Vpn', 'Torrent', 'TranslationBrowser'));
