#:package Microsoft.Playwright@1.64.1
#:property PublishAot=false
// The pictures for the README: signs in on a running local Jularr and saves a few PNGs. Pictures that come from outside the app
// (posters, backdrops, cover art, actor photos, provider logos) are never loaded: the app then shows its own empty placeholder, so
// nothing copyrighted is in a screenshot. Only the app's own icons and logos load. Reads from the instance, changes nothing.
// Usage: dotnet run scripts/readme-screens.cs -- <address> <owner.txt> <output folder>
using Microsoft.Playwright;

var address = args.Length > 0 ? args[0].TrimEnd('/') : "http://127.0.0.1:8190";
var ownerFile = args.Length > 1 ? args[1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/jularr-test/instances/main/owner.txt");
var output = args.Length > 2 ? args[2] : "docs/screenshots";
Directory.CreateDirectory(output);

// owner.txt holds "name=..." and "password=..." lines; the values are never printed.
var owner = File.ReadAllLines(ownerFile).Select(l => l.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0].Trim().ToLowerInvariant(), p => p[1].Trim());
var username = owner.FirstOrDefault(p => p.Key != "password").Value ?? throw new InvalidOperationException("owner.txt has no name line");
var password = owner.GetValueOrDefault("password") ?? throw new InvalidOperationException("owner.txt has no password line");

// Only these paths may load pictures: the app's own static files. Everything else that is an image (the media proxy, provider
// addresses, cover files) is cut off and replaced by the placeholder.
bool OwnImage(string url)
{
    if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url.StartsWith("data:", StringComparison.Ordinal);
    if (!url.StartsWith(address, StringComparison.Ordinal)) return false;
    var p = u.AbsolutePath;
    return p.StartsWith("/assets/", StringComparison.Ordinal) || p.StartsWith("/icons/", StringComparison.Ordinal) || p.StartsWith("/lib/", StringComparison.Ordinal)
        || p.EndsWith(".svg", StringComparison.Ordinal) || p.EndsWith("favicon.ico", StringComparison.Ordinal);
}
var blocked = new HashSet<string>();

// Background pictures set inline (backdrops) show as the soft accent tile of the placeholder instead.
const string Css = """
    [style*="url("]:not(svg):not(use) { background-image: none !important; background-color: var(--accent-soft) !important; }
    img[src*="://"]:not([src^="/"]) { visibility: hidden !important; }
    """;

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });

async Task<IPage> NewPage(int width, int height, ColorScheme scheme)
{
    var context = await browser.NewContextAsync(new()
    {
        ViewportSize = new() { Width = width, Height = height },
        HasTouch = width < 768,
        Locale = "en-US",
        ColorScheme = scheme,
        DeviceScaleFactor = 1
    });
    await context.RouteAsync("**/*", async route =>
    {
        if (route.Request.ResourceType == "image" && !OwnImage(route.Request.Url)) { blocked.Add(new Uri(route.Request.Url).AbsolutePath.Split('/').Take(2).Aggregate("", (a, b) => a + "/" + b)); await route.AbortAsync(); }
        else await route.ContinueAsync();
    });
    var page = await context.NewPageAsync();
    await page.GotoAsync(address + "/Account/Login");
    await page.FillAsync("[name=Username]", username);
    await page.FillAsync("[name=Password]", password);
    await page.Locator("form button[type=submit]").First.ClickAsync();
    await page.WaitForURLAsync(u => !u.Contains("/Account/Login", StringComparison.Ordinal));
    if (page.Url.Contains("/Account/Profiles", StringComparison.Ordinal))
    {
        await page.Locator("main form button[type=submit], main a[href]").First.ClickAsync();
        await page.WaitForURLAsync(u => !u.Contains("/Account/Profiles", StringComparison.Ordinal));
    }
    return page;
}

async Task Shot(IPage page, string path, string name, bool full = false)
{
    await page.GotoAsync(address + path);
    await page.WaitForLoadStateAsync(LoadState.Load);
    try { await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = 8_000 }); } catch (TimeoutException) { }
    await page.AddStyleTagAsync(new() { Content = Css });
    await page.WaitForTimeoutAsync(800);
    await page.ScreenshotAsync(new() { Path = System.IO.Path.Combine(output, name + ".png"), FullPage = full });
    Console.WriteLine($"{name}: {page.Url.Replace(address, "")}");
}

async Task<string> FirstLink(IPage page, string selector, params string[] from)
{
    foreach (var path in from)
    {
        await page.GotoAsync(address + path);
        var link = page.Locator(selector).First;
        try { await link.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 8_000 }); } catch (TimeoutException) { continue; }
        return (await link.GetAttributeAsync("href"))!;
    }
    throw new InvalidOperationException("no link " + selector);
}

var light = await NewPage(1440, 900, ColorScheme.Light);
var details = await FirstLink(light, "a[href^='/Details/']", "/Library", "/Discover");
await Shot(light, "/Discover", "hero");
await Shot(light, "/Library", "library");
await Shot(light, details, "details");
await Shot(light, "/Admin/Dashboard", "admin");
await Shot(light, "/Admin/Queue", "downloads");

var dark = await NewPage(1440, 900, ColorScheme.Dark);
await Shot(dark, "/Discover", "hero-dark");

var phone = await NewPage(375, 812, ColorScheme.Light);
await Shot(phone, "/Discover", "phone-discover");
await Shot(phone, details, "phone-details");

Console.WriteLine("blocked picture paths: " + string.Join(", ", blocked));
