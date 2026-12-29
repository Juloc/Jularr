using System.Globalization;
using Base.Ui;
using Jularr.Backend.Service.Admin.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The titles a search at the catalogs found, one row each: picture, title, year, catalog, kind, original title or author and two lines of the description. What the keys of a row do comes from outside
/// (<paramref name="actions"/>): adding a title, matching a work anew. The row named by <paramref name="focus"/> takes the cursor, so a window that is written again after a press shows it.
/// </summary>
public sealed class MetadataHits(IReadOnlyList<MetadataHit> rows, Cell<MetadataHit> actions, long? focus = null)
{
    public Table<MetadataHit> Table(IComponent? foot, int waiting) => new([.. rows], [new("works.add.col", Title) { Wrap = true, KeepWide = true }], "works.add.none")
    {
        Explorer = true, Key = "metadata-hits", ShowActionsOnPhone = true, TwoWordActions = true, Foot = foot, Waiting = waiting,
        Empty = new EmptyState(Ic.Search, "works.add.none", "works.add.none_text"), Actions = actions,
    };

    /// <summary>The name of a catalog; they are proper names in every language.</summary>
    public static string ProviderName(string key) => key switch
    {
        "tmdb" or "tmdb_movie" or "tmdb_tv" => "TMDB", "tvdb" => "TheTVDB", "anilist" => "AniList", "openlibrary" => "Open Library", "musicbrainz" => "MusicBrainz", "igdb" => "IGDB",
        "syosetu" => "Narō", "preview" => "Vorschau / Preview", _ => key,
    };

    private void Title(ref Html h, MetadataHit hit)
    {
        var result = hit.Result;
        h.Open(Tag.Div); h.Class("row"u8);
        new Avatar(result.Title) { Square = true, Size = AvatarSize.Head, Image = MediaCards.Image(result.PosterUrl, 250) }.Write(ref h);
        h.Open(Tag.Div); h.Class("g"u8);
        h.Open(Tag.B);
        if (hit.Key == focus) { h.Set(Attr.Tabindex, "-1"); h.Flag(Attr.Autofocus); }
        h.Text(result.Title);
        h.Close(Tag.B);
        h.Open(Tag.Br);
        var other = result.Author ?? (string.Equals(result.OriginalTitle, result.Title, StringComparison.OrdinalIgnoreCase) ? null : result.OriginalTitle);
        new Muted(new Compose((ref Html m) =>
        {
            if (result.ReleaseYear is { } year) m.Text(year.ToString(CultureInfo.InvariantCulture) + " · ");
            m.Text(ProviderName(result.Namespace) + " · ");
            m.T("works.kind." + hit.Question.Kind);
            if (other is not null) m.Text(" · " + other);
        })) { Inline = true }.Write(ref h);
        if (hit.Note is { } note) { h.Open(Tag.Br); new StateChip(note, "fail").Write(ref h); }
        if (result.Overview is { Length: > 0 } overview) new MoreText(overview, 2).Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
