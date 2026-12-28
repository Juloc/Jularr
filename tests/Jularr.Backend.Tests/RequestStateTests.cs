using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Logic.Acquisition;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // The stored state of a viewer's request: what each stored status says, which languages a search saw, and who may read it.
    [TestClass]
    public sealed class RequestStateTests
    {
        [TestMethod]
        [DataRow(AcquisitionRequestStatusType.Open, false, "no_candidates", RequestStateType.AwaitingApproval)]
        [DataRow(AcquisitionRequestStatusType.Approved, false, null, RequestStateType.Searching)]
        [DataRow(AcquisitionRequestStatusType.Searching, false, "grabbed", RequestStateType.Searching)]
        [DataRow(AcquisitionRequestStatusType.Searching, false, "indexers_unavailable", RequestStateType.Searching)]
        [DataRow(AcquisitionRequestStatusType.Searching, false, "no_candidates", RequestStateType.NotFound)]
        [DataRow(AcquisitionRequestStatusType.Searching, false, "manual_review", RequestStateType.NotFound)]
        [DataRow(AcquisitionRequestStatusType.Searching, true, "no_candidates", RequestStateType.Downloading)]
        [DataRow(AcquisitionRequestStatusType.Downloading, true, "grabbed", RequestStateType.Downloading)]
        [DataRow(AcquisitionRequestStatusType.Importing, false, "grabbed", RequestStateType.Downloading)]
        [DataRow(AcquisitionRequestStatusType.Completed, true, "grabbed", RequestStateType.Done)]
        [DataRow(AcquisitionRequestStatusType.Failed, false, null, RequestStateType.NotFound)]
        [DataRow(AcquisitionRequestStatusType.Rejected, false, null, RequestStateType.Rejected)]
        [DataRow(AcquisitionRequestStatusType.Cancelled, false, null, RequestStateType.Rejected)]
        public void Read_MapsEveryStoredStatus(AcquisitionRequestStatusType status, bool isDownloading, string? outcomeKey, RequestStateType expected) =>
            Assert.AreEqual(expected, RequestStateLogic.Read(status, isDownloading, outcomeKey, ["de"], "de"));

        [TestMethod]
        [DataRow(RequestStateType.Searching, true, "indexers_unavailable", "", "search_paused")]
        [DataRow(RequestStateType.Searching, false, "download_storage_reserve", "", "storage_full")]
        [DataRow(RequestStateType.Searching, false, "download_storage_unavailable", "", "storage_unavailable")]
        [DataRow(RequestStateType.Searching, false, "indexers_unavailable", "", "sources_unavailable")]
        [DataRow(RequestStateType.Searching, false, "grabbed", "download_storage_reserve", null)]
        [DataRow(RequestStateType.Downloading, false, null, "download_storage_reserve", "storage_full")]
        [DataRow(RequestStateType.Downloading, false, null, "import_storage_full", "storage_full")]
        [DataRow(RequestStateType.Downloading, false, null, "download_storage_unavailable", "storage_unavailable")]
        [DataRow(RequestStateType.Downloading, false, null, "import_storage_unavailable", "storage_unavailable")]
        [DataRow(RequestStateType.Downloading, true, "indexers_unavailable", "import_target_conflict", null)]
        [DataRow(RequestStateType.NotFound, true, "no_candidates", "", null)]
        [DataRow(RequestStateType.AwaitingApproval, true, null, "", null)]
        public void BlockedReason_NamesWhatHoldsARunningRequestUp(RequestStateType state, bool isSearchPaused, string? outcomeKey, string attentionKey, string? expected) =>
            Assert.AreEqual(expected, RequestStateLogic.BlockedReason(state, isSearchPaused, outcomeKey, attentionKey.Length == 0 ? [] : [attentionKey]));

        [TestMethod]
        public void Read_NothingFoundCountsOnlyForASearchThatAskedForTheLanguage()
        {
            Assert.AreEqual(RequestStateType.Searching, RequestStateLogic.Read(AcquisitionRequestStatusType.Searching, false, "no_candidates", null, "de"));
            Assert.AreEqual(RequestStateType.Searching, RequestStateLogic.Read(AcquisitionRequestStatusType.Searching, false, "no_candidates", ["en"], "de"));
            Assert.AreEqual(RequestStateType.NotFound, RequestStateLogic.Read(AcquisitionRequestStatusType.Searching, false, "no_candidates", [], "de"));
        }

        [TestMethod]
        public void FoundLanguages_AreThoseOfTheStoredResult_WithoutOtherTitlesAndUnusableReleases()
        {
            var evaluations = new[]
            {
                Evaluation("A (EN)", ["EN"], ReleaseIdentityEvidence.Exact("title")),
                Evaluation("A (JA)", ["jpn", "ENG"], ReleaseIdentityEvidence.Strong("title")),
                Evaluation("B (FR)", ["FR"], ReleaseIdentityEvidence.Conflict("title")),
                Evaluation("A (ES)", ["ES"], ReleaseIdentityEvidence.Exact("title"), safety: "Blocked")
            };

            CollectionAssert.AreEqual(new[] { "en", "ja" }, RequestStateLogic.FoundLanguages(evaluations));

            var described = RequestStateLogic.Describe(new RequestStateData(1, 10, AcquisitionRequestStatusType.Searching, false, null, "manual_review", ["ja"], ["en", "ja"], "ja"));
            Assert.AreEqual(RequestStateType.NotFound, described.RequestStateTypeId);
            CollectionAssert.AreEqual(new[] { "en" }, described.FoundLanguages);
        }

        [TestMethod]
        public async Task RequestState_IsReadOnlyByItsRequester()
        {
            await using var host = await Host.CreateAsync(media: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 1, 'Movie');
                INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId") VALUES (10, 202, 42, 1);
                """);
            using var anonymous = await host.SendAsync(HttpMethod.Get, "/api/v1/works/10/request-state");
            Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());

            // Another viewer's request reads as missing.
            using var foreign = await host.SendAsync(HttpMethod.Get, "/api/v1/works/10/request-state");
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);

            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/works/10/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            using var own = await host.SendAsync(HttpMethod.Get, "/api/v1/works/10/request-state");
            Assert.AreEqual(HttpStatusCode.OK, own.StatusCode, await own.Content.ReadAsStringAsync());
            var read = (await own.Content.ReadFromJsonAsync<RequestStateV1>())!;
            Assert.AreEqual((RequestStateType.Searching, "de"), (read.RequestStateTypeId, read.SearchLanguage));
            Assert.IsNull(read.BlockedReasonKey);

            await host.Fixture.RunSqlAsync("""INSERT INTO "WorkerJobs" ("Key", "IsPaused") VALUES ('wantedSearch', TRUE) ON CONFLICT ("Key") DO UPDATE SET "IsPaused" = TRUE;""");
            using var paused = await host.SendAsync(HttpMethod.Get, "/api/v1/works/10/request-state");
            Assert.AreEqual("search_paused", (await paused.Content.ReadFromJsonAsync<RequestStateV1>())!.BlockedReasonKey);
        }

        [TestMethod]
        public async Task RequestLanguage_ChangesOnlyTheViewersOwnRequest()
        {
            await using var host = await Host.CreateAsync(media: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 1, 'Movie');
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId") VALUES (900, 10, 202, 42, 1);
                """);
            using var anonymous = await host.SendAsync(HttpMethod.Put, "/api/v1/requests/900", new UpdateOwnRequestDataV1("ja"));
            Assert.AreNotEqual(HttpStatusCode.OK, anonymous.StatusCode);

            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());

            using var foreign = await host.SendAsync(HttpMethod.Put, "/api/v1/requests/900", new UpdateOwnRequestDataV1("ja"));
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\" WHERE \"ContentLanguage\" IS NOT NULL"));

            using var foreignKeep = await host.SendAsync(HttpMethod.Put, "/api/v1/requests/900", new UpdateOwnRequestDataV1(keepSearching: true));
            Assert.AreEqual(HttpStatusCode.NotFound, foreignKeep.StatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\" WHERE \"KeepSearching\""));

            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/works/10/requests", new CreateRequestDataV1(1));
            var request = (await created.Content.ReadFromJsonAsync<CreateRequestResultV1>())!;
            using var changed = await host.SendAsync(HttpMethod.Put, "/api/v1/requests/" + request.Id, new UpdateOwnRequestDataV1("jpn"));
            Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode, await changed.Content.ReadAsStringAsync());
            using var own = await host.SendAsync(HttpMethod.Get, "/api/v1/works/10/request-state");
            Assert.AreEqual("ja", (await own.Content.ReadFromJsonAsync<RequestStateV1>())!.SearchLanguage);
            Assert.AreEqual("ja", await host.ScalarAsync("SELECT \"FirstLanguage\"::text FROM \"WantedItemChains\" WHERE \"Position\" = 1"));
        }

        private static CandidateEvaluation Evaluation(string title, string[] languages, ReleaseIdentityEvidence identity, string? safety = null)
        {
            var candidate = new SelectionCandidate(title, ReleaseParser.Parse(title), null, "indexer", 1, null, identity, new SelectionCoverage(1, 1, 0))
            {
                Languages = languages,
                SafetyRejection = safety
            };
            return new CandidateEvaluation(candidate, SelectionDecision.ManualReview, null, 0, []);
        }
    }
}
