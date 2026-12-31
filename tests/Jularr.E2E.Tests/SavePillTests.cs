using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // The page's one save pill: it counts what differs from the loaded page, discards in place and saves every changed form, keeping a failing form's error.
    [TestClass]
    public sealed class SavePillTests
    {
        [TestMethod]
        [Timeout(300_000)]
        public async Task NamingPage_SavesChangedFormsTogether_DiscardsInPlace_AndKeepsAFailingFormsError()
        {
            await using var jularr = await JularrInstance.StartAsync();
            await using var browser = await BrowserSession.StartAsync(jularr);
            var page = browser.Page;
            var asked = false;
            page.Dialog += (_, dialog) => { asked = true; _ = dialog.DismissAsync(); };
            await Owner.SetUpAndSignInAsync(page);
            await page.GotoAsync("/Admin/Instance/Naming");
            var pill = page.Locator("[data-save-pill]");
            var save = pill.GetByRole(AriaRole.Button, new() { Name = "Save changes", Exact = true });
            var file = page.Locator("form[data-form-kind$=UpdateNamingPatternDataV1] [name=File]").First;
            var replaces = page.Locator("form[data-form-kind$=UpdateNamingSettingsDataV1] [name=ReplacesIllegalCharacters]").First;
            var toggle = replaces.Locator("xpath=ancestor::label");
            await Assertions.Expect(pill).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator("[data-form-save]").First).ToBeHiddenAsync();

            // The pill is the last thing of the page to arrive; the forms' own buttons are gone before it, or the page would move when they go.
            Assert.IsTrue(await page.EvaluateAsync<bool>("""
                () => {
                    const pill = document.querySelector('[data-save-pill]'), home = pill.parentNode, next = pill.nextSibling;
                    pill.remove();
                    const buttons = [...document.querySelectorAll('[data-form-save]')];
                    const gone = buttons.length > 0 && buttons.every(button => getComputedStyle(button).display === 'none');
                    home.insertBefore(pill, next);
                    return gone;
                }
                """), "The save buttons show until the pill has arrived.");

            // Two changes show in the pill; discarding restores the saved page without asking.
            var original = await file.InputValueAsync();
            await file.FillAsync("{Title} ({Year}) pill");
            await toggle.ClickAsync();
            await Assertions.Expect(pill).ToContainTextAsync("2 changes");
            await Evidence.SaveAsync(page, "save-pill-desktop");
            await page.SetViewportSizeAsync(390, 844);
            await Evidence.SaveAsync(page, "save-pill-mobile");
            await page.SetViewportSizeAsync(1280, 720);
            await Steps.FollowAsync(page, pill.GetByRole(AriaRole.Button, new() { Name = "Discard", Exact = true }));
            await Assertions.Expect(pill).ToBeHiddenAsync();
            await Assertions.Expect(file).ToHaveValueAsync(original);
            await Assertions.Expect(replaces).ToBeCheckedAsync();

            // An empty file name fails on its own form; the other form is saved all the same.
            await file.FillAsync("");
            await toggle.ClickAsync();
            await Steps.FollowAsync(page, save);
            await Assertions.Expect(pill).ToContainTextAsync("1 not saved");
            await Assertions.Expect(page.Locator("form[data-save] [role=alert]")).ToHaveCountAsync(1);
            await Assertions.Expect(replaces).Not.ToBeCheckedAsync();

            // The corrected name is saved; a fresh load shows both values.
            await file.FillAsync("{Title} ({Year}) pill");
            await Steps.FollowAsync(page, save);
            await Assertions.Expect(pill.GetByRole(AriaRole.Button, new() { Name = "Saved", Exact = true })).ToBeVisibleAsync();
            await page.ReloadAsync();
            await Assertions.Expect(file).ToHaveValueAsync("{Title} ({Year}) pill");
            await Assertions.Expect(replaces).Not.ToBeCheckedAsync();

            Assert.IsFalse(asked, "Discarding or saving asked before leaving.");
        }

        [TestMethod]
        [Timeout(300_000)]
        public async Task AdministrationNumbers_ShowTheirUnit_StepWithTheirButtons_AndTheDockCountsThem()
        {
            await using var jularr = await JularrInstance.StartAsync();
            await using var browser = await BrowserSession.StartAsync(jularr);
            var page = browser.Page;
            await Owner.SetUpAndSignInAsync(page);
            var dock = page.Locator("[data-save-pill]");

            // A number steps with its own buttons, and the dock counts it.
            await page.GotoAsync("/Admin/Instance");
            // A unit sits quietly at the end of its field, inside the frame, and does not take part in the value.
            var interval = page.Locator("input[name=HistoryRetentionDays]");
            await Assertions.Expect(interval.Locator("xpath=following-sibling::*[contains(@class,'ui-field__suffix')]")).ToHaveTextAsync("days");
            Assert.AreEqual(1, await interval.Locator("xpath=ancestor::div[contains(@class,'ui-field__control--affixed')]").CountAsync());
            var keep = page.Locator("input[name=HistoryMegabytes]");
            var value = int.Parse(await keep.InputValueAsync(), System.Globalization.CultureInfo.InvariantCulture);
            await keep.Locator("xpath=following-sibling::*[contains(@class,'ui-field__stepper')]").GetByRole(AriaRole.Button, new() { Name = "Increase value" }).ClickAsync();
            await Assertions.Expect(keep).ToHaveValueAsync((value + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            await Assertions.Expect(dock).ToContainTextAsync("1 change");
            Assert.AreEqual(0, browser.Problems.Count, string.Join(Environment.NewLine, browser.Problems));
        }
    }
}
