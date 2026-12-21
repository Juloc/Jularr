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
/// is never sent). "Test" posts the same form with the typed values and saves nothing; the old page had no test for these providers (only for the media servers), so the test says whether a key is there and does not ask the provider.
/// The media servers (Plex, Jellyfin, Emby) and the catalogue are not here: their tabs lead to the old host's pages. The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 16384), Budget(Trips = 8)]
public sealed class ProvidersPage(BaseSessionBridge bridge, ReadProvidersV1 read, UpdateProviderV1 update, SaveProviderSecretV1 saveSecret) : Page
{
    public const string Path = "/admin/integrations";
    private const string FormId = "providers-form";

    // The cards follow this order: films and series first, then books, music, games. Only these are metadata providers; the media servers have their own page.
    private static readonly string[] Order = ["tmdb", "tvdb", "anilist", "syosetu", "openlibrary", "musicbrainz", "igdb", "hardcover", "acoustid"];

    // Providers that take a key (IGDB and AniList add the application's public id).
    private static readonly string[] KeyProviders = ["tmdb", "tvdb", "igdb", "anilist", "hardcover", "acoustid"];
    private static readonly string[] IdProviders = ["igdb", "anilist"];

    private IReadOnlyList<ProviderDetailsV1> _providers = [];

    // what a test said, by provider key: the text of the answer and whether it is good
    private readonly Dictionary<string, (string TextKey, bool Good)> _tested = [];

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
            // the service would remove the stored key when it gets no secret, so the public id alone cannot be saved
            if (client.Length > 0 && secret.Length == 0 && provider.HasSecret) wrong[SecretField(provider.Key)] = "required";
            if (client.Length > 0 && !IdProviders.Contains(provider.Key)) wrong[ClientField(provider.Key)] = "invalid";
            if (secret.Length > 0 && !KeyProviders.Contains(provider.Key)) wrong[SecretField(provider.Key)] = "invalid";
        }

        // a test: nothing is saved, the typed values stay in their fields, the card says what it found
        if (form.Get("test") is { Length: > 0 } testKey)
        {
            var tested = providers.FirstOrDefault(provider => provider.Key == testKey);
            if (tested is null) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            var typed = form.Get(SecretField(tested.Key)).Trim().Length > 0;
            _tested[tested.Key] = !KeyProviders.Contains(tested.Key) ? ("providers.test.no_key", true) : typed || tested.HasSecret ? ("providers.test.key_found", true) : ("providers.test.key_missing", false);
            return PageResult.Again(new Error(ErrorKind.Invalid, "tested", "Tested, nothing saved.", TextKey: "providers.tested"));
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
        page.Add(Tabs());
        var children = new List<IComponent>();
        foreach (var provider in _providers) children.Add(CardOf(provider));
        if (_providers.Count == 0) children.Add(new Muted("providers.none"));
        children.Add(new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)) { Pill = true, ShowOnChangeOf = FormId });
        page.Add(new Form(Path, [.. children]) { Id = FormId });
    }

    /// <summary>The tabs: the providers are this page; the media servers and the catalogue still lead to the old host's pages.</summary>
    private static IComponent Tabs() => new Tabs("providers.tabs",
        new NavLink(Path, "providers.tab.providers", true),
        new NavLink("/Admin/Providers?view=servers", "providers.tab.servers"),
        new NavLink("/Admin/Catalog", "providers.tab.catalog")) { Wrap = true };

    private IComponent CardOf(ProviderDetailsV1 provider)
    {
        var key = provider.Key;
        var needsKey = KeyProviders.Contains(key);
        var typedKey = _tested.Count > 0;      // after a test the typed keys stay in their fields; after a failed save they are typed anew
        var children = new List<IComponent> { new Muted("providers.hint." + key) };
        children.Add(new FormSwitch(EnabledField(key), "providers.enabled", Form, provider.IsEnabled));
        if (needsKey)
        {
            if (IdProviders.Contains(key)) children.Add(new FormControl(ClientField(key), "providers.client_id." + key, Form, ControlKind.Text, 200).Raw().Hint("providers.client_id_hint"));
            var field = new FormControl(SecretField(key), "providers.key." + key, Form, ControlKind.Password, 500).Raw().Hints("new-password").Hint(provider.HasSecret ? "providers.key_stored" : "providers.key_missing");
            if (provider.HasSecret) field = field.Placeholder("providers.stored");
            children.Add(typedKey ? field : field.NoEcho());
        }

        if (_tested.TryGetValue(key, out var result)) children.Add(NoticeOf(result));
        children.Add(new Button("providers.test", ButtonKind.Tonal) { Name = "test", Value = key, IconName = Ic.Check, NoValidate = true });
        return new Card("providers.name." + key, [.. children]) { Action = State(provider), Id = "provider-" + key };
    }

    private static IComponent NoticeOf((string TextKey, bool Good) result) => result.Good ? Notice.Ok(result.TextKey) : Notice.Warn(result.TextKey);

    // off, still needs its key, or ready
    private static IComponent State(ProviderDetailsV1 provider) =>
        !provider.IsEnabled ? new StateChip("providers.state.off", "paused")
        : KeyProviders.Contains(provider.Key) && !provider.HasSecret ? new StateChip("providers.state.setup", "fail")
        : new StateChip("providers.state.ready", "ok");
}
