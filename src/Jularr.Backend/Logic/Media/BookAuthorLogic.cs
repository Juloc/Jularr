using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Integrations.Data.Dnb;
using Jularr.Integrations.Logic.Dnb;

namespace Jularr.Backend.Logic.Media
{
    // Followed book authors: their audiobooks as the DNB and Apple list them, and the new ones as proposals.
    internal static class BookAuthorLogic
    {
        // True while the profile's library has an audio file of the title: of one of its ISBNs, or a book of the author with the same title, read or played alike and in no other language. The three
        // arguments name the profile, the "BookAuthors" row and the "BookAuthorEntries" row. The title is compared as DnbTitles.Key writes it.
        public static string InLibrary(string profile, string author, string entry) =>
            $"""
            EXISTS (
                SELECT
                    1
                FROM
                    "Works" AS work
                    JOIN "MediaAssets" AS asset ON asset."WorkId" = work."Id" AND asset."MediaAssetTypeId" = 2
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                    JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
                    JOIN "WorkEditions" AS edition ON edition."Id" = version."WorkEditionId"
                WHERE
                    work."MediaTypeId" = 3
                    AND (
                        EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkEditionExternalIdentities" AS isbn
                            WHERE
                                isbn."WorkEditionId" = edition."Id"
                                AND isbn."Namespace" = 'isbn'
                                AND replace(isbn."Value", '-', '') = ANY({entry}."Isbns")
                        )
                        OR (
                            {Titled("work", entry)}
                            AND (edition."EditionFormatId" IS NOT DISTINCT FROM 5) = ({entry}."EditionFormatId" = 5)
                            AND (edition."LanguageCode" IS NULL OR lower(edition."LanguageCode") = {entry}."Language")
                            AND {WrittenBy("work", author)}
                        )
                    )
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = work."Id" AND visible."ProfileId" = {profile} AND NOT visible."IsHidden")
            )
            """;

        // True while the profile has a request for this recording of the book the title stands for that still counts: rejected (7) and withdrawn (9) do not. A request that
        // names no recording counts for both; only one in the title's language counts. The arguments are those of InLibrary.
        public static string Requested(string profile, string author, string entry) =>
            $"""
            EXISTS (
                SELECT
                    1
                FROM
                    "AcquisitionRequests" AS asked
                    JOIN "Works" AS work ON work."Id" = asked."WorkId"
                    JOIN "UiLocales" AS asked_in ON asked_in."Id" = asked."UiLocaleId"
                WHERE
                    asked."RequestedByProfileId" = {profile}
                    AND coalesce(asked."ContentLanguage", lower(split_part(asked_in."Locale", '-', 1))) = {entry}."Language"
                    AND asked."IsAudiobookWanted"
                    AND (asked."AudioEditionFormatId" IS NULL OR asked."AudioEditionFormatId" = {entry}."EditionFormatId")
                    AND asked."AcquisitionRequestStatusTypeId" NOT IN (7, 9)
                    AND {SameBook("work", author, entry)}
            )
            """;

        // A title as DnbTitles.Key writes it: without additions in brackets, "- Roman", punctuation and the leading article.
        private static string TitleKey(string title) =>
            $"""
            regexp_replace(btrim(regexp_replace(regexp_replace(regexp_replace(lower({title}), '\([^)]*\)|\[[^]]*\]', ' ', 'g'),
                '(\s+[-–—]|\s*:)\s+((kein|ein)\s+)?(psycho-?)?(thriller|roman|kriminalroman|krimi)\s*$', ''), '[^[:alnum:]]+', ' ', 'g')),
                '^(der|die|das|ein|eine|the|a|an) (?=.)', '')
            """;

        // One of the work's titles (its own, an edition's, a localized one) is the proposed one.
        private static string Titled(string work, string entry) =>
            $"""
            EXISTS (
                SELECT
                    1
                FROM
                    (
                        SELECT {work}."CanonicalTitle" AS "Title"
                        UNION ALL
                        SELECT other."Title" FROM "WorkEditions" AS other WHERE other."WorkId" = {work}."Id" AND other."Title" IS NOT NULL
                        UNION ALL
                        SELECT localized."Title" FROM "WorkTitles" AS localized WHERE localized."WorkId" = {work}."Id"
                    ) AS named
                WHERE
                    {TitleKey("named.\"Title\"")} = {entry}."TitleKey"
            )
            """;

