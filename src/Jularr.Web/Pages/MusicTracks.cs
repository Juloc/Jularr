using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>The songs of an album, a playlist or the liked songs as the base's track list, each line with a key at its end (the heart, or what the page gives).</summary>
internal static class MusicTracks
{
    /// <summary>Writes what stands at the end of a line instead of the heart.</summary>
    internal delegate void Keys(ref Html h, int index);

    // the base's track list has no key beside a line, so the lines are written here (stopgap: base TrackList with a key at its end)
    internal static void Write(ref Html h, IReadOnlyList<SongV1> songs, (string Name, string Value)? source, bool numberByPlace = false, bool discs = false, Keys? keys = null)
    {
        h.Use("listen-player.css");
        h.Use("music.css");
        h.Open(Tag.Ol); h.Class("track-list music-tracks"u8); if (keys is not null) h.Class("with-keys"u8); h.Set(Attr.Id, "songs"); h.AttrT(Attr.AriaLabel, "music.songs");
        var disc = 0;
        for (var i = 0; i < songs.Count; i++)
        {
            var song = songs[i];
            if (discs && (song.DiscNumber ?? 1) != disc)
            {
                disc = song.DiscNumber ?? 1;
                h.Open(Tag.Li); h.Class("music-disc"u8); h.T("music.disc", ("n", disc)); h.Close(Tag.Li);
            }
            var unit = song.WorkUnitId.ToString(CultureInfo.InvariantCulture);
            var title = song.Title ?? h.Plain("listen.js.song");
            h.Open(Tag.Li);
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("track"u8); if (!song.IsPlayable) h.Class("gone"u8);
            h.Set(Attr.Data("song"), unit);
            if (song.IsPlayable && source is var (name, value)) h.Set(Attr.Data(name), value);
            h.Flag(Attr.Disabled);
            h.Open(Tag.Span); h.Class("track-number"u8);
            h.Open(Tag.Span); h.Class("track-index"u8); h.Text(numberByPlace ? (i + 1).ToString(CultureInfo.InvariantCulture) : song.Number.ToString("0.##", CultureInfo.InvariantCulture)); h.Close(Tag.Span);
            Icon.Write(ref h, Ic.Playing);
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("track-title"u8); h.Text(title);
            // outside an album a line says whose song it is
            if (numberByPlace && song.Artists.Count > 0) { h.Open(Tag.Span); h.Class("music-by"u8); h.Text(string.Join(", ", song.Artists)); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("track-time"u8); h.Text(!song.IsPlayable ? h.Plain("music.missing") : song.DurationMs is { } length ? AudiobookPage.Clock(length) : ""); h.Close(Tag.Span);
            h.Close(Tag.Button);
            if (keys is not null) { h.Open(Tag.Span); h.Class("music-keys"u8); keys(ref h, i); h.Close(Tag.Span); }
            else
            {
                h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn bare icon-only like-key music-like"u8); h.Set(Attr.Data("like"), unit);
                h.Set(Attr.Of("aria-pressed"), song.IsLiked ? "true" : "false"); h.AttrT(Attr.AriaLabel, "listen.like"); h.AttrT(Attr.Title, "listen.like"); h.Flag(Attr.Disabled);
                Icon.Write(ref h, "heart");
                h.Close(Tag.Button);
            }
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
    }

    /// <summary>"Play" and "Shuffle" of a head; the bar's script starts them.</summary>
    internal static List<IComponent> PlayKeys(string name, string value) =>
    [
        new LinkButton("#songs", "music.play", ButtonKind.Primary) { IconName = Ic.Play, Data = [("data-" + name, value)], Size = ButtonSize.Large },
        new LinkButton("#songs", "music.shuffle", ButtonKind.Neutral) { IconName = Ic.Shuffle, Data = [("data-" + name, value), ("data-shuffle", "")], Size = ButtonSize.Large },
    ];
}
