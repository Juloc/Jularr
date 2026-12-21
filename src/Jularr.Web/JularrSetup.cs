using System.Reflection;
using Base.Core;
using Base.Ui;
using Base.Web;
using Jularr.Backend.Service.Core;

namespace Jularr.Web;

/// <summary>
/// Jularr's own setup as steps of base's guided setup (decisions 796 and 797 of base; it replaces the old wizard <c>/Setup/*</c>): after base's two door steps (language, the first account) the administrator
/// chooses how Jularr starts, then works through the pages where each thing is set up, then finishes. Each step's check reads Jularr's own setup checks (<see cref="JularrSetupState"/>),
/// the same ones the old wizard showed. A step whose page is not on this host yet is not shown (<see cref="Serves"/>); it appears by itself once that page is here.
/// Once the setup is finished, every step counts as done (the old installation's own setup was finished before).
/// </summary>
public static class JularrSetup
{
    public const string StartKey = "start";
    public const string FinishKey = "finish";

    /// <summary>The routes of this host's own pages, read once from their <see cref="PageAttribute"/>.</summary>
    private static readonly HashSet<string> Routes = [.. typeof(JularrSetup).Assembly.GetTypes()
        .Select(type => type.GetCustomAttribute<PageAttribute>()?.Route).OfType<string>()];

    /// <summary>Whether this host has a page at this path (the path of the step's link without its query).</summary>
    public static bool Serves(string link) => Routes.Contains(link.Split('?', '#')[0]);

    public static IReadOnlyList<SetupStep> Steps =>
    [
        new(StartKey, new("How Jularr starts", "Wie Jularr startet"), new("New, or taken over from Sonarr, Radarr, Readarr and Lidarr.", "Neu, oder übernommen aus Sonarr, Radarr, Readarr und Lidarr."),
            Pages.SetupStartPage.Path, MaySkip: false, call => Check(call, state => state.StartChosen)) { HasForm = true },
        Step("storage", new("Storage", "Speicher"), new("Where the libraries and downloads live.", "Wo die Bibliotheken und Downloads liegen."), "/admin/storage", state => !state.Missing("storage")),
        Step("takeover", new("Takeover", "Übernahme"), new("Read what Sonarr, Radarr, Readarr and Lidarr hold.", "Lesen, was Sonarr, Radarr, Readarr und Lidarr enthalten."), "/admin/sources/takeover",
            state => !state.Missing("takeover"), state => state.Start == Backend.Data.Enums.Instance.SetupStartType.Takeover),
        Step("features", new("Features", "Funktionen"), new("Which media and functions Jularr offers.", "Welche Medien und Funktionen Jularr anbietet."), "/admin/settings/features", state => !state.Missing("modules")),
        Step("profiles", new("Quality profiles", "Qualitätsprofile"), null, "/admin/profiles", null, state => state.HasModule("Acquisition")),
        Step("libraries", new("Libraries", "Bibliotheken"), new("A folder for every kind of media.", "Ein Ordner für jede Medienart."), "/admin/libraries", state => !state.Missing("library"), state => state.HasModule("Library")),
        Step("requests", new("Requests", "Anfragen"), new("What people may request and whether you approve it.", "Was Personen anfragen dürfen und ob du es freigibst."), Pages.RequestRulesPage.Path,
            state => !state.Missing("requests"), state => state.HasModule("Requests")),
        Step("sources", new("Indexers", "Indexer"), new("Where Jularr searches for releases.", "Wo Jularr nach Releases sucht."), "/admin/sources", state => !state.Missing("indexer"), state => state.HasModule("Acquisition")),
        Step("providers", new("Providers", "Anbieter"), new("The keys for the film, series and game data.", "Die Schlüssel für die Daten zu Filmen, Serien und Spielen."), "/admin/providers",
            state => !state.Missing("tmdb", "tvdb", "igdb", "anilist")),
        new(FinishKey, new("Finish", "Abschließen"), new("What is still missing, then done.", "Was noch fehlt, dann fertig."), Pages.SetupFinishPage.Path, MaySkip: false,
            call => Check(call, state => state.IsCompleted)) { HasForm = true },
    ];

    // A step on a page of the admin area: it may be put off, it is shown only while its page is here and it applies, and it is done when its check says so. A step without a check is
    // confirmed by the person; it is not shown once the setup is finished (nothing could mark it done there).
    private static SetupStep Step(string key, Localized title, Localized? text, string link, Func<SetupSnapshot, bool>? done, Func<SetupSnapshot, bool>? applies = null) =>
        new(key, title, text, link, MaySkip: true, done is null ? null : call => Check(call, state => state.IsCompleted || done(state)))
        {
            Applies = call => !Serves(link) ? ValueTask.FromResult(false)
                : Check(call, state => (done is not null || !state.IsCompleted) && (applies is null || applies(state))),
        };

    private static async ValueTask<bool> Check(SetupCall call, Func<SetupSnapshot, bool> rule) => rule(await call.Service<JularrSetupState>().ReadAsync(call.Ct));
}
