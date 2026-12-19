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

                // Menu entries are pills; the wordmark follows the theme switch with the same colour transition as the other elements.
                await page.GotoAsync("/");
                Assert.AreEqual("999px", await page.Locator(".nav-link").First.EvaluateAsync<string>("link => getComputedStyle(link).borderRadius"));
                StringAssert.Contains(await page.Locator(".sidebar-brand .shell-brand__name").EvaluateAsync<string>("name => getComputedStyle(name).transitionProperty"), "color");

                // The user menu has one link per administration area, each opening its first page at once; there an entry does the same.
                await page.Locator(".sidebar-secondary .nav-link", new() { HasText = "Maintenance" }).ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/Admin/System$"));
                await page.Locator(".app-sidebar--admin .menu-entry", new() { HasText = "Works" }).First.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/Admin/Works$"));

                // The calendar shows its month, switches to the week and the day in place, and opens its filter as a dialog.
                await page.GotoAsync("/Calendar");
                await Assertions.Expect(page.Locator(".calendar__grid")).ToBeVisibleAsync();

                // On a phone the status menu opens inside the screen.
                await page.SetViewportSizeAsync(375, 812);
                await page.GotoAsync("/Calendar");
                await page.Locator(".calendar__toolbar .select-link-menu__button").ClickAsync();
                var statusList = await page.Locator(".calendar__toolbar .select-link-menu[open] .select-link-menu__list").BoundingBoxAsync();
                Assert.IsNotNull(statusList);
                Assert.IsTrue(statusList.X >= 0 && statusList.X + statusList.Width <= 375.5, "The status menu leaves the phone screen: " + statusList.X + " + " + statusList.Width);
                await page.SetViewportSizeAsync(1280, 720);
                await page.GotoAsync("/Calendar");
                await page.GetByRole(AriaRole.Link, new() { Name = "Week", Exact = true }).ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("view=week"));
                await Assertions.Expect(page.Locator(".calendar__week")).ToBeVisibleAsync();
                await page.GetByRole(AriaRole.Link, new() { Name = "Day", Exact = true }).ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("view=day"));
                await Assertions.Expect(page.Locator(".calendar__strip-dates")).ToBeVisibleAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = "Filter", Exact = true }).ClickAsync();
                await Assertions.Expect(page.Locator("dialog.filter-dialog[open]")).ToBeVisibleAsync();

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
