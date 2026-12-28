using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Workers
{
    // Hosts opt in to background work; workers only run versioned System services.
    public static class WorkerRegistration
    {
        public static IServiceCollection AddJularrWorkers(this IServiceCollection services, bool preview = false)
        {
            // Tells the open pages what changed; it only reads.
            services.AddHostedService<LiveWorker>();
            // A preview (PreviewMode) does nothing by itself, except the rows of Discover that fit a profile: they are computed from its own copy of the data alone.
            if (preview) return services.AddHostedService<TasteWorker>();
            services.AddHostedService<OperationWorker>();
            services.AddHostedService<AcquisitionWorker>();
            services.AddHostedService<BrowserModuleWorker>();
            services.AddHostedService<DownloadWorker>();
            services.AddHostedService<ProviderSyncWorker>();
            services.AddHostedService<UsenetWorker>();
            services.AddHostedService<TorrentWorker>();
            services.AddHostedService<MediaWorker>();
            services.AddHostedService<StorageWorker>();
            services.AddHostedService<BackupWorker>();
            services.AddHostedService<MaintenanceWorker>();
            services.AddHostedService<TrickplayWorker>();
            services.AddHostedService<SubtitleWorker>();
            services.AddHostedService<SubtitlePreparationWorker>();
            services.AddHostedService<RecognitionWorker>();
            services.AddHostedService<DerivationWorker>();
            services.AddHostedService<TranslationWorker>();
            services.AddHostedService<TranslationMachineWorker>();
            services.AddHostedService<CatalogWorker>();
            services.AddHostedService<HealthWorker>();
            return services;
        }
    }
}
