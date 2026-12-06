using FluentAssertions;
using Microsoft.Playwright;

namespace BlueAdmin.IntegrationTests.E2E;

/// <summary>Runs only against a deployed BlueAdmin wired to BlueID dev (spec 9): <c>BA_E2E_BLUEID_URL</c>, e.g. https://localhost:55443.</summary>
public sealed class BlueIdDevFactAttribute : FactAttribute
{
    public BlueIdDevFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL")))
        {
            Skip = "Set BA_E2E_BLUEID_URL to a BlueAdmin running with BlueID dev (docs/06-van-hanh.md).";
        }
    }
}

/// <summary>
/// End-to-end against the real BlueID dev (BlueID docs/12): BlueAdmin in Docker (deploy/docker-compose.blueid-dev.yml), sign-in on
/// BlueID's own pages with its sample accounts (docs/12 section 5), then BlueAdmin reading and writing through BlueID's APIs.
/// Dev certificates come from Caddy's local CA, so this browser ignores certificate errors (dev only).
/// </summary>
[Trait("Category", "E2E-BlueID")]
public sealed class RealBlueIdE2ETests : IAsyncLifetime
{
    private static string BaseUrl => Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL")!.TrimEnd('/');
    private static string Password => Environment.GetEnvironmentVariable("BA_E2E_BLUEID_PASSWORD") ?? "Sample-User-Pass-2026";

    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async Task InitializeAsync()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL"))) return;
        _playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("BA_E2E_CHANNEL") ?? "chrome";
        _browser = await _playwright.Chromium.LaunchAsync(new() { Channel = channel == "chromium" ? null : channel, Headless = true });
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null) await _browser.DisposeAsync();
        _playwright?.Dispose();
    }

    /// <summary>Opens BlueAdmin, which sends the browser to BlueID; signs in there and comes back.</summary>
    private async Task<IPage> SignInAsync(string userName, string locale = "en-US", int width = 1366, int height = 768)
    {
        var context = await _browser!.NewContextAsync(new()
        {
            IgnoreHTTPSErrors = true,
            Locale = locale,
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(BaseUrl + "/");
        await page.WaitForURLAsync(u => u.Contains("/login", StringComparison.Ordinal), new() { Timeout = 30_000 });
        await page.Locator("#UserName").FillAsync(userName);
        await page.Locator("#login-next").ClickAsync();
        var password = page.Locator("input[type=password]");
        await password.First.WaitForAsync();
        await password.First.FillAsync(Password);
        await password.First.PressAsync("Enter");
        await page.WaitForURLAsync(u => u.StartsWith(BaseUrl, StringComparison.Ordinal), new() { Timeout = 30_000 });
        await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).WaitForAsync(new() { Timeout = 30_000 });
        return page;
    }

    [BlueIdDevFact]
    public async Task Admins_sign_in_through_BlueID_in_their_language_on_desktop_and_phone()
    {
        // docs/12 section 5: admin@acme.test is Vietnamese (Asia/Ho_Chi_Minh), admin@bluemail.test English (Europe/London).
        foreach (var (user, lang, greeting) in new[] { ("admin@acme.test", "vi", "Xin chào, "), ("admin@bluemail.test", "en", "Welcome, ") })
        {
            foreach (var (w, h) in new[] { (1366, 768), (375, 812) })
            {
                var page = await SignInAsync(user, width: w, height: h);
                (await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).TextContentAsync()).Should().StartWith(greeting, $"{user} {w}x{h}");
                (await page.Locator("html").GetAttributeAsync("lang")).Should().StartWith(lang);
                await page.GotoAsync(BaseUrl + "/users");
                await page.Locator(".ant-table-row").First.WaitForAsync(new() { Timeout = 20_000 });
                await page.Context.CloseAsync();
            }
        }
    }

    [BlueIdDevFact]
    public async Task Adds_a_licensed_user_blocks_sign_in_offboards_and_shows_what_waits_for_BlueID()
    {
        var page = await SignInAsync("admin@bluemail.test");
        await page.GotoAsync(BaseUrl + "/users?add=1");
        var wizard = page.GetByRole(AriaRole.Dialog);
        var local = "e2e." + Guid.NewGuid().ToString("N")[..8];
        await wizard.GetByLabel("Display name").FillAsync("E2E " + local);
        await wizard.GetByLabel("User name", new() { Exact = true }).FillAsync(local);
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByText(new System.Text.RegularExpressions.Regex(@"\(mail\.standard\)")).ClickAsync();
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Finish adding" }).ClickAsync();
        await wizard.GetByText($"E2E {local} was added").WaitForAsync(new() { Timeout = 30_000 });
        var result = await wizard.InnerTextAsync();
        result.Should().Contain("Account: Done").And.Contain("License mail.standard: Done", "BlueID created the person and assigned the licence");
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Open user" }).ClickAsync();

        var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "E2E " + local });
        await page.WaitForURLAsync(u => u.Contains("/users/", StringComparison.Ordinal));
        var userUrl = page.Url;
        var reset = panel.GetByRole(AriaRole.Button, new() { Name = "Reset password" });
        await reset.WaitForAsync();
        (await reset.IsDisabledAsync()).Should().BeTrue("password reset is BlueID /admin/v1, not in the contract yet (B-03)");
        var block = panel.GetByRole(AriaRole.Button, new() { Name = "Block sign-in" });
        (await block.IsDisabledAsync()).Should().BeTrue("blocking is POST /admin/v1/users/{id}/disable, which needs a delegated /admin/v1 scope (B-02)");

        // Offboarding: the directory steps BlueID's contract allows, previewed then run.
        await panel.GetByRole(AriaRole.Button, new() { Name = "Offboard user" }).ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Offboard E2E " + local });
        await drawer.GetByRole(AriaRole.Checkbox).First.WaitForAsync(new() { Timeout = 20_000 });
        var ticked = drawer.Locator("input[type=checkbox]:checked");
        while (await ticked.CountAsync() > 0) await ticked.First.UncheckAsync();
        var removeLicenses = drawer.GetByRole(AriaRole.Checkbox, new() { Name = "Remove licenses" });
        (await removeLicenses.IsEnabledAsync()).Should().BeTrue("licences are removed through /directory/v1 (contract 8.4)");
        await removeLicenses.CheckAsync();
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Preview" }).ClickAsync();
        await drawer.GetByText("Nothing has changed yet").WaitForAsync(new() { Timeout = 20_000 });
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Run" }).ClickAsync();
        var run = page.GetByRole(AriaRole.Dialog, new() { Name = "Offboard user" });
        await run.GetByRole(AriaRole.Status).GetByText(new System.Text.RegularExpressions.Regex("^Completed")).WaitForAsync(new() { Timeout = 60_000 });
        (await run.InnerTextAsync()).Should().Contain("Done");

        // Clean up BlueID dev: delete the person (soft delete, contract 8.4).
        await page.GotoAsync(userUrl);
        await panel.GetByRole(AriaRole.Button, new() { Name = "Delete user" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Delete user" }).Last.ClickAsync();
        await page.WaitForURLAsync(u => u.TrimEnd('/').EndsWith("/users", StringComparison.Ordinal), new() { Timeout = 20_000 });

        // Adding a domain is BlueID /admin/v1 (B-03): shown, locked, with the request code.
        await page.GotoAsync(BaseUrl + "/setup/domains");
        var add = page.GetByRole(AriaRole.Button, new() { Name = "Add domain" });
        await add.WaitForAsync();
        (await add.IsDisabledAsync()).Should().BeTrue();
        (await page.Locator("body").InnerTextAsync()).Should().Contain("bluemail.test", "the tenant's verified domains come from BlueID");
        await page.Context.CloseAsync();
    }
}
