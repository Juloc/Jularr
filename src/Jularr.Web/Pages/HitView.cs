using System.Globalization;
using Base.Ui;
using Jularr.Backend.Service.Admin.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// One found title in full, in the window of a search: its cover, name, original title or author, kind, year, catalog and the whole description, its key and the catalog's own page. The cross and the key at the foot lead back to the hits.
/// </summary>
internal static class HitView
{
    public static DialogCard Card(string titleKey, TitleSearch search, MetadataHit hit)
    {
        var result = hit.Result;
        var key = search.Key(hit);
        var facts = string.Join(" · ", new[] { search.KindWord(hit), result.ReleaseYear?.ToString(CultureInfo.InvariantCulture), MetadataHits.ProviderName(result.Namespace),
            string.Equals(result.OriginalTitle, result.Title, StringComparison.OrdinalIgnoreCase) ? null : result.OriginalTitle, result.Author }.OfType<string>());
        IComponent act = key.Post is { } post
            ? new PostButton(post.Action, key.TextKey) { IconName = key.Icon, Kind = ButtonKind.Primary, Fields = post.Fields }
            : key.Href is { } to ? new LinkButton(to, key.TextKey, ButtonKind.Primary) { IconName = key.Icon, Dialog = key.InWindow } : new StateChip(key.TextKey, "ok");
        IComponent[] keys = CatalogPage(hit) is { } page
            ? [act, new LinkButton(page, "works.add.view_at", ButtonKind.Neutral) { IconName = Ic.Right, NewTab = true, Words = [("name", MetadataHits.ProviderName(result.Namespace))] }]
            : [act];
        // the card of a thing one can take: the upright cover (or the sign of its kind) at the left, everything said of it beside it; a title's head cannot stand in a window
        var card = new TakeCard(result.Title)
        {
            Image = MediaCards.Image(result.PosterUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(result.PosterUrl, MediaCards.PosterWidth),
            Square = hit.Question.MediaTypeId == Backend.Data.Enums.Media.MediaType.Music, KindIcon = MediaCards.KindIcon(hit.Question.MediaTypeId, hit.Question.MediaSubtypeId),
            Sub = new Compose((ref Html h) =>
            {
                h.Text(facts);
                if (result.Overview is { Length: > 0 } overview) { h.Open(Tag.Br); h.Open(Tag.Br); h.Text(overview); }
            }),
            Key = new El(Tag.Div, keys).Class("cluster"),
        };
        var back = search.Address + "&at=" + hit.Key.ToString(CultureInfo.InvariantCulture);
        return new DialogCard(titleKey, back, [card], [], [new LinkButton(back, "works.add.back", ButtonKind.Quiet) { IconName = Ic.Left, Dialog = true }], 'w') { CrossGoesBack = true };
    }

    /// <summary>The catalog's own page of a title, only where namespace and id name it for certain (IGDB names its pages by words, so it has none).</summary>
    internal static string? CatalogPage(MetadataHit hit)
    {
        var (catalog, id) = (hit.Result.Namespace, hit.Result.ExternalId);
        var number = id.Length > 0 && id.All(char.IsAsciiDigit);
        return catalog switch
        {
            "tmdb_movie" when number => "https://www.themoviedb.org/movie/" + id,
            "tmdb_tv" when number => "https://www.themoviedb.org/tv/" + id,
            "tvdb" when number => "https://thetvdb.com/dereferrer/series/" + id,
            "anilist" when number => (hit.Question.MediaTypeId == Backend.Data.Enums.Media.MediaType.Book ? "https://anilist.co/manga/" : "https://anilist.co/anime/") + id,
            "openlibrary" when id.StartsWith("OL", StringComparison.Ordinal) && id.EndsWith('W') => "https://openlibrary.org/works/" + Uri.EscapeDataString(id),
            "musicbrainz" when Guid.TryParse(id, out _) => "https://musicbrainz.org/release-group/" + id,
            "syosetu" when id.All(char.IsAsciiLetterOrDigit) => "https://ncode.syosetu.com/" + id + "/",
            _ => null,
        };
    }
}
