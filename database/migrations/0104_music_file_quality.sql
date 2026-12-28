-- A music file's quality as the file itself says it (docs/plans/music.md, A3), a quality a person set by hand, and Opus as a music quality.

ALTER TABLE "StoredFiles" ADD COLUMN IF NOT EXISTS "AudioCodec" varchar(16) NULL;
ALTER TABLE "StoredFiles" ADD COLUMN IF NOT EXISTS "AudioBitDepth" smallint NULL CHECK ("AudioBitDepth" BETWEEN 1 AND 64);
ALTER TABLE "StoredFiles" ADD COLUMN IF NOT EXISTS "AudioSampleRate" integer NULL CHECK ("AudioSampleRate" > 0);
ALTER TABLE "StoredFiles" ADD COLUMN IF NOT EXISTS "AudioBitRate" integer NULL CHECK ("AudioBitRate" > 0);
ALTER TABLE "StoredFiles" ADD COLUMN IF NOT EXISTS "AudioCheckedAt" timestamptz NULL;
ALTER TABLE "StoredFiles" ADD COLUMN IF NOT EXISTS "IsQualityChosen" boolean NOT NULL DEFAULT FALSE;

-- A music profile names every music quality in its order. Opus stands before AAC, and is allowed where a release that named no format was.
WITH music AS (
    SELECT
        profile."Id",
        (
            SELECT
                jsonb_agg(entry.name ORDER BY entry.place)
            FROM
                (
                    SELECT
                        item.name,
                        item.place::numeric AS place
                    FROM
                        jsonb_array_elements_text(profile."Definition" -> 'QualityOrder') WITH ORDINALITY AS item (name, place)
                    UNION ALL
                    SELECT
                        'OPUS',
                        coalesce(
                            (SELECT item.place FROM jsonb_array_elements_text(profile."Definition" -> 'QualityOrder') WITH ORDINALITY AS item (name, place) WHERE item.name = 'AAC'),
                            (SELECT item.place FROM jsonb_array_elements_text(profile."Definition" -> 'QualityOrder') WITH ORDINALITY AS item (name, place) WHERE item.name = 'AUDIO'),
                            1000
                        ) - 0.5
                ) AS entry
        ) AS "Order"
    FROM
        "AcquisitionProfiles" AS profile
    WHERE
        profile."Definition"::text LIKE '%"MP3-320"%'
        AND profile."Definition"::text NOT LIKE '%"OPUS"%'
        AND jsonb_array_length(coalesce(profile."Definition" -> 'QualityOrder', '[]'::jsonb)) > 0
)
UPDATE
    "AcquisitionProfiles" AS profile
SET
    "Definition" = jsonb_set(profile."Definition", '{QualityOrder}', music."Order") || CASE
        WHEN coalesce(profile."Definition" -> 'AllowedQualities', '[]'::jsonb) ? 'AUDIO' THEN jsonb_build_object('AllowedQualities', (
            SELECT
                jsonb_agg(item.name ORDER BY item.place)
            FROM
                jsonb_array_elements_text(music."Order") WITH ORDINALITY AS item (name, place)
            WHERE
                item.name = 'OPUS'
                OR profile."Definition" -> 'AllowedQualities' ? item.name
        ))
        ELSE '{}'::jsonb
    END,
    "Version" = profile."Version" + 1
FROM
    music
WHERE
    profile."Id" = music."Id";
