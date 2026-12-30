using System.Globalization;
using System.Text.Json;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Reading;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Reading.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The markup of the reader: the page of the book, a bar over it, the line of the progress under it, and the panels in which one chooses (<see cref="OverPanel"/>).
/// The bars have their own room above and below the book, so it never lies under one and nothing moves when they come: with the mouse at an edge of the window, or with a tap in the middle.
/// </summary>
internal sealed class ReaderView(long asset, IClientFiles files) : IComponent
{
    private const string ContentsId = "reader-contents", LookId = "reader-look", MoreId = "reader-more";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Attr Role = Attr.Data("role"), Turn = Attr.Data("turn"), Panel = Attr.Data("panel"), Colour = Attr.Data("color");
    private static readonly string[] Papers = ["#f7f3ec", "#ffffff", "#f4ecd8", "#3a3a3c", "#141414"];
    // calm colours for a bound book; the first one is the one it has had
    private static readonly string[] Covers = ["#84b6cb", "#7d8f6d", "#8c4f4a", "#3d4a66", "#b59a6e", "#4a4543"];
    private static readonly int[] Minutes = [0, 10, 15, 30, 45, 60];
    private static readonly decimal[] Rates = [0.75m, 1m, 1.25m, 1.5m, 1.75m, 2m];

    public required ReadingSourceV1 Source { get; init; }
    public required ReadingDocumentV1 Book { get; init; }
    public required IReadOnlyList<ReadingBookmarkV1> Bookmarks { get; init; }

    /// <summary>The chapter and what belongs to it; null for a book of pictures.</summary>
    public ReaderText? Text { get; init; }

    /// <summary>The picture asked for, from 0; else where the person stopped.</summary>
    public int? Page { get; init; }

    /// <summary>What a book of pictures names as its chapters, and the volumes of its series.</summary>
    public IReadOnlyList<ReadingTocEntryV1> Chapters { get; set; } = [];
    public IReadOnlyList<WorkUnitItemV1> Volumes { get; set; } = [];

    private IReadOnlyList<ReadingTocEntryV1> Contents => Text?.Contents ?? Chapters;

    private string Api => "/api/v1/reading/assets/" + N(asset);
    private string Document => "/api/v1/reading/documents/" + N(Book.DocumentId);
    private int Pictures => Math.Max(1, Book.SectionCount);
    private int Picture => Math.Clamp(Page ?? (Book.Locator is { Length: > 1 } at && at[0] == 'p' && int.TryParse(at.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var saved) ? saved : 0), 0, Pictures - 1);

