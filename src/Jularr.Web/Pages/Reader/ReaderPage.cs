using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Reading;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.Public.Localization.V1;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Instance.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Data.User.Reading.V1;
using Jularr.Backend.Data.User.Speech.V1;
using Jularr.Backend.Data.User.Translation.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.Public.Localization.V1;
using Jularr.Backend.Service.User.Instance.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Reading.V1;
using Jularr.Backend.Service.User.Speech.V1;
using Jularr.Backend.Service.User.Translation.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The page of a book, a comic or a manga: the whole window is the book, and what one can choose lies in panels over it. The server writes the chapter and everything around it; the program (<c>Modules/Reader</c>, built by the old host) lays it out as
/// pages, turns them and saves the place, and finds what it needs by the <c>data-</c> attributes and the classes <c>reader__…</c>. Another chapter is this page again with another <c>s</c>; the program puts it in place without a new page.
/// A PDF whose original pages are to be seen still opens in the old reader.
/// </summary>
// the mapped account and the capabilities, the file, its book, the chapter with its marks, the contents, the person's settings, voices and languages
[Page(Path, Permissions.Session), Budget(Calls = 16, Trips = 32)]
public sealed class ReaderPage(BaseSessionBridge bridge, ReadReadingSourceV1 readSource, OpenReadingV1 open, ReadReadingSectionV1 readSection, ReadReadingTocV1 readToc, ReadReadingSectionOffsetsV1 readOffsets,
    ReadReadingBookmarksV1 readBookmarks, ReadReadingAnnotationsV1 readNotes, ReadReadingSectionAnnotationsV1 readMarks, SearchReadingV1 search, ReadWorkUnitsV1 readUnits, ReadReadingPositionV1 readPosition, ReadReaderSettingsV1 readSettings,
    ReadInstanceCapabilitiesV1 readCapabilities, ReadUiLocalesV1 readLocales, ReadLocalTranslationAvailabilityV1 readTranslation, ReadAuthenticationV1 readAccount, ReadSpeechPreferencesV1 readSpeech, IClientFiles? files = null) : JularrPage(bridge)
{
    public const string Path = "/reader/{mediaAssetId:long}";
    internal const string Program = "Modules/Reader/book.entry.ts";

    private ReaderView? _view;
    private string? _title, _status;

    public static string AddressOf(long asset, int? section = null) =>
        "/reader/" + asset.ToString(CultureInfo.InvariantCulture) + (section is { } at ? "?s=" + at.ToString(CultureInfo.InvariantCulture) : "");

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("mediaAssetId"), out var id)) { c.Fail(Error.NotFound("media_not_found", "No such file.")); return; }
        await Loading(c, async () =>
        {
            try
            {
                var asset = new ReadingAssetParametersV1(id);
                var source = await readSource.ExecuteAsync<ReadingSourceV1>(asset, c.Ct);
                _title = source.Title;
                if (files is null) { _status = "reader.off"; return; }
                // its original pages: by choice, or where the reading text of the PDF is not good enough
                var wanted = c.Query("view") == "smart" ? ReadingView.Smart : source.ReadingViewTypeId;
                if (source.HasPdf && wanted is ReadingView.Original or ReadingView.SmartPages) { c.Redirect(Original(id)); return; }
                var book = await open.ExecuteAsync<ReadingDocumentV1>(asset, default, c.Ct);
                if (source.HasPdf && book is { ReadingFormatTypeId: ReadingFormatType.Pdf, IsRecommended: false } && wanted != ReadingView.Smart) { c.Redirect(Original(id)); return; }
                _view = new ReaderView(id, files)
                {
                    Source = source, Book = book,
                    Bookmarks = [.. await readBookmarks.ExecuteAsync<BaseDataList<ReadingBookmarkV1>>(asset, c.Ct)],
                    Page = c.QueryInt("p"),
                    Text = book.ReadingFormatTypeId == ReadingFormatType.Comic ? null : await TextAsync(c, id, source, book),
                };
                if (_view.Text is null) await ComicAsync(c, _view);
            }
            catch (KeyNotFoundException) { c.Fail(Error.NotFound("media_not_found", "No such file.")); }
            catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
            catch (SecurityException) { _status = "reader.off"; }
            catch (ServiceUnavailableException e)
            {
                // a PDF without text it could show opens as its pages; every other book says what is the matter
                if (e.Code is "reading_pdf_without_text" or "reading_invalid_file" or "reading_pdf_recognizing" or "reading_pdf_unfit") c.Redirect(Original(id)); else _status = e.Code == "reading_drm" ? "reader.drm" : "reader.away";
            }
        });
    }

    // A picture book has no text to search or mark: its contents are what the file names, and the other volumes of the series.
    private async Task ComicAsync(PageContext c, ReaderView view)
    {
        view.Chapters = [.. await readToc.ExecuteAsync<BaseDataList<ReadingTocEntryV1>>(new ReadingDocumentParametersV1(view.Book.DocumentId), c.Ct)];
        view.Volumes = [.. (await readUnits.ExecuteAsync<BaseDataList<WorkUnitItemV1>>(new WorkParametersV1(view.Source.WorkId), c.Ct))
            .Where(unit => unit.WorkUnitTypeId == WorkUnitType.Volume && unit.MediaAssetId is not null && unit.MediaAssetTypeId is MediaAssetType.Ebook or MediaAssetType.Comic)];
    }

    private async Task<ReaderText> TextAsync(PageContext c, long id, ReadingSourceV1 source, ReadingDocumentV1 book)
    {
        var document = new ReadingDocumentParametersV1(book.DocumentId);
        var asked = c.QueryInt("s");
        int? block = null;
        // reached from a page of the original: the text opens where that page starts
        if (asked is null && source.HasPdf && c.QueryInt("pg") is >= 1 and { } page)
        {
            try
            {
                var place = await readPosition.ExecuteAsync<ReadingPositionV1>(new ReadingPositionParametersV1(id, page), c.Ct);
                (asked, block) = (place.SectionIndex, place.Block);
            }
            catch (KeyNotFoundException) { }
        }

        // without a chapter in the address: where the person stopped ("s3/b17")
        var saved = book.Locator is { Length: > 1 } at && at[0] == 's' && int.TryParse(at[1..].Split('/')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var stopped) ? stopped : 0;
        var index = Math.Clamp(asked ?? saved, 0, Math.Max(0, book.SectionCount - 1));
        var query = c.Query("q")?.Trim() is { Length: > 1 and <= 100 } words ? words : null;
        var can = await readCapabilities.ExecuteAsync<InstanceCapabilitiesDetailsV1>(new ReadInstanceCapabilitiesParametersV1(), c.Ct);
        var profile = (await readAccount.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct)).ProfileId ?? throw new UnauthorizedAccessException("No profile.");
        LocalTranslationAvailabilityV1? translation = null;
        IReadOnlyList<string> languages = [];
        if (can.Modules.Contains("Translation", StringComparer.Ordinal))
        {
            languages = [.. (await readLocales.ExecuteAsync<BaseDataList<UiLocaleDetailsV1>>(new ReadUiLocalesParametersV1(), c.Ct)).Select(locale => CultureInfo.GetCultureInfo(locale.Locale).TwoLetterISOLanguageName).Distinct(StringComparer.Ordinal)];
            try { translation = await readTranslation.ExecuteAsync<LocalTranslationAvailabilityV1>(new LocalTranslationAvailabilityParametersV1(), c.Ct); }
            catch (ServiceUnavailableException) { }
        }

        return new ReaderText
        {
            Section = await readSection.ExecuteAsync<ReadingSectionV1>(new ReadingSectionParametersV1(book.DocumentId, index), c.Ct),
            Contents = [.. await readToc.ExecuteAsync<BaseDataList<ReadingTocEntryV1>>(document, c.Ct)],
            Offsets = [.. await readOffsets.ExecuteAsync<BaseDataList<ReadingSectionOffsetV1>>(document, c.Ct)],
            Marks = [.. await readMarks.ExecuteAsync<BaseDataList<ReadingAnnotationV1>>(new ReadingSectionAnnotationsParametersV1(id, index), c.Ct)],
            Notes = await NotesAsync(id, c.Ct),
            Settings = await readSettings.ExecuteAsync<ReaderSettingsV1>(new ReaderSettingsParametersV1(), c.Ct),
            Profile = profile, Speech = await readSpeech.ExecuteAsync<SpeechPreferencesV1>(new ReadProfileParametersV1(profile), c.Ct),
            Translation = translation, Languages = languages, InBrowser = can.Modules.Contains("TranslationBrowser", StringComparer.Ordinal), StartBlock = block, Query = query,
            Hits = query is null ? null : [.. await search.ExecuteAsync<BaseDataList<ReadingSearchHitV1>>(new ReadingSearchParametersV1(book.DocumentId, query), c.Ct)],
        };
    }

    // The service gives them by the hundred; the panel shows all of a book.
    private async Task<IReadOnlyList<ReadingAnnotationV1>> NotesAsync(long id, CancellationToken ct)
    {
        List<ReadingAnnotationV1> notes = [];
        for (var page = 1; ; page++)
        {
            var part = await readNotes.ExecuteAsync<PageResult<ReadingAnnotationV1>>(new ReadingAnnotationsParametersV1(id, page, 100), ct);
            notes.AddRange(part.Items);
            if (part.Items.Count < 100) return notes;
        }
    }

    internal static string Original(long asset) => "/Read/" + asset.ToString(CultureInfo.InvariantCulture) + "?view=original";

    public override void Define(PageBody page)
    {
        if (_title is { } title) page.TitleOf(title); else page.Title("title.title");
        if (_view is not { } view) { page.Add(new EmptyState(Ic.Book, _status ?? "reader.away", (_status ?? "reader.away") + "_text", MyLibraryPage.Path, "player_place.library", Ic.Left)); return; }
        page.Alone(null);
        page.Add(view);
    }
}

/// <summary>What a book of text has beyond its pages: the chapter that is open, the contents, the person's marks, settings and voice, and the languages it can be read in.</summary>
internal sealed class ReaderText
{
    public required ReadingSectionV1 Section { get; init; }
    public required IReadOnlyList<ReadingTocEntryV1> Contents { get; init; }
    public required IReadOnlyList<ReadingSectionOffsetV1> Offsets { get; init; }
    public required IReadOnlyList<ReadingAnnotationV1> Marks { get; init; }
    public required IReadOnlyList<ReadingAnnotationV1> Notes { get; init; }
    public required ReaderSettingsV1 Settings { get; init; }
    public required long Profile { get; init; }
    public required SpeechPreferencesV1 Speech { get; init; }
    public required IReadOnlyList<string> Languages { get; init; }

    /// <summary>What translates now; null where nothing does.</summary>
    public LocalTranslationAvailabilityV1? Translation { get; init; }
    public bool InBrowser { get; init; }
    public int? StartBlock { get; init; }
    public string? Query { get; init; }
    public IReadOnlyList<ReadingSearchHitV1>? Hits { get; init; }
}
