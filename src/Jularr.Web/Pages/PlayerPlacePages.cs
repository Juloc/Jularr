using System.Globalization;
using System.Security;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Playback.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// Where the player and the reader stand while this host has none of its own: one friendly page that says so and leads back to the title, instead of an error for every "Play" and "Read". In a process that also serves the old host its pages answer first
/// (their address takes a number only, which is the closer match), so there nobody sees this one.
/// </summary>
public abstract class PlayerPlace(BaseSessionBridge bridge, ReadPlaybackItemV1 read) : JularrPage(bridge)
{
    private PlaybackItemV1? _item;

    protected abstract bool Reads { get; }

    public override async ValueTask Load(PageContext c)
    {
        // nothing of the title is told to somebody who may not see it: then the page says its one sentence and leads to the library
        if (!TitlePage.TryId(c.Route("id"), out var id)) return;
        await using var scope = await Bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return;
        try { _item = await read.ExecuteAsync<PlaybackItemV1>(new MediaAssetParametersV1(id), c.Ct); }
        catch (Exception e) when (e is KeyNotFoundException or SecurityException or UnauthorizedAccessException) { }
    }

    public override void Define(PageBody page)
    {
        var word = Reads ? "player_place.reads" : _item?.MediaAssetTypeId == MediaAssetType.Audio ? "player_place.listens" : "player_place.plays";
        if (_item is { } item) page.TitleOf(item.CanonicalTitle); else page.Title("title.title");
        var icon = Reads ? Ic.Book : _item?.MediaAssetTypeId == MediaAssetType.Audio ? Ic.Headphones : Ic.Film;
        page.Add(_item is { } known ? new EmptyState(icon, word, "player_place.text", TitlePage.AddressOf(known.WorkId), "player_place.back", Ic.Left) : new EmptyState(icon, word, "player_place.text", MyLibraryPage.Path, "player_place.library", Ic.Left));
    }
}

[Page("/Player/{id}", Base.Service.Permissions.Session), Budget(Calls = 1, Trips = 6)]
public sealed class PlayerPlacePage(BaseSessionBridge bridge, ReadPlaybackItemV1 read) : PlayerPlace(bridge, read)
{
    protected override bool Reads => false;
}

[Page("/Read/{id}", Base.Service.Permissions.Session), Budget(Calls = 1, Trips = 6)]
public sealed class ReaderPlacePage(BaseSessionBridge bridge, ReadPlaybackItemV1 read) : PlayerPlace(bridge, read)
{
    protected override bool Reads => true;
}
