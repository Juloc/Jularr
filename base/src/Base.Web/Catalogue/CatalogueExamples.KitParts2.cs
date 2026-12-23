using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The parts of kit slice 2 (1.4): the interactive parts apps asked for. Each one is server markup that works without script (PAGE-01); script only adds comfort. The moments are fixed, so the demo page stays the same from day to day.
/// The same rules as in <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.
/// </summary>
internal static partial class CatalogueExamples
{
    [Example("Messages", "Toast with Undo", "A toast in place, with one action at its end. The action is a link, or with HintAction.Post a button in a small form with the session's token: Undo is one tap; a deleted row goes to the bin for 30 days (Bin, AddBinPurge) and the Undo restores it (decision 484). The toast waits while a pointer or a key is on it and goes after about 8 seconds. The Hint after a redirect is this toast, placed by the page: PageResult.Redirect(to, key, values, new HintAction(\"/list/undo\", \"list.undo\", Post: true)).", typeof(Toast), typeof(HintAction))]
    private static IComponent KitToastExample()
    {
        // show
        return new El(Tag.Div,
            new Toast(new T("catalog.kp2.saved"), new HintAction("/base/catalog", "catalog.kp2.undo", Post: true)),
            new Toast(new T("catalog.kp2.failed")) { Tone = "danger" }).Class("stack");
        // end
    }

    [Example("Forms", "Date, month and time fields, and a choice of three", "A date, a month and a time of day (ControlKind.Date, Month, Time). A date has the base's own date picker (with script: the day in the page's language with a calendar icon, a month calendar as a popover or a sheet on a phone, keys, the value stays ISO under the same name); a month and a time use the browser's own pickers. Below, a choice of three (any, yes, no) posted as an empty value, 1 or 0; TriState.Parse reads it.", typeof(FormControl), typeof(ControlKind), typeof(TriState))]
    private static IComponent KitPickersExample()
    {
        // show
        var state = FormState.Empty;
        return new El(Tag.Div,
            new FieldPair(
                new FormControl("day", "catalog.kp.date", state, ControlKind.Date, start: "2026-12-04"),
                new FormControl("at", "catalog.kp.time", state, ControlKind.Time, start: "14:30")),
            new FormControl("month", "catalog.kp2.month", state, ControlKind.Month, start: "2026-12"),
            new TriState("late", "catalog.kp2.tri", state, true)).Class("stack");
        // end
    }

    [Example("Lists", "Apply steps with states", "The steps of a change that is applied to something live: check, apply, verify, roll back. Each has a mark (an empty dot, a ring that turns, a check, a cross) and its state in words. ApplySteps.Progress makes the states from where the run stands; the second list failed at the verify step and rolls back.", typeof(ApplySteps), typeof(ApplyStep), typeof(ApplyState))]
    private static IComponent KitApplyExample()
    {
        // show
        string[] keys = ["catalog.kp2.check", "catalog.kp2.apply", "catalog.kp2.verify"];
        var failed = ApplySteps.Progress(keys, 2, failed: true, rollbackKey: "catalog.kp2.rollback");
        failed[2] = failed[2] with { NoteKey = "catalog.kp2.verify_failed" };
        return new El(Tag.Div,
            new ApplySteps("catalog.kp2.apply_label", ApplySteps.Progress(keys, 1)),
            new ApplySteps("catalog.kp2.apply_label", failed)).Class("stack");
        // end
    }

