using Base.Ui;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Calendar.V1;

namespace Jularr.Web.Pages;

/// <summary>The view of a day: seven days around it under each other, and without an end those before and after them (<see cref="CalendarDays"/>), each almost as high as the window.</summary>
public static class CalendarDayView
{
    public const string Id = "calendar-days";

    /// <summary>How many days one read brings; the day asked for stands in the middle.</summary>
    public const int Span = 7;

    public static IComponent Of(CalendarBoard board) =>
        new Endless(Id, "calendar.view.day", Items(board, board.Chosen)) { Class = ReleaseDay.View, Before = More(board, -Span), After = More(board, Span) };

    public static IComponent[] Items(CalendarBoard board, DateOnly? opens) =>
        [.. Enumerable.Range(-Span / 2, Span).Select(i => board.Chosen.AddDays(i)).Select(day => new EndlessItem(
            new Stretch(CalendarQuery.Word(day), board.DayTitle(day, false), board.DayTitle(day, true), board.At(day).Href) { Today = day == board.Today ? CalendarQuery.Word(day) : null },
            new ReleaseDay(board.Date(day), board.Today) { Now = board.Clock, Form = board.Query.Form }) { Opens = day == opens })];

    /// <summary>The address of the days before or after those of <paramref name="board"/>; null where the calendar ends.</summary>
    public static string? More(CalendarBoard board, int by)
    {
        var day = board.Chosen.AddDays(by);
        return board.Reaches(day) ? (board.Query with { Day = day }).More : null;
    }
}

/// <summary>Seven more days of the view of a day, for base's <see cref="Endless"/>.</summary>
[Budget(Calls = 3, Trips = 10, Kb = 200)]
[Part(CalendarQuery.MoreRoute, Base.Service.Permissions.Session)]
public sealed class CalendarDays(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadCalendarV1 read, TextCatalog catalog) : Part
{
    private CalendarBoard? _board;

    public override async ValueTask Load(PageContext c)
    {
        var query = CalendarQuery.Read(c, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind"))) with { View = CalendarView.Day };
        _board = await CalendarBoard.ReadAsync(c, query, bridge, authentication, read, catalog);
    }

    public override IComponent Define() =>
        new EndlessMore(CalendarDayView.Items(_board!, null)) { Before = CalendarDayView.More(_board!, -CalendarDayView.Span), After = CalendarDayView.More(_board!, CalendarDayView.Span) };
}
