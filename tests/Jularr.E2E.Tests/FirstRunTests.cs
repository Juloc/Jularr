using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // A fresh installation in a real browser: the Owner is created in setup, signs in, and every page of the menu opens cleanly.
    [TestClass]
    public sealed class FirstRunTests
    {
        [TestMethod]
        [Timeout(300_000)]
        public async Task FreshInstance_OwnerSetupSignInAndMenuPages_OpenWithoutErrors()
        {
            await using var jularr = await JularrInstance.StartAsync();
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync();
            var context = await browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = jularr.Address.ToString() });
            var page = await context.NewPageAsync();
            var problems = new ConcurrentQueue<string>();
            page.Console += (_, message) =>
            {
                if (message.Type == "error" && !IsProviderCover(message.Location)) problems.Enqueue(page.Url + ": " + message.Text);
            };
            page.PageError += (_, error) => problems.Enqueue(page.Url + ": " + error);
            page.Response += (_, response) =>
            {
                if (response.Status >= 500 && !IsProviderCover(response.Url)) problems.Enqueue(response.Url + ": HTTP " + response.Status);
            };

            try
            {
                // The first visit leads to setup, where the Owner is created, then signs in again.
                await Owner.SetUpAndSignInAsync(page);

                // Every menu entry opens with its content and without server or script errors.
                var links = await page.Locator("nav a[href^='/']").EvaluateAllAsync<string[]>("links => [...new Set(links.map(link => link.getAttribute('href')))]");
                Assert.IsTrue(links.Length > 5, "The menu shows too few pages: " + string.Join(", ", links));
                foreach (var link in links.Where(link => !link.StartsWith("/Account/Logout", StringComparison.Ordinal)))
                {
                    // The page itself is what is checked: covers of the real catalogs may load slowly or never in a test run.
                    var response = await page.GotoAsync(link, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    Assert.IsNotNull(response, link);
                    if (response.Status >= 400)
                    {
                        throw new InvalidOperationException("Menu route " + link + " returned HTTP " + response.Status
                            + " (current URL " + page.Url + ")");
                    }
                    Assert.AreEqual(1, await page.Locator("main").CountAsync(), link + " has no page content");
                }

                // On the pages that stay here the menu entries are pills; the wordmark follows the theme switch with the same colour transition as the other elements.
                await page.GotoAsync("/Account/Sessions");
                Assert.AreEqual("999px", await page.Locator(".nav-link").First.EvaluateAsync<string>("link => getComputedStyle(link).borderRadius"));
                StringAssert.Contains(await page.Locator(".sidebar-brand .shell-brand__name").EvaluateAsync<string>("name => getComputedStyle(name).transitionProperty"), "color");
                await page.GotoAsync("/Admin/System");

                // An entry of the administration's menu opens its page at once.
                await page.Locator(".app-sidebar--admin .menu-entry", new() { HasText = "Works" }).First.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/Admin/Works$"));

                // The calendar shows its week and switches to the month and the day.
                await page.GotoAsync("/calendar");
                var views = page.Locator(".calbar-segs");
                await Assertions.Expect(page.Locator(".rk-head").First).ToBeVisibleAsync();
                await views.Locator("a[href*='view=month']").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("view=month"));
                await Assertions.Expect(page.Locator(".rk-ta.today")).ToBeVisibleAsync();
                await views.Locator("a[href*='view=day']").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("view=day"));
                await Assertions.Expect(page.Locator("#calendar-days .rk-day").First).ToBeAttachedAsync();

                // On a phone the choice of the view stays inside the screen.
                await page.SetViewportSizeAsync(375, 812);
                await page.GotoAsync("/calendar?view=week");
                var choice = await page.Locator(".calbar-segs").BoundingBoxAsync();
                Assert.IsNotNull(choice);
                Assert.IsTrue(choice.X >= 0 && choice.X + choice.Width <= 375.5, "The choice of the view leaves the phone screen: " + choice.X + " + " + choice.Width);
                await page.SetViewportSizeAsync(1280, 720);

                CollectionAssert.AreEqual(Array.Empty<string>(), problems.ToArray(), string.Join(Environment.NewLine, problems));
            }
            catch
            {
                await Evidence.SaveAsync(page, "first-run");
                throw;
            }
        }

        // Covers of the real catalogs (Open Library, TMDB) are fetched through the server from sites this test does not control.
        private static bool IsProviderCover(string? address) => address?.Contains("/api/v1/covers/external", StringComparison.Ordinal) == true;
    }
}
