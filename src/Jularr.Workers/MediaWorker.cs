using System.Security;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Worker;
using Jularr.Backend.Data.System.Acquisition.V1;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Data.System.Provider.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Acquisition.V1;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Backend.Service.System.Provider.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Workers
{
    // Secondary provider matching, the provider images of titles and their conversion to the chosen format run in slow passes beside the library.
    internal sealed class MediaWorker(TimeProvider time, WorkerJobs jobs, WorkerJobRunner runner) : PeriodicWorker(time, jobs, runner, WorkerGroupType.Media)
    {
        protected override async Task RunOnceAsync(CancellationToken ct)
        {
            await Runner.RunIfConnectedAsync("aniListSync", async (services, token) =>
                (await services.GetRequiredService<SyncAniListV1>().ExecuteAsync<UpdateResult>(new AniListSyncParametersV1(), default, token)).Success, ct);

            // The AniBridge mappings first, so a new release maps the anime of this pass.
            await Runner.RunAsync("animeMappings", (services, token) =>
                services.GetRequiredService<SyncAnimeMappingsV1>().ExecuteAsync<UpdateResult>(new MediaMatchParametersV1(), default, token), ct);

            // MyDubList's anime with a German dub, for the mark on cards and title pages.
            await Runner.RunAsync("animeDubs", (services, token) =>
                services.GetRequiredService<SyncAnimeDubsV1>().ExecuteAsync<UpdateResult>(new MediaMatchParametersV1(), default, token), ct);

            // The broadcast times of anime for the calendar, after the mappings that place them.
            await Runner.RunAsync("releaseTimes", (services, token) =>
                services.GetRequiredService<SyncReleaseTimesV1>().ExecuteAsync<UpdateResult>(new MediaMatchParametersV1(), default, token), ct);

            await Runner.RunAsync("aniListMatching", (services, token) =>
                services.GetRequiredService<MatchAniListV1>().ExecuteAsync<UpdateResult>(new MediaMatchParametersV1(), default, token), ct);

            // The relations AniList names for matched Works, while the AniList module is on.
            await Runner.RunAsync("aniListRelations", (services, token) =>
                services.GetRequiredService<SyncAniListRelationsV1>().ExecuteAsync<UpdateResult>(new MediaMatchParametersV1(), default, token), ct);

            // Games named by their file find their IGDB entry, then titles without description and cover are filled, three at a time with a pause for the provider.
            await Runner.RunWhileBusyAsync("metadataFill", async (services, token) =>
            {
                var games = (await services.GetRequiredService<MatchGamesV1>().ExecuteAsync<UpdateResult>(new MediaMatchParametersV1(), default, token)).Success;
                var details = (await services.GetRequiredService<FillWorkMetadataV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default, token)).Success;
                return games || details;
            }, TimeSpan.FromSeconds(5), ct);

            // Kind, discography and picture of a few artists of the library.
            await Runner.RunAsync("musicArtists", (services, token) =>
                services.GetRequiredService<RefreshMusicArtistsV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default, token), ct);

            // Titles with files and no target get a paused one, so every title page offers the same buttons.
            await Runner.RunWhileBusyAsync("wantedTargets", async (services, token) =>
                (await services.GetRequiredService<EnsureWantedTargetsV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default, token)).Success, TimeSpan.FromSeconds(2), ct);

            // The tags Jularr keeps itself follow the titles: media type, original language, genres, requesters.
            await Runner.RunAsync("autoTags", (services, token) =>
                services.GetRequiredService<RefreshAutoTagsV1>().ExecuteAsync<UpdateResult>(new AutoTagParametersV1(), default, token), ct);

            // Catalog titles nobody uses lose their details, then their rows; once a day.
            await Runner.RunAsync("catalogCleanup", (services, token) =>
                services.GetRequiredService<CleanCatalogTitlesV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default, token), ct);

            // Covers still named by a provider, a pass of twenty at a time with a short pause, and the images Discover shows first; then, a few at a time, the books and albums no provider names a cover for take the one in their own file.
            await Runner.RunWhileBusyAsync("covers", async (services, token) =>
            {
                var providers = (await services.GetRequiredService<StoreCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default, token)).Success;
                var files = (await services.GetRequiredService<StoreBookFileCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default, token)).Success;
                var albums = (await services.GetRequiredService<StoreAlbumFileCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default, token)).Success;
                var discover = false;
                try { discover = (await services.GetRequiredService<PrepareDiscoverCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default, token)).Success; }
                catch (SecurityException) { /* no lists are kept: the covers above do not wait for that module */ }
                return providers || files || albums || discover;
            }, TimeSpan.FromSeconds(2), ct);

            // Stored covers in another format than the Owner's, a few images per pass and a pause between passes.
            await Runner.RunWhileBusyAsync("coverBackfill", async (services, token) =>
                (await services.GetRequiredService<ConvertCoversV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default, token)).Success, TimeSpan.FromSeconds(3), ct);
        }
    }
}