    [Example("Calendar", "Time rail", "A day as a time rail: the hours at the left, each block a coloured plate as high as it lasts (a quarter of an hour is the step), blocks that overlap side by side, a line where it is now, and an all-day row with plates and a task chip that ticks. A block can be done (pale, a check), skipped (pale, struck) or busy (grey stripes), and carry a small icon and a text after the time. Server markup and style only; a place and a size are classes, so a page writes no style.", typeof(DayRail), typeof(TimeBlock), typeof(BlockState), typeof(AllDayItem), typeof(TimeGrid))]
    private static IComponent KitTimeRailExample()
    {
        // show
        return new DayRail("catalog.kp2.day", [
            new TimeBlock("Stand-up", 8 * 60 + 30, 30, 0, State: BlockState.Done),
            new TimeBlock("Mail check", 9 * 60 + 15, 15, 4),
            new TimeBlock("Send report", 9 * 60 + 30, 15, 1),
            new TimeBlock("Design review", 10 * 60, 90, 6, "/base/catalog", Sub: "Room 2"),
            new TimeBlock("Lunch", 12 * 60 + 30, 45, 2),
            new TimeBlock("Call with Mia", 13 * 60 + 15, 60, 3),
            new TimeBlock("Backup window", 13 * 60 + 30, 90, 5, Mark: "spark"),
            new TimeBlock("Run", 15 * 60, 45, 2, State: BlockState.Skipped),
            new TimeBlock("Sam", 16 * 60, 60, 9, State: BlockState.Busy, Sub: "busy")])
        {
            FromHour = 8, ToHour = 18, Now = 11 * 60 + 20,
            AllDay = [new AllDayItem("Holiday", 1), new AllDayItem("Pay the invoice", 0, "/base/catalog") { TickAction = Here, TickFields = [("id", "7")] }, new AllDayItem("Wrap the gift", 0) { TickAction = Here, TickFields = [("id", "8")], Done = true }],
        };
        // end
    }

    [Example("Calendar", "Week grid and weekday strip", "One to seven days as columns with blocks (the same part for a day, three days and a week; Google's head with the weekday over a round date, today filled in the accent; an all-day row; a line where it is now), and the strip of the days of one week with a dot for each thing that is due (at most three) and the day chosen; a day with an address is a link, so the choice lives in the address.", typeof(WeekGrid), typeof(DayHead), typeof(AllDayItem), typeof(WeekStrip), typeof(StripDay))]
    private static IComponent KitWeekExample()
    {
        // show
        DayHead[] days = [new(1, 30), new(2, 1), new(3, 2), new(4, 3, true), new(5, 4), new(6, 5), new(7, 6)];
        return new El(Tag.Div,
            new WeekStrip("catalog.kp2.week", [
                new StripDay(days[0], 0, false, "/base/catalog"), new StripDay(days[1], 2, false, "/base/catalog"), new StripDay(days[2], 1, false, "/base/catalog"),
                new StripDay(days[3], 3, true, "/base/catalog"), new StripDay(days[4], 5, false, "/base/catalog"), new StripDay(days[5], 0, false, "/base/catalog"), new StripDay(days[6], 1, false, "/base/catalog")]),
            new WeekGrid("catalog.kp2.week", days, [
                (0, new TimeBlock("Stand-up", 9 * 60, 30, 0)), (1, new TimeBlock("Review", 10 * 60, 90, 6)), (2, new TimeBlock("Lunch", 12 * 60, 60, 2)),
                (2, new TimeBlock("Mail check", 9 * 60 + 15, 15, 4)), (2, new TimeBlock("Pay rent", 9 * 60 + 30, 15, 1)),
                (3, new TimeBlock("Planning", 9 * 60 + 30, 120, 4)), (3, new TimeBlock("Call", 10 * 60, 45, 3)), (4, new TimeBlock("Release", 14 * 60, 90, 5)), (5, new TimeBlock("Run", 8 * 60 + 30, 60, 1, State: BlockState.Done))])
            { FromHour = 8, ToHour = 16, Now = 11 * 60, AllDay = [[], [], [new AllDayItem("Holiday", 1)], [new AllDayItem("Pay the invoice", 0) { TickAction = Here, TickFields = [("id", "7")] }], [], [], []] },
            new WeekGrid("catalog.kp2.week", [days[2], days[3], days[4]], [
                (0, new TimeBlock("Lunch", 12 * 60, 60, 2)), (1, new TimeBlock("Planning", 9 * 60 + 30, 120, 4, Mark: "spark")), (2, new TimeBlock("Release", 14 * 60, 90, 5))])
            { FromHour = 8, ToHour = 16, Now = 11 * 60 }).Class("stack");
        // end
    }

