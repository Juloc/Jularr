using Base.Accounts;
using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // A visitor asks for an account, the Owner enables it; the new user requests a film, waits for approval and sees it arrive, without administration.
    [TestClass]
    public sealed class ProfilesTests
    {
        private const string Username = "viewer_e2e";
        private const string Password = "E2e-Viewer-Password-123!";

        [TestMethod]
        [Timeout(600_000)]
        public async Task Registration_NeedsTheOwner_RequestsNeedApproval_AdministrationStaysClosed()
        {
            using var folders = new Folders("Movies");
            var film = new FakeRelease("Big.Buck.Bunny.2008.1080p.WEB-DL.H264-JLR", "bunny", 2040,
                await Steps.WriteVideoAsync(null, Path.Combine(folders.Fixtures, "video.webm")));
            await using var fakes = await FakeServices.StartAsync(folders.Downloads);
            await using var jularr = await JularrInstance.StartAsync(new Dictionary<string, string>
            {
                ["Providers:Tmdb"] = fakes.Tmdb3.ToString(),
                ["Providers:Tvdb"] = fakes.Tvdb4.ToString(),
                ["Providers:Images:image.tmdb.org"] = fakes.Images.ToString(),
                ["Providers:Images:artworks.thetvdb.com"] = fakes.Images.ToString(),
                ["Storage:LocalPaths:0"] = folders.Library
            });
            await using var owner = await BrowserSession.StartAsync(jularr);
            await using var viewer = await BrowserSession.StartAsync(jularr);
            var page = owner.Page;
            var visitor = viewer.Page;

            try
            {
                await Owner.SetUpAndSignInAsync(page);
                await Steps.SetTmdbKeyAsync(page);
                await Steps.AddLibraryAsync(page, folders.Library, new LibraryPath("Movies", "Movie"));
                await Steps.AddUsenetAsync(page, fakes, "2000,2040");

                // While sign-up is closed (the installation's mode is "invite"), the sign-in page offers no account and there is no form.
                await SetSignUpAsync(page, "invite");
                await visitor.GotoAsync("/sign-in");
                await Assertions.Expect(visitor.Locator("[name=user]")).ToBeVisibleAsync();
                Assert.AreEqual(0, await visitor.Locator("a[href='/register']").CountAsync());
                Assert.AreEqual(404, (await visitor.GotoAsync("/register"))!.Status);
                Assert.AreEqual(0, await visitor.Locator("[name=password]").CountAsync());

                // A form that was loaded while it was open is refused once it is closed.
                await SetSignUpAsync(page, "approval");
                await visitor.GotoAsync("/register");
                await visitor.FillAsync("[name=user]", Username);
                await visitor.FillAsync("[name=password]", Password);
                await SetSignUpAsync(page, "invite");
                var refused = await visitor.RunAndWaitForResponseAsync(() => visitor.Locator("form button[type=submit]").First.ClickAsync(),
                    response => new Uri(response.Url).AbsolutePath == "/register" && response.Request.Method == "POST");
                Assert.AreEqual(404, refused.Status);
                Assert.AreEqual(0L, (long)(await jularr.ScalarAsync("SELECT count(*) FROM base.users WHERE name = '" + Username + "'"))!);
                viewer.Problems.Clear();

                // The visitor asks for an account: a password, then an authenticator and its recovery codes.
                await SetSignUpAsync(page, "approval");
                await visitor.GotoAsync("/sign-in");
                await visitor.Locator("a[href='/register']").ClickAsync();
                await visitor.FillAsync("[name=user]", Username);
                await visitor.FillAsync("[name=password]", Password);
                await visitor.Locator("form button[type=submit]").First.ClickAsync();
                var secret = (await visitor.Locator("code.secret").First.InnerTextAsync()).Replace(" ", "");
                var step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / Totp.StepSeconds;
                await visitor.Locator("[name=saved]").CheckAsync();
                await visitor.FillAsync("[name=totp]", Totp.Hotp(Base32.Decode(secret), step));
                await visitor.Locator("form:has([name=totp]) button[type=submit]").ClickAsync();
                await Assertions.Expect(visitor.Locator("a[href='/sign-in']")).ToBeVisibleAsync();

                // It cannot sign in before the Owner lets it in.
                await visitor.GotoAsync("/sign-in");
                await visitor.FillAsync("[name=user]", Username);
                await visitor.FillAsync("[name=password]", Password);
                await visitor.Locator("form button[type=submit]").First.ClickAsync();
                await visitor.WaitForLoadStateAsync();
                await visitor.GotoAsync("/discover");
                Assert.AreEqual("/sign-in", new Uri(visitor.Url).AbsolutePath, "A waiting person signed in.");

                var person = await jularr.ScalarAsync("SELECT id::text FROM base.users WHERE name = '" + Username + "'");
                await page.GotoAsync("/people/" + person + "/approve");
                await page.GetByRole(AriaRole.Button, new() { Name = "Let in", Exact = true }).ClickAsync();
                await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/people/" + person);

                // Let in, the same password and the authenticator's next code work; administration stays closed.
                await visitor.GotoAsync("/sign-in");
                await visitor.FillAsync("[name=user]", Username);
                await visitor.FillAsync("[name=password]", Password);
                await visitor.Locator("form button[type=submit]").First.ClickAsync();
                // a code works once: the one after that of the sign-up
                await visitor.FillAsync("[name=code]", Totp.Hotp(Base32.Decode(secret), step + 1));
                await visitor.Locator("form:has([name=code]) button[type=submit]").First.ClickAsync();
                await visitor.WaitForURLAsync(url => !url.Contains("/sign-in", StringComparison.Ordinal));
                viewer.Problems.Clear();
                var admin = await visitor.GotoAsync("/Admin/Accounts");
                Assert.AreEqual(403, admin!.Status);
                StringAssert.Contains(new Uri(visitor.Url).AbsolutePath, "/Account/AccessDenied");
                viewer.Problems.Clear();

                // The user's request waits for the Owner; once approved it is searched, downloaded and arrives.
                await Steps.RequestAsync(visitor, "Bunny", FakeServices.MovieTitle);
                await visitor.GotoAsync("/requests?list=all");
                await Assertions.Expect(visitor.Locator("#requests-list .media-item", new() { HasText = FakeServices.MovieTitle })).ToContainTextAsync("Waiting");
                await page.GotoAsync("/Admin/Requests");
                await Steps.SubmitAsync(page, Steps.ListRow(page, FakeServices.MovieTitle).Locator("form")
                    .Filter(new() { Has = page.GetByRole(AriaRole.Button, new() { Name = "Approve" }) }));
                fakes.Offer(film);
                await Steps.OpenSearchAsync(page, FakeServices.MovieTitle);
                await Steps.GrabAsync(page, film);
                await Steps.WaitForAvailableAsync(page, FakeServices.MovieTitle);
                await visitor.GotoAsync("/requests?list=all");
                await Assertions.Expect(visitor.Locator("#requests-list .media-item", new() { HasText = FakeServices.MovieTitle })).ToContainTextAsync("Available");

                CollectionAssert.AreEqual(Array.Empty<string>(), owner.Problems.ToArray());
                CollectionAssert.AreEqual(Array.Empty<string>(), viewer.Problems.ToArray());
            }
            catch (Exception exception) when (exception is not AssertInconclusiveException)
            {
                await Evidence.SaveAsync(page, "profiles-owner");
                await Evidence.SaveAsync(visitor, "profiles-viewer");
                throw;
            }
        }

        // The installation's mode of sign-up, saved by the Owner on its page.
        private static async Task SetSignUpAsync(IPage page, string mode)
        {
            await page.GotoAsync("/settings/installation");
            var choice = "input[name='people.registration'][value=" + mode + "]";
            await page.Locator("label:has(" + choice + ")").ClickAsync();
            await page.RunAndWaitForResponseAsync(() => page.Locator("form[action='/settings/installation'] button[type=submit]").ClickAsync(),
                response => new Uri(response.Url).AbsolutePath == "/settings/installation" && response.Request.Method == "POST");
            await page.GotoAsync("/settings/installation");
            await Assertions.Expect(page.Locator(choice)).ToBeCheckedAsync();
        }
    }
}
