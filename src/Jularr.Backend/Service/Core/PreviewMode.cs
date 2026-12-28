using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Media;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace Jularr.Backend.Service.Core
{
    // The switch JULARR_PREVIEW=true: a Jularr to click through on a copy of the data. No background job runs but the one that computes a profile's own rows of Discover, so nothing is searched, downloaded, imported,
    // renamed, cleaned up or reported, and no other machine is asked or told anything (download clients, sources, accounts, NAS, VPN, browser). Pages, playing and
    // reading work; what a button would start stays queued. Only covers are still fetched, from the providers' public image hosts, without a key.
    // Its media folders belong mounted read-only: a file is deleted by the request itself, not by a job.
    public static class PreviewMode
    {
        public const string Setting = "JULARR_PREVIEW";

        // Throws for a word it does not know: a typing mistake must not start a Jularr that works on real data.
        public static bool IsOn(IConfiguration configuration) => configuration[Setting]?.Trim().ToLowerInvariant() switch
        {
            null or "" or "false" or "off" => false,
            "true" or "on" => true,
            var word => throw new InvalidOperationException($"{Setting}: unknown word '{word}'. Use true or false.")
        };

        public static void Add(IServiceCollection services)
        {
            OutsideCalls.Close();
            services.AddSingleton<IHttpMessageHandlerBuilderFilter, ClosedClients>();
        }

        // Every registered client ends in a handler that refuses, whatever handler it was registered with.
        internal sealed class ClosedClients : IHttpMessageHandlerBuilderFilter
        {
            public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
            {
                next(builder);
                if (builder.Name != nameof(CoverClient)) builder.PrimaryHandler = new RefusingHandler();
            };
        }

        private sealed class RefusingHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                throw new HttpRequestException("This is a preview: it reaches no other machine.");
        }
    }
}