        private static string WrittenBy(string work, string author) =>
            $"""
            EXISTS (
                SELECT
                    1
                FROM
                    "WorkPeople" AS credit
                    JOIN "People" AS person ON person."Id" = credit."PersonId"
                WHERE
                    credit."WorkId" = {work}."Id"
                    AND credit."PersonRoleId" = 7
                    AND (person."Id" = {author}."PersonId" OR lower(person."Name") = lower({author}."Name"))
            )
            """;

        // The plain book a proposed title stands for: it holds one of the ISBNs, or is the author's book of this title.
        private static string SameBook(string work, string author, string entry) =>
            $"""
            {work}."MediaTypeId" = 3
            AND {work}."MediaSubtypeId" IS NULL
            AND (
                EXISTS (
                    SELECT
                        1
                    FROM
                        "WorkEditions" AS printed
                        JOIN "WorkEditionExternalIdentities" AS isbn ON isbn."WorkEditionId" = printed."Id" AND isbn."Namespace" = 'isbn'
                    WHERE
                        printed."WorkId" = {work}."Id"
                        AND replace(isbn."Value", '-', '') = ANY({entry}."Isbns")
                )
                OR {Titled(work, entry)} AND {WrittenBy(work, author)}
            )
            """;

        // Requests the audiobook of a proposed title of the profile: the book it stands for, made when the library has none, then the request with the profile's rights, limit
        // and approval, searched in the title's language, for the proposed reading or audio play. All or nothing.
        public static async Task<(AcquisitionRequestData Request, bool NewlyApproved)> RequestNewAudiobookAsync(this LogicContext ctx, BookAuthorRequestData data,
            CancellationToken ct)
        {
            var sql = new SqlStatement();
            // Asked twice at once, a title must not become two Works.
            sql.Statement = "SELECT pg_advisory_xact_lock(hashtextextended('catalog-works:dnb', 0));";
            await ctx.Sql.ExecuteScalarAsync(sql, ct);

            const string proposal =
                """
                    "BookAuthorProposals" AS item
                    JOIN "BookAuthors" AS author ON author."Id" = item."AuthorId"
                    JOIN "BookAuthorEntries" AS entry ON entry."AuthorId" = item."AuthorId" AND entry."EditionFormatId" = item."EditionFormatId" AND entry."Language" = item."Language" AND entry."TitleKey" = item."TitleKey"
                """;
            sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    profile."UiLocaleId",
                    item."EditionFormatId" AS "AudioEditionFormatId",
                    item."Language",
                    (
                        SELECT
                            work."Id"
                        FROM
                            "Works" AS work
                        WHERE
                            {SameBook("work", "author", "entry")}
                        ORDER BY
                            EXISTS (SELECT 1 FROM "MediaAssets" AS asset WHERE asset."WorkId" = work."Id") DESC,
                            work."Id"
                        LIMIT 1
                    ) AS "WorkId"
                FROM
                    {proposal}
                    JOIN "Profiles" AS profile ON profile."Id" = item."ProfileId"
                WHERE
                    item."Id" = @ProposalId
                    AND item."ProfileId" = @ProfileId
                    AND item."DismissedAt" IS NULL;
                """;
            sql.Parameters.Add(data);
            var title = await ctx.ReadSql.ReadOptionalAsync<BookAuthorTitleData>(sql, ct) ?? throw new KeyNotFoundException("The audiobook was not found.");
            var workId = title.WorkId;
            if (workId is null)
            {
                sql = new SqlStatement();
                sql.Statement =
                    $"""
                    WITH source AS (
                        SELECT
                            entry."Title",
                            left(entry."FirstReleaseDate", 4)::int AS "Year",
                            author."Name",
                            COALESCE(author."PersonId", (SELECT min(known."Id") FROM "People" AS known WHERE lower(known."Name") = lower(author."Name"))) AS "PersonId"
                        FROM
                            {proposal}
                        WHERE
                            item."Id" = @ProposalId
                    ), added AS (
                        INSERT INTO "People" ("Name") SELECT source."Name" FROM source WHERE source."PersonId" IS NULL RETURNING "Id"
                    ), created AS (
                        INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle", "ReleaseYear") SELECT 3, source."Title", source."Year" FROM source RETURNING "Id"
                    )
                    INSERT INTO
                        "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position")
                    SELECT
                        created."Id",
                        COALESCE(source."PersonId", added."Id"),
                        7,
                        1
                    FROM
                        created
                        CROSS JOIN source
                        LEFT JOIN added ON TRUE
                    RETURNING
                        "WorkId" AS "Id";
                    """;
                sql.Parameters.Add(data);
                workId = (await ctx.ReadRequiredAsync<WorkIdData>(sql, ct)).Id;
            }

            await ctx.RequireWorkNotExcludedAsync(workId.Value, ct);
            // A book has one audiobook wish so far: beside the other recording it could not be met, or would be met by it.
            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                            JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
                            JOIN "WorkEditions" AS edition ON edition."Id" = version."WorkEditionId"
                        WHERE
                            asset."WorkId" = @WorkId
                            AND asset."MediaAssetTypeId" = 2
                            AND (edition."EditionFormatId" IS NOT DISTINCT FROM 5) <> (@AudioEditionFormatId = 5)
                    )
                    OR EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionRequests" AS asked
                        WHERE
                            asked."WorkId" = @WorkId
                            AND asked."IsAudiobookWanted"
                            AND asked."AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5)
                            -- A reading goes on beside a request that names no recording, as before.
                            AND asked."AudioEditionFormatId" IS DISTINCT FROM @AudioEditionFormatId
                            AND (@AudioEditionFormatId = 5 OR asked."AudioEditionFormatId" IS NOT NULL)
                    )
                    -- Nor in a second language: the profile's running request would be answered for it.
                    OR EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionRequests" AS asked
                            JOIN "UiLocales" AS asked_in ON asked_in."Id" = asked."UiLocaleId"
                        WHERE
                            asked."WorkId" = @WorkId
                            AND asked."RequestedByProfileId" = @ProfileId
                            AND asked."IsAudiobookWanted"
                            AND asked."AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5)
                            AND coalesce(asked."ContentLanguage", lower(split_part(asked_in."Locale", '-', 1))) <> @Language
                    );
                """;
            sql.Parameters.Add(new BookAuthorRecordingData(workId.Value, title.AudioEditionFormatId, data.ProfileId, title.Language));
            if (await ctx.ReadSql.ExecuteScalarAsync(sql, ct) is true)
            {
                throw new DataValidationException(nameof(NewAudiobookParametersV1.Id), "in_use");
            }