    public void Write(ref Html h)
    {
        h.Use("c/Dock.css"); h.Use("c/Toast.css"); h.Use("reader.css"); h.Use("reader.js"); h.Use("kit.js");
        foreach (var sheet in files.Styles(ReaderPage.Program)) { h.Open(Tag.Link); h.Set(Attr.Rel, "stylesheet"); h.Set(Attr.Href, sheet); h.Close(Tag.Link); }
        h.Open(Tag.Main); h.Class("reader-main"u8); h.Set(Attr.Data("program"), files.Url(ReaderPage.Program));
        h.Open(Tag.Div); h.Class("reader"u8);
        h.Set(Attr.Data("progress-url"), Api + "/progress"); h.Set(Attr.Data("bookmarks-url"), Api + "/bookmarks"); h.Set(Attr.Data("bookmark-delete-label"), h.Plain("reader.remove"));
        h.Set(Attr.Data("animation-failed"), h.Plain("reader.book_failed"));
        if (Text is { } text) Prose(ref h, text); else Comic(ref h);
        Data(ref h, "chapters", JsonSerializer.Serialize(Starts(), Json)); Data(ref h, "lands-label", h.Plain("reader.page"));
        Top(ref h);
        Canvas(ref h);
        Foot(ref h);
        Panels(ref h);
        Marking(ref h);
        if (Text is not null) { Speaking(ref h); Picture1(ref h); }
        RightClick(ref h);
        // what the reader has to say stands where the kit's messages stand
        h.Open(Tag.Div); h.Class("toasts"u8);
        Undo(ref h);
        Notice(ref h, "bars-hint", "reader.bars_hint", false); Notice(ref h, "animation-error", "reader.book_failed", true); Notice(ref h, "save-error", "reader.save_failed", true);
        h.Open(Tag.P); h.Class("toast still"u8); h.Set(Role, "translation-status"); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden); h.Close(Tag.P);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Main);
    }

    // ---- what the program needs to know ----

    private void Prose(ref Html h, ReaderText text)
    {
        var section = text.Section;
        Data(ref h, "section", N(section.SectionIndex)); Data(ref h, "sections", N(Book.SectionCount)); Data(ref h, "document-revision", Book.Revision ?? ""); Data(ref h, "sections-url", Document + "/sections/");
        Data(ref h, "blocks", N(section.Blocks)); Data(ref h, "before", N(section.CharactersBefore)); Data(ref h, "characters", N(section.Characters)); Data(ref h, "total", N(section.TotalCharacters)); Data(ref h, "locator", Book.Locator ?? "");
        Data(ref h, "annotations-url", Api + "/annotations"); Data(ref h, "annotations", JsonSerializer.Serialize(text.Marks, Json)); Data(ref h, "note-label", h.Plain("reader.note"));
        Data(ref h, "query", text.Query ?? ""); Data(ref h, "page-label", h.Plain("reader.pages")); Data(ref h, "chapter-page-label", h.Plain("reader.pages")); Data(ref h, "one-page-label", h.Plain("reader.one_page")); Data(ref h, "figure-label", h.Plain("reader.figure"));
        Data(ref h, "offsets", string.Join(',', text.Offsets.Select(offset => N(offset.CharactersBefore))));
        Data(ref h, "settings-url", "/api/v1/reading/settings"); Data(ref h, "timer-left-label", h.Plain("reader.timer_left"));
        if (text.Settings is { IsSaved: true } saved)
            Data(ref h, "profile-settings", JsonSerializer.Serialize(new { font = saved.FontTypeId == ReaderFont.Sans ? "sans" : "serif", size = saved.Size, spacing = saved.LineSpacing, paragraph = saved.ParagraphSpacing, width = saved.TextWidth, hyphenation = saved.Hyphenation }, Json));
        if (Source.HasPdf)
        {
            // a picture only the original has is drawn from the PDF in its place and leads to its page there
            Data(ref h, "file-url", Api + "/file"); Data(ref h, "original-url", ReaderPage.Original(asset)); Data(ref h, "original-label", h.Plain("reader.original")); Data(ref h, "original-link", h.Plain("reader.original_pages"));
            Data(ref h, "original-alt", h.Plain("reader.original")); Data(ref h, "pdf-from", N(section.PageFrom)); Data(ref h, "view-url", Api + "/view");
            Data(ref h, "view-chosen", Source.ReadingViewTypeId switch { ReadingView.Smart => "smart", ReadingView.Original => "original", ReadingView.SmartPages => "smartpages", _ => "auto" });
            if (text.StartBlock is { } start) Data(ref h, "start-block", N(start));
        }

        var original = Book.Language ?? Book.OriginalLanguage ?? h.Texts.Language;
        Data(ref h, "speech-preferences", JsonSerializer.Serialize(text.Speech, Json)); Data(ref h, "speech-url", "/api/v1/profiles/" + N(text.Profile) + "/speech"); Data(ref h, "speech-original-language", original);
        foreach (var word in (ReadOnlySpan<string>)["start", "translation", "unavailable", "failed", "loading", "speaking", "paused", "pause", "resume"]) Data(ref h, "speech-" + word + "-label", h.Plain("reader.speech." + word));

        if (Offered(text, h.Texts.Language).Count == 0) return;
        var local = text.Translation!.Model;
        Data(ref h, "translation-engine", "gemma"); Data(ref h, "local-model", local ?? ""); Data(ref h, "codex-model", text.Translation.Codex ?? ""); Data(ref h, "language", Book.Language ?? Book.OriginalLanguage ?? "");
        Data(ref h, "reading-language", Chosen(text, h.Texts.Language)); Data(ref h, "language-url", Api + "/language"); Data(ref h, "local-translation-url", Document + "/sections/" + N(section.SectionIndex) + "/local-translations/");
        Data(ref h, "translating-label", h.Plain("reader.translating")); Data(ref h, "language-saving-label", h.Plain("reader.language_saving")); Data(ref h, "translation-failed-label", h.Plain("reader.translation_failed"));
        Data(ref h, "provider-original-label", h.Plain("reader.by_nobody")); Data(ref h, "provider-local-label", h.Plain(local is null ? "reader.by_account" : "reader.by_server"));
        if (text.InBrowser) { Data(ref h, "browser-translation", "true"); Data(ref h, "route-url", "/api/v1/translation/routes/"); Data(ref h, "browser-unsupported-label", h.Plain("reader.translation_failed")); }
    }

    // A page of a DjVu file is drawn when it is first shown, by the old reader's address; every other one lies ready.
    private string PictureAddress => Book.RendersPages ? "/Read/" + N(asset) + "?handler=Page&document=" + N(Book.DocumentId) + "&path=" : Document + "/resource?path=";

    private void Comic(ref Html h)
    {
        Data(ref h, "format", "comic"); Data(ref h, "pages", PictureAddress); Data(ref h, "page", N(Picture)); Data(ref h, "count", N(Pictures));
        Data(ref h, "direction", Book.IsRightToLeft ? "rtl" : "ltr"); Data(ref h, "page-label", h.Plain("reader.page"));
    }

    // Where the chapters begin: in a text also as a share of it, in a book of pictures as the page.
    private object[] Starts()
    {
        var before = Text?.Offsets.ToDictionary(offset => offset.SectionIndex, offset => offset.CharactersBefore);
        var total = Math.Max(1, Text?.Section.TotalCharacters ?? 1);
        return [.. Contents.Where(entry => entry.Level == 0).DistinctBy(entry => entry.SectionIndex).Take(500)
            .Select(entry => new { section = entry.SectionIndex, title = entry.Title, before = before is not null && before.TryGetValue(entry.SectionIndex, out var at) ? Math.Round((decimal)at / total, 4) : 0 })];
    }

    // ---- the bars ----

    private void Top(ref Html h)
    {
        h.Open(Tag.Header); h.Class("reader__top"u8);
        new OverTool("common.back", Ic.Left) { Href = TitlePage.AddressOf(Source.WorkId), Data = [("reader-back", "")] }.Write(ref h);
        h.Open(Tag.Div); h.Class("reader__heading grow"u8);
        h.Open(Tag.H1); h.Class("reader__title"u8); h.Text(Book.Title); h.Close(Tag.H1);
        if (Text?.Section.Title is { Length: > 0 } chapter && chapter != Book.Title) { h.Open(Tag.P); h.Class("reader__chapter"u8); h.Open(Tag.Span); h.Class("truncated__text"u8); h.Text(chapter); h.Close(Tag.Span); h.Close(Tag.P); }
        h.Close(Tag.Div);
        h.Close(Tag.Header);

        // the keys: in the bar above, on a narrow window a row of their own below
        h.Open(Tag.Nav); h.Class("reader__tools"u8); h.AttrT(Attr.AriaLabel, "reader.tools");
        // on the narrowest phones the plate takes a second row rather than pushing the words into one another
        h.Open(Tag.Div); h.Class("pill inline cluster"u8);
        new OverTool("reader.contents", Ic.List) { Opens = ContentsId }.Write(ref h);
        new OverTool("reader.look_of", Ic.Palette) { Opens = LookId }.Write(ref h);
        if (Text is not null) new OverTool("reader.speech", Ic.Headphones) { Pressed = false, Data = [("speech-toggle", "")] }.Write(ref h);
        if (Text is not null) new OverTool("reader.mark", Ic.Edit) { Pressed = false, Data = [("reader-select", "")] }.Write(ref h);
        new OverTool("reader.bookmark", Ic.BookmarkLine) { Pressed = false, Data = [("reader-bookmark", "")] }.Write(ref h);
        new OverTool("reader.fullscreen", Ic.Fullscreen) { Pressed = false, Data = [("reader-fullscreen", ""), ("wide", "")] }.Write(ref h);
        new OverTool("reader.pin", Ic.Pin) { Pressed = false, Data = [("reader-pin", ""), ("wide", "")] }.Write(ref h);
        new OverTool("reader.more", Ic.More) { Opens = MoreId }.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Nav);
    }

    // The line of the progress: the page one is on at its left, the number of pages at its right, the chapter before and after at its ends.
    private void Foot(ref Html h)
    {
        var section = Text?.Section;
        var value = section is null ? Picture + 1 : section.TotalCharacters <= 0 ? 0 : (int)Math.Clamp(section.CharactersBefore * 1000 / section.TotalCharacters, 0, 1000);
        h.Open(Tag.Footer); h.Class("reader__foot"u8);
        ChapterKey(ref h, "previous", "reader.chapter_before", Ic.SkipBack);
        h.Open(Tag.Span); h.Class("reader__count"u8); h.Set(Role, "line-at"); if (section is null) h.Text(N(value)); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("reader__line"u8); h.Set(Role, "seek");
        h.Open(Tag.Input); h.Class("rng"u8); PercentClass.Write(ref h, section is null ? Pictures == 1 ? 100 : (value - 1) * 100 / (Pictures - 1) : value / 10);
        h.Set(Attr.Type, "range"); h.Set(Attr.Min, section is null ? "1" : "0"); h.Set(Attr.Max, section is null ? N(Pictures) : "1000"); h.Set(Attr.Value, N(value)); h.AttrT(Attr.AriaLabel, "reader.seek"); h.Close(Tag.Input);
        h.Open(Tag.Div); h.Class("card reader__card"u8); h.Set(Role, "line-card"); h.Set(Attr.AriaHidden, "true"); h.Flag(Attr.Hidden); h.Open(Tag.B); h.Close(Tag.B); h.Open(Tag.Br); h.Open(Tag.Span); h.Class("muted"u8); h.Close(Tag.Span); h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("reader__count"u8); h.Set(Role, "line-of"); if (section is null) h.Text(N(Pictures)); h.Close(Tag.Span);
        ChapterKey(ref h, "next", "reader.chapter_after", Ic.SkipNext);
        h.Close(Tag.Footer);
    }

    // Without a chapter on that side the key keeps its room, so the line never moves.
    private void ChapterKey(ref Html h, string side, string text, string icon)
    {
        var there = Text is { } prose
            ? side == "previous" ? prose.Section.SectionIndex > 0 : prose.Section.SectionIndex + 1 < Book.SectionCount
            : Contents.Count > 0;
        new OverKey(text, icon) { Data = there ? [("chapter-key", side)] : [("chapter-key", side), ("off", "")] }.Write(ref h);
    }

    // ---- the page of the book ----

    private void Canvas(ref Html h)
    {
        h.Open(Tag.Div); h.Class("reader__canvas"u8); h.Set(Attr.Tabindex, "0"); h.Set(Attr.Role, "region"); h.Set(Attr.AriaLabel, Book.Title);
        h.Open(Tag.Div); h.Class("reader__paper"u8);
        if (Text is { } text)
        {
            var at = text.Section.SectionIndex;
            h.Open(Tag.Div); h.Class("reader__content"u8); h.Set(Role, "content"); if (Book.Language is { } language) h.Set(Attr.Lang, language);
            if (at > 0) Edge(ref h, "previous", "reader.chapter_before", ReaderPage.AddressOf(asset, at - 1) + "&f=1");
            BookText.Write(ref h, text.Section.Html);
            if (at + 1 < Book.SectionCount) Edge(ref h, "next", "reader.chapter_after", ReaderPage.AddressOf(asset, at + 1) + "&f=0");
            h.Close(Tag.Div);
        }
        else
        {
            h.Open(Tag.Div); h.Class("reader__content reader__images"u8); h.Set(Role, "stage");
            h.Open(Tag.Img); h.Set(Attr.Src, PictureAddress + Uri.EscapeDataString(":page/" + Picture.ToString("D5", CultureInfo.InvariantCulture))); h.Set(Attr.Alt, h.Plain("reader.page") + " " + N(Picture + 1)); h.Close(Tag.Img);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        // a turn past the last page of a chapter goes to the next one, past the first to the end of the one before
        if (Text is { Section.SectionIndex: var open })
        {
            if (open > 0) Way(ref h, "previous", ReaderPage.AddressOf(asset, open - 1) + "&f=1");
            if (open + 1 < Book.SectionCount) Way(ref h, "next", ReaderPage.AddressOf(asset, open + 1) + "&f=0");
        }
        Turned(ref h);
        h.Open(Tag.Div); h.Class("reader__turns"u8); h.Set(Role, "turn-tools"); h.AttrT(Attr.AriaLabel, "reader.turn"); h.Set(Attr.Role, "group");
        TurnKey(ref h, "-1", "reader.page_before", Ic.Left); TurnKey(ref h, "1", "reader.page_after", Ic.Right);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void TurnKey(ref Html h, string delta, string text, string icon) => new OverKey(text, icon) { Data = [("turn", delta)] }.Write(ref h);

    private static void Way(ref Html h, string role, string href) { h.Open(Tag.A); h.Set(Role, role); h.Set(Attr.Href, href); h.Flag(Attr.Hidden); h.Close(Tag.A); }

    // The way to the chapter before and after, above and below a text one scrolls.
    private static void Edge(ref Html h, string edge, string text, string href)
    {
        h.Open(Tag.A); h.Class("reader__chapter-edge"u8); h.Set(Attr.Data("chapter-edge"), edge); h.Set(Attr.Href, href); h.T(text); h.Close(Tag.A);
    }

    // The open book with leaves that turn; the program fills it.
    private static void Turned(ref Html h)
    {
        h.Open(Tag.Div); h.Class("reader-book"u8); h.Set(Attr.AriaHidden, "true"); h.Flag(Attr.Hidden);
        h.Open(Tag.Div); h.Class("reader-book__camera"u8);
        h.Open(Tag.Div); h.Class("reader-book__body"u8);
        Piece(ref h, "solid", "solid");
        foreach (var side in (ReadOnlySpan<string>)["left", "right"])
        {
            h.Open(Tag.Div); h.Class("reader-book__half"); h.Class("reader-book__half--" + side);
            h.Open(Tag.Div); h.Class("reader-book__sheet"u8); h.Set(Attr.Data("book-sheet"), side);
            h.Open(Tag.Div); h.Class("reader-book__print"u8); h.Set(Attr.Data("book-page"), side); h.Close(Tag.Div);
            h.Close(Tag.Div); h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("reader-book__body reader-book__body--overlay"u8); h.Set(Attr.Data("book-leaves"), "");
        h.Open(Tag.Div); h.Class("reader-book__gutter"u8); h.Close(Tag.Div);
        h.Open(Tag.Template); h.Set(Attr.Data("book-leaf-template"), "");
        h.Open(Tag.Div); h.Class("reader-book__turn"u8); h.Set(Attr.Data("book-turn"), "");
        h.Open(Tag.Div); h.Class("reader-book__fold-surface"u8);
        Piece(ref h, "fold-front", "front");
        h.Open(Tag.Div); h.Class("reader-book__fold-back"u8); h.Set(Attr.Data("book-back"), ""); Piece(ref h, "back-print", "back-print"); h.Close(Tag.Div);
        Piece(ref h, "curl", "curl"); Piece(ref h, "fold-shadow", "fold-shadow"); Piece(ref h, "fold-light", "fold-light");
        h.Close(Tag.Div); h.Close(Tag.Div); h.Close(Tag.Template);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);

        static void Piece(ref Html h, string name, string data) { h.Open(Tag.Div); h.Class("reader-book__" + name); h.Set(Attr.Data("book-" + data), ""); h.Close(Tag.Div); }
    }

    // ---- the contents: chapters, bookmarks and notes, one tab each ----

    private void ContentsPanel(ref Html h)
    {
        var texts = h.Texts;
        List<IComponent> body = [];
        var tabs = new List<(string Pane, string Key, Compose Body)>();
        if (Text is not null || Chapters.Count > 0) tabs.Add(("chapters", "reader.chapters", new Compose(ChapterList)));
        else if (Volumes.Count > 1) tabs.Add(("chapters", "reader.volumes", new Compose(ChapterList)));
        tabs.Add(("bookmarks", "reader.bookmarks", new Compose(Places)));
        if (Text is not null) tabs.Add(("notes", "reader.notes", new Compose(Notes)));
        if (tabs.Count > 1) body.Add(new SegmentPost("reader-tab", "reader.contents", null, [.. tabs.Select((tab, index) => new SegmentKey(tab.Pane, MediaCards.Plain(texts, tab.Key), On: index == 0))]));
        body.AddRange(tabs.Select((tab, index) => new Compose((ref Html w) =>
        {
            w.Open(Tag.Div); w.Class("reader__pane"u8); w.Set(Attr.Data("pane"), tab.Pane); if (index > 0) w.Flag(Attr.Hidden);
            tab.Body.Write(ref w);
            w.Close(Tag.Div);
        })));
        // the search, the tabs and the list have the kit's room between them
        new OverPanel(ContentsId, "reader.contents", new Compose((ref Html w) =>
        {
            w.Open(Tag.Div); w.Class("stack"u8);
            if (Text is not null) Search(ref w);
            foreach (var part in body) part.Write(ref w);
            w.Close(Tag.Div);
        })) { Data = [("panel", "contents")] }.Write(ref h);
    }

    private void ChapterList(ref Html h)
    {
        if (Text?.Hits is { } hits)
        {
            new OverGroup("reader.hits").Write(ref h);
            if (hits.Count == 0) Hint(ref h, "reader.hits_none");
            foreach (var hit in hits) Hit(ref h, hit);
            new OverGroup("reader.chapters").Write(ref h);
        }

        // of several entries for one chapter the first is the place one is at
        var open = Text?.Section.SectionIndex;
        var here = Contents.FirstOrDefault(entry => entry.SectionIndex == open);
        // read is everything before the furthest place one has been
        var reached = Math.Max(open ?? Picture, Book.Locator is { Length: > 1 } at && at[0] == 's' && int.TryParse(at[1..].Split('/')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var stopped) ? stopped : 0);
        foreach (var entry in Contents)
        {
            var current = entry == here;
            h.Open(Tag.A); h.Class("over-line reader__chapter-line"u8); h.Set(Attr.Href, Text is null ? "?p=" + N(entry.SectionIndex) : ReaderPage.AddressOf(asset, entry.SectionIndex) + (entry.Anchor is null ? "&f=0" : "#" + Uri.EscapeDataString(entry.Anchor)));
            Data(ref h, "chapter", N(entry.SectionIndex)); if (entry.Level > 0) Data(ref h, "level", N(Math.Min(entry.Level, 3))); if (current) h.Set(Attr.AriaCurrent, "true");
            h.Open(Tag.Span); h.Class("reader__tick"u8); if (!current && entry.SectionIndex < reached) Icon.Write(ref h, Ic.Check); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("over-name"u8); h.Text(entry.Title);
            if (current && Text is not null) { h.Open(Tag.Span); h.Class("reader__done"u8); h.Set(Role, "chapter-done"); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("over-value"u8); Data(ref h, "first-page", N(entry.SectionIndex)); if (Text is null) h.Text(N(entry.SectionIndex + 1)); h.Close(Tag.Span);
            h.Close(Tag.A);
        }

        if (Text is not null && Contents.Count == 0) Hint(ref h, "reader.chapters_none");
        if (Volumes.Count <= 1) return;
        if (Contents.Count > 0) new OverGroup("reader.volumes").Write(ref h);
        foreach (var volume in Volumes)
            new OverAct("reader.volumes") { Text = MediaCards.UnitText(h.Texts, WorkUnitType.Volume, volume.Number, null), Href = ReaderPage.AddressOf(volume.MediaAssetId!.Value), Current = volume.MediaAssetId == asset }.Write(ref h);
    }

    private void Search(ref Html h)
    {
        h.Open(Tag.Form); h.Class("reader__search"u8); h.Set(Attr.Method, "get"); h.Set(Attr.Action, ReaderPage.AddressOf(asset)); h.Set(Attr.Role, "search");
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, "q"); h.Set(Attr.Value, Text!.Query ?? ""); h.Set(Attr.Maxlength, "100"); h.Set(Attr.Autocomplete, "off"); h.AttrT(Attr.Placeholder, "reader.search"); h.AttrT(Attr.AriaLabel, "reader.search"); h.Close(Tag.Input);
        h.Close(Tag.Form);
    }

    private void Hit(ref Html h, ReadingSearchHitV1 hit)
    {
        h.Open(Tag.A); h.Class("over-line reader__hit"u8); h.Set(Attr.Href, ReaderPage.AddressOf(asset, hit.SectionIndex) + "&q=" + Uri.EscapeDataString(Text!.Query!));
        h.Open(Tag.Span); h.Class("over-name"u8);
        h.Open(Tag.B); h.Text(hit.Title ?? MediaCards.Fill(h.Texts, "reader.chapter", hit.SectionIndex + 1)); h.Close(Tag.B); h.Open(Tag.Br);
        h.Open(Tag.Span); h.Class("muted"u8);
        var at = hit.Snippet.IndexOf(Text.Query!, StringComparison.OrdinalIgnoreCase);
        if (at < 0) h.Text(hit.Snippet);
        else { h.Text(hit.Snippet[(at <= 60 ? 0 : hit.Snippet.LastIndexOf(' ', at - 45) + 1)..at]); h.Open(Tag.B); h.Text(hit.Snippet.Substring(at, Text.Query!.Length)); h.Close(Tag.B); h.Text(hit.Snippet[(at + Text.Query.Length)..]); }
        h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(Tag.A);
    }

    // ---- the panels ----

    // A panel that a line of another one opens stands after it.
    private void Panels(ref Html h)
    {
        var texts = h.Texts;
        ContentsPanel(ref h);
        LookOf(ref h);
        More(ref h, Text);
        if (Text is not { } text) return;
        Language(ref h, text);
        var rates = Rates.Append(text.Speech.Rate).Distinct().Order().Select(rate => new OverPick(Rate(rate)) { Text = Times(texts, rate), Chosen = rate == text.Speech.Rate });
        new OverPanel("reader-speed", "reader.speech.rate", new OverPicks("Rate", "reader.speech.rate", [.. rates])) { Data = [("panel", "speech")] }.Write(ref h);
        new OverPanel("reader-voices", "reader.speech.voice", new OverRange("Volume", "reader.speech.volume", 0, 100, Math.Round(text.Speech.Volume * 100)) { Step = 5, Unit = " %" }, new Compose(Voices)).Write(ref h);
        new OverPanel("reader-timer", "reader.speech.timer", new OverPicks("Minutes", "reader.speech.timer", [.. Minutes.Select(minutes => new OverPick(N(minutes), minutes == 0 ? "reader.timer_off" : null)
            { Text = minutes == 0 ? null : MediaCards.Fill(texts, "reader.timer_minutes", minutes), Chosen = minutes == 0 })])) { Data = [("panel", "timer")] }.Write(ref h);
    }

    private static string Rate(decimal rate) => rate.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Times(TextSet texts, decimal rate) => Rate(rate).Replace(".", MediaCards.Plain(texts, "listen.js.decimal"), StringComparison.Ordinal) + "×";

    // what is rare
    private void More(ref Html h, ReaderText? text)
    {
        List<IComponent> lines = [];
        // on a narrow window these two keys stand here instead of in the row of keys
        lines.Add(new OverAct("reader.fullscreen") { IconName = Ic.Fullscreen, Pressed = false, Data = [("reader-fullscreen", ""), ("narrow", "")] });
        lines.Add(new OverAct("reader.pin") { IconName = Ic.Pin, Pressed = false, Data = [("reader-pin", ""), ("narrow", "")] });
        if (text is not null && Offered(text, h.Texts.Language).Count > 0) lines.Add(new OverOpens("reader-language", "reader.language") { IconName = Ic.Globe });
        if (Source.HasPdf) lines.Add(new OverAct("reader.original_pages") { IconName = Ic.Image, Href = ReaderPage.Original(asset) });
        if (Source.ReadingFormatTypeId == ReadingFormatType.Pdf) lines.Add(new OverAct("reader.save_epub") { IconName = Ic.Download, Href = Document + "/ebook", Download = true });
        foreach (var code in Book.TranslatedLanguages)
            lines.Add(new OverAct("reader.save_epub") { IconName = Ic.Download, Text = MediaCards.Fill(h.Texts, "reader.save_translated", TitleHead.Language(h.Texts, code)), Href = Document + "/ebook?language=" + Uri.EscapeDataString(code), Download = true });
        lines.Add(new OverAct("reader.to_title") { IconName = Ic.Info, Href = TitlePage.AddressOf(Source.WorkId) });
        new OverPanel(MoreId, "reader.more", [.. lines]).Write(ref h);
    }

    // How the page looks: first the way to turn, the size, the paper and the font; the rest is folded away. The script keeps every field true and saves what is chosen, so the values here are only the first ones.
    private void LookOf(ref Html h)
    {
        var prose = Text is not null;
        List<IComponent> lines = [new ChoiceTiles("Mode", "reader.mode", FormState.New(),
            [new Tile("book", "reader.look.book") { Icon = Ic.Book }, new Tile("flat", "reader.look.flat") { Icon = Ic.Copy }, new Tile("scroll", "reader.look.scroll") { Icon = Ic.Sort }], "book")];
        if (prose) lines.Add(new Compose(Size));
        lines.Add(new Compose((ref Html h) => Swatches(ref h, "Colour", "reader.colour", Papers, "")));
        lines.Add(new FormSegmented("Binding", "reader.binding", FormState.New(), [new Choice("soft", "reader.binding.soft"), new Choice("hard", "reader.binding.hard")], "soft"));
        lines.Add(new Compose((ref Html h) => Swatches(ref h, "Cover", "reader.cover", Covers, "cover")));
        if (prose) lines.Add(new FormSegmented("FontFamily", "reader.font", FormState.New(), [new Choice("serif", "reader.font.serif"), new Choice("sans", "reader.font.sans")], "serif"));
        lines.Add(new Compose((ref Html h) => { h.Open(Tag.P); h.Class("reader__hint muted"u8); h.Set(Role, "reader-settings-save-error"); h.Set(Attr.Role, "alert"); h.Flag(Attr.Hidden); h.T("reader.save_failed"); h.Close(Tag.P); }));
        lines.Add(Folded());
        new OverPanel(LookId, "reader.look_of", [.. lines]) { Data = [("panel", "settings")] }.Write(ref h);
    }

    private static void Size(ref Html h)
    {
        new OverStep("reader.size", "20 px", "reader.smaller", "reader.larger") { ValueData = [("size-value", "")], LessData = [("size-step", "-1")], MoreData = [("size-step", "1")] }.Write(ref h);
        h.Open(Tag.Input); h.Set(Attr.Type, "range"); h.Set(Attr.NameOf, "Size"); h.Set(Attr.Min, "14"); h.Set(Attr.Max, "40"); h.Set(Attr.Value, "20"); h.Flag(Attr.Hidden); h.Close(Tag.Input);
    }

    // A row of colours; the last dot is the own one, chosen with the browser's colour picker. The program paints the dots.
    private static void Swatches(ref Html h, string name, string key, string[] colours, string role)
    {
        h.Open(Tag.Div); h.Class("swatches"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, key); if (role.Length > 0) { h.Set(Role, role); h.Flag(Attr.Hidden); }
        for (var i = 0; i < colours.Length; i++)
        {
            h.Open(Tag.Label); h.Class("swatch-pick"u8); h.AttrT(Attr.Title, key + "." + N(i));
            h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, colours[i]); h.AttrT(Attr.AriaLabel, key + "." + N(i)); h.Close(Tag.Input);
            h.Open(Tag.Span); h.Class("swatch-dot swatch-cat"u8); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Open(Tag.Label); h.Class("swatch-pick"u8); h.AttrT(Attr.Title, key + ".own");
        h.Open(Tag.Input); h.Set(Attr.Type, "color"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, colours[0]); h.AttrT(Attr.AriaLabel, key + ".own"); h.Close(Tag.Input);
        h.Open(Tag.Span); h.Class("swatch-dot free"u8); Icon.Write(ref h, Ic.Palette); h.Close(Tag.Span);
        h.Close(Tag.Label);
        h.Close(Tag.Div);
    }

    private IComponent Folded()
    {
        var prose = Text is not null;
        List<IComponent> lines = [];
        if (prose) lines.AddRange([new OverRange("Spacing", "reader.spacing", 120, 220, 165) { Step = 5, Unit = " %" }, new OverRange("Paragraph", "reader.paragraph", 0, 200, 100) { Step = 10, Unit = " %" }, new OverRange("TextWidth", "reader.width", 40, 90, 68),
            new OverSwitch("Indent", "reader.indent", false), new OverSwitch("Hyphenation", "reader.hyphenation", true), new OverSwitch("Illustrations", "reader.illustrations", true),
            new OverGroup("reader.margins"), new OverRange("MarginTop", "reader.margin.top", 0, 20, 6) { Unit = " %" }, new OverRange("MarginBottom", "reader.margin.bottom", 0, 20, 6) { Unit = " %" },
            new OverRange("MarginOuter", "reader.margin.outer", 0, 20, 7) { Unit = " %" }, new OverRange("MarginInner", "reader.margin.inner", 0, 20, 8) { Unit = " %" }]);
        lines.AddRange([new OverGroup("reader.layout"), new OverPicks("Layout", "reader.layout", [new("auto", "reader.layout.auto"), new("single", "reader.layout.single"), new("spread", "reader.layout.spread")]),
            new OverGroup("reader.direction"), new OverPicks("Direction", "reader.direction", [new("ltr", "reader.direction.ltr"), new("rtl", "reader.direction.rtl")]),
            new OverGroup("reader.surface"), new OverPicks("Surface", "reader.surface", [new("paper", "reader.surface.paper"), new("clean", "reader.surface.clean")])]);
        if (prose) lines.Add(new Compose((ref Html h) =>
        {
            h.Open(Tag.P); h.Class("reader__hint muted"u8); h.Set(Role, "book-pages"); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden);
            foreach (var word in (ReadOnlySpan<string>)["calculating", "paused", "ready", "unavailable"]) Data(ref h, word + "-label", h.Plain("reader.counting." + word));
            h.Close(Tag.P);
        }));
        return new Compose((ref Html h) => new FoldRow("reader.look.more", [.. lines]) { Value = h.Plain(prose ? "reader.look.more_text" : "reader.look.more_pictures") }.Write(ref h));
    }

    private void Language(ref Html h, ReaderText text)
    {
        var offered = Offered(text, h.Texts.Language);
        if (offered.Count == 0) return;
        var chosen = Chosen(text, h.Texts.Language);
        var texts = h.Texts;
        new OverPanel("reader-language", "reader.language",
        [
            .. offered.Prepend("original").Select(code => new OverAct("reader.language_original") { Text = code == "original" ? null : TitleHead.Language(texts, code), Pressed = code == chosen, Data = [("language-choice", code)] }),
            new Compose((ref Html h) => { h.Open(Tag.P); h.Class("reader__hint muted"u8); h.Set(Attr.Data("translation-provider"), ""); h.Set(Attr.Role, "status"); h.Close(Tag.P); }),
            new Compose((ref Html h) => { if (text.Translation!.Model is not null) Retranslation(ref h, text.Section.SectionIndex); else Codex(ref h, text, chosen); }),
        ]) { Data = [("panel", "language")] }.Write(ref h);
    }

    // Translating again with another model (Retranslate.ts fills the models in when the panel opens; the services decide who may): the paragraph at the top, the chapter or the book.
    private void Retranslation(ref Html h, int section)
    {
        h.Open(Tag.Div); h.Set(Role, "retranslate"); h.Flag(Attr.Hidden);
        Data(ref h, "models-url", "/api/v1/translation/local/models"); Data(ref h, "model-class", "btn");
        Data(ref h, "codex-sections", N(Book.SectionCount)); Data(ref h, "codex-section", N(section)); Data(ref h, "codex-url", Document + "/sections/");
        foreach (var (name, key) in new[] { ("codex-chapter-label", "codex.progress"), ("codex-done-label", "codex.done"), ("codex-failed-label", "codex.failed"), ("paragraph-label", "again.paragraph_model"),
            ("done-label", "again.done"), ("book-label", "again.book_queued"), ("failed-label", "again.failed") })
            Data(ref h, name, h.Plain("reader." + key));
        new OverGroup("reader.again").Write(ref h);
        h.Open(Tag.Div); h.Class("form-actions"u8); h.Set(Role, "retranslate-models"); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "reader.again.model"); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("form-actions"u8);
        foreach (var (scope, key) in new[] { ("block", "reader.again.paragraph"), ("section", "reader.again.section"), ("book", "reader.again.book") }) Key(ref h, "retranslate", scope, key, false);
        Key(ref h, "retranslate-stop", "", "reader.codex.stop", true);
        h.Close(Tag.Div);
        h.Open(Tag.P); h.Class("reader__hint muted"u8); h.Set(Role, "retranslate-status"); h.Set(Attr.Role, "status"); h.Close(Tag.P);
        h.Close(Tag.Div);
    }

    // Without a local model a holder of the right translates a chapter with Codex by a press (CodexBar.ts shows the keys that fit); Codex never starts by itself.
    private void Codex(ref Html h, ReaderText text, string chosen)
    {
        if (text.Translation is not { } translation || (translation.Codex ?? translation.CodexProblem) is null) return;
        var source = (Book.Language ?? Book.OriginalLanguage ?? "").Split('-', '_')[0].ToLowerInvariant();
        var next = text.Section.SectionIndex + 1 < Book.SectionCount;
        var words = new Dictionary<string, string>();
        foreach (var (name, key) in CodexWords) words["reader.codex." + name] = h.Plain("reader.codex." + key);
        h.Open(Tag.Div); h.Set(Role, "codex"); Data(ref h, "texts", JsonSerializer.Serialize(words, Json)); Data(ref h, "problem", translation.CodexProblem ?? ""); Data(ref h, "has-next", next ? "true" : "false");
        if (chosen == "original" || chosen == source) h.Flag(Attr.Hidden);
        new OverGroup("reader.codex").Write(ref h);
        h.Open(Tag.P); h.Class("reader__hint muted"u8); h.Set(Role, "codex-text"); h.Set(Attr.Role, "status");
        h.T("reader.codex." + translation.CodexProblem switch { "limit" => "limit", "unavailable" => "unavailable", _ => "idle" });
        h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("form-actions"u8);
        Key(ref h, "codex", "start", "reader.codex.start", false);
        if (next) Key(ref h, "codex", "next", "reader.codex.next", true);
        Key(ref h, "codex", "stop", "reader.codex.stop", true);
        Key(ref h, "codex", "retry", "reader.codex.retry", true);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    // a key of the reader's program, found by its data attribute
    private static void Key(ref Html h, string name, string value, string textKey, bool hidden)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data(name), value); if (hidden) h.Flag(Attr.Hidden);
        h.T(textKey); h.Close(Tag.Button);
    }

    // the names CodexBar.ts asks for, and their texts
    private static readonly (string Name, string Key)[] CodexWords =
    [
        ("idle", "idle"), ("running", "running"), ("runningShort", "running_short"), ("runningStart", "running_start"), ("runningNext", "running_next"), ("runningNextShort", "running_next_short"),
        ("runningNextStart", "running_next_start"), ("chapterDone", "chapter_done"), ("nextDone", "next_done"), ("skipped", "skipped"), ("stopped", "stopped"), ("limit", "limit"),
        ("notConnected", "not_connected"), ("unavailable", "unavailable"), ("busy", "busy"), ("error", "error"), ("time.minute", "time.minute"), ("time.minutes", "time.minutes")
    ];

    // ---- places and notes ----

    private void Places(ref Html h)
    {
        h.Open(Tag.Div); h.Set(Role, "bookmarks"); if (Bookmarks.Count == 0) h.Flag(Attr.Hidden);
        h.Open(Tag.Ul); h.Class("reader__notes"u8); h.Set(Role, "bookmark-list");
        foreach (var mark in Bookmarks) Place(ref h, mark);
        h.Close(Tag.Ul); h.Close(Tag.Div);
        Hint(ref h, "reader.bookmarks_none");
        // the line of a bookmark that is made here
        h.Open(Tag.Template); h.Set(Role, "bookmark-row"); Place(ref h, null); h.Close(Tag.Template);
    }

    private void Place(ref Html h, ReadingBookmarkV1? mark)
    {
        var pictures = Text is null;
        // older bookmarks keep the chapter's name as their words, which the line says already
        var chapter = mark is null ? null : Contents.LastOrDefault(entry => entry.Level == 0 && entry.SectionIndex <= mark.SectionIndex)?.Title;
        h.Open(Tag.Li); h.Class("reader__entry"u8);
        if (mark is not null) { Data(ref h, "bookmark-id", N(mark.Id)); Data(ref h, "section", N(mark.SectionIndex)); Data(ref h, "block", N(mark.Block)); Data(ref h, "progression", mark.Progression.ToString(CultureInfo.InvariantCulture)); }
        h.Open(Tag.A); h.Class("over-line grow"u8); if (mark is not null) h.Set(Attr.Href, pictures ? "?p=" + N(mark.SectionIndex) : "?s=" + N(mark.SectionIndex) + "&b=" + N(mark.Block));
        h.Open(Tag.Span); h.Class("over-name"u8);
        h.Open(Tag.B); if (chapter is not null) h.Text(chapter); h.Close(Tag.B); h.Open(Tag.Br);
        h.Open(Tag.Span); h.Class("reader__words muted"u8); if (mark?.Title is { } words && words != chapter) h.Text(words); h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("over-value"u8);
        h.Open(Tag.Span); Data(ref h, "page-of", ""); if (pictures && mark is not null) h.Text(h.Plain("reader.page") + " " + N(mark.SectionIndex + 1)); h.Close(Tag.Span); h.Open(Tag.Br);
        h.Open(Tag.Span); Data(ref h, "day", ""); if (mark is not null) h.Text(Day(h.Texts, mark.CreatedAt)); h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(Tag.A);
        new OverKey("reader.remove", Ic.Trash) { Data = [("bookmark-delete", "")] }.Write(ref h);
        h.Close(Tag.Li);
    }

    private static string Day(TextSet texts, DateTime moment) => TitlePage.Day(texts, DateOnly.FromDateTime(moment));

    private void Notes(ref Html h)
    {
        h.Open(Tag.Ul); h.Class("reader__notes"u8); h.Set(Role, "note-list");
        foreach (var note in Text!.Notes)
        {
            h.Open(Tag.Li); h.Class("reader__entry"u8);
            h.Open(Tag.A); h.Class("over-line grow"u8); h.Set(Attr.Href, ReaderPage.AddressOf(asset, note.SectionIndex) + "&b=" + N(note.StartBlock));
            h.Open(Tag.Span); h.Class("over-name"u8);
            h.Open(Tag.Span); h.Class("reader__quote"u8); h.Set(Colour, N((byte)note.HighlightColorTypeId)); h.Text(note.Quote); h.Close(Tag.Span);
            if (note.Note is { } said) { h.Open(Tag.Br); h.Open(Tag.Span); h.Class("muted"u8); h.Text(said); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("over-value"u8); h.Text(Day(h.Texts, note.CreatedAt)); h.Close(Tag.Span);
            h.Close(Tag.A);
            new OverKey("reader.remove", Ic.Trash) { Data = [("note-delete", N(note.Id))] }.Write(ref h);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        Hint(ref h, "reader.notes_none");
    }

    // Taken out at once, with a way back instead of a question.
    private static void Undo(ref Html h)
    {
        h.Open(Tag.Div); h.Set(Role, "undo"); h.Flag(Attr.Hidden);
        new Toast(new Compose((ref Html w) => w.T("reader.removed")), new HintAction("#undo", "common.undo")).Write(ref h);
        h.Close(Tag.Div);
    }

    // What comes up beside a passage one marks: four colours and a note.
    private static void Marking(ref Html h)
    {
        h.Open(Tag.Div); h.Class("card cluster reader__toolbar"u8); h.Set(Role, "toolbar"); h.Flag(Attr.Hidden);
        Colours(ref h);
        Word(ref h, "add-note", "reader.note", Ic.Edit);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("card reader__popover"u8); h.Set(Role, "popover"); h.Flag(Attr.Hidden);
        h.Open(Tag.Div); h.Class("stack"u8);
        // the kit's text area: without a class of its own it has the radius of areas and grows with the words
        h.Open(Tag.Textarea); h.Class("input textarea"u8); h.Set(Attr.Rows, "4"); h.Set(Attr.Maxlength, "4000"); h.AttrT(Attr.AriaLabel, "reader.note"); h.AttrT(Attr.Placeholder, "reader.note"); h.Close(Tag.Textarea);
        h.Open(Tag.Div); h.Class("cluster"u8); Colours(ref h); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("cluster"u8);
        h.Open(Tag.Button); h.Class("btn go grow"u8); h.Set(Attr.Type, "button"); h.Set(Role, "save-note"); h.T("common.save"); h.Close(Tag.Button);
        h.Open(Tag.Button); h.Class("btn quiet danger-ink"u8); h.Set(Attr.Type, "button"); h.Set(Role, "delete-note"); h.T("reader.remove"); h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);

        static void Colours(ref Html h)
        {
            foreach (var colour in Enum.GetValues<HighlightColorType>()) new OverKey("reader.highlight." + N((byte)colour), Ic.Edit) { Data = [("color", N((byte)colour))] }.Write(ref h);
        }
        static void Word(ref Html h, string role, string text, string icon) => new OverTool(text, icon) { Data = [("role", role)] }.Write(ref h);
    }

    // What the right click offers; the program shows the lines that belong to where it was.
    private void RightClick(ref Html h)
    {
        var prose = Text is not null;
        List<MenuItem> items = [];
        if (prose)
        {
            items.AddRange(Enum.GetValues<HighlightColorType>().Select(colour => Line("reader.highlight." + N((byte)colour), "colour" + N((byte)colour), Ic.Edit)));
            items.AddRange([Line("reader.note", "note", Ic.Edit), Line("reader.menu.read", "read", Ic.Headphones), Line("reader.search", "search", Ic.Search), Line("reader.menu.copy", "copy", Ic.Copy), Line("reader.remove", "remove", Ic.Trash)]);
        }

        items.AddRange([Line("reader.bookmark", "bookmark", Ic.BookmarkLine), Line("reader.contents", "contents", Ic.List), Line("reader.look_of", "look", Ic.Palette), Line("reader.fullscreen", "fullscreen", Ic.Fullscreen)]);
        h.Open(Tag.Div); h.Set(Role, "menu");
        new Menu("reader.more", [.. items]).Write(ref h);
        h.Close(Tag.Div);

        static MenuItem Line(string text, string value, string icon) => MenuItem.Submit(text, "reader-menu", value, icon);
    }

    // ---- reading aloud ----

    private void Speaking(ref Html h)
    {
        var speech = Text!.Speech;
        h.Open(Tag.Div); h.Class("reader__speech"u8); h.Set(Attr.Data("speech-transport"), ""); h.Set(Attr.Role, "toolbar"); h.AttrT(Attr.AriaLabel, "reader.speech"); h.Flag(Attr.Hidden);
        h.Open(Tag.Div); h.Class("pill inline"u8);
        new OverKey("reader.speech.back", Ic.SkipBack) { Data = [("speech-back", "")] }.Write(ref h);
        new OverKey("reader.speech.start", "play") { OtherIcon = "pause", Size = OverKeySize.MainInBar, Data = [("speech-pause", ""), ("speech-play", "")] }.Write(ref h);
        new OverKey("reader.speech.forward", Ic.SkipNext) { Data = [("speech-forward", "")] }.Write(ref h);
        new OverTool("reader.speech.rate", Ic.Gauge) { Opens = "reader-speed", Text = Times(h.Texts, speech.Rate), TextData = [("speech-rate", "")] }.Write(ref h);
        new OverKey("reader.speech.voice", Ic.Sliders) { Opens = "reader-voices" }.Write(ref h);
        new OverKey("reader.speech.timer", Ic.Moon) { Opens = "reader-timer" }.Write(ref h);
        h.Open(Tag.Span); h.Class("muted"u8); h.Set(Attr.Data("speech-timer-left"), ""); h.Close(Tag.Span);
        new OverKey("reader.speech.stop", Ic.X) { Data = [("speech-stop", "")] }.Write(ref h);
        // said aloud to a screen reader; seen only when something is the matter
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Set(Attr.Data("speech-status"), ""); h.Set(Attr.Data("aside"), ""); h.Set(Attr.Role, "status"); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    // The voices this device has; only the browser knows them.
    private static void Voices(ref Html h)
    {
        h.Open(Tag.Div); h.Set(Role, "voices"); new OverPicks("Voice", "reader.speech.voice", [new("", "reader.speech.standard") { Chosen = true }]).Write(ref h); h.Close(Tag.Div);
        Hint(ref h, "reader.speech.none");
    }

    // ---- a picture of the text in full ----

    private static void Picture1(ref Html h)
    {
        h.Open(Tag.Dialog); h.Class("reader-figure"u8); h.AttrT(Attr.AriaLabel, "reader.figure");
        h.Open(Tag.Div); h.Class("reader-figure__tools"u8);
        Key(ref h, "figure-zoom", "out", "reader.smaller", Ic.ZoomOut); Key(ref h, "figure-zoom", "in", "reader.larger", Ic.ZoomIn); Key(ref h, "figure-zoom", "fit", "reader.fit", Ic.Fullscreen);
        h.Open(Tag.Input); h.Class("rng reader-figure__scale"u8); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "100"); h.Set(Attr.Max, "800"); h.Set(Attr.Value, "100"); h.AttrT(Attr.AriaLabel, "reader.larger"); h.Set(Attr.Data("figure-scale"), ""); h.Close(Tag.Input);
        h.Open(Tag.Span); h.Class("reader-figure__level"u8); h.Set(Attr.Data("figure-level"), ""); h.Text("100%"); h.Close(Tag.Span);
        Key(ref h, "figure-close", "", "common.close", Ic.X);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("reader-figure__stage"u8); h.Open(Tag.Img); h.Class("reader-figure__image"u8); h.Set(Attr.Alt, ""); h.Close(Tag.Img); h.Close(Tag.Div);
        h.Close(Tag.Dialog);

        static void Key(ref Html h, string data, string value, string text, string icon) => new OverKey(text, icon) { Data = [(data, value)] }.Write(ref h);
    }

    // ---- the parts ----

    private static void Data(ref Html h, string name, string value) => h.Set(Attr.Data(name), value);
    private static void Hint(ref Html h, string text) { h.Open(Tag.P); h.Class("reader__hint muted"u8); h.T(text); h.Close(Tag.P); }
    private static void Notice(ref Html h, string role, string text, bool danger) { h.Open(Tag.P); h.Class("toast still"u8); if (danger) h.Class("danger"u8); h.Set(Role, role); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden); h.T(text); h.Close(Tag.P); }

    // The languages the book can be read in beside its own: the person's first, then those of the app; none where nothing translates.
    private static List<string> Offered(ReaderText text, string own) =>
        text.Translation is { } x && (x.Model ?? x.Codex ?? x.CodexProblem) is not null ? [.. text.Languages.Prepend(own.Split('-')[0]).Distinct(StringComparer.Ordinal)] : [];

    private string Chosen(ReaderText text, string own)
    {
        var offered = Offered(text, own);
        return Book.ReadingLanguage is { } chosen && (chosen == "original" || offered.Contains(chosen)) ? chosen : offered.FirstOrDefault() ?? "original";
    }

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
}
