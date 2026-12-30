using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // What a person presses on the new settings pages: a kind of notices is switched off and stays off, a paired device is renamed and taken away after the question.
    [TestClass]
    public sealed class PersonSettingsTests
    {
        [TestMethod]
        [Timeout(240_000)]
        public async Task APersonSwitchesAKindOff_AndRenamesAndRemovesAPairedDevice()
        {
            await using var jularr = await JularrInstance.StartAsync(new Dictionary<string, string>());
            await using var session = await BrowserSession.StartAsync(jularr);
            var page = session.Page;
            await Owner.SetUpAndSignInAsync(page);
            await jularr.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Notifications', 'Devices');
                INSERT INTO "AccountSessions" ("AccountId", "ActiveProfileId", "TokenHash", "ExpiresAt", "DeviceName", "DevicePlatform")
                SELECT "AccountId", "ProfileId", sha256('made-up'), now() + interval '30 days', 'Living room', 'Android TV' FROM "AccountProfiles" ORDER BY "AccountId" LIMIT 1
                """);

            await page.SetViewportSizeAsync(390, 844);
            await page.GotoAsync("/settings/notices");
            var rejected = page.GetByRole(AriaRole.Switch, new() { Name = "Request rejected" });
            await Assertions.Expect(rejected).ToBeCheckedAsync();
            await page.GetByText("Request rejected").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await Assertions.Expect(page.GetByText("Settings saved.")).ToBeVisibleAsync();
            await Assertions.Expect(rejected).Not.ToBeCheckedAsync();

            await page.GotoAsync("/settings/devices");
            await page.GetByRole(AriaRole.Link, new() { Name = "Edit device" }).ClickAsync();
            await page.GetByLabel("Device name").FillAsync("Kitchen");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await Assertions.Expect(page.GetByText("Kitchen").First).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Edit device" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Remove device" }).ClickAsync();
            await Assertions.Expect(page.GetByText("has to be paired again")).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Remove device" }).ClickAsync();
            await Assertions.Expect(page.GetByText("The device was removed.")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByText("Kitchen")).ToHaveCountAsync(0);
        }
    }
}
