using System.Net;
using Base.Accounts;
using Base.Service;
using Jularr.Web.Pages;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

public sealed class TitlePageTests
{
    // a made-up series: season 1 with three episodes (1 finished, 2 in the middle, 3 without a file); a film that is here, and one that is not
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Library';
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "RuntimeMinutes") VALUES
            (501, 2, 'A Made-Up Series', 2020, NULL), (502, 1, 'A Made-Up Film', 2021, 101), (503, 1, 'Another Made-Up Film', 2022, 60);
        INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (9001, 501, 1, 1);
        INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title", "ReleasedOn") VALUES
            (9011, 501, 9001, 2, 1, 'Made-Up Pilot', DATE '2020-01-01'), (9012, 501, 9001, 2, 2, 'Made-Up Middle', DATE '2020-01-08'), (9013, 501, 9001, 2, 3, 'Made-Up Finale', DATE '2020-01-15');
        INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 501), (2, 502);
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 501, 1), (2, 502, 2);
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (71, 501, 1, 9011, 1), (72, 501, 1, 9012, 1), (73, 502, 2, NULL, 1);
        INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'media', 3, '/media', FALSE);
        INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Series', 2, 1, 'Series');
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "DurationMs") VALUES
            (1, 'one.mkv', 4, now(), 71, now(), 1440000), (1, 'two.mkv', 4, now(), 72, now(), 1440000), (1, 'film.mkv', 4, now(), 73, now(), 6060000);
        """;

    private const string Progress = """
        INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "IsCompleted", "CompletedAt")
        SELECT profile."ProfileId", entry.* FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" AND account."Username" = 'ulrich'
            CROSS JOIN (VALUES (501::bigint, 9011::bigint, 1::smallint, 1440000::bigint, 1440000::bigint, TRUE, now()), (501, 9012, 1, 540000, 1440000, FALSE, NULL)) AS entry;
        """;

    [Fact]
    public async Task AMemberSeesTheHeadOfATitleWithTheButtonForWhatComesNext()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync(Progress);

        // the series: the episode in the middle of which the person is
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/title/501?tab=units&from=%2Flibrary", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Series", body);
        Assert.Contains("href=\"/watch/72\"", body);
        Assert.Contains("Weiterschauen · S1 F2", WebUtility.HtmlDecode(body));
        Assert.Contains("1 von 3 Folgen gesehen", body);
        Assert.Contains("noch 15 Min.", body);
        Assert.Contains("href=\"/library\"", body);
        // the episodes of the season stand under it: the finished one quiet, the started one marked with what is left, the third not here
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(body, "class=\"episode-tile").Count);
        Assert.Contains("class=\"episode-tile seen\" id=\"u9011\"", body);
        Assert.Contains("class=\"episode-tile current\" id=\"u9012\"", body);
        Assert.Contains("<b class=\"episode-here\">Noch 15 Min.</b>", body);
        Assert.Contains("class=\"episode-tile missing\" id=\"u9013\"", body);
        Assert.Contains("Nicht verfügbar", WebUtility.HtmlDecode(body));
        Assert.Contains("href=\"/title/501/unit/9012?season=1", body);
        Assert.Contains("2 / 3", WebUtility.HtmlDecode(body).Replace("\u00a0", " ").Replace("2 von 3", "2 / 3"));
        Assert.DoesNotContain("href=\"/Details/501\"", body);
        // one strong key with its arrow on a wide head, which folds out a menu, the one that asks for the missing rest and "More"; the others are lines of the menu. The heart is a round key of its own
        var head = body[body.IndexOf("title-head-keys", StringComparison.Ordinal)..body.IndexOf("</section>", StringComparison.Ordinal)];
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(head, "class=\"btn go").Count);      // the strong key and its arrow; what it folds out is quiet
        Assert.Contains("class=\"split-pop\"", head);
        Assert.Contains("action=\"/title/501/request\"", head);
        Assert.Contains("action=\"/favorites/heart/501\"", body);
        Assert.Contains("own-heading", body);                                   // a phone's bar has the way back and the medium
        Assert.Matches("menu-item\" type=\"submit\">.*?Von vorne", head);
        Assert.Contains("Alles gesehen", head);
        Assert.DoesNotContain("Verwalten", head);                               // a member manages nothing
        // the tabs and what they show are one part that is swapped in place, the menu of an episode sends the form of its keys, and only an administrator may search
        Assert.Contains("<section class=\"tab-panel\" data-swap=\"title-units\">", body);
        Assert.Contains("form=\"u9012-f\" name=\"seen\" value=\"upto\"", body);
        Assert.Contains("form=\"u9012-f\" name=\"restart\" value=\"/watch/72\"", body);
        Assert.DoesNotContain("form=\"u9011-f\" name=\"seen\" value=\"true\"", body);  // the finished one offers to take the mark back
        Assert.Contains("form=\"u9011-f\" name=\"seen\" value=\"false\"", body);
        Assert.DoesNotContain("/works/501/search/", body);
        // the same as a list; the page opens with the overview: the next episodes, the facts in groups, no similar titles (they have a tab)
        var (_, list) = await DownloadsPageTests.GetAsync(app, "/title/501?tab=units&view=list", member);
        Assert.Contains("episode-grid pic-side", list);
        var (_, over) = await DownloadsPageTests.GetAsync(app, "/title/501", member);
        Assert.Contains("next-episodes", over);
        Assert.Contains("<h2>Weiterschauen</h2>", over);
        Assert.Contains("fact-groups", over);
        Assert.DoesNotContain("Nichts Ähnliches gefunden", over);
        // base writes a deferred part with the page (decision 878): the tab holds the titles themselves, or says that there are none
        Assert.Matches("Nichts Ähnliches gefunden|class=\"media-row ", (await DownloadsPageTests.GetAsync(app, "/title/501?tab=like", member)).Body);
        Assert.DoesNotContain("<style", body);

        // another person has not started it: plain play from the first episode, nothing seen yet; an address of another host is not the way back
        var (_, fresh) = await DownloadsPageTests.GetAsync(app, "/title/501?tab=units&from=https%3A%2F%2Fexample.com", admin);
        Assert.Contains("href=\"/watch/71\"", fresh);
        Assert.DoesNotContain("Weiterschauen", fresh);
        Assert.Contains("0 von 3 Folgen gesehen", WebUtility.HtmlDecode(fresh).Replace("\u00a0", " "));
        Assert.DoesNotContain("href=\"https://example.com", fresh);      // the draft panel repeats the page's own query, which leads nowhere
        // a title that is not looked for has no search: the server would refuse it. One that is has it, for the title and for the missing episode alone
        Assert.DoesNotContain("/works/501/search/", fresh);
        await db.ExecAsync("INSERT INTO \"WantedItems\" (\"Id\", \"WorkId\") VALUES (811, 501)");
        (_, fresh) = await DownloadsPageTests.GetAsync(app, "/title/501?tab=units", admin);
        Assert.Contains("action=\"/works/501/search/0\"", fresh);
        Assert.Contains("action=\"/works/501/search/9013\"", fresh);
        Assert.DoesNotContain("/works/501/search/9011", fresh);

        // a film: its length, no unit
        var (_, film) = await DownloadsPageTests.GetAsync(app, "/title/502", member);
        Assert.Contains("1 Std. 41 Min.", film);
        Assert.Contains("href=\"/watch/73\"", film);
        Assert.DoesNotContain("episode-", film);
        Assert.Contains("tab=like", film);            // the tabs that make sense: no episodes, no people where nobody is known
        Assert.DoesNotContain("tab=units", film);
        Assert.DoesNotContain("tab=people", film);
        Assert.Contains("from-cover", film);       // no picture of its own: the head is dark all the same
        Assert.Contains("fact-groups", film);
        // one that is not here has nothing to play
        var (missingStatus, missing) = await DownloadsPageTests.GetAsync(app, "/title/503", member);
        Assert.Equal(HttpStatusCode.OK, missingStatus);
        Assert.DoesNotContain("/watch/", missing);
        Assert.Contains("action=\"/title/503/request\"", missing);
        // the key that asks stays after the click and says so, also after a reload; asked for twice it is not
        var (askStatus, _, _) = await DownloadsPageTests.PostAsync(app, "/title/501/request", member, ("back", "/title/501"));
        Assert.Equal(HttpStatusCode.SeeOther, askStatus);
        for (var i = 0; i < 2; i++)
        {
            var (_, asked) = await DownloadsPageTests.GetAsync(app, "/title/501", member);
            Assert.Contains("title-asked", asked);
            Assert.Contains("Angefragt", asked);
            Assert.DoesNotContain("action=\"/title/501/request\"", asked);
        }
        await app.StopAsync();
    }

    [Fact]
    public async Task ATitleThePersonMayNotSeeIsNotFoundAndNobodyWithoutAnAccountSeesOne()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        // films are blocked for the member
        await db.ExecAsync("""
            INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked")
            SELECT profile."ProfileId", 1, TRUE FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" WHERE account."Username" = 'ulrich'
            """);

        foreach (var path in new[] { "/title/502", "/title/999999", "/title/nonsense", "/title/0" })
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.DoesNotContain("A Made-Up Film", body);
        }

        var users = app.Services.GetRequiredService<UserStore>();
        var stranger = await users.CreateAsync("stranger", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(stranger.Id, "192.0.2.7", "test");
        var (strangerStatus, strangerBody) = await DownloadsPageTests.GetAsync(app, "/title/501", token);
        Assert.NotEqual(HttpStatusCode.OK, strangerStatus);
        Assert.DoesNotContain("A Made-Up Series", strangerBody);
        await app.StopAsync();
    }

    private static Task<List<string>> DoneAsync(TestDatabase db) =>
        db.ColumnAsync("SELECT \"WorkUnitId\" || ':' || CASE WHEN \"IsCompleted\" THEN 'done' ELSE \"PositionMs\"::text END FROM \"MediaProgress\" WHERE \"WorkId\" = 501 ORDER BY \"WorkUnitId\"");

    [Fact]
    public async Task AnEpisodeIsMarkedAloneOrWithAllBeforeItAndTheUndoReturnsThePlace()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync("""
            INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "IsCompleted")
            SELECT profile."ProfileId", 501, 9012, 1, 540000, 1440000, FALSE FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" AND account."Username" = 'ulrich'
            """);
        const string back = "/title/501#u9012";
        var fields = TitleMarkPage.Fields(back, 9012, Base.Ui.EpisodeWord.Seen).ToArray();
        var door = TitleMarkPage.Door(501);

        // up to here: the first, never begun, and the second; the third stays
        var (status, _, location) = await DownloadsPageTests.PostAsync(app, door, member, [.. fields, ("seen", "upto")]);
        Assert.Equal((HttpStatusCode.SeeOther, back), (status, location));
        Assert.Equal(["9011:done", "9012:done"], await DoneAsync(db));

        // the undo of the hint: only what this mark finished, and the place in the second is back
        var marked = Assert.Single(await db.ColumnAsync("SELECT DISTINCT (extract(epoch FROM \"CompletedAt\") * 1000000)::bigint::text FROM \"MediaProgress\" WHERE \"IsCompleted\""));
        var ticks = DateTime.UnixEpoch.Ticks + long.Parse(marked, System.Globalization.CultureInfo.InvariantCulture) * 10;
        (status, _, location) = await DownloadsPageTests.PostAsync(app, door + "?undo=" + ticks + "&had=1&unit=9012&at=540000&back=%2Ftitle%2F501", member);
        Assert.Equal((HttpStatusCode.SeeOther, "/title/501"), (status, location));
        Assert.Equal(["9012:540000"], await DoneAsync(db));

        // one alone, not seen again, and from the start of the file
        await DownloadsPageTests.PostAsync(app, door, member, [.. fields, ("seen", "true")]);
        Assert.Equal(["9012:done"], await DoneAsync(db));
        await DownloadsPageTests.PostAsync(app, door, member, [.. fields, ("seen", "false")]);
        Assert.Empty(await DoneAsync(db));
        (_, _, location) = await DownloadsPageTests.PostAsync(app, door, member, [.. fields, ("restart", "/watch/72")]);
        Assert.Equal("/watch/72", location);

        // a unit of another title, no mark at all, an address that is no player, another host
        (status, _, _) = await DownloadsPageTests.PostAsync(app, TitleMarkPage.Door(502), member, [.. fields, ("seen", "true")]);
        Assert.Equal(HttpStatusCode.NotFound, status);
        (status, _, _) = await DownloadsPageTests.PostAsync(app, door, member, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        (status, _, _) = await DownloadsPageTests.PostAsync(app, door, member, [.. fields, ("restart", "/sign-out")]);
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        (_, _, location) = await DownloadsPageTests.PostAsync(app, door, member, ("seen", "true"), ("back", "https://other.example.com/"));
        Assert.Equal("/title/501", location);
        Assert.Equal(["9011:done", "9012:done", "9013:done"], await DoneAsync(db));        // the whole title: all that has aired
        await app.StopAsync();
    }

    [Fact]
    public async Task AMarkNeedsTheFormsTokenAndASession()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        using var client = app.GetTestClient();
        foreach (var signedIn in new[] { true, false })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, TitleMarkPage.Door(501)) { Content = new FormUrlEncodedContent([new("seen", "true")]) };
            if (signedIn) request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + member);
            using var response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        }
        Assert.Empty(await DoneAsync(db));
        await app.StopAsync();
    }

    [Fact]
    public async Task VolumesTracksABookAndAGameEachHaveTheirPageAndAVolumeIsRead()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed + """
            INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES (601, 3, 2, 'A Made-Up Manga'), (602, 6, NULL, 'A Made-Up Album'), (603, 3, NULL, 'A Made-Up Book'), (604, 7, NULL, 'A Made-Up Game');
            INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title", "DurationMs") VALUES (6011, 601, 3, 1, NULL, NULL), (6012, 601, 3, 2, 'Made-Up Kite', NULL), (6013, 601, 3, 3, NULL, NULL),
                (6019, 601, 4, 140, NULL, NULL), (6021, 602, 5, 1, 'Made-Up Song', 221000), (6022, 602, 5, 2, 'Made-Up Reprise', 65000);
            INSERT INTO "People" ("Id", "Name") VALUES (1, 'Ada Made-Up'); INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (601, 1, 7, 1);
            INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (11, 601), (12, 602), (13, 603), (14, 604);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (11, 601, 11), (12, 602, 12), (13, 603, 13), (14, 604, 14);
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (81, 601, 11, 6011, 4), (82, 601, 11, 6012, 4), (83, 602, 12, 6021, 2), (84, 603, 13, NULL, 3);
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") VALUES (1, 'm1.cbz', 4, now(), 81, now()), (1, 'm2.cbz', 4, now(), 82, now()), (1, 't.flac', 4, now(), 83, now()), (1, 'b.epub', 4, now(), 84, now());
            """);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        async Task<string> Page(string path)
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.Equal(HttpStatusCode.OK, status);
            return WebUtility.HtmlDecode(body);
        }

        // volumes as covers or rows; one opens in place with its chapters, and a chapter without a volume stands in a group of its own
        var manga = await Page("/title/601?tab=units");
        Assert.Contains("volume-shelf covers", manga);
        Assert.Contains("Made-Up Kite", manga);
        Assert.Contains("href=\"/reader/81\"", manga);
        Assert.Contains("aria-expanded=\"true\"", manga);
        Assert.Contains("Kapitel 140", manga);
        Assert.Contains("Einzelne Kapitel", manga);
        Assert.Contains("volume-shelf rows", await Page("/title/601?tab=units&view=list"));
        var second = await Page("/title/601?tab=units&band=2");
        Assert.Contains("href=\"/reader/82\"", second);
        Assert.Contains("band=-1", second);                 // a second press closes it
        Assert.DoesNotContain("volume-panel", await Page("/title/601?tab=units&band=-1"));
        await DownloadsPageTests.PostAsync(app, TitleMarkPage.Door(601), member, [.. TitleMarkPage.Fields("/title/601", 6012, Base.Ui.EpisodeWord.Read), ("seen", "upto")]);
        Assert.Equal(["6011", "6012"], await db.ColumnAsync("SELECT \"WorkUnitId\"::text FROM \"MediaProgress\" WHERE \"WorkId\" = 601 AND \"IsCompleted\" AND \"ProgressPositionTypeId\" = 2 ORDER BY 1"));

        var album = await Page("/title/602?tab=units");
        Assert.Contains("episode-grid slim", album);         // the tracks as slim rows, not the cover eleven times
        Assert.Contains(">Made-Up Song</a>", album);
        Assert.Contains("action=\"/title/602/play\"", album);       // play and shuffle through the person's queue
        Assert.Contains("action=\"/song-heart/6021\"", album);
        await DownloadsPageTests.PostAsync(app, SongHeartPage.Door(6021), member, [("liked", "true")]);
        Assert.Matches("/song-heart/6021\"[^§]*?aria-pressed=\"true\"", (await Page("/title/602")).Replace("</form>", "§"));
        Assert.Contains("von Ada Made-Up", await Page("/title/601"));
        Assert.Contains("3:41", album);
        // a file without volumes: read it, nothing empty
        var book = await Page("/title/603");
        Assert.Contains("href=\"/reader/84\"", book);
        Assert.DoesNotContain("episode-", book);
        Assert.DoesNotContain("tab=units", book);
        // a game that is not here is asked for in its dialog and has no marks
        var game = await Page("/title/604");
        Assert.Contains("href=\"/title/604/platform\"", game);
        Assert.DoesNotContain("/title/604/mark", game);

        // the sheet of one volume and of one episode; a unit of another title is not there
        var sheet = await Page("/title/601/unit/6012?back=%2Ftitle%2F601");
        Assert.Contains("Band 2 · Made-Up Kite", sheet);
        Assert.Contains("Nicht gelesen", sheet);
        Assert.Contains("Bis hier", await Page("/title/501/unit/9012?season=1&back=%2Ftitle%2F501"));
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/title/601/unit/9012", member)).Status);
        Assert.Equal(HttpStatusCode.OK, (await DownloadsPageTests.GetAsync(app, "/title-similar/601", member)).Status);
        await app.StopAsync();
    }

    [Fact]
    public async Task ABookThatIsOnlyHeardStartsWithListeningAndABegunRecordingGoesOnFromEveryTab()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed + """
            UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Playback';
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (603, 3, 'A Made-Up Play'), (604, 3, 'A Made-Up Book');
            INSERT INTO "WorkEditions" ("Id", "WorkId", "LanguageCode", "EditionFormatId") VALUES (13, 603, 'de', 5), (14, 604, 'de', 3), (15, 604, 'de', 2);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (13, 603, 13), (14, 604, 14), (15, 604, 15);
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (84, 603, 13, 2), (85, 604, 14, 2), (86, 604, 15, 3);
            INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "DurationMs")
            VALUES (984, 1, 'play.m4b', 4, now(), 84, now(), 3600000), (985, 1, 'heard.m4b', 4, now(), 85, now(), 3600000), (986, 1, 'read.epub', 4, now(), 86, now(), NULL);
            INSERT INTO "MediaChapters" ("StoredFileId", "ChapterIndex", "StartMs", "EndMs", "Title")
            VALUES (984, 0, 0, 3600000, 'The Only One'), (985, 0, 0, 1800000, 'The First Half'), (985, 1, 1800000, 3600000, 'The Second Half');
            """);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        async Task<string> Page(string path) => WebUtility.HtmlDecode((await DownloadsPageTests.GetAsync(app, path, member)).Body);
        static string Head(string page) => page[..page.IndexOf("<section class=\"take", StringComparison.Ordinal)];

        var play = await Page("/title/603");
        Assert.Contains("href=\"/listen?file=84\"", Head(play));
        Assert.DoesNotContain("The Only One", play);           // in one piece: nothing to choose
        var book = await Page("/title/604");
        Assert.Contains("href=\"/reader/86\"", Head(book));      // nothing begun: the text first, as before
        Assert.Contains("The Second Half", book);

        await db.ExecAsync("""INSERT INTO "ListeningProgress" ("ProfileId", "WorkId", "WorkEditionId", "PositionMs", "UpdatedAt") SELECT "Id", 604, 14, 1900000, now() FROM "Profiles" """);
        foreach (var tab in new[] { "/title/604", "/title/604?tab=like" })
        {
            var begun = await Page(tab);
            Assert.True(begun.IndexOf("href=\"/listen?file=85\"", StringComparison.Ordinal) is >= 0 and var listen && listen < begun.IndexOf("href=\"/reader/86\"", StringComparison.Ordinal), tab);
        }

        // two recordings begun: the one heard last leads in the head, among the cards and with its chapters
        await db.ExecAsync("""
            INSERT INTO "WorkEditions" ("Id", "WorkId", "LanguageCode", "EditionFormatId", "Name") VALUES (16, 604, 'de', 3, 'Another Reading');
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (16, 604, 16);
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (87, 604, 16, 2);
            INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "DurationMs") VALUES (987, 1, 'other.m4b', 4, now(), 87, now(), 3600000);
            INSERT INTO "MediaChapters" ("StoredFileId", "ChapterIndex", "StartMs", "EndMs", "Title") VALUES (987, 0, 0, 1800000, 'Another Beginning'), (987, 1, 1800000, 3600000, 'Another End');
            INSERT INTO "ListeningProgress" ("ProfileId", "WorkId", "WorkEditionId", "PositionMs", "UpdatedAt") SELECT "Id", 604, 16, 60000, now() + interval '1 minute' FROM "Profiles";
            """);
        var last = await Page("/title/604");
        Assert.Contains("href=\"/listen?file=87\"", Head(last));
        Assert.DoesNotContain("href=\"/listen?file=85\"", Head(last));
        var cards = last[Head(last).Length..];
        Assert.True(cards.IndexOf("href=\"/listen?file=87\"", StringComparison.Ordinal) < cards.IndexOf("href=\"/listen?file=85\"", StringComparison.Ordinal));
        Assert.Contains("Another End", last);
        Assert.DoesNotContain("The Second Half", last);
        await app.StopAsync();
    }

    [Fact]
    public async Task ABookWithEditionsLetsThePersonChooseAndThePlayerAndReaderHaveAFriendlyPlace()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed + """
            UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Playback';
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (603, 3, 'A Made-Up Book');
            INSERT INTO "WorkEditions" ("Id", "WorkId", "LanguageCode", "EditionFormatId", "Publisher", "ReleaseYear") VALUES (13, 603, 'de', 2, 'Example Press', 2018), (14, 603, 'en', 3, NULL, 2019);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (13, 603, 13);
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (84, 603, 13, NULL, 3);
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") VALUES (1, 'b.epub', 4, now(), 84, now());
            """);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        var book = WebUtility.HtmlDecode((await DownloadsPageTests.GetAsync(app, "/title/603", member)).Body);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(book, "<section class=\"take").Count);
        Assert.Contains("href=\"/reader/84\"", book);
        Assert.Contains("class=\"take gone\"", book);          // the other one is not here: its key asks for it
        Assert.Contains("href=\"/title/603/book-request?want=audiobook\"", book);
        var (askedStatus, asked) = await DownloadsPageTests.GetAsync(app, "/title/603/book-request?want=audiobook", member);
        Assert.Equal(HttpStatusCode.OK, askedStatus);
        Assert.Contains("value=\"both\"", asked);              // e-book, audiobook or both
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/title/502/book-request", member)).Status);
        Assert.Contains("Example Press · 2018", book);

        // where the player and the reader are to stand: a page that says so and leads back to the title
        foreach (var (path, words, back) in new[] { ("/Read/84", "Hier öffnet sich das Buch", "/title/603") })
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Contains(words, WebUtility.HtmlDecode(body));
            Assert.Contains("href=\"" + back + "\"", body);
        }
        // the old player's address leads to where the file is now
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/Player/999999", member)).Status);
        // a title this person may not see is not named there
        await db.ExecAsync("""
            INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked")
            SELECT profile."ProfileId", 3, TRUE FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" WHERE account."Username" = 'ulrich'
            """);
        Assert.DoesNotContain("A Made-Up Book", (await DownloadsPageTests.GetAsync(app, "/Read/84", member)).Body);
        await app.StopAsync();
    }

    [Fact]
    public async Task ThePeopleOfATitleLeadToTheirPageAndTheAniListEntryHasTheFieldsOfThePersonsOwnEditor()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed + """
            UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('AniList', 'DiscoverCache', 'LocalDiscovery');
            UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'tmdb_movie';
            INSERT INTO "People" ("Id", "Name") VALUES (1, 'Ada Made-Up'), (2, 'Ben Made-Up'), (3, 'Cleo Made-Up');
            INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position", "Credit") VALUES (502, 1, 1, 1, 'The Keeper'), (502, 2, 3, 1, NULL), (502, 3, 5, 1, NULL);
            INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (502, 'anilist', '4711');
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace", "ImageUrl") VALUES (504, 1, 'A Made-Up Neighbour', 'tmdb_movie', 'https://images.example.com/504.jpg');
            INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (504, 'tmdb_movie', '504');
            """);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        async Task<string> Page(string path) => WebUtility.HtmlDecode((await DownloadsPageTests.GetAsync(app, path, member)).Body);

        var people = await Page("/title/502?tab=people");
        Assert.Contains("href=\"/person/1?from=%2Ftitle%2F502", people);       // with the way back to the tab
        Assert.Contains("The Keeper", people);
        var person = await Page("/person/1");
        Assert.Contains("Ada Made-Up", person);
        Assert.Contains("href=\"/title/502\"", person);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/person/999", member)).Status);
        // the covers are as large as the person set them on Discover, on a person's page and among the similar titles
        await DownloadsPageTests.PostAsync(app, "/media-size", member, ("zoom", "73"));
        Assert.Contains("sized pt-7 po-3", await Page("/person/1"));
        Assert.Contains("sized pt-7 po-3", await Page("/title-similar/502"));

        // without an account one invitation; with one the fields of AniList's own editor in the person's scale, categories and lists
        Assert.Contains("automatisch auf deiner Liste", await Page("/title/502?tab=anilist"));
        await db.ExecAsync("""
            INSERT INTO "AniListConnections" ("ProfileId", "ViewerId", "ViewerName", "ProtectedToken", "Options")
            SELECT profile."ProfileId", 1, 'made-up', '\\x00', '{"ScoreFormat": "POINT_10_DECIMAL", "Anime": {"Categories": ["Made-up Story", "Made-up Look"], "Lists": ["A Made-Up List"]}, "Manga": {"Categories": [], "Lists": []}}'
            FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" WHERE account."Username" = 'ulrich';
            """);
        Assert.Contains("name=\"status\" value=\"PLANNING\"", await Page("/title/502?tab=anilist"));
        await db.ExecAsync("""
            INSERT INTO "AniListEntries" ("ProfileId", "MediaId", "ListEntryId", "IsManga", "Title", "Status", "Progress", "Score", "TotalCount", "RemoteUpdatedAt", "Fields") SELECT "ProfileId", 4711, 1, FALSE, 'A Made-Up Film', 'CURRENT', 0, 85, 1, now(),
                '{"Started": "2026-01-02", "Finished": "2026", "Repeats": 0, "Notes": "A made-up note", "IsPrivate": false, "Scores": {"Made-up Story": 8, "Made-up Look": 9}, "Lists": ["A Made-Up List"]}' FROM "AniListConnections";
            """);
        var entry = await Page("/title/502?tab=anilist");
        Assert.Matches("name=\"score\"[^>]*value=\"8,5\"", entry);
        Assert.Matches("name=\"score1\"[^>]*value=\"9\"", entry);
        Assert.Matches("name=\"started\"[^>]*value=\"2026-01-02\"", entry);
        Assert.Matches("name=\"finished\"[^>]*value=\"\"", entry);        // a year alone is no day
        Assert.Contains("A made-up note", entry);
        Assert.Contains("A Made-Up List", entry);
        // the sign-in here cannot be read, so AniList refuses: nothing changes and nothing is there to take back; a wrong value is refused before
        await DownloadsPageTests.PostAsync(app, TitleAniListPage.Door(502), member, [("score0", "6")]);
        Assert.DoesNotContain("Letzte Änderung zurücknehmen", await Page("/title/502?tab=anilist"));
        Assert.Equal(HttpStatusCode.BadRequest, (await DownloadsPageTests.PostAsync(app, TitleAniListPage.Door(502), member, [("score", "11")])).Status);
        Assert.Matches("name=\"score\"[^>]*value=\"8,5\"", await Page("/title/502?tab=anilist"));
        await app.StopAsync();
    }
}
