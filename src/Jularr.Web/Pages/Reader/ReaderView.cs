using System.Globalization;
using System.Text.Json;
using Base.Ui;
using Jularr.Backend.Data.Enums.Reading;
using Jularr.Backend.Data.User.Reading.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The markup of the reader: the page of the book, a bar over it, the line of the progress under it, and the panels in which one chooses (<see cref="OverPanel"/>). Three looks to choose from (<see cref="Look"/>): a bars above and below, b the contents
/// beside the book as well, c the book alone, whose bars come when one asks for them. On a phone the book is alone in all three.
/// </summary>
internal sealed class ReaderView(long asset, IClientFiles files) : IComponent
{
    private const string ContentsId = "reader-contents";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Attr Role = Attr.Data("role"), Turn = Attr.Data("turn"), Panel = Attr.Data("panel"), Colour = Attr.Data("color");
    private static readonly string[] Papers = ["#f7f3ec", "#ffffff", "#f4ecd8", "#3a3a3c", "#141414"];
    private static readonly int[] Minutes = [0, 10, 15, 30, 45, 60];

    public required char Look { get; init; }
    public required ReadingSourceV1 Source { get; init; }
    public required ReadingDocumentV1 Book { get; init; }
    public required IReadOnlyList<ReadingBookmarkV1> Bookmarks { get; init; }

    /// <summary>The chapter and what belongs to it; null for a book of pictures.</summary>
    public ReaderText? Text { get; init; }

    /// <summary>The picture asked for, from 0; else where the person stopped.</summary>
    public int? Page { get; init; }

    private string Api => "/api/v1/reading/assets/" + N(asset);
    private string Document => "/api/v1/reading/documents/" + N(Book.DocumentId);
    private int Pictures => Math.Max(1, Book.SectionCount);
    private int Picture => Math.Clamp(Page ?? (Book.Locator is { Length: > 1 } at && at[0] == 'p' && int.TryParse(at.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var saved) ? saved : 0), 0, Pictures - 1);

    public void Write(ref Html h)
    {
        h.Use("reader.css"); h.Use("reader.js"); h.Use("kit.js");
        foreach (var sheet in files.Styles(ReaderPage.Program)) { h.Open(Tag.Link); h.Set(Attr.Rel, "stylesheet"); h.Set(Attr.Href, sheet); h.Close(Tag.Link); }
        h.Open(Tag.Main); h.Class("reader-main"u8); h.Set(Attr.Data("program"), files.Url(ReaderPage.Program));
        h.Open(Tag.Div); h.Class("reader"u8);
        h.Set(Attr.Data("look"), (Text is null && Look == 'b' ? 'a' : Look).ToString()); h.Set(Attr.Data("progress-url"), Api + "/progress"); h.Set(Attr.Data("bookmarks-url"), Api + "/bookmarks"); h.Set(Attr.Data("bookmark-delete-label"), h.Plain("reader.remove"));
        h.Set(Attr.Data("animation-failed"), h.Plain("reader.book_failed"));
        if (Text is { } text) Prose(ref h, text); else Comic(ref h);
        Top(ref h);
        if (Look == 'b' && Text is not null) Side(ref h);
        Canvas(ref h);
        Foot(ref h);
        Panels(ref h);
        Marking(ref h);
        if (Text is not null) { Speaking(ref h); Picture1(ref h); }
        Notice(ref h, "bars-hint", "reader.bars_hint"); Notice(ref h, "animation-error", "reader.book_failed"); Notice(ref h, "save-error", "reader.save_failed");
        h.Open(Tag.P); h.Class("reader__notice"u8); h.Set(Role, "translation-status"); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden); h.Close(Tag.P);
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
        Data(ref h, "offsets", string.Join(',', text.Offsets.Select(offset => N(offset.CharactersBefore)))); Data(ref h, "chapters", JsonSerializer.Serialize(Ticks(text), Json));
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
        foreach (var word in (ReadOnlySpan<string>)["translation", "unavailable", "failed", "loading", "speaking", "paused", "pause", "resume"]) Data(ref h, "speech-" + word + "-label", h.Plain("reader.speech." + word));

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

