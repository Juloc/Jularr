using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>The size of cards and rows (0 to 100), one for every list page: this device's cookie first (<see cref="MediaView.SizeOf"/>), else what the person last chose on any device, kept with the account by <see cref="MediaSizePage"/>.</summary>
public static class MediaSizes
{
    internal const string Key = "media.zoom", EpisodeKey = "media.zoom.episodes";

    /// <summary>The size of the episodes of a title, apart from the covers': wide pictures want another one.</summary>
    internal const string EpisodeCookie = "episode_zoom";
    internal const string EpisodeField = "episodes";

    public static async ValueTask<int> OfEpisodesAsync(PageContext c)
    {
        if (Read(c.Request.Cookies[EpisodeCookie]) is { } here) return here;
        if (c.Caller is not { } caller) return MediaView.Default;
        var kept = await c.Request.HttpContext.RequestServices.GetRequiredService<SettingsStore>().GetAllAsync(caller.UserId, c.Ct);
        return Read(kept.GetValueOrDefault(EpisodeKey)) ?? MediaView.Default;
    }

    /// <summary>A size as the two classes base's stylesheet makes a number of (<c>pt-5 po-7</c>: 57), so no style stands in the page.</summary>
    internal static void Classes(ref Html h, int size)
    {
        h.Class("pt-" + (size / 10).ToString(CultureInfo.InvariantCulture)); h.Class("po-" + (size % 10).ToString(CultureInfo.InvariantCulture));
    }

    internal static int? Read(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var size) && size <= 100 ? size : null;

    public static async ValueTask<int> OfAsync(PageContext c)
    {
        // the account is asked only on a device that has no size of its own yet
        if (c.Caller is not { } caller || c.Request.Cookies.ContainsKey(MediaView.SizeCookie) || c.Query(MediaView.SizeField) is not null) return MediaView.SizeOf(c);
        var kept = await c.Request.HttpContext.RequestServices.GetRequiredService<SettingsStore>().GetAllAsync(caller.UserId, c.Ct);
        return MediaView.SizeOf(c, kept.TryGetValue(Key, out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : null);
    }
}

/// <summary>The post door of the size slider: keeps the size with the account.</summary>
[Page(Path, Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Trips = 3)]
public sealed class MediaSizePage(SettingsStore settings) : Page
{
    public const string Path = "/media-size";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (MediaSizes.Read(form.Get(MediaSizes.EpisodeField)) is { } episodes)
        {
            await settings.SetAsync(c.Caller!.UserId, MediaSizes.EpisodeKey, episodes.ToString(CultureInfo.InvariantCulture), c.Ct);
            return PageResult.Redirect(DiscoverQuery.Route);
        }
        if (MediaView.ReadPost(form) is not { } size) return PageResult.Fail(Error.Invalid("invalid", "A size is a whole number from 0 to 100."));
        await settings.SetAsync(c.Caller!.UserId, MediaSizes.Key, size.ToString(CultureInfo.InvariantCulture), c.Ct);
        return PageResult.Redirect(DiscoverQuery.Route);
    }

    public override void Define(PageBody page) { }
}