    [Example("Calendar", "Calendar bar", "The one-line bar of a calendar: Today, back, forward, the date (which opens a date choice, here as a dialog) and a menu of views. The date has a long wording from 900 px and a short one below; a search button stands before the menu on a wide screen only. Everything stays on one line on a narrow phone, where only the date is cut. Every button is a link, so it works without script.", typeof(CalendarBar))]
    private static IComponent KitCalendarBarExample()
    {
        // show
        MenuItem[] Views(string current) =>
        [
            .. new[] { "day", "three", "week", "month", "year", "overview" }.Select(v => MenuItem.Link("catalog.calbar." + v, "/base/catalog?view=" + v, current: v == current)),
            MenuItem.Separator(),
            MenuItem.Link("catalog.calbar.family", "/base/catalog?family=1", Ic.User),
        ];
        IComponent Search() => new LinkButton("/base/catalog", "catalog.calbar.search", ButtonKind.Quiet) { IconName = Ic.Search, IconOnly = true };
        return new El(Tag.Div,
            new CalendarBar("/base/catalog?day=2026-12-23", "/base/catalog?day=2026-12-14", "/base/catalog?day=2026-12-28",
                "21–27 December 2026 · week 52", "Week 52", "/base/catalog?pick=1", "catalog.calbar.week", Views("week")) { DateDialog = true, Trailing = Search() },
            new CalendarBar("/base/catalog?day=2026-12-23", "/base/catalog?day=2026-12-21", "/base/catalog?day=2027-01-04",
                "28 December 2026 – 3 January 2027 · week 53", "28 Dec – 3 Jan", "/base/catalog?pick=1", "catalog.calbar.overview", Views("overview")) { Trailing = Search() }).Class("stack");
        // end
    }

    [Example("Calendar", "Week of releases", "A view that goes on without an end (Endless), here sideways with the days of a calendar of releases: a release with a time stands in its hour, one without in the all-day line, an hour without any is folded. The bar above names the week on the screen. The cards are the slim form of the media card with its keys in the lower corners.", typeof(Endless), typeof(EndlessItem), typeof(EndlessMore), typeof(Stretch), typeof(ReleaseWeek), typeof(ReleaseDay), typeof(Release), typeof(SwapCard), typeof(ReleaseCards), typeof(ReleaseDays))]
    private static IComponent KitReleaseWeekExample()
    {
        // show
        MediaCard Card(string title, string? time, MediaAvailability state) => new(title, "/base/catalog")
        {
            Corners = true, Slim = true, When = time, Kind = "Series", KindAsIcon = true, Year = "S1 · E5", Availability = state,
            CoverHref = "/base/catalog", CoverKey = state == MediaAvailability.Have ? "media.cover.play" : "media.cover.request"
        };
        var monday = new DateOnly(2026, 12, 21);
        ReleaseDay Day(int i, params Release[] releases) => new(monday.AddDays(i), releases);
        var week = new ReleaseWeek(new Stretch("2026-12-21", "21–27 December 2026", "21–27 Dec", "/base/catalog"), monday.AddDays(1), [
            Day(0, new Release(Card("The Lighthouse", "17:30", MediaAvailability.Have), 1050)), Day(1, new Release(Card("Night Train", null, MediaAvailability.Missing))),
            Day(2), Day(3, new Release(Card("Paper Garden", "15:00", MediaAvailability.Upcoming), 900)), Day(4), Day(5), Day(6)]) { NoneKey = "catalog.releases.none", Now = 960 };
        return new Endless("catalog-releases", "catalog.kp2.week", week) { Sideways = true, Class = "rw", Rail = ReleaseWeek.Hours, Lead = ReleaseWeek.OpenAll };
        // end
    }

