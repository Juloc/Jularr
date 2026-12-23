using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Integrations.Data.Dnb;
using Jularr.Integrations.Logic.Dnb;

namespace Jularr.Backend.Logic.Media
{
    // Followed book authors: their audiobooks as the DNB lists them, and the new ones as proposals.
    internal static class BookAuthorLogic
    {
        // True while the profile's library has an audio file of the title: of one of its ISBNs, or a book of the author with the same title, read or played alike. The three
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
                            regexp_replace(btrim(regexp_replace(regexp_replace(lower(work."CanonicalTitle"), '\([^)]*\)|\[[^]]*\]', ' ', 'g'), '[^[:alnum:]]+', ' ', 'g')),
                                '^(der|die|das|ein|eine|the|a|an) (?=.)', '') = {entry}."TitleKey"
                            AND (edition."EditionFormatId" IS NOT DISTINCT FROM 5) = ({entry}."EditionFormatId" = 5)
                            AND EXISTS (
                                SELECT
                                    1
                                FROM
                                    "WorkPeople" AS credit
                                    JOIN "People" AS person ON person."Id" = credit."PersonId"
                                WHERE
                                    credit."WorkId" = work."Id"
                                    AND credit."PersonRoleId" = 7
                                    AND (person."Id" = {author}."PersonId" OR lower(person."Name") = lower({author}."Name"))
                            )
                        )
                    )
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = work."Id" AND visible."ProfileId" = {profile} AND NOT visible."IsHidden")
            )
            """;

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

        // Stores what a full read found: the author and these titles.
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

                DELETE FROM
                    "BookAuthorEntries" AS entry
                USING
                    "BookAuthors" AS author
                WHERE
                    entry."AuthorId" = author."Id"
                    AND author."GndId" = @GndId
                    AND NOT @IsTruncated
                    AND (entry."EditionFormatId", entry."TitleKey") NOT IN (
                        SELECT item."EditionFormatId", item."TitleKey" FROM jsonb_to_recordset(@Entries::jsonb) AS item ("EditionFormatId" smallint, "TitleKey" text)
                    );

                INSERT INTO
                    "BookAuthorEntries" AS entry ("AuthorId", "EditionFormatId", "TitleKey", "Title", "Narrators", "FirstReleaseDate", "Isbns", "SeenAt")
                SELECT
                    author."Id",
                    item."EditionFormatId",
                    item."TitleKey",
                    item."Title",
                    item."Narrators",
                    item."FirstReleaseDate",
                    item."Isbns",
                    CASE WHEN author."ReadAt" IS NOT NULL THEN now() END
                FROM
                    "BookAuthors" AS author
                    CROSS JOIN jsonb_to_recordset(@Entries::jsonb)
                        AS item ("EditionFormatId" smallint, "TitleKey" text, "Title" text, "Narrators" text[], "FirstReleaseDate" text, "Isbns" text[])
                WHERE
                    author."GndId" = @GndId
                ON CONFLICT ("AuthorId", "EditionFormatId", "TitleKey") DO UPDATE SET
                    "Title" = excluded."Title",
                    "Narrators" = excluded."Narrators",
                    -- With records left unread an earlier date already known stays.
                    "FirstReleaseDate" = CASE WHEN @IsTruncated THEN LEAST(entry."FirstReleaseDate", excluded."FirstReleaseDate") ELSE excluded."FirstReleaseDate" END,
                    "Isbns" = excluded."Isbns";

                UPDATE "BookAuthors" AS author SET "ReadAt" = now(), "TriedAt" = now() WHERE author."GndId" = @GndId;
                """;
            sql.Parameters.Add(new BookAuthorData(read.GndId, read.Name, read.LifeDates, entries, read.IsTruncated));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Proposes, once per profile: a title of a month from the month of following on, when that month begins; a title of a year alone when the year has begun, is not before the
        // year of following and the title appeared after following.
        public static async Task ProposeNewAudiobooksAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "BookAuthorProposals" ("ProfileId", "AuthorId", "EditionFormatId", "TitleKey")
                SELECT
                    follow."ProfileId",
                    follow."AuthorId",
                    entry."EditionFormatId",
                    entry."TitleKey"
                FROM
                    "BookAuthorFollows" AS follow
                    JOIN "BookAuthorEntries" AS entry ON entry."AuthorId" = follow."AuthorId"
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
                ON CONFLICT ("ProfileId", "AuthorId", "EditionFormatId", "TitleKey") DO NOTHING;
                """;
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
                    JOIN "BookAuthorEntries" AS entry ON entry."AuthorId" = item."AuthorId" AND entry."EditionFormatId" = item."EditionFormatId" AND entry."TitleKey" = item."TitleKey"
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