            return await ctx.CreateAcquisitionRequestAsync(new AcquisitionRequestCreationData(workId.Value, data.ProfileId, data.AccountId, title.UiLocaleId, null, null, data.IsOwner,
                isEbookWanted: false, isAudiobookWanted: true, contentLanguage: title.Language,
                audioEditionFormatId: title.AudioEditionFormatId), ct);
        }

        // The author of the same name in the library, where there is exactly one.
        private const string LibraryPerson =
            """
            (
                SELECT
                    min(person."Id")
                FROM
                    "People" AS person
                WHERE
                    lower(person."Name") = lower(@Name)
                    AND EXISTS (SELECT 1 FROM "WorkPeople" AS credit WHERE credit."PersonId" = person."Id" AND credit."PersonRoleId" = 7)
                HAVING
                    count(*) = 1
            )
            """;

        // An author just followed: name and life dates only. The daily job reads the titles.
        public static async Task SaveNewBookAuthorAsync(this LogicContext ctx, DnbAuthorRecords found, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                INSERT INTO
                    "BookAuthors" ("GndId", "Name", "LifeDates", "PersonId")
                VALUES
                    (@GndId, @Name, @LifeDates, {LibraryPerson})
                ON CONFLICT ("GndId") DO NOTHING;
                """;
            sql.Parameters.Add(new BookAuthorData(found.GndId, found.Name, found.LifeDates, "[]", false));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Stores what a full read of the DNB found: the author and these titles, all German.
        public static async Task SaveBookAuthorAsync(this LogicContext ctx, DnbAuthorRecords read, CancellationToken ct)
        {
            var entries = JsonSerializer.Serialize(DnbTitles.Group(read.Records, read.Name).Select(title => new
            {
                EditionFormatId = (int)(title.IsAudioPlay ? EditionFormat.AudioPlay : EditionFormat.Audiobook),
                TitleKey = title.Key,
                title.Title,
                title.Narrators,
                FirstReleaseDate = title.FirstDate,
                title.Isbns
            }));
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                INSERT INTO
                    "BookAuthors" ("GndId", "Name", "LifeDates", "PersonId")
                VALUES
                    (@GndId, @Name, @LifeDates, {LibraryPerson})
                ON CONFLICT ("GndId") DO UPDATE SET
                    "Name" = excluded."Name",
                    "LifeDates" = excluded."LifeDates",
                    "PersonId" = excluded."PersonId";

                UPDATE
                    "BookAuthorEntries" AS entry
                SET
                    "FromDnb" = FALSE,
                    "DnbDate" = NULL
                FROM
                    "BookAuthors" AS author
                WHERE
                    entry."AuthorId" = author."Id"
                    AND author."GndId" = @GndId
                    AND NOT @IsTruncated
                    AND entry."FromDnb"
                    AND (entry."EditionFormatId", entry."Language", entry."TitleKey") NOT IN (
                        SELECT item."EditionFormatId", 'de', item."TitleKey" FROM jsonb_to_recordset(@Entries::jsonb) AS item ("EditionFormatId" smallint, "TitleKey" text)
                    );

                DELETE FROM
                    "BookAuthorEntries" AS entry
                USING
                    "BookAuthors" AS author
                WHERE
                    entry."AuthorId" = author."Id"
                    AND author."GndId" = @GndId
                    AND NOT entry."FromDnb"
                    AND NOT entry."FromApple";

                INSERT INTO
                    "BookAuthorEntries" AS entry ("AuthorId", "EditionFormatId", "Language", "TitleKey", "Title", "Narrators", "DnbDate", "Isbns", "FromDnb", "SeenAt")
                SELECT
                    author."Id",
                    item."EditionFormatId",
                    'de',
                    item."TitleKey",
                    item."Title",
                    item."Narrators",
                    item."FirstReleaseDate",
                    item."Isbns",
                    TRUE,
                    CASE WHEN author."ReadAt" IS NOT NULL THEN now() END
                FROM
                    "BookAuthors" AS author
                    CROSS JOIN jsonb_to_recordset(@Entries::jsonb)
                        AS item ("EditionFormatId" smallint, "TitleKey" text, "Title" text, "Narrators" text[], "FirstReleaseDate" text, "Isbns" text[])
                WHERE
                    author."GndId" = @GndId
                ON CONFLICT ("AuthorId", "EditionFormatId", "Language", "TitleKey") DO UPDATE SET
                    "Title" = excluded."Title",
                    "Narrators" = excluded."Narrators",
                    -- With records left unread an earlier date already known stays.
                    "DnbDate" = CASE WHEN @IsTruncated THEN LEAST(entry."DnbDate", excluded."DnbDate") ELSE excluded."DnbDate" END,
                    "Isbns" = excluded."Isbns",
                    "FromDnb" = TRUE;

                UPDATE "BookAuthors" AS author SET "ReadAt" = now(), "TriedAt" = now() WHERE author."GndId" = @GndId;
                """;
            sql.Parameters.Add(new BookAuthorData(read.GndId, read.Name, read.LifeDates, entries, read.IsTruncated));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Stores what a full read of Apple found for a stored author. The DNB's title, narrators and ISBNs stay where it has the entry too.
        public static async Task SaveAppleAudiobooksAsync(this LogicContext ctx, string gndId, IReadOnlyList<AppleTitle> titles, bool isTruncated, CancellationToken ct)
        {
            var entries = JsonSerializer.Serialize(titles.Select(title => new
            {
                EditionFormatId = (int)(title.IsAudioPlay ? EditionFormat.AudioPlay : EditionFormat.Audiobook),
                title.Language,
                TitleKey = title.Key,
                title.Title,
                FirstReleaseDate = title.FirstDate
            }));
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "BookAuthorEntries" AS entry
                SET
                    "FromApple" = FALSE,
                    "AppleDate" = NULL
                FROM
                    "BookAuthors" AS author
                WHERE
                    entry."AuthorId" = author."Id"
                    AND author."GndId" = @GndId
                    AND NOT @IsTruncated
                    AND entry."FromApple"
                    AND (entry."EditionFormatId", entry."Language", entry."TitleKey") NOT IN (
                        SELECT item."EditionFormatId", item."Language", item."TitleKey"
                        FROM jsonb_to_recordset(@Entries::jsonb) AS item ("EditionFormatId" smallint, "Language" text, "TitleKey" text)
                    );

                DELETE FROM
                    "BookAuthorEntries" AS entry
                USING
                    "BookAuthors" AS author
                WHERE
                    entry."AuthorId" = author."Id"
                    AND author."GndId" = @GndId
                    AND NOT entry."FromDnb"
                    AND NOT entry."FromApple";

                INSERT INTO
                    "BookAuthorEntries" AS entry ("AuthorId", "EditionFormatId", "Language", "TitleKey", "Title", "Narrators", "AppleDate", "Isbns", "FromApple", "SeenAt")
                SELECT
                    author."Id",
                    item."EditionFormatId",
                    item."Language",
                    item."TitleKey",
                    item."Title",
                    ARRAY[]::text[],
                    item."FirstReleaseDate",
                    ARRAY[]::text[],
                    TRUE,
                    CASE WHEN author."AppleReadAt" IS NOT NULL THEN now() END
                FROM
                    "BookAuthors" AS author
                    CROSS JOIN jsonb_to_recordset(@Entries::jsonb)
                        AS item ("EditionFormatId" smallint, "Language" text, "TitleKey" text, "Title" text, "FirstReleaseDate" text)
                WHERE
                    author."GndId" = @GndId
                ON CONFLICT ("AuthorId", "EditionFormatId", "Language", "TitleKey") DO UPDATE SET
                    "Title" = CASE WHEN entry."FromDnb" THEN entry."Title" ELSE excluded."Title" END,
                    "AppleDate" = CASE WHEN @IsTruncated THEN LEAST(entry."AppleDate", excluded."AppleDate") ELSE excluded."AppleDate" END,
                    "FromApple" = TRUE;

                UPDATE "BookAuthors" AS author SET "AppleReadAt" = now(), "AppleTriedAt" = now() WHERE author."GndId" = @GndId;
                """;
            sql.Parameters.Add(new BookAuthorAppleData(gndId, entries, isTruncated));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Proposes, once per profile and only in one of its content languages (German when it has none): a title of a month from the month of following on, when that month begins; a title
        // of a year alone when the year has begun, is not before the year of following and the title appeared after following. Apple writes the subtitle into the title, the DNB does not:
        // "Title: Subtitle" is the book "Title" when that is out in the same year or is the DNB's and the longer one is only Apple's. Of the two only the first one found is proposed.
        public static async Task ProposeNewAudiobooksAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "BookAuthorProposals" ("ProfileId", "AuthorId", "EditionFormatId", "Language", "TitleKey")
                SELECT
                    follow."ProfileId",
                    follow."AuthorId",
                    entry."EditionFormatId",
                    entry."Language",
                    entry."TitleKey"
                FROM
                    "BookAuthorFollows" AS follow
                    JOIN "BookAuthorEntries" AS entry ON entry."AuthorId" = follow."AuthorId"
                    JOIN "Profiles" AS profile ON profile."Id" = follow."ProfileId"
                        AND (entry."Language" = coalesce(profile."FirstContentLanguage", 'de') OR entry."Language" = profile."SecondContentLanguage")
                    CROSS JOIN LATERAL (
                        SELECT
                            (entry."FirstReleaseDate" || CASE length(entry."FirstReleaseDate") WHEN 7 THEN '-01' ELSE '-01-01' END)::date AS "Day"
                    ) AS out
                WHERE
                    out."Day" <= current_date
                    AND CASE length(entry."FirstReleaseDate")
                        WHEN 7 THEN out."Day" >= date_trunc('month', follow."FollowedAt")::date
                        ELSE out."Day" >= date_trunc('year', follow."FollowedAt")::date AND entry."SeenAt" > follow."FollowedAt"
                    END
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "BookAuthorEntries" AS other
                        WHERE
                            other."AuthorId" = entry."AuthorId"
                            AND other."EditionFormatId" = entry."EditionFormatId"
                            AND other."Language" = entry."Language"
                            AND other."TitleKey" <> entry."TitleKey"
                            AND (
                                starts_with(lower(entry."Title"), lower(other."Title"))
                                AND substr(entry."Title", length(other."Title") + 1) ~ '^\s*[:.–—-]\s'
                                AND (
                                    left(other."FirstReleaseDate", 4) = left(entry."FirstReleaseDate", 4)
                                    OR other."FromDnb" AND NOT entry."FromDnb"
                                )
                                OR starts_with(lower(other."Title"), lower(entry."Title"))
                                AND substr(other."Title", length(entry."Title") + 1) ~ '^\s*[:.–—-]\s'
                                AND left(other."FirstReleaseDate", 4) = left(entry."FirstReleaseDate", 4)
                                AND EXISTS (
                                    SELECT
                                        1
                                    FROM
                                        "BookAuthorProposals" AS told
                                    WHERE
                                        told."ProfileId" = follow."ProfileId"
                                        AND told."AuthorId" = other."AuthorId"
                                        AND told."EditionFormatId" = other."EditionFormatId"
                                        AND told."Language" = other."Language"
                                        AND told."TitleKey" = other."TitleKey"
                                )
                            )
                    )
                ON CONFLICT ("ProfileId", "AuthorId", "EditionFormatId", "Language", "TitleKey") DO NOTHING;
                """;
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Proposals to request at once. Proposed since the switch is on, not tried yet, without what the library has or the profile asked for, while requests are on and the account that switched it on may still act for the profile.
        public static Task<IReadOnlyList<BookAuthorLoadData>> ReadDueAudiobookLoadsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    item."Id",
                    item."ProfileId",
                    follow."AccountId",
                    follow."IsOwnerSession" AND account."AccountRoleTypeId" = 1 AS "IsOwner"
                FROM
                    "BookAuthorProposals" AS item
                    JOIN "BookAuthorFollows" AS follow ON follow."ProfileId" = item."ProfileId" AND follow."AuthorId" = item."AuthorId"
                    JOIN "Accounts" AS account ON account."Id" = follow."AccountId" AND account."IsEnabled"
                    JOIN "AccountProfiles" AS member ON member."AccountId" = follow."AccountId" AND member."ProfileId" = item."ProfileId"
                    JOIN "BookAuthors" AS author ON author."Id" = item."AuthorId"
                    JOIN "BookAuthorEntries" AS entry ON entry."AuthorId" = item."AuthorId" AND entry."EditionFormatId" = item."EditionFormatId" AND entry."Language" = item."Language" AND entry."TitleKey" = item."TitleKey"
                    JOIN "InstanceModules" AS module ON module."Key" = 'Requests' AND module."IsEnabled"
                WHERE
                    item."LoadTriedAt" IS NULL
                    AND item."DismissedAt" IS NULL
                    AND follow."LoadsAtOnceSince" <= item."ProposedAt"
                    AND NOT {InLibrary("item.\"ProfileId\"", "author", "entry")}
                    AND NOT {Requested("item.\"ProfileId\"", "author", "entry")}
                ORDER BY
                    item."Id"
                LIMIT 5;
                """;
            return ctx.ReadSql.ReadListAsync<BookAuthorLoadData>(sql, ct);
        }

        public static async Task MarkAudiobookLoadTriedAsync(this LogicContext ctx, BookAuthorProposalListData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """UPDATE "BookAuthorProposals" AS item SET "LoadTriedAt" = now() WHERE item."Id" = ANY(@ProposalIds);""";
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Proposed titles not told about yet, without those the library has, while the notifications module is on. The author stands where the artist of a release does.
        public static Task<IReadOnlyList<FollowedReleaseNoticeData>> ReadDueAudiobookNoticesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    item."Id",
                    item."ProfileId",
                    who."BaseUserId",
                    entry."Title",
                    author."Name" AS "ArtistName",
                    locale."Locale"
                FROM
                    "BookAuthorProposals" AS item
                    JOIN "BookAuthorFollows" AS follow ON follow."ProfileId" = item."ProfileId" AND follow."AuthorId" = item."AuthorId"
                    JOIN "AccountBaseUsers" AS who ON who."AccountId" = follow."AccountId"
                    JOIN "Profiles" AS profile ON profile."Id" = item."ProfileId"
                    JOIN "UiLocales" AS locale ON locale."Id" = profile."UiLocaleId"
                    JOIN "BookAuthors" AS author ON author."Id" = item."AuthorId"
                    JOIN "BookAuthorEntries" AS entry ON entry."AuthorId" = item."AuthorId" AND entry."EditionFormatId" = item."EditionFormatId" AND entry."Language" = item."Language" AND entry."TitleKey" = item."TitleKey"
                    JOIN "InstanceModules" AS module ON module."Key" = 'Notifications' AND module."IsEnabled"
                WHERE
                    item."NotifiedAt" IS NULL
                    AND item."DismissedAt" IS NULL
                    AND NOT {InLibrary("item.\"ProfileId\"", "author", "entry")}
                ORDER BY
                    item."ProfileId",
                    item."Id"
                LIMIT 200;
                """;
            return ctx.ReadSql.ReadListAsync<FollowedReleaseNoticeData>(sql, ct);
        }

        public static async Task MarkAudiobookNoticesSentAsync(this LogicContext ctx, BookAuthorProposalListData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """UPDATE "BookAuthorProposals" AS item SET "NotifiedAt" = now() WHERE item."Id" = ANY(@ProposalIds);""";
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