    // the releases of the three drafts below, one of each medium
    private static ReleaseItem KitRelease(string id, string title, string kind, string icon, int cat, string? unit, string? time, MediaAvailability state) => new(title, "/base/catalog")
    {
        Id = id, Kind = kind, KindIcon = icon, Cat = cat, Unit = unit, Time = time, DayWords = "Tuesday, 22 December", Availability = state,
        Primary = state == MediaAvailability.Have ? new LinkButton("/base/catalog", "media.play", ButtonKind.Primary) { IconName = "play" } : null, Heart = new MediaHeart("/base/catalog/media/like", state == MediaAvailability.Have),
    };

    [Example("Calendar", "Week of releases, plates", "A draft of the week of releases as in a calendar app: each release is a coloured plate in the colour of its medium with a small cover, the title and what comes out; a press opens a small window beside it (the browser's popover, no script). The plates stand in a ReleaseWeek with Plates.", typeof(ReleasePlate), typeof(ReleaseItem))]
    private static IComponent KitReleasePlatesExample()
    {
        // show
        var monday = new DateOnly(2026, 12, 21);
        ReleaseDay Day(int i, params Release[] releases) => new(monday.AddDays(i), releases);
        var week = new ReleaseWeek(new Stretch("2026-12-21", "21–27 December 2026", "21–27 Dec", "/base/catalog"), monday.AddDays(1), [
            Day(0, new Release(new ReleasePlate(KitRelease("kp-1", "The Lighthouse", "Series", Ic.Monitor, 0, "S1 · E5", "17:30", MediaAvailability.Have)), 1050)), Day(1, new Release(new ReleasePlate(KitRelease("kp-2", "Night Train", "Film", Ic.Video, 1, null, null, MediaAvailability.Missing)))),
            Day(2), Day(3, new Release(new ReleasePlate(KitRelease("kp-3", "Paper Garden", "Anime", Ic.Spark, 3, "S2 · E1", "15:00", MediaAvailability.Upcoming)), 900)), Day(4), Day(5), Day(6)]) { NoneKey = "catalog.releases.none", Now = 960, Plates = true };
        return new Endless("catalog-plates", "catalog.kp2.week", week) { Sideways = true, Class = "rw plates", Rail = ReleaseWeek.Hours };
        // end
    }

    [Example("Calendar", "Week of releases, shelf", "A draft of the week of releases as seven trays side by side with the library's own cards in them, sorted by the time, which stands as a tab on the upper edge of the cover; today's tray is filled in the accent.", typeof(ReleaseShelf), typeof(ReleaseShelfDay))]
    private static IComponent KitReleaseShelfExample()
    {
        // show
        var monday = new DateOnly(2026, 12, 21);
        MediaCard Card(string title, MediaAvailability state) => new(title, "/base/catalog") { Kind = "Series", KindAsIcon = true, Year = "S1 · E5", Availability = state };
        var shelf = new ReleaseShelf(new Stretch("2026-12-21", "21–27 December 2026", "21–27 Dec", "/base/catalog"), monday.AddDays(1), [
            new(monday, [("17:30", Card("The Lighthouse", MediaAvailability.Have))]), new(monday.AddDays(1), [("15:00", Card("Paper Garden", MediaAvailability.Requested)), (null, Card("Night Train", MediaAvailability.Have))]),
            .. Enumerable.Range(2, 5).Select(i => new ReleaseShelfDay(monday.AddDays(i), []))]) { NoneKey = "catalog.releases.none" };
        return new Endless("catalog-shelf", "catalog.kp2.week", shelf) { Sideways = true, Class = "shelf" };
        // end
    }

