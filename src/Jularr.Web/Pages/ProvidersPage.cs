using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Admin.Provider.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Providers (the metadata providers): one card each with what it gives, its state, the switch and, when it takes one, the key. ONE form and ONE save for every card (the owner, 2026-12-20): the backend's
/// <see cref="UpdateProviderV1"/> for a switch that changed and <see cref="SaveProviderSecretV1"/> for a key that was typed. A key field never shows the stored key; empty keeps it (the old service would remove the key on an empty save, so an empty field
/// is never sent). There is no Test button: the old page had no test for these providers and the backend has no check per provider (not built).
/// The media servers (Plex, Jellyfin, Emby) are not here (their tab is <see cref="MediaServersPage"/>); the Discover catalogue is <see cref="CatalogPage"/>. The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 16384), Budget(Trips = 8)]
public sealed class ProvidersPage(BaseSessionBridge bridge, ReadProvidersV1 read, UpdateProviderV1 update, SaveProviderSecretV1 saveSecret) : Page
{
    public const string Path = "/admin/integrations";
    private const string FormId = "providers-form";

    // The cards follow this order: films and series first, then books, music, games. Only these are metadata providers; the media servers have their own page.
    private static readonly string[] Order = ["tmdb", "tvdb", "tvmaze", "anilist", "syosetu", "openlibrary", "musicbrainz", "igdb", "hardcover", "acoustid"];

    // Providers that take a key (IGDB and AniList add the application's public id).
    private static readonly string[] KeyProviders = ["tmdb", "tvdb", "igdb", "anilist", "hardcover", "acoustid"];
    private static readonly string[] IdProviders = ["igdb", "anilist"];

    private IReadOnlyList<ProviderDetailsV1> _providers = [];

    private static bool Known(ProviderDetailsV1 provider) => Array.IndexOf(Order, provider.Key) >= 0;

    private async Task<IReadOnlyList<ProviderDetailsV1>> ReadAsync(CancellationToken ct) =>
        [.. (await read.ExecuteAsync<PageResult<ProviderDetailsV1>>(new ReadProvidersParametersV1(1, 100), ct)).Items.Where(Known).OrderBy(provider => Array.IndexOf(Order, provider.Key))];

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _providers = await ReadAsync(c.Ct);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var providers = await ReadAsync(c.Ct);

        // what was typed, checked here; the backend checks again
        var wrong = new Dictionary<string, string>();
        foreach (var provider in providers)
        {
            var secret = form.Get(SecretField(provider.Key)).Trim();
            var client = form.Get(ClientField(provider.Key)).Trim();
            if (secret.Length > 500) wrong[SecretField(provider.Key)] = "too_long";
            if (client.Length > 200) wrong[ClientField(provider.Key)] = "too_long";
            // the service would remove the stored key when it gets no secret, and with none stored the id would be dropped, so the public id alone cannot be saved
            if (client.Length > 0 && secret.Length == 0) wrong[SecretField(provider.Key)] = "required";
            if (client.Length > 0 && !IdProviders.Contains(provider.Key)) wrong[ClientField(provider.Key)] = "invalid";
            if (secret.Length > 0 && !KeyProviders.Contains(provider.Key)) wrong[SecretField(provider.Key)] = "invalid";
        }

        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        try
        {
            foreach (var provider in providers)
            {
                var on = form.Get(EnabledField(provider.Key)) == "1";
                if (on != provider.IsEnabled)
                    await update.ExecuteAsync<UpdateResult>(new UpdateProviderParametersV1(provider.Id), new UpdateProviderDataV1(on, provider.IsEnabled), c.Ct);
                var secret = form.Get(SecretField(provider.Key)).Trim();
                if (secret.Length == 0) continue;
                var client = form.Get(ClientField(provider.Key)).Trim();
                await saveSecret.ExecuteAsync<UpdateResult>(new UpdateProviderParametersV1(provider.Id), new SaveProviderSecretDataV1(secret, client.Length == 0 ? null : client), c.Ct);
            }
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The providers could not be saved.", TextKey: "providers.err." + exception.Code));
        }

        return PageResult.Redirect(Path, "providers.hint.saved");
    }

    private static string EnabledField(string key) => "on-" + key;
    private static string SecretField(string key) => "secret-" + key;
    private static string ClientField(string key) => "client-" + key;

    public override void Define(PageBody page)
    {
        page.Title("providers.title").Layout("narrow stack");
        page.Add(IntegrationViews.Tabs(Path));
        var children = new List<IComponent>();
        foreach (var provider in _providers) children.Add(CardOf(provider));
        if (_providers.Count == 0) children.Add(new Muted("providers.none"));
        children.Add(new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)) { Pill = true, ShowOnChangeOf = FormId });
        page.Add(new Form(Path, [.. children]) { Id = FormId });
    }

    private IComponent CardOf(ProviderDetailsV1 provider)
    {
        var key = provider.Key;
        var needsKey = KeyProviders.Contains(key);
        var children = new List<IComponent> { new Muted("providers.hint." + key) };
        children.Add(new FormSwitch(EnabledField(key), "providers.enabled", Form, provider.IsEnabled));

        // What the provider's scheduled read did last, where there is one.
        if (provider.SyncedAt is { } synced) children.Add(new Muted(new SayAt("providers.synced", "at", new DateTimeOffset(DateTime.SpecifyKind(synced, DateTimeKind.Utc)))));
        if (provider.SyncFailedAt is { } failed) children.Add(new Muted(new SayAt("providers.sync_failed", "at", new DateTimeOffset(DateTime.SpecifyKind(failed, DateTimeKind.Utc)))));
        // TVmaze's licence asks for a link back.
        if (key == "tvmaze") children.Add(new QuietLink("https://www.tvmaze.com/", "providers.attribution.tvmaze"));
        if (needsKey)
        {
            if (IdProviders.Contains(key)) children.Add(new FormControl(ClientField(key), "providers.client_id." + key, Form, ControlKind.Text, 200).Raw().Hint("providers.client_id_hint"));
            var field = new FormControl(SecretField(key), "providers.key." + key, Form, ControlKind.Password, 500).Raw().Hints("new-password").Hint(provider.HasSecret ? "providers.key_stored" : "providers.key_missing");
            if (provider.HasSecret) field = field.Placeholder("providers.stored");
            children.Add(field.NoEcho());
        }

        return new Card("providers.name." + key, [.. children]) { Action = State(provider), Id = "provider-" + key };
    }

    // off, still needs its key, or ready
    private static IComponent State(ProviderDetailsV1 provider) =>
        !provider.IsEnabled ? new StateChip("providers.state.off", "paused")
        : KeyProviders.Contains(provider.Key) && !provider.HasSecret ? new StateChip("providers.state.setup", "fail")
        : new StateChip("providers.state.ready", "ok");
}
