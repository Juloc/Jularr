using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>A film: its versions and extras as cards one can take. The rest of its overview is <see cref="TitleOverview"/>.</summary>
internal static class TitleFilm
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    /// <summary>The word for a picture's height: "4K", "1080p"; null when nobody knows it.</summary>
    internal static string? Quality(int? height) => height is not { } h ? null : h >= 2000 ? "4K" : h >= 900 ? "1080p" : h >= 660 ? "720p" : h.ToString(Plain) + "p";

    internal static El Size(long bytes) => new(Tag.Span, new Compose((ref Html h) => h.Bytes(bytes)));

    private static IComponent Flags(TitleBody t, string[] codes) => TitleOverview.Spoken(t.Texts, 3, codes) ?? new El(Tag.Span);

    /// <summary>The versions of a film as cards one can take (what cut, how sharp, which languages, how long, how large), and its trailer.</summary>
    public static PanelPart? Versions(TitleBody t)
    {
        var files = t.Files.Where(x => x.MediaAssetTypeId == MediaAssetType.Video).ToArray();
        var cards = new List<TakeCard>(files.Length + 1);
        foreach (var x in files)
        {
            var edition = t.BookEditions.FirstOrDefault(e => e.Id == x.WorkEditionId)?.Name;
            var current = files.Length > 1 && x.Id == t.Known.Next?.AssetId && x.ResumePositionMs is > 0;
            var lines = new List<(string, IComponent)>(4);
            if (x.AudioLanguages.Length > 0) lines.Add((Ic.Volume, Flags(t, x.AudioLanguages)));
            if (x.SubtitleLanguages.Length > 0) lines.Add((Ic.Chat, new El(Tag.Span, Flags(t, x.SubtitleLanguages))));
            if (x.DurationMs is > 0 and { } length) lines.Add((Ic.Clock, new Text(TitleHead.Length(t.Texts, (int)Math.Max(1, length / 60000)))));
            if (x.SizeBytes > 1 << 20) lines.Add((Ic.Disk, Size(x.SizeBytes)));
            // the place is kept for the film, not for one of its versions: it is said at the one that goes on
            var left = x.IsCompleted || files.Length > 1 && x.Id != t.Known.Next?.AssetId ? null : MediaCards.LeftText(t.Texts, x.ResumePositionMs, x.DurationMs);
            cards.Add(new TakeCard(edition ?? MediaCards.Plain(t.Texts, "title.version.cinema"))
            {
                Image = MediaCards.Image(t.Work.PosterUrl, 500), Sources = MediaCards.Sources(t.Work.PosterUrl, 500), KindIcon = Ic.Film, Current = current, Sub = Quality(x.Height) is { } quality ? new Text(quality) : null, Lines = [.. lines],
                Availability = x.IsAvailable ? MediaAvailability.Have : MediaAvailability.Missing, ProgressText = left is null ? null : char.ToUpperInvariant(left[0]) + left[1..], Progress = left is null ? null : (int)Math.Clamp(x.ResumePositionMs!.Value * 100 / x.DurationMs!.Value, 1, 100),
                Key = !x.IsAvailable ? null : new LinkButton(VideoPage.AddressOf(x.Id), left is not null ? "title.watch_on_plain" : x.IsCompleted ? "title.play_again" : "title.play", cards.Count == 0 ? ButtonKind.Primary : ButtonKind.Neutral) { IconName = "play" },
            });
        }
        if (t.Work.TrailerKey is { Length: > 0 } trailer)
            cards.Add(new TakeCard(MediaCards.Plain(t.Texts, "title.trailer"))
            {
                Image = MediaCards.Image(t.Work.BackdropUrl ?? t.Work.PosterUrl, 500), Wide = true, KindIcon = Ic.Video, Sub = new T("title.trailer_where"),
                Key = new LinkButton("https://www.youtube.com/watch?v=" + Uri.EscapeDataString(trailer), "title.trailer_watch", ButtonKind.Neutral) { IconName = "play", NewTab = true },
            });
        return cards.Count == 0 ? null : new PanelPart(files.Length > 1 ? "title.versions" : "title.version", new TakeGrid([.. cards]));
    }
}