    [Example("Calendar", "Week of releases, programme", "A draft of the week of releases as the programme of a cinema: the days one under the other, the day large at the left, wide tiles like small banners at the right that scroll sideways; the row of today is larger.", typeof(ReleaseProgram), typeof(ReleaseProgramDay), typeof(ReleaseTile))]
    private static IComponent KitReleaseProgramExample()
    {
        // show
        var monday = new DateOnly(2026, 12, 21);
        return new ReleaseProgram(monday.AddDays(1), [
            new(monday.AddDays(1), [KitRelease("kt-1", "Paper Garden", "Anime", Ic.Spark, 3, "S2 · E1", "15:00", MediaAvailability.Have), KitRelease("kt-2", "The Lighthouse", "Series", Ic.Monitor, 0, "S1 · E5", "17:30", MediaAvailability.Requested)]),
            new(monday.AddDays(2), [KitRelease("kt-3", "Night Train", "Film", Ic.Video, 1, null, null, MediaAvailability.Upcoming)]), new(monday.AddDays(3), [])]) { NoneKey = "catalog.releases.none" };
        // end
    }

    // a release on a board: the first of a day large, the others small
    private static ReleaseSlot KitSlot(string title, string? time, MediaAvailability state, bool mini) => new(new MediaCard(title, "/base/catalog") { Mini = mini, When = mini ? time : null, Kind = "Series", KindAsIcon = true, Year = "S1 · E5", Availability = state }, mini ? null : time);

    [Example("Calendar", "Releases, a week", "A week of releases, a tray for each day, on one screen without scrolling down: what has no room stands behind \"+n more\", which leads to that day (the stylesheet shows the number that fits the height, no script). The mouse wheel scrolls it sideways, a phone swipes from week to week. Three drafts of the arrangement (ReleaseLook), each as tiles or rows.", typeof(ReleaseBoard), typeof(ReleaseBoardDay))]
    private static IComponent KitReleaseBoardExample()
    {
        // show
        var monday = new DateOnly(2026, 12, 21);
        var week = new ReleaseBoard(new Stretch("2026-12-21", "21–27 December 2026", "21–27 Dec", "/base/catalog") { Today = "2026-12-22" }, monday.AddDays(1), [
            new(monday, "/base/catalog", [KitSlot("The Lighthouse", "17:30", MediaAvailability.Have, false), KitSlot("Night Train", null, MediaAvailability.Missing, true), KitSlot("Paper Garden", "19:00", MediaAvailability.Requested, true)]),
            new(monday.AddDays(1), "/base/catalog", [KitSlot("Paper Garden", "15:00", MediaAvailability.Requested, false)]), .. Enumerable.Range(2, 5).Select(i => new ReleaseBoardDay(monday.AddDays(i), "/base/catalog", []))]) { NoneKey = "catalog.releases.none" };
        return new Endless("catalog-board", "catalog.kp2.week", week) { Sideways = true, WheelSideways = true, Class = ReleaseBoard.Class(ReleaseLook.Stage, rows: false) };
        // end
    }

    [Example("Calendar", "Releases, a day", "Everything that comes out on one day, the next day below it (a phone swipes from day to day); here parted by the time.", typeof(ReleaseDayBoard), typeof(ReleaseHour))]
    private static IComponent KitReleaseDayExample()
    {
        // show
        var day = new DateOnly(2026, 12, 22);
        ReleaseHour[] hours = [new("15:00", [KitSlot("Paper Garden", null, MediaAvailability.Have, true), KitSlot("The Lighthouse", null, MediaAvailability.Requested, true)]), new(null, [KitSlot("Night Train", null, MediaAvailability.Upcoming, true)])];
        var board = new ReleaseDayBoard(new Stretch("2026-12-22", "Tuesday, 22 December 2026", "Tue, 22 Dec", "/base/catalog") { Today = "2026-12-22" }, day, new ReleaseBoardDay(day, "/base/catalog", [.. hours.SelectMany(h => h.Slots)])) { NoneKey = "catalog.releases.none", Hours = hours };
        return new Endless("catalog-day-board", "catalog.kp2.week", board) { PhoneSideways = true, Class = ReleaseBoard.Class(ReleaseLook.Board, rows: false, "day") };
        // end
    }

