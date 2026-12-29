using System.Net;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Nas;
using Jularr.Workers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jularr.Backend.Tests
{
    // The preview runs on a copy of real data: nothing may leave it. It closes the whole process, so no other test runs beside it.
    [TestClass]
    [DoNotParallelize]
    public sealed class PreviewModeTests
    {
        private static bool IsOn(string? word) => PreviewMode.IsOn(new ConfigurationBuilder().AddInMemoryCollection([new(PreviewMode.Setting, word)]).Build());

        [TestMethod]
        public void The_switch_is_off_by_default_and_refuses_a_typing_mistake()
        {
            Assert.IsFalse(IsOn(null));
            Assert.IsFalse(IsOn("false"));
            Assert.IsTrue(IsOn("true"));
            Assert.ThrowsExactly<InvalidOperationException>(() => IsOn("ture"));
        }

        [TestMethod]
        public void A_preview_runs_no_worker_but_those_that_touch_nothing_but_its_own_rows()
        {
            var workers = new ServiceCollection().AddJularrWorkers(preview: true).Where(service => service.ServiceType == typeof(IHostedService)).Select(service => service.ImplementationType).ToArray();
            CollectionAssert.AreEqual(new[] { typeof(LiveWorker), typeof(TasteWorker) }, workers);
            Assert.IsGreaterThan(15, new ServiceCollection().AddJularrWorkers().Count(service => service.ServiceType == typeof(IHostedService)));
        }

        [TestMethod]
        public async Task A_preview_reaches_no_other_machine_except_for_covers()
        {
            try
            {
                var services = new ServiceCollection();
                PreviewMode.Add(services);
                services.AddHttpClient("source").ConfigurePrimaryHttpMessageHandler(() => new Answering());
                services.AddHttpClient(nameof(CoverClient)).ConfigurePrimaryHttpMessageHandler(() => new Answering());
                await using var provider = services.BuildServiceProvider();
                var clients = provider.GetRequiredService<IHttpClientFactory>();

                await Assert.ThrowsExactlyAsync<HttpRequestException>(() => clients.CreateClient("source").GetAsync("http://source.invalid/"));
                Assert.AreEqual(HttpStatusCode.OK, (await clients.CreateClient(nameof(CoverClient)).GetAsync("http://covers.invalid/")).StatusCode);
                await Assert.ThrowsExactlyAsync<HttpRequestException>(() => new WakeOnLanClient().SendAsync("02:00:00:00:00:01", "127.0.0.1", CancellationToken.None));
            }
            finally
            {
                OutsideCalls.Open();
            }
        }

        private sealed class Answering : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
