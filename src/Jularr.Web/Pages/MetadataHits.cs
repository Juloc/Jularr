using System.Globalization;
using Base.Ui;
using Jularr.Backend.Service.Admin.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>The one key of a found title: a link (the title is here, take this match) or a post (add it). Without either the words only mark the row (the match a title has now).</summary>
public sealed record HitKey(string TextKey, string Icon, string? Href = null, MediaPost? Post = null)
{
    /// <summary>The address of the link opens in the same window (a step of it).</summary>
    public bool InWindow { get; init; }
}

/// <summary>
/// The titles a search at the catalogs found, in the list view of the library (<see cref="MediaItemList"/>): cover, title, kind, year, catalog, original title or author and two lines of the description. Where the title of a row
/// leads and what its key does come from outside: adding a title, matching a work anew. The row named by <paramref name="focus"/> takes the cursor, so a window that is written again after a press shows it.
/// </summary>
public sealed class MetadataHits(IReadOnlyList<MetadataHit> rows, Func<MetadataHit, string> href, Func<MetadataHit, HitKey> key, TextSet texts, long? focus = null)
{
    // from this size on a row of the list view has both lines of the description
    public MediaItemList List() => new([.. rows.Select(Item)]) { Size = 50 };

    /// <summary>The name of a catalog; they are proper names in every language.</summary>
    public static string ProviderName(string provider) => provider switch
    {
        "tmdb" or "tmdb_movie" or "tmdb_tv" => "TMDB", "tvdb" => "TheTVDB", "anilist" => "AniList", "openlibrary" => "Open Library", "musicbrainz" => "MusicBrainz", "igdb" => "IGDB", "syosetu" => "Narō",
        _ => provider,
    };

    /// <summary>The words beside the kind and the year: the catalog, then the author or the original title.</summary>
    public static string[] Facts(MetadataHit hit)
    {
        var result = hit.Result;
        var other = result.Author ?? (string.Equals(result.OriginalTitle, result.Title, StringComparison.OrdinalIgnoreCase) ? null : result.OriginalTitle);
        return other is null ? [ProviderName(result.Namespace)] : [ProviderName(result.Namespace), other];
    }

    private MediaItem Item(MetadataHit hit)
    {
        var (result, question) = (hit.Result, hit.Question);
        var action = key(hit);
        return new MediaItem(result.Title, href(hit))
        {
            Id = "hit-" + hit.Key.ToString(CultureInfo.InvariantCulture),
            Image = MediaCards.Image(result.PosterUrl, 250), KindIcon = MediaCards.KindIcon(question.MediaTypeId, question.MediaSubtypeId),
            Kind = MediaCards.Plain(texts, "works.kind." + question.Kind), Year = result.ReleaseYear?.ToString(CultureInfo.InvariantCulture), Facts = Facts(hit),
            Text = result.Overview is { Length: > 0 } overview ? overview : null,
            Line = hit.Key == focus || hit.Note is not null ? Said(hit, hit.Key == focus) : null,
            Primary = action.Href is { } to ? new LinkButton(to, action.TextKey, ButtonKind.Tonal) { IconName = action.Icon, Dialog = action.InWindow } : null,
            State = action.Href is null && action.Post is null ? new StateChip(action.TextKey, "ok") : null,
            PrimaryPost = action.Post, PrimaryPostKey = action.Post is null ? null : action.TextKey, PrimaryPostIcon = action.Post is null ? null : action.Icon,
        };
    }

    // what the last press said, and the place the window scrolls to
    private static IComponent Said(MetadataHit hit, bool takesFocus) => new Compose((ref Html h) =>
    {
        h.Open(Tag.Span);
        if (takesFocus) { h.Set(Attr.Tabindex, "-1"); h.Flag(Attr.Autofocus); }
        if (hit.Note is { } note) new StateChip(note, "fail").Write(ref h);
        else if (hit.IsAdded) new StateChip("works.add.added", "ok").Write(ref h);
        h.Close(Tag.Span);
    });
}
