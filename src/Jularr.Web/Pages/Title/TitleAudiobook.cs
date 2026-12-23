using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.User.Listening.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The recording of a book (an audiobook, an audio play). The seam for the listening pages: its chapters are the recording's own (<see cref="AudiobookDetailV1"/>, they belong to the audio file and not to the chapters of the text), its narrators, its place.
/// Where a chapter and the narrator lead is said here alone (<see cref="ChapterHref"/>).
/// </summary>
internal static class TitleAudiobook
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    public static string Href(long asset) => "/Player/" + asset.ToString(Plain);

    /// <summary>The player at the start of a chapter; <c>t</c> is the whole recording's second.</summary>
    public static string ChapterHref(long asset, AudiobookChapterV1 chapter) => Href(asset) + "?t=" + (chapter.StartMs / 1000).ToString(Plain);

    /// <summary>The narrators, in an audio play with the figure each speaks.</summary>
    public static string? Narrators(AudiobookV1 x) => x.Narrators.Count == 0 ? null : string.Join(", ", x.Narrators.Take(4).Select(n => string.IsNullOrWhiteSpace(n.Figure) ? n.Name : n.Name + " (" + n.Figure + ")"));

    /// <summary>The chapter in play: the last one that begins at or before the place; -1 while it was not begun.</summary>
    public static int Place(IReadOnlyList<AudiobookChapterV1> chapters, long? positionMs)
    {
        if (positionMs is not > 0 and not 0) return -1;
        var place = -1;
        for (var i = 0; i < chapters.Count; i++) if (chapters[i].StartMs <= positionMs) place = i;
        return place;
    }

    /// <summary>The recording's chapters as slim rows with their lengths, the ones behind the place done.</summary>
    public static EpisodeGrid Rows(TitleBody t, AudiobookDetailV1 x, int from = 0, int? take = null)
    {
        var place = x.Audiobook.IsCompleted ? x.Chapters.Count : Place(x.Chapters, x.Audiobook.PositionMs);
        return new EpisodeGrid([.. x.Chapters.Skip(from).Take(take ?? x.Chapters.Count).Select((chapter, i) =>
        {
            var at = from + i;
            var into = at == place && chapter.DurationMs is > 0 and { } length ? (int?)Math.Clamp((x.Audiobook.PositionMs!.Value - chapter.StartMs) * 100 / length, 1, 100) : null;
            var name = MediaCards.UnitText(t.Texts, Jularr.Backend.Data.Enums.Media.WorkUnitType.Chapter, chapter.Number, null)!;
            return new EpisodeCard(name, chapter.Title ?? "")
            {
                Id = "a" + chapter.Number.ToString(Plain), Number = string.IsNullOrWhiteSpace(chapter.Title) ? null : chapter.Number.ToString(Plain), KindIcon = Ic.Headphones, PlayHref = ChapterHref(x.Audiobook.MediaAssetId, chapter), State = at < place ? EpisodeState.Seen : EpisodeState.New,
                SeenPost = null, Facts = chapter.DurationMs is > 0 and { } long_ ? TitleUnits.Clock(long_) : null, HereText = at == place ? MediaCards.Plain(t.Texts, "title.here") : null, Progress = into,
            };
        })]) { Layout = EpisodeLayout.Rows };
    }

    public static string Far(TitleBody t, AudiobookDetailV1 x)
    {
        var place = Place(x.Chapters, x.Audiobook.PositionMs);
        var length = x.Audiobook.TotalDurationMs is > 0 and { } all ? TitleHead.Length(t.Texts, (int)Math.Max(1, all / 60000)) : null;
        return string.Join(" \u00b7 ", new[] { MediaCards.Fill(t.Texts, "title.chapter_count", x.Chapters.Count), length, place >= 0 ? MediaCards.LeftText(t.Texts, x.Audiobook.PositionMs, x.Audiobook.TotalDurationMs) : null }.OfType<string>());
    }
}