    [Example("Calendar", "Releases, a month", "A month of releases with small covers: \"+n\" always says what a day does not show, and it and the day lead to that day. With rows only the days with releases are there, each release a compact row.", typeof(ReleaseMonth), typeof(ReleaseMonthDay))]
    private static IComponent KitReleaseMonthExample()
    {
        // show
        var first = new DateOnly(2026, 12, 1);
        ReleaseCover Cover(string title, MediaAvailability state, string? time = null) => new(title, "/base/catalog", null, Ic.Film, state, time, "S1 · E5");
        ReleaseMonthDay[] days = [new(first.AddDays(3), "/base/catalog", [Cover("Paper Garden", MediaAvailability.Have, "15:00")]),
            new(first.AddDays(21), "/base/catalog", [Cover("The Lighthouse", MediaAvailability.Have, "17:30"), Cover("Night Train", MediaAvailability.Requested), Cover("Paper Garden", MediaAvailability.Upcoming), Cover("Harbour", MediaAvailability.Missing), Cover("North", MediaAvailability.Have)])];
        var month = new ReleaseMonth(new Stretch("2026-12-01", "December 2026", "Dec 2026", "/base/catalog"), first, first.AddDays(21), days, ReleaseLook.Shelf, rows: false) { NoneKey = "catalog.releases.none" };
        return new Endless("catalog-month-board", "catalog.kp2.week", month) { Class = ReleaseBoard.Class(ReleaseLook.Shelf, rows: false, "month") };
        // end
    }

    [Example("Calendar", "Twelve months of a year", "A year as twelve small months (Google's year view): seven columns of days from the first day of the week, a dot under a day that has entries, today a filled circle in the accent, and every day a link. No script.", typeof(YearMonths))]
    private static IComponent KitYearMonthsExample()
    {
        // show
        HashSet<DateOnly> busy = [new(2026, 1, 6), new(2026, 3, 17), new(2026, 5, 21), new(2026, 12, 3), new(2026, 12, 24), new(2026, 12, 25)];
        return new YearMonths("catalog.year.label", 2026, new DateOnly(2026, 12, 3), busy, static day => "/base/catalog?day=" + day.ToString("yyyy-MM-dd"));
        // end
    }

    [Example("Calendar", "Agenda (schedule view)", "Google's schedule view: a heading for each month, a row for each day (the weekday over a round date, today filled), its entries at the right. On a wide screen an entry is a row of dot, time and title; on a phone it is a coloured plate. An entry can be done, skipped or busy and carry a small icon. No script.", typeof(Agenda), typeof(AgendaDay), typeof(AgendaEntry))]
    private static IComponent KitAgendaExample()
    {
        // show
        return new Agenda("catalog.agenda.label", new DateOnly(2026, 12, 3), [
            new AgendaDay(new DateOnly(2026, 12, 3), [
                new AgendaEntry("Holiday", "all day", 1),
                new AgendaEntry("Stand-up", "08:30–09:00", 0, "/base/catalog", State: BlockState.Done),
                new AgendaEntry("Backup window", "13:30–15:00", 5, "/base/catalog", Mark: "spark"),
                new AgendaEntry("Sam", "16:00–17:00 · busy", 9, State: BlockState.Busy)], "/base/catalog"),
            new AgendaDay(new DateOnly(2026, 12, 24), [new AgendaEntry("Family dinner", "16:00–19:00", 3, "/base/catalog")], "/base/catalog"),
            new AgendaDay(new DateOnly(2027, 1, 1), [new AgendaEntry("New year", "all day", 6), new AgendaEntry("Run", "10:00–10:45", 2, State: BlockState.Skipped)], "/base/catalog")]);
        // end
    }

    [Example("Lists", "Week-square year grid", "A year as one square for each week, in five shades by how much there was that week (a habit kept, a backup made), the week of today ringed. The picture is one image for a screen reader.", typeof(YearGrid))]
    private static IComponent KitYearExample()
    {
        // show
        int[] weeks = [0, 3, 5, 5, 2, 0, 7, 8, 8, 6, 4, 0, 1, 2, 5, 6, 7, 3, 0, 0, 4, 6, 8, 8, 5, 3, 2, 0, 1, 4, 6, 7, 8, 5, 2, 0, 3, 5, 6, 4, 2, 7, 8, 6, 3, 1, 0, 2, 4, 5, 6, 0, 0];
        return new Card(null, new YearGrid("catalog.kp2.year", 2026, weeks) { CurrentWeek = 49 });
        // end
    }