    // Where the chapters begin, as a share of the text, for the marks on the line of the progress.
    private static object[] Ticks(ReaderText text)
    {
        var before = text.Offsets.ToDictionary(offset => offset.SectionIndex, offset => offset.CharactersBefore);
        var total = Math.Max(1, text.Section.TotalCharacters);
        return [.. text.Contents.Where(entry => entry.Level == 0 && before.ContainsKey(entry.SectionIndex)).DistinctBy(entry => entry.SectionIndex).Take(500)
            .Select(entry => new { section = entry.SectionIndex, title = entry.Title, before = Math.Round((decimal)before[entry.SectionIndex] / total, 4) })];
    }

    // ---- the bars ----

    private void Top(ref Html h)
    {
        h.Open(Tag.Header); h.Class("reader__top"u8);
        h.Open(Tag.A); h.Class("reader__key"u8); h.Set(Attr.Data("reader-back"), ""); h.Set(Attr.Href, TitlePage.AddressOf(Source.WorkId)); h.AttrT(Attr.AriaLabel, "common.back"); h.AttrT(Attr.Title, "common.back"); Icon.Write(ref h, Ic.Left); h.Close(Tag.A);
        h.Open(Tag.Div); h.Class("reader__heading"u8);
        h.Open(Tag.H1); h.Class("reader__title"u8); h.Text(Book.Title); h.Close(Tag.H1);
        if (Text?.Section.Title is { Length: > 0 } chapter && chapter != Book.Title) { h.Open(Tag.P); h.Class("reader__chapter"u8); h.Open(Tag.Span); h.Class("truncated__text"u8); h.Text(chapter); h.Close(Tag.Span); h.Close(Tag.P); }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("reader__drafts"u8);
        new Capsule("reader.look", [.. new[] { 'a', 'b', 'c' }.Select(look => new NavLink(Here(look), "reader.look." + look, look == Look))]).Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Header);

