using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // The first Owner, created in setup and signed in again, as every browser test starts.
    internal static class Owner
    {
        // The sign-in name and a strong password (12+ characters, lower and upper case, digit, special).
        public const string Username = "owner_e2e";
        public const string Password = "E2e-Owner-Password-123!";

        // The setup code of base's first setup on the instances of these tests (BASE_SETUP_CODE).
        public const string SetupCode = "TEST-CODE-0000";

        // The Owner is created in the real setup; the rest of the wizard is shortened to its end by marking it finished, so the test reaches the application itself.
        // The wizard has its own tests (SetupFlowTests).
        public static async Task SetUpAndSignInAsync(IPage page)
        {
            await CreateAsync(page);
            await JularrInstance.Latest!.RunSqlAsync("UPDATE \"InstanceSetupState\" SET \"CompletedAt\" = now(), \"SetupStepTypeId\" = 12");
            await page.GotoAsync("/discover");
        }

        // Creates the first account on base's setup page; the first visit of an old page then makes it Jularr's Owner and stays in the old wizard, signed in.
        public static async Task CreateAsync(IPage page)
        {
            await page.GotoAsync("/setup");
            await page.FillAsync("[name=code]", SetupCode);
            await page.Locator("form button[type=submit]").First.ClickAsync();
            // the language and the time zone as they are offered
            await Assertions.Expect(page.Locator("input[name=step][value=welcome]")).ToBeAttachedAsync();
            await page.Locator("form button[type=submit]").Last.ClickAsync();
            await page.FillAsync("[name=user]", Username);
            // a password, not the passkey that is offered first where the address can have one
            var password = page.Locator("label:has(input[name=way][value=password])");
            if (await password.CountAsync() > 0) await password.ClickAsync();
            await page.FillAsync("[name=password]", Password);
            await page.Locator("form button[type=submit]").Last.ClickAsync();
            await page.WaitForLoadStateAsync();
            await page.GotoAsync("/");
            await page.WaitForURLAsync("**/Setup**");
        }
    }
}