    [Example("Lists", "File rows and file tiles", "A file or a folder as a row with a menu of actions at its end , and the same files as tiles in a grid: the thumbnail of an image (Thumb), or the ending of the name on the colour of its kind. The upload field itself is FileDrop, which already takes a dropped file with script and a chosen file without.", typeof(FileRow), typeof(FileTile), typeof(FileGrid))]
    private static IComponent KitFilesExample()
    {
        // show
        MenuItem[] actions = [MenuItem.Link("catalog.kp2.down", "/base/catalog", "download"), MenuItem.Link("catalog.kp2.rename", "/base/catalog", Ic.Edit), MenuItem.Separator(), MenuItem.Post("catalog.kp2.delete", Here, Ic.Trash, true)];
        return new El(Tag.Div,
            new Card("catalog.kp2.files", new RowList(
                new FileRow("Photos", "12 items", true, actions),
                new FileRow("report-2026.pdf", "2.4 MB · yesterday", false, actions),
                new FileRow("backup.tar.gz", "812 MB · 3 days ago", false, actions))),
            new FileGrid("catalog.kp2.tiles",
                new FileTile("Photos", "12 items") { Folder = true, Href = "/base/catalog" },
                new FileTile("report-2026.pdf", "2.4 MB") { Ending = FileTile.EndingOf("report-2026.pdf"), Cat = 8, Href = "/base/catalog" },
                new FileTile("backup.tar.gz", "812 MB") { Ending = "GZ", Cat = 1 },
                new FileTile("notes.txt", "3 KB") { Ending = "TXT", Cat = 4 })).Class("stack");
        // end
    }

    [Example("Lists", "File lines", "Files and folders as the lines of one list, for a window that opens or saves: a picture (folder, thumbnail, the ending of the name on its kind's colour, or an icon), a name, a second line (words, a size and a moment) and one end: a link, a check box, a radio, a radio with a field (a new folder) or nothing. A tap anywhere on a line chooses it. Under a field label with LabelKey. The list is in the rows look in every app.", typeof(FileLines), typeof(FileLine))]
    private static IComponent KitFileLinesExample()
    {
        // show
        var at = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        return new El(Tag.Div,
            new Card(null, new FileLines(
                new FileLine(LinePicture.Folder, new Text("Photos"), LineEnd.Link("/base/catalog")),
                new FileLine(LinePicture.File("report-2026.pdf"), new Text("report-2026.pdf"), LineEnd.Check("p", "/report-2026.pdf", true)) { Size = 2_400_000, At = at },
                new FileLine(LinePicture.File("notes.txt"), new Text("notes.txt")) { Sub = new Say("catalog.kp2.from", ("name", "Notes")), Size = 3_000 })),
            new Card(null, new FileLines(
                new FileLine(LinePicture.Of(Ic.Folder), new T("catalog.kp2.this_folder"), LineEnd.Radio("dest", "here", true)) { Sub = new Text("/Documents") },
                new FileLine(LinePicture.Of(Ic.Plus), new T("catalog.kp2.new_folder"), LineEnd.Radio("dest", "new", false, new LineField("newdir", "catalog.kp2.new_folder_name"))))
                { LabelKey = "catalog.kp2.folder" })).Class("stack");
        // end
    }

    [Example("Frame", "Page inside another app's dialog", "The frame of a page that another app shows inside a dialog: the body scrolls, the foot stays at the bottom with its buttons at the right, and no shell or padding of the door stands around it (page.Door().Add). Post makes body and foot one form; Data gives the page's script its data attributes, encoded.", typeof(EmbeddedPage))]
    private static IComponent KitEmbeddedPageExample()
    {
        // show
        return new EmbeddedPage(
            [new FileLines(new FileLine(LinePicture.File("floor-plan.pdf"), new Text("floor-plan.pdf"), LineEnd.Check("f", "1")) { Size = 812_000 })],
            new Button("catalog.kp2.cancel", ButtonKind.Quiet), new Button("catalog.kp2.choose", ButtonKind.Primary))
        { Data = new Dictionary<string, string> { ["pick"] = "demo" } };
        // end
    }