        // the keys: in the bar above on a wide page, else a row of their own below
        h.Open(Tag.Nav); h.Class("reader__tools"u8); h.AttrT(Attr.AriaLabel, "reader.tools");
        if (Text is { } text)
        {
            Tool(ref h, "reader.contents", Ic.List, opens: ContentsId, contents: true);
            Tool(ref h, "reader.speech", Ic.Headphones, data: ("speech-toggle", ""), pressed: true);
            if (Offered(text, h.Texts.Language).Count > 0) Tool(ref h, "reader.language", Ic.Globe, opens: "reader-language", wide: true);
        }
        Tool(ref h, "reader.look_of", Ic.Palette, opens: "reader-look");
        Tool(ref h, "reader.bookmark", Ic.BookmarkLine, data: ("reader-bookmark", ""), pressed: true);
        Tool(ref h, "reader.more", Ic.More, opens: "reader-more");
        h.Close(Tag.Nav);
    }

    private string Here(char look) => (Text is { } text ? ReaderPage.AddressOf(asset, text.Section.SectionIndex) : ReaderPage.AddressOf(asset) + "?p=" + N(Picture)) + "&d_reader=" + look;

    private static void Tool(ref Html h, string text, string icon, string? opens = null, (string Name, string Value)? data = null, bool pressed = false, bool wide = false, bool contents = false)
    {
        h.Open(Tag.Button); h.Class("reader__tool"u8); if (wide) h.Class("reader__tool--wide"u8); if (contents) h.Class("reader__tool--contents"u8); h.Set(Attr.Type, "button");
        if (opens is not null) h.Set(Attr.PopoverTarget, opens);
        if (data is { } d) h.Set(Attr.Data(d.Name), d.Value);
        if (pressed) h.Set(Attr.AriaPressed, "false");
        Icon.Write(ref h, icon);
        h.Open(Tag.Span); h.T(text); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }

    private void Foot(ref Html h)
    {
        var section = Text?.Section;
        h.Open(Tag.Footer); h.Class("reader__foot"u8);
        if (section is not null) Chapter(ref h, "previous", "reader.chapter_before", Ic.SkipBack, section.SectionIndex > 0 ? ReaderPage.AddressOf(asset, section.SectionIndex - 1) + "&f=1" : null);
        h.Open(Tag.Div); h.Class("reader__line"u8); h.Set(Role, "seek");
        var value = section is null ? Picture + 1 : section.TotalCharacters <= 0 ? 0 : (int)Math.Clamp(section.CharactersBefore * 1000 / section.TotalCharacters, 0, 1000);
        h.Open(Tag.Input); h.Class("rng"u8); PercentClass.Write(ref h, section is null ? Pictures == 1 ? 100 : (value - 1) * 100 / (Pictures - 1) : value / 10);
        h.Set(Attr.Type, "range"); h.Set(Attr.Min, section is null ? "1" : "0"); h.Set(Attr.Max, section is null ? N(Pictures) : "1000"); h.Set(Attr.Value, N(value)); h.AttrT(Attr.AriaLabel, "reader.seek"); h.Close(Tag.Input);
        h.Open(Tag.Div); h.Class("reader__ticks"u8); h.Set(Role, "ticks"); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Div);
        h.Close(Tag.Div);
        if (section is not null) Chapter(ref h, "next", "reader.chapter_after", Ic.SkipNext, section.SectionIndex + 1 < Book.SectionCount ? ReaderPage.AddressOf(asset, section.SectionIndex + 1) : null);
        h.Open(Tag.P); h.Class("reader__place"u8);
        if (section?.Title is { Length: > 0 } title) { h.Open(Tag.Span); h.Class("reader__caption"u8); h.Set(Role, "caption"); h.Open(Tag.Span); h.Class("truncated__text"u8); h.Text(title); h.Close(Tag.Span); h.Close(Tag.Span); }
        h.Open(Tag.Span); h.Set(Role, "pages"); h.Set(Attr.AriaLive, "polite"); if (section is null) h.Text(N(value) + " / " + N(Pictures)); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Set(Role, "position"); if (section is null) h.Flag(Attr.Hidden); else h.Text(N(value / 10) + " %"); h.Close(Tag.Span);
        h.Close(Tag.P);
        h.Close(Tag.Footer);
    }

    private static void Chapter(ref Html h, string role, string text, string icon, string? href)
    {
        h.Open(href is null ? Tag.Span : Tag.A); h.Class("reader__key"u8);
        if (href is null) h.Set(Attr.AriaHidden, "true"); else { h.Set(Role, role); h.Set(Attr.Href, href); h.AttrT(Attr.Title, text); }
        Icon.Write(ref h, icon); h.Open(Tag.Span); h.Class("sr-only"u8); h.T(text); h.Close(Tag.Span);
        h.Close(href is null ? Tag.Span : Tag.A);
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
            if (at + 1 < Book.SectionCount) Edge(ref h, "next", "reader.chapter_after", ReaderPage.AddressOf(asset, at + 1));
            h.Close(Tag.Div);
        }
        else
        {
            h.Open(Tag.Div); h.Class("reader__content reader__images"u8); h.Set(Role, "stage");
            h.Open(Tag.Img); h.Set(Attr.Src, PictureAddress + Uri.EscapeDataString(":page/" + Picture.ToString("D5", CultureInfo.InvariantCulture))); h.Set(Attr.Alt, h.Plain("reader.page") + " " + N(Picture + 1)); h.Close(Tag.Img);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        Turned(ref h);
        h.Open(Tag.Div); h.Class("reader__turns"u8); h.Set(Role, "turn-tools"); h.AttrT(Attr.AriaLabel, "reader.turn"); h.Set(Attr.Role, "group");
        TurnKey(ref h, "-1", "reader.page_before", Ic.Left); TurnKey(ref h, "1", "reader.page_after", Ic.Right);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void TurnKey(ref Html h, string delta, string text, string icon)
    {
        h.Open(Tag.Button); h.Class("reader__turn"u8); h.Set(Attr.Type, "button"); h.Set(Turn, delta); h.AttrT(Attr.AriaLabel, text); Icon.Write(ref h, icon); h.Close(Tag.Button);
    }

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

    // ---- the contents ----

    // Beside the book on a wide page, in one of the looks.
    private void Side(ref Html h)
    {
        h.Open(Tag.Aside); h.Class("reader__side"u8); h.AttrT(Attr.AriaLabel, "reader.contents");
        foreach (var part in Contents(h.Texts)) part.Write(ref h);
        h.Close(Tag.Aside);
    }

    private List<IComponent> Contents(TextSet texts)
    {
        var text = Text!;
        List<IComponent> lines =
        [
            new Part(Search),
            new OverOpens("reader-bookmarks", "reader.bookmarks") { IconName = Ic.BookmarkLine },
            new OverOpens("reader-notes", "reader.notes") { IconName = Ic.Edit, Value = text.Notes.Count == 0 ? null : N(text.Notes.Count) },
        ];
        if (text.Hits is { } hits)
        {
            lines.Add(new OverGroup("reader.hits"));
            if (hits.Count == 0) lines.Add(new Part((ref Html h) => Hint(ref h, "reader.hits_none")));
            lines.AddRange(hits.Select(hit => new Part((ref Html h) => Hit(ref h, hit))));
        }

        lines.Add(new OverGroup("reader.chapters"));
        // of several entries for one chapter the first is the place one is at
        var here = text.Contents.FirstOrDefault(entry => entry.SectionIndex == text.Section.SectionIndex);
        lines.AddRange(text.Contents.Select(entry => new OverAct("reader.chapters")
        {
            Text = entry.Title, Href = ReaderPage.AddressOf(asset, entry.SectionIndex) + (entry.Anchor is null ? "" : "#" + Uri.EscapeDataString(entry.Anchor)), Current = entry == here, Data = entry.Level > 0 ? [("level", N(Math.Min(entry.Level, 3)))] : [],
        }));
        if (text.Contents.Count == 0) lines.Add(new Part((ref Html h) => Hint(ref h, "reader.chapters_none")));
        return lines;
    }

    private void Search(ref Html h)
    {
        h.Open(Tag.Form); h.Class("reader__search"u8); h.Set(Attr.Method, "get"); h.Set(Attr.Action, ReaderPage.AddressOf(asset)); h.Set(Attr.Role, "search");
        Icon.Write(ref h, Ic.Search);
        h.Open(Tag.Input); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, "q"); h.Set(Attr.Value, Text!.Query ?? ""); h.Set(Attr.Maxlength, "100"); h.Set(Attr.Autocomplete, "off"); h.AttrT(Attr.Placeholder, "reader.search"); h.AttrT(Attr.AriaLabel, "reader.search"); h.Close(Tag.Input);
        h.Close(Tag.Form);
    }

    private void Hit(ref Html h, ReadingSearchHitV1 hit)
    {
        h.Open(Tag.A); h.Class("reader__hit"u8); h.Set(Attr.Href, ReaderPage.AddressOf(asset, hit.SectionIndex) + "&q=" + Uri.EscapeDataString(Text!.Query!));
        h.Open(Tag.B); h.Text(hit.Title ?? MediaCards.Fill(h.Texts, "reader.chapter", hit.SectionIndex + 1)); h.Close(Tag.B);
        h.Open(Tag.Span);
        var at = hit.Snippet.IndexOf(Text.Query!, StringComparison.OrdinalIgnoreCase);
        if (at < 0) h.Text(hit.Snippet);
        else { h.Text(hit.Snippet[(at <= 60 ? 0 : hit.Snippet.LastIndexOf(' ', at - 45) + 1)..at]); h.Open(Tag.B); h.Text(hit.Snippet.Substring(at, Text.Query!.Length)); h.Close(Tag.B); h.Text(hit.Snippet[(at + Text.Query.Length)..]); }
        h.Close(Tag.Span);
        h.Close(Tag.A);
    }

    // ---- the panels ----

    // A panel that a line of another one opens stands after it.
    private void Panels(ref Html h)
    {
        var texts = h.Texts;
        if (Text is { } text)
        {
            new OverPanel(ContentsId, "reader.contents", [.. Contents(texts)]).Write(ref h);
            More(ref h, text);
            LookOf(ref h);
            Language(ref h, text);
            new OverPanel("reader-notes", "reader.notes", new Part(Notes)).Write(ref h);
            new OverPanel("reader-voice", "reader.speech", new OverRange("Rate", "reader.speech.rate", 0.5m, 2, text.Speech.Rate) { Step = 0.05m, Unit = "×" }, new OverRange("Volume", "reader.speech.volume", 0, 100, Math.Round(text.Speech.Volume * 100)) { Step = 5, Unit = " %" },
                new OverOpens("reader-voices", "reader.speech.voice"), new OverOpens("reader-timer", "reader.speech.timer")) { Data = [("panel", "speech")] }.Write(ref h);
            new OverPanel("reader-voices", "reader.speech.voice", new Part(Voices)).Write(ref h);
            new OverPanel("reader-timer", "reader.speech.timer", new OverPicks("Minutes", "reader.speech.timer", [.. Minutes.Select(minutes => new OverPick(N(minutes), minutes == 0 ? "reader.timer_off" : null)
                { Text = minutes == 0 ? null : MediaCards.Fill(texts, "reader.timer_minutes", minutes), Chosen = minutes == 0 })])) { Data = [("panel", "timer")] }.Write(ref h);
        }
        else
        {
            More(ref h, null);
            LookOf(ref h);
        }
        new OverPanel("reader-bookmarks", "reader.bookmarks", new Part(Places)).Write(ref h);
    }

    private void More(ref Html h, ReaderText? text)
    {
        List<IComponent> lines = [];
        if (text is not null && Offered(text, h.Texts.Language).Count > 0) lines.Add(new OverOpens("reader-language", "reader.language") { IconName = Ic.Globe });
        if (text is not null) lines.Add(new OverOpens("reader-voice", "reader.speech") { IconName = Ic.Headphones });
        if (text is null) lines.Add(new OverOpens("reader-bookmarks", "reader.bookmarks") { IconName = Ic.BookmarkLine });
        lines.Add(new OverAct("reader.fullscreen") { IconName = Ic.Fullscreen, Pressed = false, Data = [("reader-fullscreen", "")] });
        if (text is not null) lines.Add(new OverAct("reader.select") { IconName = Ic.Edit, Pressed = false, Data = [("reader-select", "")] });
        if (Source.HasPdf) lines.Add(new OverAct("reader.original_pages") { IconName = Ic.Image, Href = ReaderPage.Original(asset) });
        if (Source.ReadingFormatTypeId == ReadingFormatType.Pdf) lines.Add(new OverAct("reader.save_epub") { IconName = Ic.Download, Href = Document + "/ebook", Download = true });
        foreach (var code in Book.TranslatedLanguages)
            lines.Add(new OverAct("reader.save_epub") { IconName = Ic.Download, Text = MediaCards.Fill(h.Texts, "reader.save_translated", TitleHead.Language(h.Texts, code)), Href = Document + "/ebook?language=" + Uri.EscapeDataString(code), Download = true });
        lines.Add(new OverAct("reader.to_title") { IconName = Ic.Info, Href = TitlePage.AddressOf(Source.WorkId) });
        new OverPanel("reader-more", "reader.more", [.. lines]).Write(ref h);
    }

    // How the page looks: the script keeps every field true and saves what is chosen, so the values here are only the first ones.
    private void LookOf(ref Html h)
    {
        var prose = Text is not null;
        List<IComponent> lines = [new OverPicks("Mode", "reader.mode", [new("book", "reader.mode.book"), new("flat", "reader.mode.flat"), new("scroll", "reader.mode.scroll")])];
        if (prose) lines.Add(new OverRange("Size", "reader.size", 14, 40, 20) { Unit = " px" });
        if (prose) lines.Add(new OverOpens("reader-font", "reader.font"));
        lines.Add(new OverOpens("reader-paper", "reader.paper"));
        if (prose) lines.Add(new OverOpens("reader-margins", "reader.margins"));
        lines.Add(new OverOpens("reader-layout", "reader.layout"));
        lines.Add(new Part((ref Html h) => { h.Open(Tag.P); h.Class("reader__hint"u8); h.Set(Role, "reader-settings-save-error"); h.Set(Attr.Role, "alert"); h.Flag(Attr.Hidden); h.T("reader.save_failed"); h.Close(Tag.P); }));
        if (prose) lines.Add(new Part((ref Html h) =>
        {
            h.Open(Tag.P); h.Class("reader__hint"u8); h.Set(Role, "book-pages"); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden);
            foreach (var word in (ReadOnlySpan<string>)["calculating", "paused", "ready", "unavailable"]) Data(ref h, word + "-label", h.Plain("reader.counting." + word));
            h.Close(Tag.P);
        }));
        Set("reader-look", "reader.look_of", [.. lines]).Write(ref h);
        if (prose)
        {
            Set("reader-font", "reader.font", new OverPicks("FontFamily", "reader.font", [new("serif", "reader.font.serif"), new("sans", "reader.font.sans")]),
                new OverRange("Spacing", "reader.spacing", 120, 220, 165) { Step = 5, Unit = " %" }, new OverRange("Paragraph", "reader.paragraph", 0, 200, 100) { Step = 10, Unit = " %" }, new OverRange("TextWidth", "reader.width", 40, 90, 68),
                new OverSwitch("Indent", "reader.indent", false), new OverSwitch("Hyphenation", "reader.hyphenation", true), new OverSwitch("Illustrations", "reader.illustrations", true)).Write(ref h);
            Set("reader-margins", "reader.margins", new OverRange("MarginTop", "reader.margin.top", 0, 20, 6) { Unit = " %" }, new OverRange("MarginBottom", "reader.margin.bottom", 0, 20, 6) { Unit = " %" },
                new OverRange("MarginOuter", "reader.margin.outer", 0, 20, 7) { Unit = " %" }, new OverRange("MarginInner", "reader.margin.inner", 0, 20, 8) { Unit = " %" }).Write(ref h);
        }
        Set("reader-paper", "reader.paper", new OverPicks("Colour", "reader.colour", [.. Papers.Select((colour, i) => new OverPick(colour, "reader.colour." + N(i)) { Lead = new Part((ref Html h) => { h.Open(Tag.Span); h.Class("reader__swatch"u8); h.Set(Attr.Data("paper"), N(i)); h.Close(Tag.Span); }) })]),
            new Part((ref Html h) => { h.Open(Tag.Label); h.Class("reader__own"u8); h.Open(Tag.Span); h.T("reader.colour.own"); h.Close(Tag.Span); h.Open(Tag.Input); h.Set(Attr.Type, "color"); h.Set(Attr.NameOf, "Colour"); h.Set(Attr.Value, Papers[0]); h.Close(Tag.Input); h.Close(Tag.Label); }),
            new OverGroup("reader.surface"), new OverPicks("Surface", "reader.surface", [new("paper", "reader.surface.paper"), new("clean", "reader.surface.clean")]),
            new OverGroup("reader.binding"), new OverPicks("Binding", "reader.binding", [new("soft", "reader.binding.soft"), new("hard", "reader.binding.hard")])).Write(ref h);
        Set("reader-layout", "reader.layout", new OverPicks("Layout", "reader.layout", [new("auto", "reader.layout.auto"), new("single", "reader.layout.single"), new("spread", "reader.layout.spread")]),
            new OverGroup("reader.direction"), new OverPicks("Direction", "reader.direction", [new("ltr", "reader.direction.ltr"), new("rtl", "reader.direction.rtl")])).Write(ref h);

        static OverPanel Set(string id, string title, params IComponent[] lines) => new(id, title, lines) { Data = [("panel", "settings")] };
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
            new Part((ref Html h) => { h.Open(Tag.P); h.Class("reader__hint"u8); h.Set(Attr.Data("translation-provider"), ""); h.Set(Attr.Role, "status"); h.Close(Tag.P); }),
        ]) { Data = [("panel", "language")] }.Write(ref h);
    }

    // ---- places and notes ----

    private void Places(ref Html h)
    {
        var pictures = Text is null;
        h.Open(Tag.Div); h.Set(Role, "bookmarks"); if (Bookmarks.Count == 0) h.Flag(Attr.Hidden);
        h.Open(Tag.Ul); h.Class("reader__notes"u8); h.Set(Role, "bookmark-list");
        foreach (var mark in Bookmarks)
        {
            var share = Math.Round(mark.Progression * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
            h.Open(Tag.Li); h.Class("reader__note"u8); Data(ref h, "bookmark-id", N(mark.Id)); Data(ref h, "section", N(mark.SectionIndex)); Data(ref h, "block", N(mark.Block)); Data(ref h, "progression", mark.Progression.ToString(CultureInfo.InvariantCulture));
            h.Open(Tag.A); h.Class("reader__note-quote"u8); h.Set(Attr.Href, pictures ? "?p=" + N(mark.SectionIndex) : "?s=" + N(mark.SectionIndex) + "&b=" + N(mark.Block)); h.Text(pictures ? h.Plain("reader.page") + " " + N(mark.SectionIndex + 1) : mark.Title ?? share); h.Close(Tag.A);
            h.Open(Tag.P); h.Class("reader__note-text"u8); h.Text(share); h.Close(Tag.P);
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Set(Attr.Data("bookmark-delete"), ""); h.T("reader.remove"); h.Close(Tag.Button);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul); h.Close(Tag.Div);
        Hint(ref h, "reader.bookmarks_none");
    }

    private void Notes(ref Html h)
    {
        h.Open(Tag.Ul); h.Class("reader__notes"u8);
        foreach (var note in Text!.Notes)
        {
            h.Open(Tag.Li); h.Class("reader__note"u8);
            h.Open(Tag.A); h.Class("reader__note-quote"u8); h.Set(Colour, N((byte)note.HighlightColorTypeId)); h.Set(Attr.Href, ReaderPage.AddressOf(asset, note.SectionIndex) + "&b=" + N(note.StartBlock)); h.Text(note.Quote); h.Close(Tag.A);
            if (note.Note is { } said) { h.Open(Tag.P); h.Class("reader__note-text"u8); h.Text(said); h.Close(Tag.P); }
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Set(Attr.Data("note-delete"), N(note.Id)); h.T("reader.remove"); h.Close(Tag.Button);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        Hint(ref h, "reader.notes_none");
    }

    // What comes up beside a passage one marks: four colours and a note.
    private static void Marking(ref Html h)
    {
        h.Open(Tag.Div); h.Class("reader__toolbar"u8); h.Set(Role, "toolbar"); h.Flag(Attr.Hidden);
        Colours(ref h);
        Word(ref h, "add-note", "reader.note");
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("reader__popover"u8); h.Set(Role, "popover"); h.Flag(Attr.Hidden);
        h.Open(Tag.Textarea); h.Set(Attr.Rows, "4"); h.Set(Attr.Maxlength, "4000"); h.AttrT(Attr.AriaLabel, "reader.note"); h.AttrT(Attr.Placeholder, "reader.note"); h.Close(Tag.Textarea);
        h.Open(Tag.Div); Colours(ref h); h.Close(Tag.Div);
        h.Open(Tag.Div); Word(ref h, "save-note", "common.save"); Word(ref h, "delete-note", "reader.remove"); h.Close(Tag.Div);
        h.Close(Tag.Div);

        static void Colours(ref Html h)
        {
            foreach (var colour in Enum.GetValues<HighlightColorType>()) { h.Open(Tag.Button); h.Class("reader__color"u8); h.Set(Attr.Type, "button"); h.Set(Colour, N((byte)colour)); h.AttrT(Attr.AriaLabel, "reader.highlight." + N((byte)colour)); h.AttrT(Attr.Title, "reader.highlight." + N((byte)colour)); h.Close(Tag.Button); }
        }
        static void Word(ref Html h, string role, string text) { h.Open(Tag.Button); h.Class("reader__word"u8); h.Set(Attr.Type, "button"); h.Set(Role, role); h.T(text); h.Close(Tag.Button); }
    }

    // ---- reading aloud ----

    private static void Speaking(ref Html h)
    {
        h.Open(Tag.Div); h.Class("reader__speech"u8); h.Set(Attr.Data("speech-transport"), ""); h.Set(Attr.Role, "toolbar"); h.AttrT(Attr.AriaLabel, "reader.speech"); h.Flag(Attr.Hidden);
        h.Open(Tag.Button); h.Class("reader__key"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("speech-pause"), ""); h.Set(Attr.AriaPressed, "false"); h.AttrT(Attr.AriaLabel, "reader.speech.pause"); Icon.Write(ref h, Ic.Pause, "reader__to-pause"); Icon.Write(ref h, "play", "reader__to-play"); h.Close(Tag.Button);
        h.Open(Tag.Span); h.Set(Attr.Data("speech-status"), ""); h.Set(Attr.Role, "status"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("reader__left"u8); h.Set(Attr.Data("speech-timer-left"), ""); h.Close(Tag.Span);
        h.Open(Tag.Button); h.Class("reader__key"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, "reader-voice"); h.AttrT(Attr.AriaLabel, "reader.speech.settings"); h.AttrT(Attr.Title, "reader.speech.settings"); Icon.Write(ref h, Ic.Sliders); h.Close(Tag.Button);
        h.Open(Tag.Button); h.Class("reader__key"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("speech-stop"), ""); h.AttrT(Attr.AriaLabel, "reader.speech.stop"); h.AttrT(Attr.Title, "reader.speech.stop"); Icon.Write(ref h, Ic.X); h.Close(Tag.Button);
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

        static void Key(ref Html h, string data, string value, string text, string icon) { h.Open(Tag.Button); h.Class("reader__key"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data(data), value); h.AttrT(Attr.AriaLabel, text); h.AttrT(Attr.Title, text); Icon.Write(ref h, icon); h.Close(Tag.Button); }
    }

    // ---- the parts ----

    private delegate void Draw(ref Html h);
    private sealed class Part(Draw draw) : IComponent { public void Write(ref Html h) => draw(ref h); }

    private static void Data(ref Html h, string name, string value) => h.Set(Attr.Data(name), value);
    private static void Hint(ref Html h, string text) { h.Open(Tag.P); h.Class("reader__hint"u8); h.T(text); h.Close(Tag.P); }
    private static void Notice(ref Html h, string role, string text) { h.Open(Tag.P); h.Class("reader__notice"u8); h.Set(Role, role); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden); h.T(text); h.Close(Tag.P); }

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
