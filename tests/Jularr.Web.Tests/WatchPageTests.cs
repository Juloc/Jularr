using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jularr.Web.Tests;

/// <summary>
/// What the page of the player (<c>/watch/{id}</c>) hands to its program, in the whole program: the program reads nothing but this markup.
/// </summary>
public sealed class WatchPageTests
{
    // a made-up series of one season with four episodes, each with its file; the second has two sounds, subtitles in and beside the file, chapters, an intro and thumbnails
    private const string Seed = """
        update "InstanceModules" set "IsEnabled" = true where "Key" in ('Library', 'Playback', 'Trickplay');
        insert into "Works" ("Id", "MediaTypeId", "CanonicalTitle") values (501, 2, 'Made-up Show');
        insert into "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") values (9000, 501, 1, 1);
        insert into "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title", "Overview")
        select 9000 + number, 501, 9000, 2, number, 'Chapter ' || number, 'Summary of episode ' || number from generate_series(1, 4) as number;
        insert into "WorkEditions" ("Id", "WorkId") values (501, 501);
        insert into "WorkVersions" ("Id", "WorkId", "WorkEditionId") values (501, 501, 501);
        insert into "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") select 70 + number, 501, 501, 9000 + number, 1 from generate_series(1, 4) as number;
        insert into "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") overriding system value values (1, 'media', 3, '/media', false);
        insert into "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") values (1, 'Series', 2, 1, 'Series');
        insert into "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "DurationMs") overriding system value
        select 70 + number, 1, 'made-up-' || number || '.mkv', 4, now(), 70 + number, now(), 1440000 from generate_series(1, 4) as number;
        insert into "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") overriding system value values (90, 1, 'made-up-2.de.forced.srt', 4, now(), 72, now());
        update "StoredFiles" set "TrickplayFrames" = 50, "TrickplayCheckedAt" = now() where "Id" = 72;
        insert into "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "Language", "Title", "Width", "Height", "Channels", "IsDefault", "IsForced") values
            (72, 0, 1, 'h264', null, null, 1920, 1080, null, true, false),
            (72, 1, 2, 'aac', 'jpn', null, null, null, 2, true, false),
            (72, 2, 2, 'aac', 'ger', 'Kommentar', null, null, 2, false, false),
            (72, 3, 3, 'subrip', 'eng', null, null, null, null, false, false);
        insert into "MediaChapters" ("StoredFileId", "ChapterIndex", "StartMs", "EndMs", "Title") values (72, 0, 0, 28000, 'Cold open'), (72, 1, 28000, 118000, 'Intro'), (72, 2, 118000, 1300000, null), (72, 3, 1300000, 1440000, 'Credits');
        insert into "MediaMarkers" ("StoredFileId", "MediaMarkerKindTypeId", "MediaMarkerSourceTypeId", "StartMs", "EndMs") values (72, 1, 1, 28000, 118000);
        """;

    [Fact]
    public async Task ThePlayerGetsTracksPreferencesChaptersEpisodesAndNeighboursOfItsFile()
    {
        await using var install = await Install.ExistingAsync();
        await install.Db.ExecAsync(Seed);
        // another sound than the file's first and subtitles out of the file need a converter; nothing is converted here
        await using var program = await install.StartAsync(null, settings: new Dictionary<string, string> { ["Media:FfmpegPath"] = "/bin/true" });
        var browser = await program.SignedInAsync("olivia", Install.OwnerPassword);
        using (var saved = await browser.ApiAsync(HttpMethod.Put, "/api/v1/playback/preferences",
            new { audioLanguage = "de", subtitleLanguage = "en", subtitleModeTypeId = 3, speed = 1.5m, autoplayNext = true, introSkipModeTypeId = 2, outroSkipModeTypeId = 2 }))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }

        var (status, _, html) = await browser.GetAsync("/watch/72");
        Assert.Equal(HttpStatusCode.OK, status);
        var page = WebUtility.HtmlDecode(html);
        // identity, never a file path
        Assert.Contains("data-start-url=\"/api/v1/playback/assets/72/sessions\"", page);
        Assert.Contains("data-trickplay-url=\"/api/v1/playback/assets/72/trickplay\"", page);
        Assert.DoesNotContain("made-up-2", page);

        // the chosen sound and subtitle, the remembered speed and autoplay
        Assert.Contains("data-preferred-speed=\"1.5\"", page);
        Assert.Contains("data-autoplay=\"true\"", page);
        var chosen = Regex.Matches(page, "<input[^>]*data-chosen=\"true\"[^>]*>").Select(match => match.Value).ToArray();
        Assert.Contains(chosen, input => input.Contains("data-setting=\"audio\"") && input.Contains("value=\"2\""));
        Assert.Contains(chosen, input => input.Contains("data-setting=\"subtitle\"") && input.Contains("value=\"s3\""));
        // both sounds with readable languages and the track's own title, the file beside the video as a subtitle too
        Assert.Matches("<input[^>]*value=\"1\"[^>]*data-setting=\"audio\"|<input[^>]*data-setting=\"audio\"[^>]*value=\"1\"", page);
        Assert.Contains("Kommentar · Stereo", page);
        Assert.Matches("<input[^>]*value=\"f90\"", page);
        Assert.Equal(4, Regex.Matches(page, "<input[^>]*data-setting=\"quality\"").Count);

        // the stretches to skip and a key for every chapter
        Assert.Contains("data-markers=\"[{\"kind\":\"Intro\",\"start\":28,\"end\":118}]\"", page);
        Assert.Contains("data-skip-intro=\"Button\"", page);
        Assert.Equal(4, Regex.Matches(page, "player__chapter\"[^>]*data-chapter=\"").Count);
        Assert.Contains("Cold open", page);

        // the episode's line and summary, the season's episodes in order with the one that plays marked, and the way to the neighbours
        Assert.Contains("Made-up Show", page);
        Assert.Contains("Summary of episode 2", page);
        var episodes = page[page.IndexOf("class=\"player__episodes\"", StringComparison.Ordinal)..];
        Assert.True(episodes.IndexOf("/watch/71", StringComparison.Ordinal) < episodes.IndexOf("/watch/73", StringComparison.Ordinal));
        Assert.True(episodes.IndexOf("/watch/73", StringComparison.Ordinal) < episodes.IndexOf("/watch/74", StringComparison.Ordinal));
        Assert.Contains("data-href=\"/watch/71\"", page);
        Assert.Contains("data-href=\"/watch/73\"", page);

        // the old player's address also leads a game, a book and music to their own places; a time it named goes along to the big player
        foreach (var (type, there) in new[] { (2, "/listen?file=74&t=12"), (3, "/reader/74"), (5, "/play/74") })
        {
            await install.Db.ExecAsync($"update \"MediaAssets\" set \"MediaAssetTypeId\" = {type} where \"Id\" = 74");
            Assert.Equal(there, (await browser.GetAsync("/Player/74?t=12")).Location);
        }
    }
}