    [Example("Lists", "Attachments", "The files that belong to something of an app (decision 407): a dense list of the files of one owner key, each with a menu (open for a picture or a PDF, download, share by link, delete), and under it the upload field. It is links and forms of the file part, so it works without script; with script the field takes dropped files. A page passes it what the service ListFiles gave (one call) and the page to come back to; put it in a Card. The links here lead nowhere: the catalogue has no files.", typeof(Attachments), typeof(AttachmentEntry), typeof(AttachmentMeta), typeof(FileMenu))]
    private static IComponent KitAttachmentsExample()
    {
        // show
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        AttachmentEntry[] files =
        [
            new(Guid.Parse("00000000-0000-7000-8000-00000000a001"), "floor-plan.pdf", 2_400_000, "application/pdf", now.AddDays(-1), Links: 1),
            new(Guid.Parse("00000000-0000-7000-8000-00000000a002"), "front.png", 812_000, "image/png", now.AddDays(-3)),
        ];
        return new Card("catalog.kp2.attachments", new Attachments("catalog:demo", files, "/base/catalog") { Id = "attach-demo", Thumbs = false });
        // end
    }

    [Example("Lists", "Log", "A log: lines in a fixed-width face on a dark ground, the level of each in a colour and in its word (debug, info, warn, error). It is a log region that does not announce itself. The lines are written by the server; a stream that follows by itself is the live feed.", typeof(LogView), typeof(LogLine))]
    private static IComponent KitLogExample()
    {
        // show
        return new LogView("catalog.kp2.log", [
            new LogLine("info", "proxy started on :443", "14:02:11"),
            new LogLine("debug", "loaded 4 sites from the config", "14:02:11"),
            new LogLine("warn", "certificate for files.example.com expires in 9 days", "14:02:12"),
            new LogLine("info", "GET /app 200 12ms", "14:02:15"),
            new LogLine("error", "upstream 192.0.2.7:8080 refused the connection, retrying in 5 s", "14:02:19")]);
        // end
    }

    [Example("Lists", "Terminal and remote desktop screens", "The frame of a terminal and of a remote desktop: a title bar with the state of the connection in words (a pulsing amber dot while it connects, green, red when lost), the screen, and the bar of extra keys a phone lacks (buttons with data-key for the app's script). The frame is markup and style; the app's script talks to the machine and draws the screen.", typeof(TerminalScreen), typeof(RemoteScreen), typeof(ConnectionState))]
    private static IComponent KitScreensExample()
    {
        // show
        return new El(Tag.Div,
            new TerminalScreen("admin@server-1: ~", ConnectionState.Connected, ["$ docker ps", "CONTAINER ID   IMAGE    STATUS", "3f2a9c1d7b10   proxy    Up 3 days", "$"]),
            new RemoteScreen("Desktop of server-1", ConnectionState.Connecting),
            new RemoteScreen("Desktop of server-2", ConnectionState.Lost)).Class("stack");
        // end
    }

    [Example("Forms", "Country list", "Countries to choose from, a row each with its flag, name and code and a check box. The boxes share one name; CountryList.Read takes the ticked codes of the countries that were offered. The flag is made of the two letters of the code.", typeof(CountryList), typeof(Country))]
    private static IComponent KitCountriesExample()
    {
        // show
        return new CountryList("blocked", "catalog.kp2.countries", [
            new Country("DE", "Germany"), new Country("FR", "France", true), new Country("IT", "Italy"), new Country("JP", "Japan"),
            new Country("NL", "Netherlands", true), new Country("SE", "Sweden"), new Country("US", "United States")]);
        // end
    }
}
