using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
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

/// <summary>A run of about 15 minutes: <c>BA_E2E_LONG=1</c> as well.</summary>
public sealed class BlueIdDevLongFactAttribute : FactAttribute
{
    public BlueIdDevLongFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL")) || Environment.GetEnvironmentVariable("BA_E2E_LONG") != "1")
            Skip = "Set BA_E2E_BLUEID_URL and BA_E2E_LONG=1 (about 15 minutes).";
    }
}

/// <summary>Also needs a dev-only platform operator account (B-21): <c>BA_E2E_OPERATOR_USER</c>, and <c>BA_E2E_OPERATOR_PASSWORD</c> unless it uses the sample password.</summary>
public sealed class BlueIdDevOperatorFactAttribute : FactAttribute
{
    public BlueIdDevOperatorFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL")) || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_OPERATOR_USER")))
        {
            Skip = "Set BA_E2E_BLUEID_URL and BA_E2E_OPERATOR_USER (a dev-only platform operator, B-21).";
        }
    }
}

/// <summary>Needs BlueMail's dev API on the host too (BlueMail scripts/dev-run.sh api; products.env BASEURL host.docker.internal:5080).</summary>
public sealed class BlueIdDevSampleFactAttribute : FactAttribute
{
    public BlueIdDevSampleFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL")) || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_MAIL_API")))
            Skip = "Set BA_E2E_BLUEID_URL and BA_E2E_MAIL_API to run against BlueID dev with the SKU sample.standard.";
    }
}

public sealed class BlueMailDevFactAttribute : FactAttribute
{
    public BlueMailDevFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL")) || Environment.GetEnvironmentVariable("BA_E2E_MAIL") != "1")
            Skip = "Set BA_E2E_BLUEID_URL and BA_E2E_MAIL=1 with BlueMail's dev API running (docs/06-van-hanh.md).";
    }
}

/// <summary>Needs BlueDrive's dev API on the host too (products.env BASEURL host.docker.internal:5132; BlueDrive docs/chuyen-sang-blueid.md).</summary>
public sealed class BlueDriveDevFactAttribute : FactAttribute
{
    public BlueDriveDevFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL")) || Environment.GetEnvironmentVariable("BA_E2E_DRIVE") != "1")
            Skip = "Set BA_E2E_BLUEID_URL and BA_E2E_DRIVE=1 with BlueDrive's dev API running (docs/06-van-hanh.md).";
    }
}

/// <summary>Needs BlueChat's dev API on the host, listening on 0.0.0.0 (products.env BASEURL host.docker.internal:5180).</summary>
public sealed class BlueChatDevFactAttribute : FactAttribute
{
    public BlueChatDevFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL")) || Environment.GetEnvironmentVariable("BA_E2E_CHAT") != "1")
            Skip = "Set BA_E2E_BLUEID_URL and BA_E2E_CHAT=1 with BlueChat's dev API running (docs/06-van-hanh.md).";
    }
}

public sealed class BlueOfficeDevFactAttribute : FactAttribute
{
    public BlueOfficeDevFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL")) || Environment.GetEnvironmentVariable("BA_E2E_OFFICE") != "1")
            Skip = "Set BA_E2E_BLUEID_URL and BA_E2E_OFFICE=1 with BlueOffice's dev API running (docs/06-van-hanh.md).";
    }
}

/// <summary>
/// End-to-end against the real BlueID dev (BlueID docs/12): BlueAdmin in Docker (deploy/docker-compose.blueid-dev.yml), sign-in on
/// BlueID's own pages with its sample accounts (docs/12 section 5), then BlueAdmin reading and writing through BlueID's APIs.
/// Dev certificates come from Caddy's local CA, so this browser ignores certificate errors (dev only).
/// </summary>
[Trait("Category", "E2E-BlueID")]
public sealed class RealBlueIdE2ETests(Xunit.Abstractions.ITestOutputHelper output) : IAsyncLifetime
{
    private static string BaseUrl => Environment.GetEnvironmentVariable("BA_E2E_BLUEID_URL")!.TrimEnd('/');
    private static string Password => Environment.GetEnvironmentVariable("BA_E2E_BLUEID_PASSWORD") ?? "Sample-User-Pass-2026";

    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private IPage? _lastPage;
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _apiLog = new();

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
    private async Task<IPage> SignInAsync(string userName, string locale = "en-US", int width = 1366, int height = 768, string? secret = null)
    {
        var context = await _browser!.NewContextAsync(new()
        {
            IgnoreHTTPSErrors = true,
            Locale = locale,
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
        });
        var page = await context.NewPageAsync();
        _lastPage = page;
        // Evidence for a failure: every BlueAdmin API answer that was not a success.
        page.Response += (_, r) =>
        {
            if (r.Url.Contains("/api/", StringComparison.Ordinal) && r.Status >= 400) _apiLog.Enqueue($"{DateTimeOffset.UtcNow:HH:mm:ss} {r.Status} {r.Request.Method} {r.Url}");
        };
        await page.GotoAsync(BaseUrl + "/");
        await page.WaitForURLAsync(u => u.Contains("/login", StringComparison.Ordinal), new() { Timeout = 30_000 });
        await page.Locator("#UserName").FillAsync(userName);
        await page.Locator("#login-next").ClickAsync();
        var passwordText = secret ?? Password;
        var password = page.Locator("input[type=password]");
        await password.First.WaitForAsync();
        await password.First.FillAsync(passwordText);
        await password.First.PressAsync("Enter");
        try
        {
            await page.WaitForURLAsync(u => u.StartsWith(BaseUrl, StringComparison.Ordinal), new() { Timeout = 30_000 });
        }
        catch (TimeoutException e)
        {
            throw new TimeoutException($"Signing in {userName} stopped at {page.Url.Split('?')[0]}: {await page.Locator("body").InnerTextAsync()}", e);
        }
        await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).WaitForAsync(new() { Timeout = 30_000 });
        return page;
    }

    /// <summary>Runs a scenario; when it fails, keeps a screenshot, the dialog/page text and failed API calls under TestResults/e2e-blueid.</summary>
    private async Task WithEvidenceAsync(string name, Func<Task> scenario)
    {
        try
        {
            await scenario();
        }
        catch (Exception) when (_lastPage is { IsClosed: false })
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "TestResults", "e2e-blueid");
            Directory.CreateDirectory(dir);
            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            await _lastPage.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{name}-{stamp}.png"), FullPage = true });
            var text = await _lastPage.Locator("body").InnerTextAsync();
            await File.WriteAllTextAsync(Path.Combine(dir, $"{name}-{stamp}.txt"),
                _lastPage.Url + Environment.NewLine + text + Environment.NewLine + "--- failed API calls ---" + Environment.NewLine + string.Join(Environment.NewLine, _apiLog));
            throw;
        }
    }

    [BlueIdDevFact]
    public Task Admins_sign_in_through_BlueID_in_English_on_desktop_and_phone() =>
        WithEvidenceAsync(nameof(Admins_sign_in_through_BlueID_in_English_on_desktop_and_phone), SignInScenarioAsync);

    private async Task SignInScenarioAsync()
    {
        // docs/12 section 5: admin@acme.test is Vietnamese (Asia/Ho_Chi_Minh), admin@bluemail.test English (Europe/London).
        // BlueAdmin itself is English until the admin picks a language here, whatever their BlueID profile says.
        foreach (var (user, lang, greeting) in new[] { ("admin@acme.test", "en", "Welcome, "), ("admin@acme.test", "vi", "Xin chào, "), ("admin@bluemail.test", "en", "Welcome, ") })
        {
            foreach (var (w, h) in new[] { (1366, 768), (375, 812) })
            {
                var page = await SignInAsync(user, width: w, height: h);
                var prefs = (await (await page.APIRequest.GetAsync(BaseUrl + "/api/me")).JsonAsync())!.Value.GetProperty("prefs");
                await SetLanguageAsync(page, prefs, lang);
                try
                {
                    await page.ReloadAsync();
                    await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).WaitForAsync(new() { Timeout = 30_000 });
                    (await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).TextContentAsync()).Should().StartWith(greeting, $"{user} {lang} {w}x{h}");
                    (await page.Locator("html").GetAttributeAsync("lang")).Should().StartWith(lang);
                    await page.GotoAsync(BaseUrl + "/users");
                    await page.Locator(".ant-table-row").First.WaitForAsync(new() { Timeout = 20_000 });
                }
                finally
                {
                    await SetLanguageAsync(page, prefs, prefs.GetProperty("locale").GetString() ?? "en"); // null leaves it as it is
                }
                await page.Context.CloseAsync();
            }
        }
    }

    /// <summary>Changes only the language of the admin's own preferences.</summary>
    private static async Task SetLanguageAsync(IPage page, JsonElement prefs, string? locale)
    {
        var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        var body = prefs.EnumerateObject().Where(p => p.Name != "locale").ToDictionary(p => p.Name, p => (object?)p.Value);
        body["locale"] = locale;
        var put = await page.APIRequest.PutAsync(BaseUrl + "/api/me/prefs", new() { DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
        put.Ok.Should().BeTrue(await put.TextAsync());
    }

    [BlueIdDevFact]
    public Task Adds_a_licensed_user_blocks_sign_in_offboards_and_shows_what_waits_for_BlueID() =>
        WithEvidenceAsync(nameof(Adds_a_licensed_user_blocks_sign_in_offboards_and_shows_what_waits_for_BlueID), AddUserScenarioAsync);

    /// <summary>
    /// Deletes (through BlueAdmin's own API, so audited like any write) the people this test creates — display name
    /// "E2E e2e.&lt;8 hex&gt;", user name "e2e.&lt;8 hex&gt;@" — that an earlier run left behind in BlueID dev when it failed half-way.
    /// </summary>
    private static async Task<int> DeleteLeftoversAsync(IPage page) => await page.EvaluateAsync<int>("""
        async () => {
          const list = await (await fetch('/api/users?search=' + encodeURIComponent('E2E e2e.') + '&top=100')).json();
          const csrf = document.cookie.split('; ').find((c) => c.startsWith('__Host-ba-csrf='))?.split('=')[1] ?? '';
          const ids = (list.users?.value ?? [])
            .filter((u) => /^E2E e2e\.[0-9a-f]{8}$/.test(u.displayName) && /^e2e\.[0-9a-f]{8}@/.test(u.userPrincipalName))
            .map((u) => u.id);
          let deleted = 0;
          for (const id of ids) {
            const r = await fetch('/api/users/' + encodeURIComponent(id), { method: 'DELETE', headers: { 'X-BA-CSRF': csrf } });
            if (r.ok) deleted++;
          }
          return deleted;
        }
        """);

    private async Task AddUserScenarioAsync()
    {
        var page = await SignInAsync("admin@bluemail.test");
        output.WriteLine($"Deleted {await DeleteLeftoversAsync(page)} people left by earlier failed runs.");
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
        result.Should().Contain("Password: Done").And.Contain("This password is shown only now", "the first password is BlueID's generated one, shown once (B-15)");
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Open user" }).ClickAsync();

        var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "E2E " + local });
        await page.WaitForURLAsync(u => u.Contains("/users/", StringComparison.Ordinal));
        var userUrl = page.Url;
        var reset = panel.GetByRole(AriaRole.Button, new() { Name = "Reset password" });
        await reset.WaitForAsync();
        // Contract 1.23 (8.7): BlueID makes the password and answers it once; BlueAdmin shows it once.
        await reset.ClickAsync();
        var resetDialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Reset password for E2E " + local });
        await resetDialog.GetByRole(AriaRole.Button, new() { Name = "Reset password" }).ClickAsync();
        await resetDialog.GetByText("This password is shown only now").WaitForAsync(new() { Timeout = 20_000 });
        (await resetDialog.Locator("code").InnerTextAsync()).Length.Should().BeGreaterThanOrEqualTo(20, "BlueID makes passwords of at least 20 characters");
        await resetDialog.GetByRole(AriaRole.Button, new() { Name = "I have copied it" }).ClickAsync();

        // A new user name through POST /admin/v1/users/{id}/rename (B-15); it keeps the e2e.<8 hex> shape so leftovers are still found.
        var renamedLocal = "e2e." + Guid.NewGuid().ToString("N")[..8];
        await panel.GetByRole(AriaRole.Button, new() { Name = "Change user name" }).ClickAsync();
        var renameDialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Change the user name of E2E " + local });
        await renameDialog.GetByLabel("User name", new() { Exact = true }).FillAsync(renamedLocal);
        await renameDialog.GetByRole(AriaRole.Button, new() { Name = "Change" }).ClickAsync();
        await renameDialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
        await panel.GetByText(renamedLocal + "@").First.WaitForAsync(new() { Timeout = 20_000 });
        var block = panel.GetByRole(AriaRole.Button, new() { Name = "Block sign-in" });
        // Contract 1.23: POST /admin/v1/users/{id}/disable with the admin's own token (admin.readwrite, B-02).
        (await block.IsEnabledAsync()).Should().BeTrue("BlueAdmin asks admin.readwrite at sign-in (B-02)");
        await block.ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = $"Block sign-in for E2E {local}?" }).GetByRole(AriaRole.Button, new() { Name = "Block sign-in" }).ClickAsync();
        await panel.GetByText("Sign-in blocked").WaitForAsync(new() { Timeout = 20_000 });

        // Offboarding: the directory steps BlueID's contract allows, previewed then run.
        await panel.GetByRole(AriaRole.Button, new() { Name = "Offboard user" }).ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Offboard E2E " + local });
        await drawer.GetByRole(AriaRole.Checkbox).First.WaitForAsync(new() { Timeout = 20_000 });
        // Products' plans arrive on their own; a ticked box can also be locked (a conflict or a required step): leave those.
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        var ticked = drawer.Locator("input[type=checkbox]:checked:not(:disabled)");
        while (await ticked.CountAsync() > 0) await ticked.First.UncheckAsync();
        var removeLicenses = drawer.GetByRole(AriaRole.Checkbox, new() { Name = "Remove licenses" });
        (await removeLicenses.IsEnabledAsync()).Should().BeTrue("licences are removed through /directory/v1 (contract 8.4)");
        await removeLicenses.CheckAsync();
        // Contract 1.24 (8.6): the person becomes a shared mailbox; that replaces removing the licence, which BlueID drops itself.
        await drawer.GetByRole(AriaRole.Checkbox, new() { Name = "Convert to a shared mailbox" }).CheckAsync();
        (await removeLicenses.IsCheckedAsync()).Should().BeFalse();
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Preview" }).ClickAsync();
        await drawer.GetByText("Nothing has changed yet").WaitForAsync(new() { Timeout = 20_000 });
        (await drawer.InnerTextAsync()).Should().Contain("Will work");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Run" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = "These steps can't be undone" }).GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = $"Run these steps for E2E {local} now? They can't be undone." }).GetByRole(AriaRole.Button, new() { Name = "Run" }).ClickAsync();
        var run = page.GetByRole(AriaRole.Dialog, new() { Name = "Offboard user" });
        await run.GetByRole(AriaRole.Status).GetByText(new System.Text.RegularExpressions.Regex("^Completed")).WaitForAsync(new() { Timeout = 60_000 });
        var runText = await run.InnerTextAsync();
        output.WriteLine("Offboarding: " + runText);
        runText.Should().Contain("Done").And.NotContain("Failed");
        var userId = new Uri(userUrl).AbsolutePath.TrimEnd('/').Split('/')[^1];
        var converted = await page.APIRequest.GetAsync(BaseUrl + "/api/users/" + userId);
        var convertedText = await converted.TextAsync();
        output.WriteLine("After conversion: " + convertedText[..Math.Min(600, convertedText.Length)]);
        convertedText.Should().Contain("SHARED_MAILBOX", "BlueID keeps the sub and makes it a shared mailbox");

        // Clean up BlueID dev: delete the person (soft delete, contract 8.4).
        await page.GotoAsync(userUrl);
        await panel.GetByRole(AriaRole.Button, new() { Name = "Delete user" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Delete user" }).Last.ClickAsync();
        await page.WaitForURLAsync(u => u.TrimEnd('/').EndsWith("/users", StringComparison.Ordinal), new() { Timeout = 20_000 });

        // Adding a domain is BlueID /admin/v1 (contract 1.23, B-03): open to a global admin.
        await page.GotoAsync(BaseUrl + "/setup/domains");
        var add = page.GetByRole(AriaRole.Button, new() { Name = "Add domain" });
        await add.WaitForAsync();
        (await add.IsEnabledAsync()).Should().BeTrue();
        (await page.Locator("body").InnerTextAsync()).Should().Contain("bluemail.test", "the tenant's verified domains come from BlueID");
        await page.Context.CloseAsync();
    }

    [BlueIdDevFact]
    public async Task Administrative_units_round_trip_at_BlueID()
    {
        // A-032: /admin/v1/org-units (OpenAPI admin-v1). The dev unit is deleted again.
        var page = await SignInAsync("admin@bluemail.test");
        var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        await page.Context.SetExtraHTTPHeadersAsync([new("X-BA-CSRF", csrf)]);
        var api = page.APIRequest;
        var list = await api.GetAsync(BaseUrl + "/api/org-units");
        var listText = await list.TextAsync();
        output.WriteLine($"GET /api/org-units: {list.Status} {listText[..Math.Min(400, listText.Length)]}");
        (await list.JsonAsync())!.Value.GetProperty("units").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/org-units");
        var name = "BlueAdmin " + Guid.NewGuid().ToString("N")[..6];
        var created = await api.PostAsync(BaseUrl + "/api/org-units", new() { DataObject = new { name } });
        var createdText = await created.TextAsync();
        output.WriteLine($"POST /api/org-units: {created.Status} {createdText}");
        created.Status.Should().Be(200, createdText);
        var id = (await created.JsonAsync())!.Value.GetProperty("id").GetString()!;
        try
        {
            var renamed = await api.PatchAsync(BaseUrl + "/api/org-units/" + id, new() { DataObject = new { name = name + " renamed" } });
            output.WriteLine($"PATCH: {renamed.Status} {await renamed.TextAsync()}");
            renamed.Status.Should().Be(200);
            var detail = await api.GetAsync(BaseUrl + "/api/org-units/" + id);
            var detailText = await detail.TextAsync();
            output.WriteLine($"GET unit: {detail.Status} {detailText[..Math.Min(600, detailText.Length)]}");
            detail.Status.Should().Be(200, detailText);
            (await detail.JsonAsync())!.Value.GetProperty("members").GetProperty("state").GetString().Should().Be("Ok", "members by orgUnitId filter");
        }
        finally
        {
            var deleted = await api.DeleteAsync(BaseUrl + "/api/org-units/" + id);
            output.WriteLine($"DELETE: {deleted.Status} {await deleted.TextAsync()}");
            deleted.Status.Should().Be(204);
        }
        await page.Context.CloseAsync();
    }

    [BlueIdDevFact]
    public async Task Photos_group_addresses_and_unit_scoped_creation_round_trip_at_BlueID()
    {
        // Contract 1.43 (photos, POST users inside a unit) and 1.44 (extra addresses of a group). Everything made here is deleted again.
        var tag = "ba" + Guid.NewGuid().ToString("N")[..6];
        const string FirstPassword = "Quiet-Harbour-Lamp-58";
        var page = await SignInAsync("admin@bluemail.test");
        async Task<(int Status, JsonElement Body)> CallAsync(IPage p, string method, string path, object? body = null)
        {
            var csrf = (await p.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var r = await p.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            var text = await r.TextAsync();
            // The one-time password of a new account is not written to the log.
            output.WriteLine($"{method} {path}: {r.Status} {(path == "/api/users" && r.Status == 201 ? "" : text[..Math.Min(500, text.Length)])}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }

        var cleanup = new Stack<string>();
        try
        {
            // Extra addresses of a distribution list.
            var group = await CallAsync(page, "POST", "/api/groups", new { displayName = "BlueAdmin " + tag, type = "DISTRIBUTION", membership = "ASSIGNED", mailLocalPart = tag + "g", domain = "bluemail.test" });
            group.Status.Should().Be(200);
            var groupPath = "/api/groups/" + group.Body.GetProperty("id").GetString();
            cleanup.Push(groupPath);
            var added = await CallAsync(page, "POST", groupPath + "/aliases", new { mailLocalPart = tag + "h", domain = "bluemail.test" });
            added.Status.Should().Be(200);
            added.Body.GetProperty("addresses").EnumerateArray().Select(a => a.GetProperty("type").GetString() + " " + a.GetProperty("address").GetString())
                .Should().Equal($"PRIMARY {tag}g@bluemail.test", $"ALIAS {tag}h@bluemail.test");
            (await CallAsync(page, "GET", groupPath)).Body.GetProperty("group").GetProperty("addresses").GetArrayLength().Should().Be(2);
            (await CallAsync(page, "POST", groupPath + "/aliases", new { mailLocalPart = "admin", domain = "bluemail.test" })).Body.GetProperty("code").GetString().Should().Be("address_taken");
            (await CallAsync(page, "DELETE", $"{groupPath}/aliases/{tag}g%40bluemail.test")).Body.GetProperty("code").GetString().Should().Be("address_is_primary");
            (await CallAsync(page, "DELETE", $"{groupPath}/aliases/{tag}h%40bluemail.test")).Status.Should().Be(200);

            // An admin of one unit, who then adds someone there.
            var unit = await CallAsync(page, "POST", "/api/org-units", new { name = "BlueAdmin " + tag });
            unit.Status.Should().Be(200);
            var unitId = unit.Body.GetProperty("id").GetString()!;
            cleanup.Push("/api/org-units/" + unitId);
            var admin = await CallAsync(page, "POST", "/api/users", new
            {
                userNameLocalPart = tag + "a", domain = "bluemail.test", displayName = "Unit admin " + tag, password = new { mode = "manual", value = FirstPassword, forceChange = false },
            });
            admin.Status.Should().Be(201);
            var adminId = admin.Body.GetProperty("user").GetProperty("id").GetString()!;
            cleanup.Push("/api/users/" + adminId);
            admin.Body.GetProperty("steps").EnumerateArray().Should().OnlyContain(s => s.GetProperty("state").GetString() == "Ok", admin.Body.GetProperty("steps").ToString());

            // The photo, in the sizes the page makes.
            var sizes = await page.EvaluateAsync<Dictionary<string, string>>(@"() => Object.fromEntries([48, 96, 240].map(s => {
                const c = document.createElement('canvas'); c.width = c.height = s; c.getContext('2d').fillRect(0, 0, s, s);
                return [String(s), c.toDataURL('image/jpeg', 0.9).split(',')[1]]; }))");
            (await CallAsync(page, "PUT", $"/api/users/{adminId}/photo", new { sizes })).Status.Should().Be(204);
            (await CallAsync(page, "GET", $"/api/users/{adminId}/photo")).Status.Should().Be(200);
            (await CallAsync(page, "DELETE", $"/api/users/{adminId}/photo")).Status.Should().Be(204);

            (await CallAsync(page, "POST", $"/api/org-units/{unitId}/admins", new { role = "USER_ADMIN", userId = adminId })).Status.Should().Be(204);
            var unitPage = await SignInAsync(tag + "a@bluemail.test", secret: FirstPassword);
            (await CallAsync(unitPage, "GET", "/api/users/units")).Body.GetProperty("value").EnumerateArray().Select(u => u.GetProperty("id").GetString()).Should().Equal(unitId);
            (await CallAsync(unitPage, "GET", "/api/users/domains")).Body.GetProperty("value").GetArrayLength().Should().BePositive();
            var outside = await CallAsync(unitPage, "POST", "/api/users", new { userNameLocalPart = tag + "x", domain = "bluemail.test", displayName = "Nobody" });
            (outside.Status, outside.Body.GetProperty("code").GetString()).Should().Be((403, "org_unit_outside_scope"));
            var person = await CallAsync(unitPage, "POST", "/api/users", new
            {
                userNameLocalPart = tag + "n", domain = "bluemail.test", displayName = "New " + tag, orgUnitId = unitId, jobTitle = "Seller", office = "Hue", password = new { mode = "auto", forceChange = true },
            });
            person.Status.Should().Be(201);
            cleanup.Push("/api/users/" + person.Body.GetProperty("user").GetProperty("id").GetString());
            person.Body.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("step").GetString() + s.GetProperty("state").GetString()).Should().Equal("accountOk", "profileOk", "passwordOk");
            var seen = (await CallAsync(unitPage, "GET", cleanup.Peek())).Body.GetProperty("user");
            (seen.GetProperty("orgUnitId").GetString(), seen.GetProperty("jobTitle").GetString(), seen.GetProperty("office").GetString()).Should().Be((unitId, "Seller", "Hue"));
            await unitPage.Context.CloseAsync();
        }
        finally
        {
            while (cleanup.TryPop(out var path))
            {
                await CallAsync(page, "DELETE", path);
                // A unit is not empty while someone deleted could still come back to it.
                if (path.StartsWith("/api/users/", StringComparison.Ordinal)) await CallAsync(page, "DELETE", path + "/permanent");
            }
        }
        await page.Context.CloseAsync();
    }

    /// <summary>Contract 1.90 (B-54, B-62): BlueID leaves out the groups with an owner, private ones included, and takes office, phone and country with the new person.</summary>
    [BlueIdDevFact]
    public Task Ownerless_groups_and_every_detail_of_a_new_person_come_from_BlueID() => WithEvidenceAsync("ownerless-and-new-person", async () =>
    {
        var page = await SignInAsync("admin@bluemail.test");
        var tag = "o" + Guid.NewGuid().ToString("N")[..8];
        async Task<(int Status, JsonElement Body)> CallAsync(string method, string path, object? body = null)
        {
            var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var r = await page.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }

        var cleanup = new Stack<string>();
        try
        {
            async Task<string> GroupAsync(string name, bool owned)
            {
                var made = await CallAsync("POST", "/api/groups", new { displayName = $"{tag} {name}", type = "SECURITY", membership = "ASSIGNED", visibility = "PRIVATE" });
                var id = made.Body.GetProperty("id").GetString()!;
                cleanup.Push("/api/groups/" + id);
                var owners = (await CallAsync("GET", "/api/groups/" + id)).Body.GetProperty("owners").GetProperty("value").EnumerateArray().Select(o => o.GetProperty("id").GetString()!).ToList();
                var me = (await CallAsync("GET", "/api/me")).Body.GetProperty("sub").GetString()!;
                if (owned && owners.Count == 0) (await CallAsync("POST", $"/api/groups/{id}/owners", new { userId = me })).Status.Should().BeOneOf(200, 204);
                if (!owned) foreach (var o in owners) (await CallAsync("DELETE", $"/api/groups/{id}/owners/{o}")).Status.Should().Be(204);
                return id;
            }

            var orphan = await GroupAsync("orphan", false);
            await GroupAsync("owned", true);
            var list = (await CallAsync("GET", $"/api/groups?ownerless=true&search={tag}")).Body;
            list.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Equal(orphan);

            var person = await CallAsync("POST", "/api/users", new
            {
                userNameLocalPart = tag, domain = "bluemail.test", displayName = "Details " + tag, office = "Floor 3", mobilePhone = "+84900000001", usageLocation = "VN",
                password = new { mode = "auto", forceChange = true },
            });
            person.Status.Should().Be(201);
            var userId = person.Body.GetProperty("user").GetProperty("id").GetString()!;
            cleanup.Push("/api/users/" + userId);
            person.Body.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("step").GetString() == "profile").GetProperty("state").GetString().Should().Be("Ok");
            var u = (await CallAsync("GET", "/api/users/" + userId)).Body.GetProperty("user");
            new[] { "office", "mobilePhone", "usageLocation" }.Select(f => u.GetProperty(f).GetString()).Should().Equal("Floor 3", "+84900000001", "VN");
            (await CallAsync("GET", "/api/audit/actions?action=user.update")).Body.GetProperty("items").GetRawText().Should().NotContain(userId, "BlueID took everything while creating the person");
        }
        finally
        {
            while (cleanup.TryPop(out var path))
            {
                await CallAsync("DELETE", path);
                await CallAsync("DELETE", path + "/permanent");
            }
        }
        await page.Context.CloseAsync();
    });

    /// <summary>
    /// Contract 1.52 to 1.55 (B-44, B-45, B-46, B-48). Needs a stack that knows the SKU sample.standard (the only one with apps at BlueID dev)
    /// and sends mail to BlueID dev's mail catcher; its HTTP API is BA_E2E_MAIL_API.
    /// </summary>
    [BlueIdDevSampleFact]
    public async Task Profile_card_owner_links_license_apps_and_platform_domains_round_trip_at_BlueID()
    {
        var mailApi = Environment.GetEnvironmentVariable("BA_E2E_MAIL_API")!.TrimEnd('/');
        const string Sku = "sample.standard";
        const string Card = "/api/settings/security/blueid/profile-card";
        var tag = "ba" + Guid.NewGuid().ToString("N")[..6];
        var page = await SignInAsync("admin@bluemail.test");
        async Task<(int Status, JsonElement Body)> CallAsync(string method, string path, object? body = null)
        {
            var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var r = await page.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status} {(path == "/api/users" ? "" : text[..Math.Min(500, text.Length)])}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }

        async Task<JsonElement> CardAsync() => (await CallAsync("GET", "/api/settings/security")).Body.GetProperty("profileCard");
        static IEnumerable<string?> Ids(JsonElement list) => list.EnumerateArray().Select(x => x.GetString());

        var cardBefore = await CardAsync();
        cardBefore.GetProperty("state").GetString().Should().Be("Ok", "GET policies/profile-card (1.52)");
        var cleanup = new Stack<string>();
        try
        {
            // 1.52: the fields of the profile card, in order.
            (await CallAsync("PUT", Card, new { values = new { fields = new[] { "mail", "jobTitle" } } })).Status.Should().Be(200);
            Ids((await CardAsync()).GetProperty("value").GetProperty("fields")).Should().Equal("mail", "jobTitle");

            // 1.54: apps of a license, for a new person, then changed; then for a group.
            var plans = (await CallAsync("GET", "/api/users/license-options")).Body.GetProperty("seats").GetProperty("value").EnumerateArray()
                .Single(s => s.GetProperty("sku").GetString() == Sku).GetProperty("servicePlans").EnumerateArray().Select(p => p.GetProperty("id").GetString()!).ToList();
            plans.Should().HaveCountGreaterThan(1);
            var made = await CallAsync("POST", "/api/users", new
            {
                userNameLocalPart = tag, domain = "bluemail.test", displayName = "Apps " + tag, licenses = new[] { Sku }, disabledPlans = new Dictionary<string, string[]> { [Sku] = [plans[0]] },
                password = new { mode = "auto", forceChange = true },
            });
            made.Status.Should().Be(201, made.Body.ToString());
            var userId = made.Body.GetProperty("user").GetProperty("id").GetString()!;
            cleanup.Push("/api/users/" + userId);
            made.Body.GetProperty("steps").EnumerateArray().Should().Contain(s => s.GetProperty("step").GetString() == "license:" + Sku && s.GetProperty("state").GetString() == "Ok");
            async Task<JsonElement> LicenseAsync() => (await CallAsync("GET", "/api/users/" + userId)).Body.GetProperty("licenses").GetProperty("value").EnumerateArray().Single(l => l.GetProperty("sku").GetString() == Sku);
            Ids((await LicenseAsync()).GetProperty("disabledPlans")).Should().Equal(plans[0]);
            (await CallAsync("PUT", $"/api/users/{userId}/licenses/{Sku}", new { disabledPlans = new[] { plans[1] } })).Status.Should().Be(200);
            (await LicenseAsync()).GetProperty("plans").EnumerateArray().Where(p => !p.GetProperty("enabled").GetBoolean()).Select(p => p.GetProperty("id").GetString()).Should().Equal(plans[1]);
            (await CallAsync("PUT", $"/api/users/{userId}/licenses/{Sku}", new { disabledPlans = new[] { "nope" } })).Body.GetProperty("code").GetString().Should().Be("service_plan_unknown");

            var groupId = (await CallAsync("POST", "/api/groups", new { displayName = "BlueAdmin " + tag, type = "SECURITY", membership = "ASSIGNED" })).Body.GetProperty("id").GetString()!;
            cleanup.Push("/api/groups/" + groupId);
            (await CallAsync("POST", $"/api/groups/{groupId}/licenses", new { sku = Sku, disabledPlans = new[] { plans[0] } })).Status.Should().Be(200);
            (await CallAsync("PUT", $"/api/groups/{groupId}/licenses/{Sku}", new { disabledPlans = new[] { plans[1] } })).Status.Should().Be(200);
            Ids((await CallAsync("GET", "/api/groups/" + groupId)).Body.GetProperty("licensePlans")[0].GetProperty("disabledPlans")).Should().Equal(plans[1]);

            // 1.53: the member of a group nobody owns gets a link of their own.
            (await CallAsync("POST", $"/api/groups/{groupId}/members", new { type = "user", id = userId })).Status.Should().Be(204);
            var owners = (await CallAsync("GET", "/api/groups/" + groupId)).Body.GetProperty("owners").GetProperty("value");
            foreach (var o in owners.EnumerateArray()) (await CallAsync("DELETE", $"/api/groups/{groupId}/owners/{o.GetProperty("id").GetString()}")).Status.Should().Be(204);
            (await CallAsync("POST", "/api/groups/ownerless-policy/notify")).Status.Should().BeOneOf(200, 202);
            using var http = new HttpClient();
            var mail = "";
            for (var i = 0; i < 60 && mail.Length == 0; i++)
            {
                await Task.Delay(1000);
                var found = JsonDocument.Parse(await http.GetStringAsync($"{mailApi}/api/v1/search?query=" + Uri.EscapeDataString($"subject:{tag}"))).RootElement.GetProperty("messages");
                if (found.GetArrayLength() > 0) mail = JsonDocument.Parse(await http.GetStringAsync($"{mailApi}/api/v1/message/{found[0].GetProperty("ID").GetString()}")).RootElement.GetProperty("Text").GetString()!;
            }

            mail.Should().Contain("https://id.blue.test:54443/", "the link opens at BlueID");

            // 1.55: read only here; the first platform domain of an organization can never be removed.
            var domains = (await CallAsync("GET", "/api/domains")).Body;
            domains.GetProperty("platform").GetProperty("suffix").GetString().Should().NotBeNullOrEmpty();
            (await CallAsync("POST", "/api/domains/platform", new { name = "admin" })).Status.Should().BeOneOf(400, 409);
            (await CallAsync("POST", "/api/domains/bluemail.test/fallback")).Body.GetProperty("code").GetString().Should().Be("domain_not_platform");
        }
        finally
        {
            // No list = the usual fields again.
            var usual = cardBefore.GetProperty("value").GetProperty("isDefault").GetBoolean();
            await CallAsync("PUT", Card, new { values = new { fields = usual ? null : Ids(cardBefore.GetProperty("value").GetProperty("fields")).ToArray() } });
            (await CardAsync()).GetProperty("value").GetProperty("isDefault").GetBoolean().Should().Be(usual);
            while (cleanup.TryPop(out var path))
            {
                await CallAsync("DELETE", path);
                await CallAsync("DELETE", path + "/permanent");
            }
        }
        await page.Context.CloseAsync();
    }

    [BlueIdDevOperatorFact]
    public async Task Support_approval_unit_groups_and_themes_round_trip_at_BlueID()
    {
        // Contract 1.47 to 1.51 (B-39 to B-43). Everything made here is deleted, and both policies are put back.
        var tag = "ba" + Guid.NewGuid().ToString("N")[..6];
        const string FirstPassword = "Quiet-Harbour-Lamp-58";
        var page = await SignInAsync("admin@bluemail.test");
        async Task<(int Status, JsonElement Body)> CallAsync(IPage p, string method, string path, object? body = null)
        {
            var csrf = (await p.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var r = await p.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            var text = await r.TextAsync();
            // Neither a one-time password nor the link that opens a session is written to the log.
            var secret = (path == "/api/users" && r.Status == 201) || path.EndsWith("/start", StringComparison.Ordinal);
            output.WriteLine($"{method} {path}: {r.Status} {(secret ? "" : text[..Math.Min(500, text.Length)])}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }

        const string Themes = "/api/settings/profile/themes";
        var supportBefore = (await CallAsync(page, "GET", "/api/settings/support-access")).Body.GetProperty("approvalRequired");
        supportBefore.GetProperty("state").GetString().Should().Be("Ok", "GET policies/support-access (1.47)");
        var guestsBefore = (await CallAsync(page, "GET", "/api/settings/security")).Body.GetProperty("guestInvitations");
        guestsBefore.GetProperty("state").GetString().Should().Be("Ok");
        guestsBefore.GetProperty("value").TryGetProperty("ownersMayInvite", out var owners).Should().BeTrue("contract 1.49");
        var cleanup = new Stack<string>();
        try
        {
            // 1.49: group owners may invite guests.
            (await CallAsync(page, "PUT", "/api/settings/security/blueid/guest-invitations", new { values = new { ownersMayInvite = !owners.GetBoolean() } })).Status.Should().Be(200);
            (await CallAsync(page, "GET", "/api/settings/security")).Body.GetProperty("guestInvitations").GetProperty("value").GetProperty("ownersMayInvite").GetBoolean().Should().Be(!owners.GetBoolean());

            // 1.50: read only; planned changes are the platform operator's to make.
            (await CallAsync(page, "GET", "/api/billing")).Body.ToString().Should().Contain("scheduledChanges");

            // 1.48: a unit's admin of groups.
            var unitId = (await CallAsync(page, "POST", "/api/org-units", new { name = "BlueAdmin " + tag })).Body.GetProperty("id").GetString()!;
            cleanup.Push("/api/org-units/" + unitId);
            var admin = await CallAsync(page, "POST", "/api/users", new
            {
                userNameLocalPart = tag + "a", domain = "bluemail.test", displayName = "Unit admin " + tag, password = new { mode = "manual", value = FirstPassword, forceChange = false },
            });
            admin.Status.Should().Be(201);
            var adminId = admin.Body.GetProperty("user").GetProperty("id").GetString()!;
            cleanup.Push("/api/users/" + adminId);
            var elsewhere = (await CallAsync(page, "POST", "/api/groups", new { displayName = "BlueAdmin else " + tag, type = "SECURITY", membership = "ASSIGNED" })).Body.GetProperty("id").GetString()!;
            cleanup.Push("/api/groups/" + elsewhere);
            var ours = (await CallAsync(page, "POST", "/api/groups", new { displayName = "BlueAdmin ours " + tag, type = "SECURITY", membership = "ASSIGNED" })).Body.GetProperty("id").GetString()!;
            cleanup.Push("/api/groups/" + ours);
            (await CallAsync(page, "POST", $"/api/org-units/{unitId}/groups", new { add = new[] { ours } })).Status.Should().Be(204);
            (await CallAsync(page, "GET", "/api/org-units/" + unitId)).Body.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Equal(ours);
            (await CallAsync(page, "POST", $"/api/org-units/{unitId}/admins", new { role = "GROUPS_ADMIN", userId = adminId })).Status.Should().Be(204);
            var unitPage = await SignInAsync(tag + "a@bluemail.test", secret: FirstPassword);
            (await CallAsync(unitPage, "GET", "/api/groups/units")).Body.GetProperty("value").EnumerateArray().Select(u => u.GetProperty("name").GetString()).Should().Equal("BlueAdmin " + tag);
            (await CallAsync(unitPage, "GET", "/api/groups?top=50")).Body.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Equal(ours);
            (await CallAsync(unitPage, "GET", "/api/groups/" + ours)).Body.GetProperty("orgUnitName").GetString().Should().Be("BlueAdmin " + tag);
            (await CallAsync(unitPage, "GET", "/api/groups/" + elsewhere)).Status.Should().Be(404);
            (await CallAsync(unitPage, "POST", "/api/groups", new { displayName = "BlueAdmin no " + tag, type = "SECURITY", membership = "ASSIGNED" })).Body.GetProperty("code").GetString().Should().Be("org_unit_outside_scope");
            var made = await CallAsync(unitPage, "POST", "/api/groups", new { displayName = "BlueAdmin new " + tag, type = "SECURITY", membership = "ASSIGNED", orgUnitId = unitId });
            made.Status.Should().Be(200);
            cleanup.Push("/api/groups/" + made.Body.GetProperty("id").GetString());
            await unitPage.Context.CloseAsync();

            // 1.51: themes and dark logos, in the pixels a browser makes.
            var png = await page.EvaluateAsync<string>("() => { const c = document.createElement('canvas'); c.width = c.height = 64; c.getContext('2d').fillRect(0, 0, 64, 64); return c.toDataURL('image/png').split(',')[1]; }");
            var before = (await CallAsync(page, "GET", Themes)).Body.GetProperty("value").EnumerateArray().Select(x => x.GetProperty("id").GetString()!).ToList();
            var ids = new List<string>();
            foreach (var n in new[] { "1", "2" })
            {
                var theme = await CallAsync(page, "POST", Themes, new { name = tag + n, accentColor = "#0b4f2a", groupIds = new[] { ours } });
                theme.Status.Should().Be(200);
                ids.Add(theme.Body.GetProperty("id").GetString()!);
                cleanup.Push($"{Themes}/{ids[^1]}");
            }
            (await CallAsync(page, "POST", Themes, new { name = tag + "3", accentColor = "#ffff00", groupIds = new[] { ours } })).Status.Should().Be(400, "white is not readable on yellow");
            (await CallAsync(page, "PUT", $"{Themes}/{ids[0]}/logo-dark", new { image = png })).Status.Should().Be(204);
            (await CallAsync(page, "PUT", $"{Themes}/{ids[0]}", new { name = tag + "one", accentColor = "#112233", groupIds = new[] { ours, elsewhere } })).Status.Should().Be(200);
            (await CallAsync(page, "PUT", Themes + "/order", new { ids = new[] { ids[1], ids[0] }.Concat(before) })).Status.Should().Be(204);
            var themes = (await CallAsync(page, "GET", Themes)).Body.GetProperty("value").EnumerateArray().ToList();
            themes.Select(x => x.GetProperty("id").GetString()).Should().Equal(new[] { ids[1], ids[0] }.Concat(before));
            (themes[1].GetProperty("hasDarkLogo").GetBoolean(), themes[1].GetProperty("groups").GetArrayLength(), themes[1].GetProperty("name").GetString()).Should().Be((true, 2, tag + "one"));
            (await CallAsync(page, "DELETE", $"{Themes}/{ids[0]}/logo-dark")).Status.Should().Be(204);
            var profile = (await CallAsync(page, "GET", "/api/settings/profile")).Body.GetProperty("brandingValue").GetProperty("value");
            if (!profile.GetProperty("hasDarkLogo").GetBoolean())
            {
                (await CallAsync(page, "PUT", "/api/settings/profile/branding/logo-dark", new { image = png })).Body.GetProperty("brandingValue").GetProperty("value").GetProperty("hasDarkLogo").GetBoolean().Should().BeTrue();
                (await CallAsync(page, "DELETE", "/api/settings/profile/branding/logo-dark")).Body.GetProperty("brandingValue").GetProperty("value").GetProperty("hasDarkLogo").GetBoolean().Should().BeFalse();
            }

            // 1.47: the organization approves a support session, on the person made above, before the operator gets its link.
            (await CallAsync(page, "PUT", "/api/settings/support-access", new { approvalRequired = true })).Status.Should().Be(200);
            var ticket = await CallAsync(page, "POST", "/api/support/requests", new
            {
                title = "BlueAdmin " + tag, description = "Automated check of support approval", service = "ID", severity = "C", contact = new { name = "Admin", email = "admin@bluemail.test", preferredLanguage = "en" },
            });
            ticket.Status.Should().Be(201);
            var op = await SignInAsync(Environment.GetEnvironmentVariable("BA_E2E_OPERATOR_USER")!, secret: Environment.GetEnvironmentVariable("BA_E2E_OPERATOR_PASSWORD"));
            var support = "/api/operator/support/" + ticket.Body.GetProperty("id").GetString();
            var asked = await CallAsync(op, "POST", support + "/support-session", new { userId = adminId, reason = "BlueAdmin " + tag, minutes = 5 });
            asked.Status.Should().Be(200);
            asked.Body.GetProperty("url").ValueKind.Should().Be(JsonValueKind.Null, "the organization has not approved yet");
            var request = asked.Body.GetProperty("request").GetProperty("id").GetString()!;
            (await CallAsync(op, "POST", $"{support}/session-requests/{request}/start")).Status.Should().BeGreaterThanOrEqualTo(400);
            (await CallAsync(page, "POST", $"/api/settings/support-access/requests/{request}/approve")).Status.Should().BeOneOf(200, 204);
            var started = await CallAsync(op, "POST", $"{support}/session-requests/{request}/start");
            started.Status.Should().Be(200);
            started.Body.GetProperty("url").GetString().Should().StartWith("https://", "the browser opens it at BlueID, not here").And.NotStartWith(BaseUrl);
            await op.Context.CloseAsync();
        }
        finally
        {
            await CallAsync(page, "PUT", "/api/settings/support-access", new { approvalRequired = supportBefore.GetProperty("value").GetBoolean() });
            await CallAsync(page, "PUT", "/api/settings/security/blueid/guest-invitations", new { values = new { ownersMayInvite = owners.GetBoolean() } });
            while (cleanup.TryPop(out var path))
            {
                await CallAsync(page, "DELETE", path);
                // A unit is not empty while someone or something deleted could still come back to it.
                if (!path.StartsWith(Themes, StringComparison.Ordinal) && !path.StartsWith("/api/org-units/", StringComparison.Ordinal)) await CallAsync(page, "DELETE", path + "/permanent");
            }
        }
        await page.Context.CloseAsync();
    }

    [BlueIdDevFact]
    public async Task License_errors_and_requests_round_trip_at_BlueID()
    {
        // Contract 1.45 (license errors) and 1.46 (requests from "My account"). Everything made here is deleted again.
        var tag = "ba" + Guid.NewGuid().ToString("N")[..6];
        const string FirstPassword = "Quiet-Harbour-Lamp-58";
        var page = await SignInAsync("admin@bluemail.test");
        async Task<(int Status, JsonElement Body)> CallAsync(string method, string path, object? body = null)
        {
            var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var r = await page.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status} {(path == "/api/users" && r.Status == 201 ? "" : text[..Math.Min(400, text.Length)])}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }

        var skus = (await CallAsync("GET", "/api/billing")).Body.GetProperty("subscriptions").GetProperty("value").EnumerateArray()
            .Where(s => s.GetProperty("status").GetString() == "ACTIVE" && s.GetProperty("seats").GetInt32() > s.GetProperty("used").GetInt32()).Select(s => s.GetProperty("sku").GetString()!).ToList();
        skus.Should().HaveCountGreaterThan(1, "the sample organization has free seats");
        var cleanup = new Stack<string>();
        try
        {
            // A room in a group that gives a license: BlueID says it needs none.
            var group = await CallAsync("POST", "/api/groups", new { displayName = "BlueAdmin " + tag, type = "SECURITY", membership = "ASSIGNED" });
            group.Status.Should().Be(200);
            var groupId = group.Body.GetProperty("id").GetString();
            cleanup.Push("/api/groups/" + groupId);
            var room = await CallAsync("POST", "/api/resources", new { kind = "ROOM", userNameLocalPart = tag + "r", domain = "bluemail.test", displayName = "Room " + tag });
            room.Status.Should().Be(201);
            var roomId = room.Body.GetProperty("id").GetString();
            cleanup.Push("/api/users/" + roomId);
            (await CallAsync("POST", $"/api/groups/{groupId}/licenses", new { sku = skus[0] })).Status.Should().Be(200);
            (await CallAsync("POST", $"/api/groups/{groupId}/members", new { type = "user", id = roomId })).Status.Should().BeOneOf(200, 204);
            var errors = (await CallAsync("GET", "/api/billing/license-errors")).Body.GetProperty("value").GetProperty("items").EnumerateArray().Where(e => e.GetProperty("userId").GetString() == roomId).ToList();
            errors.Should().ContainSingle();
            (errors[0].GetProperty("code").GetString(), errors[0].GetProperty("groupId").GetString(), errors[0].GetProperty("sku").GetString()).Should().Be(("resource_account_unlicensed", groupId, skus[0]));
            (await CallAsync("DELETE", $"/api/groups/{groupId}/licenses/{skus[0]}")).Status.Should().Be(200);
            (await CallAsync("GET", "/api/billing/license-errors")).Body.GetProperty("value").GetProperty("items").EnumerateArray().Should().NotContain(e => e.GetProperty("userId").GetString() == roomId);

            // A person asks for two licenses in BlueID's "My account".
            var person = await CallAsync("POST", "/api/users", new
            {
                userNameLocalPart = tag + "p", domain = "bluemail.test", displayName = "Asker " + tag, password = new { mode = "manual", value = FirstPassword, forceChange = false },
            });
            person.Status.Should().Be(201);
            var personId = person.Body.GetProperty("user").GetProperty("id").GetString()!;
            cleanup.Push("/api/users/" + personId);
            await AskInMyAccountAsync(tag + "p@bluemail.test", FirstPassword, skus[0], skus[1]);

            async Task<Dictionary<string, JsonElement>> RequestsAsync(string status) =>
                (await CallAsync("GET", "/api/billing/license-requests?status=" + status)).Body.GetProperty("value").EnumerateArray().Where(r => r.GetProperty("userId").GetString() == personId)
                    .ToDictionary(r => r.GetProperty("sku").GetString()!);
            var waiting = await RequestsAsync("PENDING");
            waiting.Keys.Should().BeEquivalentTo(skus.Take(2));
            waiting[skus[0]].GetProperty("reason").GetString().Should().Be("Needed for " + tag);
            var (first, second) = (waiting[skus[0]].GetProperty("id").GetString(), waiting[skus[1]].GetProperty("id").GetString());
            var approved = await CallAsync("POST", $"/api/billing/license-requests/{first}/approve", new { message = "Welcome" });
            var decided = approved.Body.GetProperty("request");
            (approved.Status, decided.GetProperty("status").GetString(), decided.GetProperty("decisionMessage").GetString()).Should().Be((200, "APPROVED", "Welcome"));
            approved.Body.GetProperty("appsError").ValueKind.Should().Be(JsonValueKind.Null);
            (await CallAsync("POST", $"/api/billing/license-requests/{first}/deny", new { })).Body.GetProperty("code").GetString().Should().Be("license_request_decided");
            (await CallAsync("POST", $"/api/billing/license-requests/{second}/deny", new { })).Status.Should().Be(200);
            (await RequestsAsync("PENDING")).Should().BeEmpty();

            // 1.57 (B-49): the organization's own process, put back as it was.
            const string Process = "/api/billing/license-request-process";
            var before = (await CallAsync("GET", Process)).Body.GetProperty("process");
            before.GetProperty("state").GetString().Should().Be("Ok", "GET policies/license-requests (1.57)");
            (await CallAsync("PUT", Process, new { ownProcess = true, message = "Ask the IT desk " + tag, url = "https://it.bluemail.test/licenses" })).Status.Should().Be(200);
            var own = (await CallAsync("GET", Process)).Body.GetProperty("process").GetProperty("value");
            (own.GetProperty("ownProcess").GetBoolean(), own.GetProperty("message").GetString()).Should().Be((true, "Ask the IT desk " + tag));
            var old = before.GetProperty("value");
            (await CallAsync("PUT", Process, new { ownProcess = old.GetProperty("ownProcess").GetBoolean(), message = old.GetProperty("message").GetString(), url = old.GetProperty("url").GetString() })).Status.Should().Be(200);
            (await CallAsync("GET", "/api/users/" + personId)).Body.GetProperty("user").GetProperty("licenses").EnumerateArray().Select(l => l.GetString()).Should().Equal(skus[0]);
        }
        finally
        {
            while (cleanup.TryPop(out var path))
            {
                await CallAsync("DELETE", path);
                if (path.StartsWith("/api/users/", StringComparison.Ordinal)) await CallAsync("DELETE", path + "/permanent");
            }
        }
        await page.Context.CloseAsync();
    }

    /// <summary>Signs the person in to BlueID's account portal (BlueID docs/12) and asks there with their own session.</summary>
    private async Task AskInMyAccountAsync(string userName, string secret, params string[] skus)
    {
        var portal = Environment.GetEnvironmentVariable("BA_E2E_BLUEID_PORTAL") ?? "https://id.blue.test:54443/portal/";
        await using var context = await _browser!.NewContextAsync(new() { IgnoreHTTPSErrors = true, Locale = "en-US" });
        var page = await context.NewPageAsync();
        var asked = page.WaitForRequestAsync(r => r.Url.Contains("/me/v1/", StringComparison.Ordinal), new() { Timeout = 60_000 });
        await page.GotoAsync(portal);
        await page.Locator("#UserName").FillAsync(userName);
        await page.Locator("#login-next").ClickAsync();
        var password = page.Locator("input[type=password]").First;
        await password.WaitForAsync();
        await password.FillAsync(secret);
        await password.PressAsync("Enter");
        await asked;
        // The portal's session is a cookie; a write also needs this header (BlueID docs/00).
        var sent = new Dictionary<string, string> { ["X-BlueID-CSRF"] = "1" };
        foreach (var sku in skus)
        {
            var r = await context.APIRequest.PostAsync(new Uri(new Uri(portal), "/me/v1/license-requests").ToString(), new() { DataObject = new { sku, reason = "Needed for " + userName[..^"p@bluemail.test".Length] }, Headers = sent });
            output.WriteLine($"POST /me/v1/license-requests {sku}: {r.Status} {await r.TextAsync()}");
            r.Status.Should().Be(200);
        }
    }

    [BlueIdDevFact]
    public async Task Group_policy_and_renewal_round_trip_at_BlueID()
    {
        // A-023: /admin/v1/policies/groups and groups/{id}/renew (contract 1.28). Only a random blocked word is added, so groups other
        // teams make on the shared dev tenant are not renamed; the policy is put back as it was.
        var page = await SignInAsync("admin@bluemail.test");
        var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        var api = page.APIRequest;
        var read = await api.GetAsync(BaseUrl + "/api/groups/policy");
        var readText = await read.TextAsync();
        output.WriteLine($"GET /api/groups/policy: {read.Status} {readText}");
        var dto = (await read.JsonAsync())!.Value;
        dto.GetProperty("policy").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/policies/groups");
        var original = dto.GetProperty("policy").GetProperty("value").Clone();
        var etag = dto.GetProperty("eTag").GetString()!;
        var word = "blk" + Guid.NewGuid().ToString("N")[..8];
        var naming = original.GetProperty("naming");
        var words = naming.GetProperty("blockedWords").EnumerateArray().Select(w => w.GetString()!).Append(word).ToArray();
        object Body(string[] blocked) => new
        {
            naming = new { prefix = naming.GetProperty("prefix").GetString(), suffix = naming.GetProperty("suffix").GetString(), blockedWords = blocked },
            expiration = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(original.GetProperty("expiration").GetRawText())!
                .Where(kv => kv.Key != "since").ToDictionary(kv => kv.Key, kv => kv.Value),
        };
        var put = await api.PutAsync(BaseUrl + "/api/groups/policy", new() { DataObject = Body(words), Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf, ["If-Match"] = etag } });
        var putText = await put.TextAsync();
        output.WriteLine($"PUT /api/groups/policy: {put.Status} {putText}");
        put.Status.Should().Be(200, putText);
        var newTag = (await put.JsonAsync())!.Value.GetProperty("eTag").GetString()!;
        string? groupId = null;
        try
        {
            var stale = await api.PutAsync(BaseUrl + "/api/groups/policy", new() { DataObject = Body(words[..^1]), Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf, ["If-Match"] = etag } });
            output.WriteLine($"PUT stale: {stale.Status} {await stale.TextAsync()}");
            stale.Status.Should().Be(412);
            var headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf };
            var created = await api.PostAsync(BaseUrl + "/api/groups", new() { DataObject = new { displayName = "BlueAdmin renew " + word[3..], type = "SECURITY", membership = "ASSIGNED" }, Headers = headers });
            var createdText = await created.TextAsync();
            output.WriteLine($"POST group: {created.Status} {createdText}");
            created.Status.Should().Be(200, createdText);
            groupId = (await created.JsonAsync())!.Value.GetProperty("id").GetString()!;
            var blocked = await api.PostAsync(BaseUrl + "/api/groups", new() { DataObject = new { displayName = "BlueAdmin " + word, type = "SECURITY", membership = "ASSIGNED" }, Headers = headers });
            var blockedText = await blocked.TextAsync();
            output.WriteLine($"POST blocked: {blocked.Status} {blockedText}");
            blockedText.Should().Contain("group_name_blocked");
            var exp = await api.GetAsync(BaseUrl + $"/api/groups/{groupId}/expiration");
            output.WriteLine($"GET expiration: {exp.Status} {await exp.TextAsync()}");
            (await exp.JsonAsync())!.Value.GetProperty("state").GetString().Should().Be("Ok");
            var renew = await api.PostAsync(BaseUrl + $"/api/groups/{groupId}/renew", new() { DataObject = new { displayName = "BlueAdmin renew" }, Headers = headers });
            var renewText = await renew.TextAsync();
            output.WriteLine($"POST renew: {renew.Status} {renewText}");
            renew.Status.Should().Be(200, renewText);
        }
        finally
        {
            if (groupId is not null)
            {
                var del = await api.DeleteAsync(BaseUrl + "/api/groups/" + groupId, new() { Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
                output.WriteLine($"DELETE group: {del.Status}");
            }
            // The ETag a PUT answers with equals the one GET gives for that version (BlueID BUG-127, 1cae978).
            var again = (await (await api.GetAsync(BaseUrl + "/api/groups/policy")).JsonAsync())!.Value;
            var fresh = again.GetProperty("eTag").GetString()!;
            output.WriteLine($"ETag after PUT: {newTag}, on GET: {fresh}");
            fresh.Should().Be(newTag);
            // Every test word goes, also one a failed earlier run left behind.
            var kept = again.GetProperty("policy").GetProperty("value").GetProperty("naming").GetProperty("blockedWords").EnumerateArray()
                .Select(w => w.GetString()!).Where(w => !System.Text.RegularExpressions.Regex.IsMatch(w, "^blk[0-9a-f]{8}$")).ToArray();
            var back = await api.PutAsync(BaseUrl + "/api/groups/policy", new() { DataObject = Body(kept), Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf, ["If-Match"] = fresh } });
            output.WriteLine($"PUT back: {back.Status} {await back.TextAsync()}");
            back.Status.Should().Be(200);
        }
        await page.Context.CloseAsync();
    }

    /// <summary>An authenticator app of a person made for a test (RFC 6238). A code works once, so the next one waits for its half minute.</summary>
    private sealed class Authenticator(string secret)
    {
        private readonly byte[] _key = Decode(secret);
        private long _used;

        public async Task<string> CodeAsync()
        {
            while (DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30 <= _used) await Task.Delay(500);
            _used = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
            var step = new byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(step, _used);
#pragma warning disable CA5350 // What authenticator apps use.
            var hash = System.Security.Cryptography.HMACSHA1.HashData(_key, step);
#pragma warning restore CA5350
            var at = hash[^1] & 15;
            var number = (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(at, 4)) & int.MaxValue) % 1_000_000;
            return number.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static byte[] Decode(string base32)
        {
            var bytes = new List<byte>();
            int bits = 0, count = 0;
            foreach (var ch in base32.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant))
            {
                bits = (bits << 5) | "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(ch, StringComparison.Ordinal);
                count += 5;
                if (count < 8) continue;
                count -= 8;
                bytes.Add((byte)(bits >> count));
                bits &= (1 << count) - 1;
            }
            return [.. bytes];
        }
    }

    /// <summary>Answers BlueID's pages (name, password, authenticator) until the browser is back at BlueAdmin.</summary>
    private async Task AnswerBlueIdAsync(IPage page, string userName, string secret, Authenticator? app)
    {
        var until = DateTimeOffset.UtcNow.AddSeconds(120);
        while (!page.Url.StartsWith(BaseUrl, StringComparison.Ordinal))
        {
            if (DateTimeOffset.UtcNow > until) throw new TimeoutException($"{userName} stopped at {page.Url.Split('?')[0]}: {await page.Locator("body").InnerTextAsync()}");
            var before = page.Url;
            output.WriteLine($"  at {before.Split('?')[0]} {(await page.Locator("#mfa-error").IsVisibleAsync() ? await page.Locator("#mfa-error").InnerTextAsync() : "")}");
            if (app is not null && await page.Locator("#TotpCode").IsVisibleAsync())
            {
                await page.Locator("#TotpCode").FillAsync(await app.CodeAsync());
                await page.Locator("#mfa-totp-submit").ClickAsync();
            }
            else if (await page.Locator("input[type=password]").First.IsVisibleAsync())
            {
                await page.Locator("input[type=password]").First.FillAsync(secret);
                await page.Locator("input[type=password]").First.PressAsync("Enter");
            }
            else if (await page.Locator("#UserName").IsVisibleAsync())
            {
                await page.Locator("#UserName").FillAsync(userName);
                await page.Locator("#login-next").ClickAsync();
            }
            for (var i = 0; i < 20 && page.Url == before; i++) await Task.Delay(100);
        }
        await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).WaitForAsync(new() { Timeout = 30_000 });
    }

    /// <summary>Adds an authenticator app in the person's own account (BlueID /me/v1/security/totp), so their sessions have MFA.</summary>
    private async Task<Authenticator> AddAuthenticatorAsync(string userName, string secret)
    {
        var portal = Environment.GetEnvironmentVariable("BA_E2E_BLUEID_PORTAL") ?? "https://id.blue.test:54443/portal/";
        await using var context = await _browser!.NewContextAsync(new() { IgnoreHTTPSErrors = true, Locale = "en-US" });
        var page = await context.NewPageAsync();
        var asked = page.WaitForRequestAsync(r => r.Url.Contains("/me/v1/", StringComparison.Ordinal), new() { Timeout = 60_000 });
        await page.GotoAsync(portal);
        await page.Locator("#UserName").FillAsync(userName);
        await page.Locator("#login-next").ClickAsync();
        await page.Locator("input[type=password]").First.FillAsync(secret);
        await page.Locator("input[type=password]").First.PressAsync("Enter");
        await asked;
        var sent = new Dictionary<string, string> { ["X-BlueID-CSRF"] = "1" };
        var begun = await context.APIRequest.PostAsync(new Uri(new Uri(portal), "/me/v1/security/totp").ToString(), new() { DataObject = new { name = "e2e" }, Headers = sent });
        begun.Status.Should().Be(200);
        var data = (await begun.JsonAsync())!.Value.GetProperty("data");
        var app = new Authenticator(data.GetProperty("secret").GetString()!);
        var confirmed = await context.APIRequest.PostAsync(new Uri(new Uri(portal), $"/me/v1/security/totp/{data.GetProperty("methodId").GetString()}/confirm").ToString(), new() { DataObject = new { code = await app.CodeAsync() }, Headers = sent });
        confirmed.Status.Should().Be(200);
        return app;
    }

    [BlueIdDevFact]
    public Task A_partner_is_accepted_works_at_the_customer_and_goes_home_at_BlueID() =>
        WithEvidenceAsync(nameof(A_partner_is_accepted_works_at_the_customer_and_goes_home_at_BlueID), PartnerScenarioAsync);

    /// <summary>Contract 1.87 (B-58): bluemail.test is the partner, acme.test the customer. Both people are made for this and deleted again.</summary>
    private async Task PartnerScenarioAsync()
    {
        var secret = "Q-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)) + "-z8";
        var tag = "pr" + Guid.NewGuid().ToString("N")[..6];
        async Task<(int Status, JsonElement Body)> CallAsync(IPage p, string method, string path, object? body = null)
        {
            var csrf = (await p.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var r = await p.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            var text = await r.TextAsync();
            // The link of an invitation is not written to the log.
            output.WriteLine($"{method} {path}: {r.Status} {(path.EndsWith("/invitations", StringComparison.Ordinal) && r.Status == 200 ? "" : text[..Math.Min(400, text.Length)])}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }
        async Task<(string Id, string Upn, Authenticator App)> PersonAsync(IPage admin, string domain, string name)
        {
            var made = await CallAsync(admin, "POST", "/api/users", new { userNameLocalPart = tag, domain, displayName = $"{name} {tag}", password = new { mode = "manual", value = secret, forceChange = false } });
            made.Status.Should().Be(201);
            var id = made.Body.GetProperty("user").GetProperty("id").GetString()!;
            _undo.Push(async () =>
            {
                await CallAsync(admin, "DELETE", "/api/users/" + id);
                await CallAsync(admin, "DELETE", $"/api/users/{id}/permanent");
            });
            return (id, $"{tag}@{domain}", await AddAuthenticatorAsync($"{tag}@{domain}", secret));
        }
        async Task<IPage> EnterAsync(string upn, Authenticator app)
        {
            var context = await _browser!.NewContextAsync(new() { IgnoreHTTPSErrors = true, Locale = "en-US", ViewportSize = new() { Width = 1366, Height = 768 }, ReducedMotion = ReducedMotion.Reduce });
            var p = await context.NewPageAsync();
            _lastPage = p;
            await p.GotoAsync(BaseUrl + "/");
            await p.WaitForURLAsync(u => u.Contains("/login", StringComparison.Ordinal), new() { Timeout = 30_000 });
            await AnswerBlueIdAsync(p, upn, secret, app);
            return p;
        }

        var home = await SignInAsync("admin@bluemail.test");
        var customer = await SignInAsync("admin@acme.test");
        try
        {
            var worker = await PersonAsync(home, "bluemail.test", "Partner person");
            (await CallAsync(home, "POST", "/api/roles/assignments", new { role = "HELPDESK_ADMIN", userId = worker.Id })).Status.Should().Be(204);
            var decider = await PersonAsync(customer, "acme.test", "Customer admin");
            (await CallAsync(customer, "POST", "/api/roles/assignments", new { role = "GLOBAL_ADMIN", userId = decider.Id })).Status.Should().Be(204);

            // The partner invites; a customer admin without MFA is asked for it, one with MFA accepts one role less.
            var made = await CallAsync(home, "POST", "/api/partners/customers/invitations", new { name = "E2E " + tag, roles = new[] { "USER_ADMIN", "GROUPS_ADMIN" }, days = 1 });
            made.Status.Should().Be(200);
            var code = Uri.UnescapeDataString(made.Body.GetProperty("link").GetString()!.Split('#')[1]);
            (await CallAsync(customer, "POST", "/api/partners/invitations/look", new { code })).Status.Should().Be(200);
            var weak = await CallAsync(customer, "POST", "/api/partners/invitations/accept", new { code, roles = new[] { "USER_ADMIN" } });
            (weak.Status, weak.Body.GetProperty("code").GetString()).Should().Be((403, "partner_mfa_required"));
            var accepting = await EnterAsync(decider.Upn, decider.App);
            await accepting.GotoAsync(BaseUrl + "/settings/partners/accept#" + Uri.EscapeDataString(code));
            await accepting.GetByRole(AriaRole.Checkbox, new() { Name = "Groups administrator" }).UncheckAsync(new() { Timeout = 30_000 });
            await accepting.GetByRole(AriaRole.Button, new() { Name = "Accept", Exact = true }).ClickAsync();
            await accepting.WaitForURLAsync("**/settings/partners", new() { Timeout = 30_000 });
            var id = (await CallAsync(accepting, "GET", "/api/partners")).Body.GetProperty("partners").GetProperty("value").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "E2E " + tag).GetProperty("id").GetString()!;
            _undo.Push(() => CallAsync(home, "POST", $"/api/partners/customers/{id}/end"));

            (await CallAsync(home, "PUT", $"/api/partners/customers/{id}/people", new { people = new[] { new { userId = worker.Id, roles = new[] { "USER_ADMIN" } } } })).Status.Should().Be(200);

            // Into the customer.
            var page = await EnterAsync(worker.Upn, worker.App);
            var homeTenant = (await CallAsync(page, "GET", "/api/me")).Body.GetProperty("tenantId").GetString();
            await page.GotoAsync(BaseUrl + "/partner/" + id);
            await AnswerBlueIdAsync(page, worker.Upn, secret, worker.App);
            await page.GetByRole(AriaRole.Button, new() { Name = "Return to your organization" }).WaitForAsync(new() { Timeout = 30_000 });
            var me = (await CallAsync(page, "GET", "/api/me")).Body;
            var customerTenant = me.GetProperty("tenantId").GetString();
            customerTenant.Should().NotBe(homeTenant);
            me.GetProperty("partner").GetProperty("name").GetString().Should().NotBeNullOrEmpty();
            var users = (await CallAsync(page, "GET", "/api/users?view=active&search=" + decider.Upn)).Body.GetProperty("users");
            users.GetProperty("state").GetString().Should().Be("Ok");
            users.GetProperty("value").EnumerateArray().Select(u => u.GetProperty("id").GetString()).Should().Contain(decider.Id);
            var detail = (await CallAsync(page, "GET", "/api/users/" + decider.Id)).Body;
            foreach (var part in new[] { "licenses", "groups" }) detail.GetProperty(part).GetProperty("state").GetString().Should().Be("Ok", part);
            foreach (var path in new[] { "/api/org-units", "/api/roles", "/api/home" }) (await CallAsync(page, "GET", path)).Status.Should().Be(200, path);
            var groups = (await CallAsync(page, "GET", "/api/groups")).Body.GetProperty("groups");
            groups.GetProperty("state").GetString().Should().Be("Ok", "a user admin reads groups");
            // Of the customer's admin roles only the accepted one: no domains, no policies.
            (await CallAsync(page, "GET", "/api/domains")).Status.Should().Be(403);

            // A fresh sign-in for a change comes back to the customer.
            await page.GotoAsync(BaseUrl + "/signin?reauth=true&returnUrl=%2Fusers");
            await AnswerBlueIdAsync(page, worker.Upn, secret, worker.App);
            page.Url.Should().StartWith(BaseUrl + "/users");
            var again = (await CallAsync(page, "GET", "/api/me")).Body;
            again.GetProperty("tenantId").GetString().Should().Be(customerTenant);
            again.GetProperty("partner").ValueKind.Should().Be(JsonValueKind.Object);

            // Home again.
            await page.GetByRole(AriaRole.Button, new() { Name = "Return to your organization" }).ClickAsync();
            await page.WaitForURLAsync(u => !u.StartsWith(BaseUrl + "/users", StringComparison.Ordinal), new() { Timeout = 30_000 });
            await AnswerBlueIdAsync(page, worker.Upn, secret, worker.App);
            var back = (await CallAsync(page, "GET", "/api/me")).Body;
            back.GetProperty("tenantId").GetString().Should().Be(homeTenant);
            back.GetProperty("partner").ValueKind.Should().Be(JsonValueKind.Null);

            // Contract 1.85 (B-56): a role taken away or given back counts in the open session, without signing in again.
            async Task<int> UntilAsync(int status)
            {
                var got = 0;
                for (var i = 0; i < 30 && got != status; i++)
                {
                    if (i > 0) await Task.Delay(2000);
                    got = (await CallAsync(page, "GET", "/api/users?top=1")).Status;
                }

                return got;
            }
            (await UntilAsync(200)).Should().Be(200);
            var held = (await CallAsync(home, "GET", "/api/roles")).Body.GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("code").GetString() == "HELPDESK_ADMIN")
                .GetProperty("holders").GetProperty("value").EnumerateArray().Single(h => h.GetProperty("id").GetString() == worker.Id).GetProperty("assignmentId").GetString();
            (await CallAsync(home, "DELETE", "/api/roles/assignments/" + held)).Status.Should().Be(204);
            (await UntilAsync(403)).Should().Be(403, "BlueID says that the role is gone");
            (await CallAsync(home, "POST", "/api/roles/assignments", new { role = "HELPDESK_ADMIN", userId = worker.Id })).Status.Should().Be(204);
            (await UntilAsync(200)).Should().Be(200, "BlueID says that the role is back");

            // The customer ends it.
            (await CallAsync(accepting, "POST", $"/api/partners/{id}/end")).Body.GetProperty("endedBy").GetString().Should().Be("CUSTOMER");
        }
        finally
        {
            while (_undo.TryPop(out var undo)) await undo();
        }
    }

    private readonly Stack<Func<Task>> _undo = new();

    /// <summary>Contract 1.83, 1.84 and 1.86 (B-60, B-59, B-57). Test groups are deleted again and the release track goes back as it was.</summary>
    [BlueIdDevFact]
    public async Task Release_track_collaboration_group_and_group_with_a_role_round_trip_at_BlueID()
    {
        var page = await SignInAsync("admin@bluemail.test");
        var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        await page.Context.SetExtraHTTPHeadersAsync([new("X-BA-CSRF", csrf)]);
        var api = page.APIRequest;
        var tag = Guid.NewGuid().ToString("N")[..6];
        async Task<(int Status, string Text)> Call(string method, string path, object? body = null)
        {
            var r = await api.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body });
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status} {text[..Math.Min(500, text.Length)]}");
            return (r.Status, text);
        }
        static JsonElement Parse(string text) => JsonDocument.Parse(text).RootElement.Clone();
        async Task<string> MakeAsync(object body)
        {
            var (status, text) = await Call("POST", "/api/groups", body);
            status.Should().Be(200, text);
            return Parse(text).GetProperty("id").GetString()!;
        }

        var made = new List<string>();
        string? assignmentId = null;
        try
        {
            // Release track (B-60).
            var before = Parse((await Call("GET", "/api/settings/profile")).Text).GetProperty("releaseTrack");
            before.GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/policies/release-track (1.83)");
            var old = before.GetProperty("value");
            try
            {
                var (status, text) = await Call("PUT", "/api/settings/security/blueid/release-track", new { values = new { track = "TARGETED_ALL" } });
                status.Should().Be(200, text);
                Parse((await Call("GET", "/api/settings/profile")).Text).GetProperty("releaseTrack").GetProperty("value").GetProperty("track").GetString().Should().Be("TARGETED_ALL");
            }
            finally
            {
                var values = new Dictionary<string, object?> { ["track"] = old.GetProperty("track").GetString() };
                if (old.TryGetProperty("groupIds", out var ids) && ids.ValueKind == JsonValueKind.Array && ids.GetArrayLength() > 0) values["groupIds"] = ids;
                (await Call("PUT", "/api/settings/security/blueid/release-track", new { values })).Status.Should().Be(200);
            }

            // Collaboration group (B-59).
            var domains = Parse((await Call("GET", "/api/domains")).Text);
            var domain = System.Text.RegularExpressions.Regex.Match(domains.GetRawText(), "\"name\":\"([^\"]*bluemail\\.test)\"").Groups[1].Value;
            domain.Should().NotBeEmpty("the dev organization has a verified bluemail.test domain");
            var team = await MakeAsync(new { displayName = "BlueAdmin team " + tag, type = "COLLABORATION", membership = "ASSIGNED", mailLocalPart = "ba-team-" + tag, domain, visibility = "PRIVATE", allowGuests = false });
            made.Add(team);
            var group = Parse((await Call("GET", "/api/groups/" + team)).Text).GetProperty("group");
            group.GetProperty("type").GetString().Should().Be("COLLABORATION");
            group.GetProperty("allowGuests").GetBoolean().Should().BeFalse();
            (await Call("PATCH", "/api/groups/" + team, new { allowGuests = true })).Status.Should().Be(200);
            Parse((await Call("GET", "/api/groups/" + team)).Text).GetProperty("group").GetProperty("allowGuests").GetBoolean().Should().BeTrue();
            (await Call("GET", $"/api/groups/{team}/parts")).Status.Should().Be(200);

            // Guests in every collaboration group (B-61, contract 1.89).
            var everyGroup = Parse((await Call("GET", "/api/settings/security")).Text).GetProperty("collaborationGroups");
            everyGroup.GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/policies/collaboration-groups (1.89)");
            var mayAccess = everyGroup.GetProperty("value").GetProperty("guestsMayAccess").GetBoolean();
            async Task GuestsAsync(bool on)
            {
                if (on == Parse((await Call("GET", "/api/settings/security")).Text).GetProperty("collaborationGroups").GetProperty("value").GetProperty("guestsMayAccess").GetBoolean()) return;
                var (status, text) = await Call("PUT", "/api/settings/security/blueid/collaboration-groups", new { values = new { guestsMayAccess = on } });
                status.Should().Be(200, text);
            }
            try
            {
                foreach (var on in new[] { false, true })
                {
                    await GuestsAsync(on);
                    var now = Parse((await Call("GET", "/api/groups/" + team)).Text).GetProperty("group");
                    now.GetProperty("guestAccess").GetBoolean().Should().Be(on);
                    now.GetProperty("allowGuests").GetBoolean().Should().BeTrue("the group keeps its own setting");
                }
            }
            finally
            {
                await GuestsAsync(mayAccess);
            }

            // Group that holds an admin role (B-57); the signed-in global admin is its member, so nobody gains anything.
            var holders = await MakeAsync(new { displayName = "BlueAdmin holders " + tag, type = "SECURITY", membership = "ASSIGNED", isAssignableToRole = true });
            made.Add(holders);
            Parse((await Call("GET", "/api/groups/" + holders)).Text).GetProperty("group").GetProperty("isAssignableToRole").GetBoolean().Should().BeTrue();
            (await Call("GET", "/api/groups?roleAssignable=true&top=200")).Text.Should().Contain(holders).And.NotContain(team);
            var sub = Parse((await Call("GET", "/api/me")).Text).GetProperty("sub").GetString()!;
            (await Call("POST", $"/api/groups/{holders}/members", new { type = "user", id = sub })).Status.Should().BeLessThan(300);
            var plain = await MakeAsync(new { displayName = "BlueAdmin plain " + tag, type = "SECURITY", membership = "ASSIGNED" });
            made.Add(plain);
            var refused = await Call("POST", $"/api/groups/{holders}/members", new { type = "group", id = plain });
            refused.Text.Should().Contain("group_nesting_not_allowed");
            var given = await Call("POST", "/api/roles/assignments", new { role = "HELPDESK_ADMIN", groupId = holders });
            given.Status.Should().Be(204, given.Text);
            var rows = Parse((await Call("GET", "/api/roles")).Text).GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("code").GetString() == "HELPDESK_ADMIN")
                .GetProperty("holders").GetProperty("value").EnumerateArray().ToList();
            assignmentId = rows.Single(h => h.GetProperty("id").GetString() == holders).GetProperty("assignmentId").GetString();
            var through = rows.Single(h => h.GetProperty("id").GetString() == sub && h.GetProperty("via").ValueKind == JsonValueKind.String);
            var notHere = await Call("DELETE", "/api/roles/assignments/" + through.GetProperty("assignmentId").GetString());
            notHere.Status.Should().Be(409);
            notHere.Text.Should().Contain("role_from_group");
            (await Call("DELETE", "/api/roles/assignments/" + assignmentId)).Status.Should().Be(204);
            assignmentId = null;
        }
        finally
        {
            if (assignmentId is not null) await Call("DELETE", "/api/roles/assignments/" + assignmentId);
            foreach (var id in made) await Call("DELETE", "/api/groups/" + id);
        }
        await page.Context.CloseAsync();
    }

    /// <summary>A-009 with BlueID 1.31 (B-26): a script signs in by device code with <c>blueadmin-cli</c> and calls /api with the token. Reads only.</summary>
    [BlueIdDevFact]
    public Task A_script_signs_in_by_device_code_and_calls_the_admin_api() =>
        WithEvidenceAsync(nameof(A_script_signs_in_by_device_code_and_calls_the_admin_api), ScriptScenarioAsync);

    private async Task ScriptScenarioAsync()
    {
        var issuer = (Environment.GetEnvironmentVariable("BA_E2E_ISSUER") ?? "https://id.blue.test:54443/").TrimEnd('/');
        var resource = Environment.GetEnvironmentVariable("BA_E2E_RESOURCE") ?? "https://api.admin.blue.test";
        var page = await SignInAsync("admin@bluemail.test");
        var http = page.APIRequest;
        var device = await http.PostAsync(issuer + "/connect/device", new()
        {
            Form = FormOf(http, ("client_id", "blueadmin-cli"), ("scope", "openid offline_access admin.center"), ("resource", resource)),
        });
        device.Status.Should().Be(200, await device.TextAsync());
        var d = (await device.JsonAsync())!.Value;
        var deviceCode = d.GetProperty("device_code").GetString()!;

        // The person enters the code at BlueID, in the browser where they are already signed in.
        await page.GotoAsync(d.GetProperty("verification_uri_complete").GetString()!);
        var confirm = page.GetByRole(AriaRole.Button, new() { NameRegex = new System.Text.RegularExpressions.Regex("continue|confirm|allow|approve|yes|accept|submit|tiếp tục|đồng ý|xác nhận|cho phép", System.Text.RegularExpressions.RegexOptions.IgnoreCase) });
        for (var step = 0; step < 3 && await confirm.CountAsync() > 0; step++)
        {
            await confirm.First.ClickAsync();
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        }
        var shown = await page.Locator("body").InnerTextAsync();
        output.WriteLine("device page: " + shown[..Math.Min(300, shown.Length)]);

        string? token = null;
        for (var i = 0; i < 20 && token is null; i++)
        {
            var t = await http.PostAsync(issuer + "/connect/token", new()
            {
                Form = FormOf(http, ("grant_type", "urn:ietf:params:oauth:grant-type:device_code"), ("device_code", deviceCode), ("client_id", "blueadmin-cli")),
            });
            var body = (await t.JsonAsync())!.Value;
            if (t.Status == 200) token = body.GetProperty("access_token").GetString();
            else if (body.GetProperty("error").GetString() is not ("authorization_pending" or "slow_down")) throw new InvalidOperationException("device token: " + body);
            else await Task.Delay(2000);
        }
        token.Should().NotBeNull("the device code was approved");

        // A fresh request context: no BlueAdmin cookie, only the token.
        var script = await _playwright!.APIRequest.NewContextAsync(new()
        {
            IgnoreHTTPSErrors = true,
            ExtraHTTPHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
        });
        async Task<JsonElement> Read(string path)
        {
            var r = await script.GetAsync(BaseUrl + path);
            var text = await r.TextAsync();
            output.WriteLine($"script GET {path}: {r.Status} {text[..Math.Min(300, text.Length)]}");
            r.Status.Should().Be(200, text);
            return (await r.JsonAsync())!.Value;
        }
        (await Read("/api/me")).GetProperty("sub").GetString().Should().NotBeNullOrEmpty();
        (await Read("/api/apps/permissions")).GetProperty("consents").GetProperty("state").GetString().Should().Be("Ok", "/admin/v1 through the built-in exchange (1.31)");
        (await Read("/api/users?view=admins&top=20")).GetProperty("users").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/users through the exchange");
        var active = (await Read("/api/users?view=active&top=20")).GetProperty("users");
        active.GetProperty("state").GetString().Should().Be("Ok", "/directory/v1 through the built-in exchange (1.32, B-27)");
        await script.DisposeAsync();
        await page.Context.CloseAsync();
    }

    private static IFormData FormOf(IAPIRequestContext http, params (string Name, string Value)[] fields)
    {
        var form = http.CreateFormData();
        foreach (var (name, value) in fields) form.Set(name, value);
        return form;
    }

    /// <summary>Spec 6.2.1 / lesson 5: the count of a view equals the rows got by walking every page of it — no row twice, none lost.</summary>
    [BlueIdDevFact]
    public async Task Every_user_view_counts_the_rows_its_pages_give()
    {
        var page = await SignInAsync("admin@bluemail.test");
        var api = page.APIRequest;
        foreach (var view in new[] { "active", "members", "guests", "resources", "rooms", "blocked", "admins", "licensed", "unlicensed" })
        {
            var ids = new List<string>();
            long? count = null;
            string? cursor = null;
            var pages = 0;
            do
            {
                var path = $"/api/users?view={view}&top=2&count=true" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
                var r = await api.GetAsync(BaseUrl + path);
                var text = await r.TextAsync();
                r.Status.Should().Be(200, path + " " + text);
                var body = (await r.JsonAsync())!.Value;
                body.GetProperty("users").GetProperty("state").GetString().Should().Be("Ok", path + " " + text);
                ids.AddRange(body.GetProperty("users").GetProperty("value").EnumerateArray().Select(u => u.GetProperty("id").GetString()!));
                if (pages == 0 && body.GetProperty("count").ValueKind == JsonValueKind.Number) count = body.GetProperty("count").GetInt64();
                cursor = body.GetProperty("nextCursor").ValueKind == JsonValueKind.String ? body.GetProperty("nextCursor").GetString() : null;
                (++pages).Should().BeLessThan(500, view + ": the cursor never ends");
            }
            while (cursor is not null);
            output.WriteLine($"view {view}: count {count?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}, {ids.Count} rows in {pages} pages");
            ids.Should().OnlyHaveUniqueItems(view + ": a row came on two pages");
            count.Should().NotBeNull(view + ": count=true asks for the count");
            ids.Count.Should().Be((int)count!.Value, view + ": the count is the rows of the pages");
        }
    }

    [BlueIdDevFact]
    public async Task Groups_seats_and_deleted_users_come_from_BlueID_admin_api()
    {
        var page = await SignInAsync("admin@bluemail.test");
        var api = page.APIRequest;
        async Task<JsonElement> Read(string path)
        {
            var r = await api.GetAsync(BaseUrl + path);
            var text = await r.TextAsync();
            output.WriteLine($"GET {path}: {r.Status} {text[..Math.Min(400, text.Length)]}");
            r.Status.Should().Be(200, text);
            return (await r.JsonAsync())!.Value;
        }

        var billing = await Read("/api/billing");
        billing.GetProperty("subscriptions").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/subscriptions (B-11)");
        var bought = billing.GetProperty("subscriptions").GetProperty("value").EnumerateArray().Select(x => x.GetProperty("sku").GetString()!).ToList();
        (await Read("/api/users/deleted")).GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/users/deleted");
        foreach (var view in new[] { "admins", "licensed", "unlicensed" })
        {
            var users = (await Read("/api/users?view=" + view + "&top=50")).GetProperty("users");
            users.GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/users?" + view + " (B-03)");
            output.WriteLine($"view {view}: {users.GetProperty("value").GetArrayLength()} people");
        }
        foreach (var report in new[] { "signIns?period=D7", "failedSignIns?period=D7", "inactiveUsers?period=D30", "mfaCoverage?period=D30", "authMethods?period=D30", "appUsage?period=D30" })
            (await Read("/api/reports/ID/" + report)).GetProperty("data").GetProperty("rows").ValueKind.Should().Be(JsonValueKind.Array, "BlueID report " + report + " (B-13, B-50)");
        var audit = await Read("/api/audit/search?services=ID");
        audit.GetProperty("sources").EnumerateArray().Single(x => x.GetProperty("service").GetString() == "ID").GetProperty("source").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/audit-logs (B-13)");
        var apps = await Read("/api/apps");
        apps.GetProperty("apps").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/enterprise-apps (contract 4.5, A-066)");
        apps.GetProperty("apps").GetProperty("value").GetProperty("idp").GetProperty("metadataUrl").GetString().Should().Contain("/saml/");
        var appPermissions = await Read("/api/apps/permissions");
        appPermissions.GetProperty("consents").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/consents");
        appPermissions.GetProperty("external").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/applications/external (1.18)");
        // B-28 (1.33): "waiting for BlueID" until the dev BlueID runs 1.33, then the list itself (read-only here).
        (await Read("/api/apps/consent-requests")).GetProperty("requests").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/consent-requests (1.33, B-28)");
        (await Read("/api/apps/blocked")).GetProperty("apps").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/applications/blocked (1.34, B-29)");
        (await Read("/api/apps/catalog")).GetProperty("apps").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/applications/catalog (1.35, B-30)");
        if (apps.GetProperty("apps").GetProperty("value").GetProperty("oidc").EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.Object } oidcApp)
            (await Read("/api/apps/" + oidcApp.GetProperty("id").GetString() + "/listing")).GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/applications/{id}/listing (1.35, B-30)");
        (await Read("/api/billing/auto-claim")).GetProperty("policy").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/policies/license-auto-claim (1.29, B-23)");
        (await Read("/api/settings/cross-tenant")).GetProperty("policy").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/policies/cross-tenant (4.1, 4.6)");
        var sync = await Read("/api/health/directory-sync");
        sync.GetProperty("provisioning").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/provisioning (4.4)");
        sync.GetProperty("federation").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/federation (4.3)");
        var roles = await Read("/api/roles");
        roles.GetProperty("globalAdmins").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/admin-role-assignments (B-10)");
        roles.GetProperty("globalAdmins").GetProperty("value").GetArrayLength().Should().BeGreaterThan(0);
        roles.GetProperty("productRoles").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/admin-roles and app-role-assignments");
        // A-071: relevance reads the organization's subscriptions at BlueID; every post lands in exactly one relevance.
        var all = (await Read("/api/messages?view=all&top=200")).GetProperty("total").GetInt32();
        var byRelevance = 0;
        foreach (var relevance in new[] { "high", "medium", "low" }) byRelevance += (await Read("/api/messages?view=all&top=200&relevance=" + relevance)).GetProperty("total").GetInt32();
        byRelevance.Should().Be(all, "relevance from BlueID's subscriptions sorts every post once");
        // A-040: the licenses export pages BlueID's subscriptions (read only; one audit row).
        var export = await api.GetAsync(BaseUrl + "/api/billing/licenses/export");
        export.Status.Should().Be(200);
        (await export.TextAsync()).Should().Contain("product,sku,seats,used");

        // Writes carry the CSRF cookie's value in X-BA-CSRF, as the web client does.
        var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        await page.Context.SetExtraHTTPHeadersAsync([new("X-BA-CSRF", csrf)]);
        var security = await Read("/api/settings/security");
        foreach (var key in new[] { "passwordPolicy", "defaultMfa", "tokenPolicy", "selfServiceReset", "guestInvitations", "profileFields" })
            security.GetProperty(key).GetProperty("state").GetString().Should().Be("Ok", key + " comes from /admin/v1/policies (B-03; self-service reset 1.25, B-20; guest invitations 1.26; profile fields 1.30, B-24)");
        // Self-service reset (1.25, B-20): a round trip of one field, then back as it was.
        var secondFactor = security.GetProperty("selfServiceReset").GetProperty("value").GetProperty("secondFactor").GetString()!;
        foreach (var value in new[] { secondFactor == "REQUIRED" ? "IF_REGISTERED" : "REQUIRED", secondFactor })
        {
            var put = await api.PutAsync(BaseUrl + "/api/settings/security/blueid/self-service-reset", new() { DataObject = new { values = new { secondFactor = value } } });
            var text = await put.TextAsync();
            output.WriteLine($"PUT self-service-reset secondFactor={value}: {put.Status} {text[..Math.Min(300, text.Length)]}");
            put.Status.Should().Be(200, text);
        }
        var history = security.GetProperty("passwordPolicy").GetProperty("value").GetProperty("history").GetInt32();
        async Task SetHistory(int value)
        {
            var put = await api.PutAsync(BaseUrl + "/api/settings/security/blueid/password", new() { DataObject = new { values = new { history = value } } });
            var text = await put.TextAsync();
            output.WriteLine($"PUT password policy history={value}: {put.Status} {text}");
            put.Status.Should().Be(200, text);
        }
        await SetHistory(history == 24 ? 23 : history + 1);
        await SetHistory(history);

        var home = await Read("/api/home");
        var idCard = home.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "ID");
        output.WriteLine("home ID card: " + idCard.GetProperty("metrics").GetRawText());
        idCard.GetProperty("metrics").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/overview (B-03)");
        home.GetProperty("blueIdRecommendations").GetProperty("ok").GetBoolean().Should().BeTrue();
        var org = await Read("/api/settings/profile");
        org.GetProperty("settings").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/tenant (B-03)");
        org.GetProperty("brandingValue").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/branding (B-03)");
        org.GetProperty("settings").GetProperty("value").GetProperty("dataRegion").ValueKind.Should().Be(JsonValueKind.String, "GET /admin/v1/tenant has dataRegion (1.30, B-25)");
        var profileValue = org.GetProperty("settings").GetProperty("value").GetProperty("profile");
        output.WriteLine("tenant profile before: " + profileValue.GetRawText());
        string? contact = profileValue.ValueKind == JsonValueKind.Object && profileValue.TryGetProperty("technicalContactName", out var tc) ? tc.GetString() : null;
        async Task SetContact(string? value)
        {
            var patch = await api.PatchAsync(BaseUrl + "/api/settings/profile/organization", new() { DataObject = new { profile = new { technicalContactName = value ?? "" } } });
            var text = await patch.TextAsync();
            output.WriteLine($"PATCH organization contact={value}: {patch.Status} {text[..Math.Min(300, text.Length)]}");
            patch.Status.Should().Be(200, text);
        }
        await SetContact("E2E contact");
        await SetContact(contact);

        // Guests (contract 1.23): invite, keep longer, remove; the e2e.<8 hex> name lets leftovers be found.
        (await Read("/api/users/guests")).GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/guests");
        var guestLocal = "e2e." + Guid.NewGuid().ToString("N")[..8];
        var guestMail = guestLocal + "@example.test";
        var invite = await api.PostAsync(BaseUrl + "/api/users/guests/invitations", new() { DataObject = new { email = guestMail, displayName = "E2E " + guestLocal, expiresInDays = 7 } });
        var inviteText = await invite.TextAsync();
        output.WriteLine($"POST guest invitation: {invite.Status} {inviteText}");
        invite.Status.Should().Be(200, inviteText);
        var guestId = (await invite.JsonAsync())!.Value.GetProperty("id").GetString()!;
        try
        {
            var review = await api.PostAsync(BaseUrl + "/api/users/guests/" + guestId + "/review", new() { DataObject = new { expiresInDays = 30 } });
            var reviewText = await review.TextAsync();
            output.WriteLine($"POST guest review: {review.Status} {reviewText}");
            review.Status.Should().Be(200, reviewText);
            (await Read("/api/users/guests")).GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Contain(guestId);
        }
        finally
        {
            var removed = await api.DeleteAsync(BaseUrl + "/api/users/" + guestId);
            output.WriteLine($"DELETE guest: {removed.Status}");
        }

        var domainName = "e2e" + Guid.NewGuid().ToString("N")[..8] + ".test";
        var addDomain = await api.PostAsync(BaseUrl + "/api/domains", new() { DataObject = new { domain = domainName, supportedServices = new[] { "email" } } });
        var addText = await addDomain.TextAsync();
        output.WriteLine($"POST /api/domains: {addDomain.Status} {addText}");
        addDomain.Status.Should().Be(200, addText);
        try
        {
            var records = await Read("/api/domains/" + domainName + "/records");
            records.GetProperty("records")[0].GetProperty("record").GetProperty("type").GetString().Should().Be("TXT", "BlueID's verification record comes first (B-03)");
            var early = await api.PostAsync(BaseUrl + "/api/domains/" + domainName + "/verify");
            output.WriteLine($"verify before the TXT exists: {early.Status} {await early.TextAsync()}");
            early.Status.Should().BeOneOf([422, 400, 409]);
        }
        finally
        {
            var removed = await api.DeleteAsync(BaseUrl + "/api/domains/" + domainName);
            output.WriteLine($"DELETE domain: {removed.Status} {await removed.TextAsync()}");
            removed.Status.Should().Be(204);
        }
        var name = "E2E group " + Guid.NewGuid().ToString("N")[..6];
        var created = await api.PostAsync(BaseUrl + "/api/groups", new() { DataObject = new { displayName = name, type = "SECURITY", membership = "ASSIGNED", visibility = "PRIVATE" } });
        var createdText = await created.TextAsync();
        output.WriteLine($"POST /api/groups: {created.Status} {createdText}");
        created.Status.Should().Be(200, createdText);
        var id = (await created.JsonAsync())!.Value.GetProperty("id").GetString()!;
        try
        {
            var patched = await api.PatchAsync(BaseUrl + "/api/groups/" + id, new() { DataObject = new { description = "Made by the BlueAdmin E2E" } });
            patched.Status.Should().Be(200, await patched.TextAsync());
            var users = await Read("/api/users?top=1");
            var owner = users.GetProperty("users").GetProperty("value")[0].GetProperty("id").GetString()!;
            var addOwner = await api.PostAsync(BaseUrl + "/api/groups/" + id + "/owners", new() { DataObject = new { userId = owner } });
            addOwner.Status.Should().Be(204, await addOwner.TextAsync());
            var configured = (await Read("/api/users/license-options")).GetProperty("options").EnumerateArray().Select(o => o.GetProperty("sku").GetString()!);
            if (configured.Intersect(bought).FirstOrDefault() is { } sku)
            {
                var lic = await api.PostAsync(BaseUrl + "/api/groups/" + id + "/licenses", new() { DataObject = new { sku } });
                var licText = await lic.TextAsync();
                output.WriteLine($"POST licenses {sku}: {lic.Status} {licText}");
                lic.Status.Should().Be(200, licText);
                (await lic.JsonAsync())!.Value.EnumerateArray().Select(x => x.GetString()).Should().Contain(sku);
                (await api.DeleteAsync(BaseUrl + "/api/groups/" + id + "/licenses/" + Uri.EscapeDataString(sku))).Status.Should().Be(200);
            }
            var detail = await Read("/api/groups/" + id);
            detail.GetProperty("owners").GetProperty("value").EnumerateArray().Select(o => o.GetProperty("id").GetString()).Should().Contain(owner);
            detail.GetProperty("licenses").GetProperty("state").GetString().Should().Be("Ok");
        }
        finally
        {
            var deleted = await api.DeleteAsync(BaseUrl + "/api/groups/" + id);
            output.WriteLine($"DELETE group: {deleted.Status} {await deleted.TextAsync()}");
            deleted.Status.Should().Be(204);
        }

        // Deleted groups (1.25, B-19): listed with restoreUntil, restored, then deleted for good so BlueID dev keeps nothing.
        var gone = await Read("/api/groups/deleted");
        gone.GetProperty("value").EnumerateArray().Should().Contain(g => g.GetProperty("id").GetString() == id);
        var restored = await api.PostAsync(BaseUrl + "/api/groups/" + id + "/restore");
        var restoredText = await restored.TextAsync();
        output.WriteLine($"POST restore: {restored.Status} {restoredText[..Math.Min(400, restoredText.Length)]}");
        restored.Status.Should().Be(200, restoredText);
        (await api.DeleteAsync(BaseUrl + "/api/groups/" + id)).Status.Should().Be(204);
        var purged = await api.DeleteAsync(BaseUrl + "/api/groups/" + id + "/permanent");
        purged.Status.Should().Be(204, await purged.TextAsync());
        await page.Context.CloseAsync();
    }

    [BlueIdDevOperatorFact]
    public async Task Operator_sees_BlueIDs_organizations()
    {
        // GET /admin/v1/platform/tenants with the operator's own token (contract 1.23, B-07).
        var page = await SignInAsync(Environment.GetEnvironmentVariable("BA_E2E_OPERATOR_USER")!, secret: Environment.GetEnvironmentVariable("BA_E2E_OPERATOR_PASSWORD"));
        var overview = await page.APIRequest.GetAsync(BaseUrl + "/api/operator/overview");
        var text = await overview.TextAsync();
        output.WriteLine($"Operator overview: {overview.Status} {text[..Math.Min(600, text.Length)]}");
        overview.Status.Should().Be(200, text);
        var tenants = (await overview.JsonAsync())!.Value.GetProperty("tenants");
        tenants.GetProperty("state").GetString().Should().Be("Ok", text);
        tenants.GetProperty("value").GetArrayLength().Should().BeGreaterThan(0, "BlueID dev seeds tenants (docs/12)");
        await page.GotoAsync(BaseUrl + "/operator");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Organizations" }).WaitForAsync(new() { Timeout = 20_000 });
        await page.Locator(".ant-table-row").First.WaitForAsync(new() { Timeout = 20_000 });
        // App catalog reviews (1.35, B-30): only read the queue.
        var reviews = (await (await page.APIRequest.GetAsync(BaseUrl + "/api/operator/catalog-reviews")).JsonAsync())!.Value;
        reviews.GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/platform/catalog-reviews (1.35, B-30)");
        await page.Context.CloseAsync();
    }

    [BlueIdDevFact]
    public async Task Product_admin_tokens_come_from_the_sessions_refresh()
    {
        // Contract 1.23 3.5 after BUG-126 (B-18): refresh with resource=<product>, scope=<product>.admin gives a token for the product.
        var page = await SignInAsync("admin@bluemail.test");
        var users = await (await page.APIRequest.GetAsync(BaseUrl + "/api/users?top=1")).JsonAsync();
        var id = users!.Value.GetProperty("users").GetProperty("value")[0].GetProperty("id").GetString()!;
        foreach (var product in new[] { "MAIL", "CHAT", "DRIVE" })
        {
            var r = await page.APIRequest.GetAsync(BaseUrl + "/api/users/" + Uri.EscapeDataString(id) + "/cards/" + product);
            var text = await r.TextAsync();
            output.WriteLine($"{product} card: {r.Status} {text[..Math.Min(400, text.Length)]}");
            r.Status.Should().Be(200, text);
            var card = (await r.JsonAsync())!.Value.GetProperty("card");
            card.GetProperty("state").GetString().Should().NotBe("AwaitingBlueId", text);
            new[] { "product_token_refused", "token_audience", "invalid_target" }.Should().NotContain(card.TryGetProperty("code", out var c) ? c.GetString() : null, text);
        }
        (await page.APIRequest.GetAsync(BaseUrl + "/api/users?top=1")).Status.Should().Be(200, "the rotated refresh token still serves /admin/v1 and the directory");
        await page.Context.CloseAsync();
    }

    [BlueMailDevFact]
    public async Task BlueMails_migration_contract_answers_for_real()
    {
        // P-MAIL-13 with made-up credentials: no real Entra app exists, so the check fails at the source, which is expected.
        var page = await SignInAsync("admin@bluemail.test");
        var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        await page.Context.SetExtraHTTPHeadersAsync([new("X-BA-CSRF", csrf)]);
        var api = page.APIRequest;
        async Task<(int Status, JsonElement Json)> Call(string method, string path, object? body = null, string? ifMatch = null)
        {
            var options = new APIRequestContextOptions { Method = method, DataObject = body };
            if (ifMatch is not null) options.Headers = new Dictionary<string, string> { ["If-Match"] = ifMatch };
            var r = await api.FetchAsync(BaseUrl + path, options);
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status} {text[..Math.Min(6000, text.Length)]}");
            return (r.Status, text.TrimStart().StartsWith('{') ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }

        var overview = await Call("GET", "/api/migration");
        overview.Status.Should().Be(200);
        overview.Json.GetProperty("connections").GetProperty("state").GetString().Should().Be("Ok", "GET /blueadmin/v1/migration/connections");
        overview.Json.GetProperty("batches").GetProperty("state").GetString().Should().Be("Ok", "GET /blueadmin/v1/migration/batches");
        var name = "BlueAdmin test " + Guid.NewGuid().ToString("N")[..6];
        var created = await Call("POST", "/api/migration/connections", new
        {
            kind = "M365", name, directoryId = Guid.NewGuid().ToString(), clientId = Guid.NewGuid().ToString(), secret = "not-a-real-secret-" + Guid.NewGuid().ToString("N"),
        });
        created.Status.Should().Be(200);
        created.Json.TryGetProperty("secret", out _).Should().BeFalse("the secret never comes back");
        var id = created.Json.GetProperty("id").GetString()!;
        string? batchId = null;
        try
        {
            var renamed = await Call("PATCH", "/api/migration/connections/" + id, new { name = name + " renamed" }, created.Json.GetProperty("etag").GetString());
            renamed.Status.Should().Be(200);
            var check = await Call("POST", "/api/migration/connections/" + id + "/check", new { });
            check.Status.Should().Be(200, "the check answers with what failed");
            var batch = await Call("POST", "/api/migration/batches", new
            {
                connectionId = id, name, workloads = new[] { "MAIL", "CONTACTS" }, users = new[] { new { source = "someone@example.invalid", target = "admin@bluemail.test" } }, start = false,
            });
            batch.Status.Should().Be(200);
            batchId = batch.Json.GetProperty("batch").GetProperty("id").GetString()!;
            batch.Json.GetProperty("users")[0].GetProperty("status").GetString().Should().Be("NOT_STARTED");
            (await Call("GET", "/api/migration/batches/" + batchId)).Status.Should().Be(200);
            (await Call("POST", "/api/migration/batches/" + batchId + "/cancel")).Status.Should().BeOneOf(200, 409);
        }
        finally
        {
            (await Call("DELETE", "/api/migration/connections/" + id + "/secret")).Status.Should().Be(200);
            // P-MAIL-14: the batch goes first, then the connection is no longer in use.
            if (batchId is not null) (await Call("DELETE", "/api/migration/batches/" + batchId)).Status.Should().Be(204);
            (await Call("DELETE", "/api/migration/connections/" + id)).Status.Should().Be(204);
        }
        await page.Context.CloseAsync();
    }

    /// <summary>P-MAIL-16: a test notification from the organization's own address through BlueMail, to the admin's own internal mailbox only; the sender is put back.</summary>
    [BlueMailDevFact]
    public async Task BlueMail_sends_notifications_from_the_organizations_domain_for_real()
    {
        var admin = Environment.GetEnvironmentVariable("BA_E2E_MAIL_ADMIN") ?? "admin@acme.test";
        var domain = admin[(admin.IndexOf('@', StringComparison.Ordinal) + 1)..];
        var page = await SignInAsync(admin);
        var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        await page.Context.SetExtraHTTPHeadersAsync([new("X-BA-CSRF", csrf)]);
        var api = page.APIRequest;
        var before = (await (await api.GetAsync(BaseUrl + "/api/settings/notification-sender")).JsonAsync())!.Value;
        output.WriteLine("sender before: " + before.GetRawText());
        try
        {
            // BlueMail sends only from a domain whose DKIM it has seen in DNS: checking the records (as the domain page does) stores that.
            var records = await api.GetAsync(BaseUrl + "/api/domains/" + Uri.EscapeDataString(domain) + "/records?check=true");
            output.WriteLine($"records: {records.Status} {(await records.TextAsync())[..Math.Min(500, (await records.TextAsync()).Length)]}");
            records.Status.Should().Be(200);
            var set = await api.PutAsync(BaseUrl + "/api/settings/notification-sender", new() { DataObject = new { address = "notifications@" + domain, displayName = "E2E" } });
            set.Status.Should().Be(200, await set.TextAsync());
            // "Send a test to me": to the admin's own (internal) mailbox only.
            var test = await api.PostAsync(BaseUrl + "/api/settings/notification-sender/test");
            output.WriteLine($"test: {test.Status} {await test.TextAsync()}");
            test.Status.Should().Be(200);
            var after = (await (await api.GetAsync(BaseUrl + "/api/settings/notification-sender")).JsonAsync())!.Value;
            output.WriteLine("sender after: " + after.GetRawText());
            after.GetProperty("lastOk").GetBoolean().Should().BeTrue("BlueMail took the mail from " + domain + ": " + after.GetProperty("lastError"));
        }
        finally
        {
            var restore = before.GetProperty("address").ValueKind == JsonValueKind.String
                ? new { address = before.GetProperty("address").GetString(), displayName = before.GetProperty("displayName").GetString() }
                : new { address = (string?)null, displayName = (string?)null };
            (await api.PutAsync(BaseUrl + "/api/settings/notification-sender", new() { DataObject = restore })).Status.Should().Be(200);
            await page.Context.CloseAsync();
        }
    }

    [BlueMailDevFact]
    public async Task BlueMails_admin_contract_answers_for_real()
    {
        // P-MAIL-01…11 (BlueMail, 2026-12-07): read-only checks against BlueMail's dev /blueadmin/v1.
        var page = await SignInAsync("admin@bluemail.test");
        async Task<System.Text.Json.JsonElement> Get(string path)
        {
            var r = await page.APIRequest.GetAsync(BaseUrl + path);
            var text = await r.TextAsync();
            output.WriteLine($"GET {path}: {r.Status} {text[..Math.Min(500, text.Length)]}");
            r.Status.Should().Be(200, text);
            return (await r.JsonAsync())!.Value;
        }
        static System.Text.Json.JsonElement Mail(System.Text.Json.JsonElement list) =>
            list.EnumerateArray().Single(p => p.GetProperty("product").GetString() == "MAIL" || (p.TryGetProperty("system", out var s) && s.GetString() == "MAIL"));

        var home = await Get("/api/home");
        Mail(home.GetProperty("products")).GetProperty("metrics").GetProperty("state").GetString().Should().Be("Ok", "summary (P-MAIL-02)");

        var health = await Get("/api/health");
        health.GetProperty("services").EnumerateArray().Should().Contain(s => s.GetProperty("service").GetString() == "MAIL", "health (P-MAIL-03)");

        // P-MAIL-17: product feedback (dev may have none); nobody is named unless they allowed contact.
        var feedback = await Get("/api/health/feedback?kind=PROBLEM");
        feedback.GetProperty("sources").EnumerateArray().Single(x => x.GetProperty("system").GetString() == "MAIL").GetProperty("state").GetString().Should().Be("Ok", "feedback (P-MAIL-17)");
        feedback.GetProperty("items").EnumerateArray().Where(x => x.GetProperty("service").GetString() == "MAIL")
            .Should().NotContain(x => x.GetProperty("item").GetProperty("kind").GetString() != "PROBLEM"
                || (!x.GetProperty("item").GetProperty("contactAllowed").GetBoolean() && x.GetProperty("item").GetProperty("user").ValueKind != System.Text.Json.JsonValueKind.Null),
                "the kind filter holds and nobody is named without consent");

        var users = await Get("/api/users?top=1");
        var id = users.GetProperty("users").GetProperty("value")[0].GetProperty("id").GetString()!;
        var card = await Get("/api/users/" + Uri.EscapeDataString(id) + "/cards/MAIL");
        card.GetProperty("card").GetProperty("state").GetString().Should().Be("Ok", "card (P-MAIL-04)");

        var plan = await Get("/api/users/" + Uri.EscapeDataString(id) + "/offboarding");
        var text = plan.GetRawText();
        text.Should().Contain("forwardTo").And.Contain("autoReply").And.Contain("signOutEverywhere", "offboarding steps (P-MAIL-05)");

        // Organisation contacts (P-MAIL-12): add, find, change with If-Match, delete; the dev contact is removed again.
        var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        await page.Context.SetExtraHTTPHeadersAsync([new("X-BA-CSRF", csrf)]);
        var tag = "ba" + Guid.NewGuid().ToString("N")[..6];
        var created = await page.APIRequest.PostAsync(BaseUrl + "/api/contacts", new() { DataObject = new { displayName = "BlueAdmin " + tag, email = tag + "@Partner.example" } });
        output.WriteLine($"POST /api/contacts: {created.Status} {await created.TextAsync()}");
        created.Status.Should().Be(200, "create contact (P-MAIL-12)");
        var contact = (await created.JsonAsync())!.Value;
        var contactId = contact.GetProperty("id").GetString()!;
        try
        {
            contact.GetProperty("email").GetString().Should().Be(tag + "@partner.example");
            var found = await Get("/api/contacts?search=" + tag);
            var row = found.GetProperty("contacts").GetProperty("value").EnumerateArray().Single();
            var patched = await page.APIRequest.PatchAsync(BaseUrl + "/api/contacts/" + contactId, new()
            {
                DataObject = new { jobTitle = "Buyer" },
                Headers = new Dictionary<string, string> { ["If-Match"] = row.GetProperty("etag").GetString()! },
            });
            output.WriteLine($"PATCH contact: {patched.Status} {await patched.TextAsync()}");
            patched.Status.Should().Be(200, "update contact with If-Match (P-MAIL-12)");
            (await patched.JsonAsync())!.Value.GetProperty("jobTitle").GetString().Should().Be("Buyer");
            var taken = await page.APIRequest.PostAsync(BaseUrl + "/api/contacts", new() { DataObject = new { displayName = "Again", email = tag + "@partner.example" } });
            taken.Status.Should().Be(409, "contact_email_taken");
        }
        finally
        {
            var deleted = await page.APIRequest.DeleteAsync(BaseUrl + "/api/contacts/" + contactId);
            output.WriteLine($"DELETE contact: {deleted.Status}");
            deleted.Status.Should().Be(204, "delete contact (P-MAIL-12)");
        }
        await page.Context.CloseAsync();
    }

    [BlueDriveDevFact]
    public async Task BlueDrives_sites_round_trip_for_real()
    {
        // P-DRIVE-12: a test site with one owner, a quota change, then a (soft) delete. Nothing else is touched.
        var page = await SignInAsync(Environment.GetEnvironmentVariable("BA_E2E_DRIVE_ADMIN") ?? "admin@acme.test");
        var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        await page.Context.SetExtraHTTPHeadersAsync([new("X-BA-CSRF", csrf)]);
        var api = page.APIRequest;
        async Task<(int Status, JsonElement Json)> Call(string method, string path, object? body = null, string? ifMatch = null)
        {
            var options = new APIRequestContextOptions { Method = method, DataObject = body };
            if (ifMatch is not null) options.Headers = new Dictionary<string, string> { ["If-Match"] = ifMatch };
            var r = await api.FetchAsync(BaseUrl + path, options);
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status} {text[..Math.Min(900, text.Length)]}");
            return (r.Status, text.TrimStart().StartsWith('{') ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }

        var list = await Call("GET", "/api/sites?top=5");
        list.Json.GetProperty("sites").GetProperty("state").GetString().Should().Be("Ok", "GET /blueadmin/v1/sites");
        var me = (await Call("GET", "/api/me")).Json.GetProperty("sub").GetString()!;
        var name = "BlueAdmin test " + Guid.NewGuid().ToString("N")[..6];
        var created = await Call("POST", "/api/sites", new { name, owners = new[] { me } });
        created.Status.Should().Be(200);
        var site = created.Json.GetProperty("site");
        var id = site.GetProperty("id").GetString()!;
        try
        {
            var changed = await Call("PATCH", "/api/sites/" + id, new { storageQuotaBytes = 2L * 1024 * 1024 * 1024 }, site.GetProperty("etag").GetString());
            changed.Status.Should().Be(200);
            changed.Json.GetProperty("site").GetProperty("storageQuotaBytes").GetInt64().Should().Be(2L * 1024 * 1024 * 1024);
        }
        finally
        {
            (await Call("DELETE", "/api/sites/" + id)).Status.Should().Be(204);
        }
        await page.Context.CloseAsync();
    }

    [BlueDriveDevFact]
    public async Task BlueDrives_deleted_sites_drive_role_and_offboarding_preview_for_real()
    {
        // P-DRIVE-19…23: only a person and a site made here are touched.
        var tag = "dr" + Guid.NewGuid().ToString("N")[..6];
        var secret = "Q-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)) + "-z8";
        async Task<(int Status, JsonElement Json)> Call(IPage p, string method, string path, object? body = null)
        {
            var csrf = (await p.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var r = await p.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status} {text[..Math.Min(900, text.Length)]}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }

        var admin = await SignInAsync(Environment.GetEnvironmentVariable("BA_E2E_DRIVE_ADMIN") ?? "admin@acme.test");
        var made = await Call(admin, "POST", "/api/users", new { userNameLocalPart = tag, domain = "acme.test", displayName = "Drive person " + tag, password = new { mode = "manual", value = secret, forceChange = false } });
        made.Status.Should().Be(201);
        var id = made.Json.GetProperty("user").GetProperty("id").GetString()!;
        try
        {
            // P-DRIVE-19: someone BlueDrive may not know yet has a card all the same, and no steps.
            var card = (await Call(admin, "GET", $"/api/users/{id}/cards/DRIVE")).Json.GetProperty("card");
            card.GetProperty("state").GetString().Should().Be("Ok", "a person BlueDrive has not copied yet (P-DRIVE-19)");
            var plan = (await Call(admin, "GET", $"/api/users/{id}/offboarding")).Json.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "DRIVE").GetProperty("steps");
            plan.GetProperty("state").GetString().Should().Be("Ok");
            plan.GetProperty("value").GetArrayLength().Should().Be(0);

            // P-DRIVE-21, 22: read on someone BlueDrive knows, never written. A choice that cannot be emptied says so; a step without its receiver fails alone.
            var me = (await Call(admin, "GET", "/api/me")).Json.GetProperty("sub").GetString()!;
            var quota = (await Call(admin, "GET", $"/api/users/{me}/cards/DRIVE")).Json.GetProperty("card").GetProperty("value").GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == "quotaBytes");
            quota.GetProperty("required").GetBoolean().Should().BeTrue("P-DRIVE-21");
            var settings = (await Call(admin, "GET", "/api/settings/services/DRIVE")).Json;
            var choices = Objects(settings).Where(f => f.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "enum" && f.GetProperty("editable").GetBoolean()).ToList();
            output.WriteLine("choices: " + string.Join(" ", choices.Select(f => f.GetProperty("key") + "=" + f.GetProperty("required"))));
            choices.Should().NotBeEmpty().And.OnlyContain(f => f.GetProperty("required").GetBoolean(), "P-DRIVE-21");
            static IEnumerable<JsonElement> Objects(JsonElement e) => e.ValueKind switch
            {
                JsonValueKind.Object => e.EnumerateObject().SelectMany(p => Objects(p.Value)).Prepend(e),
                JsonValueKind.Array => e.EnumerateArray().SelectMany(Objects),
                _ => [],
            };
            var known = (await Call(admin, "GET", "/api/users?top=1")).Json.GetProperty("users").GetProperty("value")[0].GetProperty("id").GetString()!;
            var preview = await Call(admin, "POST", $"/api/users/{known}/offboarding/preview", new
            {
                directory = Array.Empty<string>(),
                products = new[] { new { product = "DRIVE", steps = new object[] { new { id = "transferFiles", parameters = new { } }, new { id = "revokeSharingLinks", parameters = new { } } } } },
            });
            var steps = preview.Json.EnumerateArray().ToDictionary(x => x.GetProperty("key").GetString()!, x => x.GetProperty("status").GetString());
            steps["DRIVE:transferFiles"].Should().Be("WOULD_FAIL");
            steps["DRIVE:revokeSharingLinks"].Should().NotBe("WOULD_FAIL", "one step's mistake is not another's (P-DRIVE-22)");

            // P-DRIVE-20: the BlueID role DRIVE_ADMIN opens BlueDrive.
            (await Call(admin, "POST", "/api/roles/assignments", new { role = "DRIVE_ADMIN", userId = id })).Status.Should().Be(204);
            var holder = await SignInAsync(tag + "@acme.test", secret: secret);
            (await Call(holder, "GET", "/api/home")).Json.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "DRIVE")
                .GetProperty("metrics").GetProperty("state").GetString().Should().Be("Ok", "DRIVE_ADMIN counts as Drive.Admin (P-DRIVE-20)");

            // P-DRIVE-23: who deleted the site, until when it can be restored, and deleting it for good.
            var site = (await Call(admin, "POST", "/api/sites", new { name = "BlueAdmin test " + tag, owners = new[] { me } })).Json.GetProperty("site").GetProperty("id").GetString()!;
            (await Call(admin, "DELETE", "/api/sites/" + site)).Status.Should().Be(204);
            var deleted = (await Call(admin, "GET", "/api/sites/deleted?search=" + tag)).Json.GetProperty("sites").GetProperty("value").EnumerateArray()
                .Select(x => x.GetProperty("site")).Single(x => x.GetProperty("id").GetString() == site);
            deleted.GetProperty("restoreUntil").ValueKind.Should().Be(JsonValueKind.String);
            deleted.GetProperty("deletedBy").GetRawText().Should().Contain(me);
            (await Call(admin, "POST", $"/api/sites/{site}/purge")).Status.Should().Be(204);
            (await Call(admin, "GET", "/api/sites/deleted?search=" + tag)).Json.GetProperty("sites").GetProperty("value").GetArrayLength().Should().Be(0);
        }
        finally
        {
            await Call(admin, "DELETE", "/api/users/" + id);
            await Call(admin, "DELETE", $"/api/users/{id}/permanent");
        }
    }

    [BlueDriveDevFact]
    public Task BlueDrives_site_of_a_collaboration_group_follows_the_group_for_real() => GroupPartScenarioAsync("DRIVE");

    [BlueChatDevFact]
    public Task BlueChats_space_of_a_collaboration_group_follows_the_group_for_real() => GroupPartScenarioAsync("CHAT");

    [BlueMailDevFact]
    public Task BlueMails_reports_settings_audit_and_records_answer_for_real() => ReadContractAsync("MAIL");

    [BlueChatDevFact]
    public Task BlueChats_reports_settings_audit_and_records_answer_for_real() => ReadContractAsync("CHAT");

    [BlueDriveDevFact]
    public Task BlueDrives_reports_settings_audit_and_records_answer_for_real() => ReadContractAsync("DRIVE");

    [BlueOfficeDevFact]
    public Task BlueOffices_reports_settings_audit_and_records_answer_for_real() => ReadContractAsync("OFFICE");

    /// <summary>
    /// P-MAIL-19 to 23: what BlueAdmin changes at BlueMail for a person, a shared mailbox, a distribution list and the organization's
    /// calendars. Each change is read back; the test's people and group are deleted and the setting goes back as it was.
    /// </summary>
    [BlueMailDevFact]
    public async Task BlueMails_card_group_and_calendar_changes_round_trip_for_real()
    {
        const string Domain = "bluemail.test", Setting = "calendarExternalSharing";
        var admin = await SignInAsync("admin@bluemail.test");
        var tag = "bm" + Guid.NewGuid().ToString("N")[..6];
        async Task<(int Status, JsonElement Json)> Call(string method, string path, object? body = null, string? ifMatch = null)
        {
            var headers = new Dictionary<string, string> { ["X-BA-CSRF"] = (await admin.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value };
            if (ifMatch is not null) headers["If-Match"] = ifMatch;
            var r = await admin.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = headers });
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status} {(path == "/api/users" ? "" : text[..Math.Min(6000, text.Length)])}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }
        async Task<JsonElement> CardAsync(string id)
        {
            for (var i = 0; ; i++)
            {
                var card = (await Call("GET", $"/api/users/{id}/cards/MAIL")).Json.GetProperty("card");
                if (card.GetProperty("state").GetString() == "Ok" && card.GetProperty("value").GetProperty("fields").GetArrayLength() > 1) return card.GetProperty("value");
                if (i == 30) throw new TimeoutException("BlueMail has no card: " + card.GetRawText());
                await Task.Delay(2000);
            }
        }
        static JsonElement Field(JsonElement of, string key) => of.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == key);
        async Task<string> PersonAsync(string name)
        {
            var made = await Call("POST", "/api/users", new { userNameLocalPart = tag + name, domain = Domain, displayName = $"Mail {name} {tag}", licenses = new[] { "mail.standard" }, password = new { mode = "auto", forceChange = true } });
            made.Status.Should().Be(201, made.Json.ToString());
            return made.Json.GetProperty("user").GetProperty("id").GetString()!;
        }
        // Turns every switch over and gives every list of people the colleague; what the card then says must be that.
        async Task ChangeAllAsync(string id, string colleague, string mail)
        {
            // Forwarding and automatic replies are turned on with what they need.
            var changes = new List<Dictionary<string, object>>
            {
                new() { ["forwardingAddress"] = mail, ["forwardingKeepCopy"] = true },
                new() { ["autoReplyEnabled"] = true, ["autoReplyMessage"] = "Away " + tag },
            };
            foreach (var f in (await CardAsync(id)).GetProperty("fields").EnumerateArray().Where(f => f.GetProperty("editable").GetBoolean()))
            {
                var key = f.GetProperty("key").GetString()!;
                if (changes.Any(c => c.ContainsKey(key))) continue;
                if (f.GetProperty("type").GetString() == "bool") changes.Add(new() { [key] = !f.GetProperty("value").GetBoolean() });
                if (f.GetProperty("type").GetString() == "users") changes.Add(new() { [key] = new[] { colleague } });
            }

            output.WriteLine("  changing " + string.Join(", ", changes.SelectMany(c => c.Keys)));
            foreach (var values in changes)
            {
                var saved = await Call("PATCH", $"/api/users/{id}/cards/MAIL", new { values }, (await CardAsync(id)).GetProperty("etag").GetString());
                saved.Status.Should().Be(200, saved.Json.ToString());
                var card = await CardAsync(id);
                foreach (var (key, value) in values)
                {
                    var now = Field(card, key).GetProperty("value").GetRawText();
                    if (value is bool on) now.Should().Be(on ? "true" : "false", key);
                    else now.Should().Contain(value as string ?? colleague, key);
                }
            }
        }

        var people = new List<string>();
        string? group = null;
        try
        {
            people.Add(await PersonAsync("a"));
            people.Add(await PersonAsync("b"));
            await CardAsync(people[1]);
            await ChangeAllAsync(people[0], people[1], $"{tag}b@{Domain}");

            group = (await Call("POST", "/api/groups", new { displayName = "Mail list " + tag, type = "DISTRIBUTION", membership = "ASSIGNED", mailLocalPart = tag + "l", domain = Domain })).Json.GetProperty("id").GetString()!;
            JsonElement mail = default;
            for (var i = 0; i < 30; i++)
            {
                mail = (await Call("GET", $"/api/groups/{group}/mail")).Json;
                if (mail.GetProperty("state").GetString() == "Ok") break;
                await Task.Delay(2000);
            }

            mail.GetProperty("value").GetProperty("allowExternalSenders").GetBoolean().Should().BeFalse("only the organization writes to a new list");
            (await Call("PATCH", $"/api/groups/{group}/mail", new { allowExternalSenders = true }, mail.GetProperty("value").GetProperty("etag").GetString())).Status.Should().Be(200);
            (await Call("GET", $"/api/groups/{group}/mail")).Json.GetProperty("value").GetProperty("allowExternalSenders").GetBoolean().Should().BeTrue();

            async Task<JsonElement> SettingsAsync() => (await Call("GET", "/api/settings/services/MAIL")).Json.GetProperty("settings").GetProperty("value");
            static JsonElement Calendar(JsonElement s) => s.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == Setting);
            var settings = await SettingsAsync();
            var was = Calendar(settings).GetProperty("value").GetString()!;
            var other = Calendar(settings).GetProperty("constraints").GetProperty("options").EnumerateArray().Select(x => x.GetProperty("value").GetString()!).First(v => v != was);
            async Task SetAsync(string value) => (await Call("PATCH", "/api/settings/services/MAIL", new { values = new Dictionary<string, string> { [Setting] = value } }, (await SettingsAsync()).GetProperty("etag").GetString())).Status.Should().Be(200);
            try
            {
                await SetAsync(other);
                Calendar(await SettingsAsync()).GetProperty("value").GetString().Should().Be(other);
            }
            finally
            {
                await SetAsync(was);
            }

            var shared = await Call("POST", "/api/resources", new { kind = "SHARED_MAILBOX", displayName = "Mail shared " + tag, userNameLocalPart = tag + "s", domain = Domain });
            shared.Status.Should().Be(201, shared.Json.ToString());
            people.Add(shared.Json.GetProperty("id").GetString()!);
            await ChangeAllAsync(people[2], people[1], $"{tag}b@{Domain}");

            var room = await Call("POST", "/api/resources", new { kind = "ROOM", displayName = "Mail room " + tag, userNameLocalPart = tag + "r", domain = Domain, capacity = 8 });
            room.Status.Should().Be(201, room.Json.ToString());
            people.Add(room.Json.GetProperty("id").GetString()!);
            await CardAsync(people[3]);
        }
        finally
        {
            if (group is not null)
            {
                await Call("DELETE", "/api/groups/" + group);
                await Call("DELETE", $"/api/groups/{group}/permanent");
            }

            foreach (var id in people)
            {
                await Call("DELETE", "/api/users/" + id);
                await Call("DELETE", $"/api/users/{id}/permanent");
            }
        }
    }

    /// <summary>
    /// The parts of the product contract that only read (6, 8 to 12), each as BlueAdmin shows it: every report in every period and as CSV,
    /// settings, audit, DNS records, links and the last day of activity. Everything found is told at once.
    /// </summary>
    private async Task ReadContractAsync(string product)
    {
        var page = await SignInAsync(Environment.GetEnvironmentVariable($"BA_E2E_{product}_ADMIN") ?? "admin@acme.test");
        var wrong = new List<string>();
        async Task<JsonElement?> Get(string path)
        {
            var r = await page.APIRequest.GetAsync(BaseUrl + path);
            var text = await r.TextAsync();
            output.WriteLine($"GET {path}: {r.Status} {text[..Math.Min(400, text.Length)]}");
            if (r.Status == 200) return text.StartsWith('{') || text.StartsWith('[') ? JsonDocument.Parse(text).RootElement.Clone() : JsonDocument.Parse("{}").RootElement.Clone();
            wrong.Add($"{path}: {r.Status} {text[..Math.Min(200, text.Length)]}");
            return null;
        }
        void Ok(string what, JsonElement source)
        {
            if (source.GetProperty("state").GetString() != "Ok") wrong.Add($"{what}: {source.GetRawText()}");
        }

        var catalog = (await Get("/api/reports"))!.Value.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == product).GetProperty("reports");
        Ok("reports", catalog);
        foreach (var report in catalog.GetProperty("value").EnumerateArray())
        {
            var name = report.GetProperty("name").GetString()!;
            foreach (var period in report.GetProperty("periods").EnumerateArray().Select(p => p.GetString()))
            {
                if (await Get($"/api/reports/{product}/{name}?period={period}") is not { } answer) continue;
                var data = answer.GetProperty("data");
                var keys = data.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("key").GetString()!).ToHashSet();
                var rows = data.GetProperty("rows").EnumerateArray().ToList();
                if (keys.Count == 0) wrong.Add($"{name} {period}: no columns");
                if (rows.SelectMany(r => r.EnumerateObject()).Select(c => c.Name).Except(keys).ToList() is { Count: > 0 } unknown) wrong.Add($"{name} {period}: cells without a column: {string.Join(", ", unknown)}");
                if (data.GetProperty("from").GetString() is { } from && data.GetProperty("to").GetString() is { } to && string.CompareOrdinal(from, to) > 0) wrong.Add($"{name} {period}: from {from} is after to {to}");
            }

            var csv = await page.APIRequest.GetAsync($"{BaseUrl}/api/reports/{product}/{name}.csv?period={report.GetProperty("periods")[0].GetString()}");
            if (csv.Status != 200) wrong.Add($"{name}.csv: {csv.Status} {await csv.TextAsync()}");
        }

        if (await Get("/api/reports/active-users/details?period=D30") is { } active)
        {
            var mine = active.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == product);
            Ok("active users by person", mine.GetProperty("data"));
            if (!mine.GetProperty("hasLastDay").GetBoolean()) wrong.Add("active users by person: no last day of activity");
        }

        if (await Get("/api/settings/services/" + product) is { } settings) Ok("settings", settings.GetProperty("settings"));

        var until = DateTimeOffset.UtcNow;
        var since = until.AddDays(-30);
        string Day(DateTimeOffset d) => Uri.EscapeDataString(d.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        if (await Get($"/api/audit/search?services={product}&from={Day(since)}&to={Day(until)}") is { } audit)
        {
            Ok("audit", audit.GetProperty("sources").EnumerateArray().Single(x => x.GetProperty("service").GetString() == product).GetProperty("source"));
            var times = audit.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("occurredAt").GetDateTimeOffset()).ToList();
            if (times.Any(t => t < since || t > until)) wrong.Add("audit: entries outside the days asked for");
            if (!times.SequenceEqual(times.OrderDescending())) wrong.Add("audit: not the newest first");
        }

        // A domain that serves this product, when the organization has one.
        foreach (var domain in (await Get("/api/domains"))!.Value.GetProperty("domains").GetProperty("value").EnumerateArray().Select(d => d.GetProperty("name").GetString()!))
        {
            if (await Get($"/api/domains/{domain}/records") is not { } records) continue;
            foreach (var source in records.GetProperty("sources").EnumerateArray().Where(x => x.GetProperty("product").GetString() == product)) Ok($"records of {domain}", source.GetProperty("records"));
        }

        // A product that refuses the admin is left out of the page, so it must be there.
        Ok("links", (await Get("/api/admin-centers"))!.Value.EnumerateArray().Single(c => c.GetProperty("system").GetString() == product).GetProperty("source"));
        wrong.Should().BeEmpty($"{product} answers what the contract says");
        await page.Context.CloseAsync();
    }

    /// <summary>
    /// P-DRIVE-27, P-CHAT-27, docs/11 M-131: a guest of a collaboration group reaches its part in the product only while the organization lets
    /// guests in. Needs BlueID dev's mail catcher (BA_E2E_MAIL_API) and the product's web (BA_E2E_DRIVE_WEB, BA_E2E_CHAT_WEB).
    /// </summary>
    [BlueDriveDevFact]
    public Task BlueDrive_keeps_guests_out_of_a_groups_site_while_the_organization_does_for_real() =>
        WithEvidenceAsync(nameof(BlueDrive_keeps_guests_out_of_a_groups_site_while_the_organization_does_for_real), () => GuestScenarioAsync("DRIVE"));

    [BlueChatDevFact]
    public Task BlueChat_keeps_guests_out_of_a_groups_team_while_the_organization_does_for_real() =>
        WithEvidenceAsync(nameof(BlueChat_keeps_guests_out_of_a_groups_team_while_the_organization_does_for_real), () => GuestScenarioAsync("CHAT"));

    private async Task GuestScenarioAsync(string product)
    {
        const string Setting = "/api/settings/security/blueid/collaboration-groups";
        var mailApi = (Environment.GetEnvironmentVariable("BA_E2E_MAIL_API") ?? "http://localhost:54025").TrimEnd('/');
        var web = (Environment.GetEnvironmentVariable($"BA_E2E_{product}_WEB") ?? (product == "DRIVE" ? "http://localhost:5200" : "http://localhost:5173")).TrimEnd('/');
        var signIn = web + (product == "DRIVE" ? "/api/v1/auth/signin?returnUrl=/" : "/auth/signin");
        var tag = Guid.NewGuid().ToString("N")[..8];
        var guestMail = $"e2e.{tag}@example.test";
        var admin = await SignInAsync(Environment.GetEnvironmentVariable("BA_E2E_DRIVE_ADMIN") ?? "admin@acme.test");
        using var http = new HttpClient();
        async Task<(int Status, JsonElement Json)> Call(string method, string path, object? body = null)
        {
            var csrf = (await admin.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var r = await admin.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status} {text[..Math.Min(300, text.Length)]}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }
        // The newest mail to the guest that has what is looked for.
        async Task<string> MailedAsync(string pattern)
        {
            for (var i = 0; i < 40; i++)
            {
                var found = JsonDocument.Parse(await http.GetStringAsync($"{mailApi}/api/v1/search?query=" + Uri.EscapeDataString("to:" + guestMail))).RootElement.GetProperty("messages");
                foreach (var m in found.EnumerateArray())
                {
                    var text = JsonDocument.Parse(await http.GetStringAsync($"{mailApi}/api/v1/message/{m.GetProperty("ID").GetString()}")).RootElement.GetProperty("Text").GetString()!;
                    if (Regex.Match(text, pattern) is { Success: true } hit) return hit.Value;
                }
                await Task.Delay(1000);
            }
            throw new TimeoutException($"no mail to the guest has {pattern}");
        }
        async Task<bool> MayAsync() => (await Call("GET", "/api/settings/security")).Json.GetProperty("collaborationGroups").GetProperty("value").GetProperty("guestsMayAccess").GetBoolean();
        async Task LetAsync(bool on)
        {
            if (await MayAsync() != on) (await Call("PUT", Setting, new { values = new { guestsMayAccess = on } })).Status.Should().Be(200);
        }

        var before = await MayAsync();
        string? group = null, guest = null;
        try
        {
            var me = (await Call("GET", "/api/me")).Json.GetProperty("sub").GetString()!;
            group = (await Call("POST", "/api/groups", new { displayName = "BlueAdmin guest team " + tag, type = "COLLABORATION", membership = "ASSIGNED", mailLocalPart = "ba-guest-" + tag, domain = "acme.test", visibility = "PRIVATE", allowGuests = true })).Json.GetProperty("id").GetString()!;
            (await Call("POST", $"/api/groups/{group}/owners", new { userId = me })).Status.Should().BeOneOf(200, 204, 409);
            (await Call("POST", $"/api/groups/{group}/members", new { type = "user", id = me })).Status.Should().BeOneOf(200, 204, 409);
            var invited = await Call("POST", "/api/users/guests/invitations", new { email = guestMail, displayName = "E2E " + tag, expiresInDays = 1 });
            invited.Status.Should().BeOneOf(200, 201);
            guest = invited.Json.GetProperty("id").GetString()!;
            (await Call("POST", $"/api/users/{guest}/licenses", new { sku = product.ToLowerInvariant() + ".standard" })).Status.Should().BeLessThan(300, "the product lets in only people with a license");

            // Off: the group takes no guest at all.
            await LetAsync(false);
            var refused = await Call("POST", $"/api/groups/{group}/members", new { type = "user", id = guest });
            (refused.Status, refused.Json.GetProperty("code").GetString()).Should().Be((422, "group_guests_not_allowed"));
            await LetAsync(true);
            (await Call("POST", $"/api/groups/{group}/members", new { type = "user", id = guest })).Status.Should().BeLessThan(300);

            string? space = null;
            if (product == "DRIVE")
            {
                string? site = null;
                for (var i = 0; i < 40 && site is null; i++)
                {
                    await Task.Delay(5000);
                    site = (await Call("GET", "/api/sites?search=" + tag)).Json.GetProperty("sites").GetProperty("value").EnumerateArray().Select(x => x.GetProperty("site"))
                        .Where(x => x.GetProperty("groupId").GetString() == group).Select(x => x.GetProperty("id").GetString()).SingleOrDefault();
                }

                site.Should().NotBeNull("BlueDrive opens the group's site");
                await admin.GotoAsync(signIn);
                await admin.WaitForURLAsync(u => u.StartsWith(web, StringComparison.Ordinal), new() { Timeout = 30_000 });
                var details = await admin.APIRequest.GetAsync($"{web}/api/v1/sites/{site}");
                details.Status.Should().Be(200, await details.TextAsync());
                space = (await details.JsonAsync())!.Value.GetProperty("spaceId").GetString()!;
            }

            // The guest accepts with the code from the mail and opens the product.
            var link = await MailedAsync(@"https://\S+/invite\?token=[A-Za-z0-9_-]+");
            var context = await _browser!.NewContextAsync(new() { IgnoreHTTPSErrors = true, Locale = "en-US" });
            var page = _lastPage = await context.NewPageAsync();
            await page.GotoAsync(link);
            await page.Locator("#invite-send-code").ClickAsync();
            await page.Locator("#Code").FillAsync(await MailedAsync(@"(?<![\w-])\d{6}(?![\w-])"));
            await page.Locator("#invite-verify").ClickAsync();
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            output.WriteLine($"  accepted, at {page.Url.Split('?')[0]}");
            // Accepting signs the guest in at BlueID.
            await page.GotoAsync(signIn);
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            page.Url.Should().StartWith(web);
            async Task<(int Status, string Text)> AskAsync(string path)
            {
                var r = await page.APIRequest.GetAsync(web + path);
                r.Status.Should().BeOneOf([200, 404], "the guest is signed in and has a license");
                return (r.Status, await r.TextAsync());
            }
            string? posts = null;
            async Task<bool> ReachesAsync()
            {
                if (product == "DRIVE") return (await AskAsync("/api/v1/workspaces/" + space)).Status == 200;
                var team = JsonDocument.Parse((await AskAsync("/api/v1/teams")).Text).RootElement.GetProperty("data").EnumerateArray()
                    .FirstOrDefault(x => x.GetProperty("name").GetString()!.EndsWith(tag, StringComparison.Ordinal));
                var listed = team.ValueKind == JsonValueKind.Object;
                if (listed) posts ??= $"/api/v1/teams/{team.GetProperty("id").GetString()}/channels/{team.GetProperty("channels")[0].GetProperty("id").GetString()}/posts";

                // Not in the list is not enough: what was read before must be closed too.
                return posts is not null && (await AskAsync(posts)).Status == 200 && listed;
            }
            // The products read the setting again within two minutes.
            async Task OpensAsync(bool expected)
            {
                for (var i = 0; i < 26 && await ReachesAsync() != expected; i++) await Task.Delay(5000);
                (await ReachesAsync()).Should().Be(expected);
                if (posts is not null) (await AskAsync(posts)).Status.Should().Be(expected ? 200 : 404);
                output.WriteLine($"  guest reaches the group's part: {expected}");
            }

            await OpensAsync(true);
            await LetAsync(false);
            await OpensAsync(false);
            (await Call("GET", $"/api/groups/{group}")).Json.GetProperty("members").GetRawText().Should().Contain(guest, "the guest stays a member");
            await LetAsync(true);
            await OpensAsync(true);
        }
        finally
        {
            await LetAsync(before);
            if (group is not null)
            {
                await Call("DELETE", "/api/groups/" + group);
                await Call("DELETE", $"/api/groups/{group}/permanent");
            }

            if (guest is not null)
            {
                await Call("DELETE", "/api/users/" + guest);
                await Call("DELETE", $"/api/users/{guest}/permanent");
            }
        }
    }

    /// <summary>P-CHAT-24, P-DRIVE-24: one group made here; the product's part opens, closes with the group and comes back with it.</summary>
    private async Task GroupPartScenarioAsync(string product)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var admin = await SignInAsync(Environment.GetEnvironmentVariable("BA_E2E_DRIVE_ADMIN") ?? "admin@acme.test");
        async Task<(int Status, JsonElement Json)> Call(string method, string path, object? body = null, string? ifMatch = null)
        {
            var csrf = (await admin.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf };
            if (ifMatch is not null) headers["If-Match"] = ifMatch;
            var r = await admin.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = headers });
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status} {text[..Math.Min(600, text.Length)]}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }
        async Task<JsonElement> PartAsync(string group, string state)
        {
            for (var i = 0; ; i++)
            {
                var part = (await Call("GET", $"/api/groups/{group}/parts")).Json.EnumerateArray().Single(p => p.GetProperty("product").GetString() == product).GetProperty("part");
                if (part.GetProperty("value") is { ValueKind: JsonValueKind.Object } v && v.GetProperty("state").GetString() == state) return v;
                if (i == 40) throw new TimeoutException($"group {group} is not {state} at {product}: {part.GetRawText()}");
                await Task.Delay(5000);
            }
        }

        var me = (await Call("GET", "/api/me")).Json.GetProperty("sub").GetString()!;
        var made = await Call("POST", "/api/groups", new { displayName = "BlueAdmin site team " + tag, type = "COLLABORATION", membership = "ASSIGNED", mailLocalPart = "ba-site-" + tag, domain = "acme.test", visibility = "PRIVATE", allowGuests = false });
        made.Status.Should().Be(200);
        var id = made.Json.GetProperty("id").GetString()!;
        try
        {
            (await Call("POST", $"/api/groups/{id}/owners", new { userId = me })).Status.Should().BeOneOf(200, 204, 409);
            (await Call("POST", $"/api/groups/{id}/members", new { type = "user", id = me })).Status.Should().BeOneOf(200, 204, 409);
            (await PartAsync(id, "PROVISIONED")).GetProperty("url").GetString().Should().StartWith("http");
            if (product == "DRIVE")
            {
                var site = (await Call("GET", "/api/sites?search=" + tag)).Json.GetProperty("sites").GetProperty("value").EnumerateArray().Select(x => x.GetProperty("site"))
                    .Single(x => x.GetProperty("groupId").GetString() == id).GetProperty("id").GetString()!;
                var kept = await Call("DELETE", "/api/sites/" + site);
                (kept.Status, kept.Json.GetProperty("code").GetString()).Should().Be((409, "site_managed_by_group"));
            }
            (await Call("GET", "/api/reports/group-activity?period=D30")).Json.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == product)
                .GetProperty("data").GetProperty("state").GetString().Should().Be("Ok");

            (await Call("DELETE", "/api/groups/" + id)).Status.Should().Be(204);
            (await PartAsync(id, "CLOSED")).GetProperty("url").ValueKind.Should().Be(JsonValueKind.Null);
            (await Call("POST", $"/api/groups/{id}/restore")).Status.Should().BeLessThan(300);
            await PartAsync(id, "PROVISIONED");
        }
        finally
        {
            await Call("DELETE", "/api/groups/" + id);
            await Call("DELETE", $"/api/groups/{id}/permanent");
        }
    }

    [BlueDriveDevFact]
    public async Task BlueDrives_admin_contract_answers_for_real()
    {
        // P-DRIVE-01…11 (BlueDrive, 2026-12-07): read-only checks against BlueDrive's dev /blueadmin/v1 (tenant acme.test).
        var page = await SignInAsync(Environment.GetEnvironmentVariable("BA_E2E_DRIVE_ADMIN") ?? "admin@acme.test");
        async Task<System.Text.Json.JsonElement> Get(string path)
        {
            var r = await page.APIRequest.GetAsync(BaseUrl + path);
            var text = await r.TextAsync();
            output.WriteLine($"GET {path}: {r.Status} {text[..Math.Min(700, text.Length)]}");
            r.Status.Should().Be(200, text);
            return (await r.JsonAsync())!.Value;
        }

        var home = await Get("/api/home");
        home.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "DRIVE")
            .GetProperty("metrics").GetProperty("state").GetString().Should().Be("Ok", "summary (P-DRIVE-02)");
        var health = await Get("/api/health");
        health.GetProperty("services").EnumerateArray().Should().Contain(s => s.GetProperty("service").GetString() == "DRIVE", "health (P-DRIVE-03)");

        var users = await Get("/api/users?top=1");
        var id = users.GetProperty("users").GetProperty("value")[0].GetProperty("id").GetString()!;
        var card = await Get("/api/users/" + Uri.EscapeDataString(id) + "/cards/DRIVE");
        card.GetProperty("card").GetProperty("state").GetString().Should().Be("Ok", "card (P-DRIVE-04)");

        var plan = (await Get("/api/users/" + Uri.EscapeDataString(id) + "/offboarding")).GetRawText();
        plan.Should().Contain("transferFiles").And.Contain("grantDriveAccess").And.Contain("revokeSharingLinks", "offboarding steps (P-DRIVE-05)");
        // P-DRIVE-13 ("adoption report" at BlueDrive, dca507e): BlueDrive counts in content collaboration, teamwork and mobility.
        foreach (var period in new[] { "D7", "D30" })
        {
            var adoption = await Get("/api/reports/adoption?period=" + period);
            adoption.GetProperty("sources").EnumerateArray().Single(x => x.GetProperty("system").GetString() == "DRIVE").GetProperty("state").GetString().Should().Be("Ok", "adoption report (P-DRIVE-13)");
            foreach (var key in new[] { "contentCollaboration", "teamwork", "mobility" })
                adoption.GetProperty("categories").EnumerateArray().Single(c => c.GetProperty("key").GetString() == key).GetProperty("products").EnumerateArray()
                    .Select(x => x.GetString()).Should().Contain("BlueDrive", key + " is measured by BlueDrive");
        }
        // P-DRIVE-14: product feedback (dev may have none); nobody is named unless they allowed contact.
        var feedback = await Get("/api/health/feedback?kind=PROBLEM");
        feedback.GetProperty("sources").EnumerateArray().Single(x => x.GetProperty("system").GetString() == "DRIVE").GetProperty("state").GetString().Should().Be("Ok", "feedback (P-DRIVE-14)");
        feedback.GetProperty("items").EnumerateArray().Where(x => x.GetProperty("service").GetString() == "DRIVE")
            .Should().NotContain(x => x.GetProperty("item").GetProperty("kind").GetString() != "PROBLEM"
                || (!x.GetProperty("item").GetProperty("contactAllowed").GetBoolean() && x.GetProperty("item").GetProperty("user").ValueKind != System.Text.Json.JsonValueKind.Null),
                "the kind filter holds and nobody is named without consent");

        // A real run (P-DRIVE-05, 11) needs BlueDrive's own test people: only the product step, no BlueID step.
        var leaver = Environment.GetEnvironmentVariable("BA_E2E_DRIVE_LEAVER");
        var receiver = Environment.GetEnvironmentVariable("BA_E2E_DRIVE_RECEIVER");
        if (leaver is not null && receiver is not null)
        {
            var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            await page.Context.SetExtraHTTPHeadersAsync([new("X-BA-CSRF", csrf)]);
            var input = new
            {
                directory = Array.Empty<string>(),
                products = new[] { new { product = "DRIVE", steps = new[] { new { id = "transferFiles", parameters = new Dictionary<string, object> { ["user"] = receiver } } } } },
            };
            var path = "/api/users/" + Uri.EscapeDataString(leaver) + "/offboarding";
            var preview = await page.APIRequest.PostAsync(BaseUrl + path + "/preview", new() { DataObject = input });
            var previewText = await preview.TextAsync();
            output.WriteLine($"POST preview: {preview.Status} {previewText}");
            preview.Status.Should().Be(200, previewText);
            previewText.Should().Contain("WOULD_SUCCEED");
            var run = await page.APIRequest.PostAsync(BaseUrl + path, new() { DataObject = input });
            var runText = await run.TextAsync();
            output.WriteLine($"POST offboarding: {run.Status} {runText}");
            run.Status.Should().Be(202, runText);
            var opId = (await run.JsonAsync())!.Value.GetProperty("id").GetString();
            System.Text.Json.JsonElement op = default;
            for (var i = 0; i < 60; i++)
            {
                op = await Get("/api/operations/" + opId);
                if (op.GetProperty("state").GetString() is not ("Queued" or "Running")) break;
                await Task.Delay(1000);
            }
            output.WriteLine("operation: " + op.GetRawText());
            op.GetProperty("state").GetString().Should().Be("Succeeded", op.GetRawText());
        }
        await page.Context.CloseAsync();
    }

    [BlueChatDevFact]
    public async Task BlueChats_answers_for_someone_it_does_not_know_required_fields_and_health_for_real()
    {
        // P-CHAT-20, 21, 23 (22 only when no recorder is deployed): only a person made here is touched.
        var tag = "ch" + Guid.NewGuid().ToString("N")[..6];
        var admin = await SignInAsync(Environment.GetEnvironmentVariable("BA_E2E_CHAT_ADMIN") ?? "admin@acme.test");
        async Task<(int Status, JsonElement Json)> Call(string method, string path, object? body = null)
        {
            var csrf = (await admin.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var r = await admin.APIRequest.FetchAsync(BaseUrl + path, new() { Method = method, DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            var text = await r.TextAsync();
            output.WriteLine($"{method} {path}: {r.Status} {text[..Math.Min(700, text.Length)]}");
            return (r.Status, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }

        var made = await Call("POST", "/api/users", new { userNameLocalPart = tag, domain = "acme.test", displayName = "Chat person " + tag, password = new { mode = "auto", forceChange = true } });
        made.Status.Should().Be(201);
        var id = made.Json.GetProperty("user").GetProperty("id").GetString()!;
        try
        {
            var steps = (await Call("GET", $"/api/users/{id}/offboarding")).Json.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "CHAT").GetProperty("steps");
            steps.GetProperty("state").GetString().Should().Be("Ok", "P-CHAT-23");
            steps.GetProperty("value").GetArrayLength().Should().Be(0, "P-CHAT-23");

            var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(-7).ToString("O"));
            var to = Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O"));
            var audit = await Call("GET", $"/api/audit/search?services=CHAT&actor={id}&from={from}&to={to}");
            audit.Status.Should().Be(200);
            audit.Json.GetProperty("items").GetArrayLength().Should().Be(0, "nobody else's rows (P-CHAT-20)");

            var me = (await Call("GET", "/api/me")).Json.GetProperty("sub").GetString()!;
            var fields = (await Call("GET", $"/api/users/{me}/cards/CHAT")).Json.GetProperty("card").GetProperty("value").GetProperty("fields").EnumerateArray()
                .Where(f => f.GetProperty("editable").GetBoolean()).ToList();
            output.WriteLine("choices: " + string.Join(" ", fields.Select(f => $"{f.GetProperty("key")}:{f.GetProperty("type")}={f.GetProperty("required")}")));
            fields.Where(f => f.GetProperty("type").GetString() == "enum").Should().NotBeEmpty().And.OnlyContain(f => f.GetProperty("required").GetBoolean(), "P-CHAT-21");

            var chat = (await Call("GET", "/api/health")).Json.GetProperty("services").EnumerateArray().Single(x => x.GetProperty("service").GetString() == "CHAT");
            output.WriteLine("health: " + chat.GetRawText());
            chat.GetProperty("components").EnumerateArray().Should().NotContain(x => x.GetProperty("key").GetString() == "recording" && x.GetProperty("status").GetString() == "Interrupted", "a recorder that is not deployed is not an interruption (P-CHAT-22)");
        }
        finally
        {
            await Call("DELETE", "/api/users/" + id);
            await Call("DELETE", $"/api/users/{id}/permanent");
        }
    }

    [BlueChatDevFact]
    public async Task BlueChats_admin_contract_answers_for_real()
    {
        // P-CHAT-01…11 (BlueChat cf307ae, 2026-12-07): checks against BlueChat's dev /blueadmin/v1.
        var page = await SignInAsync(Environment.GetEnvironmentVariable("BA_E2E_CHAT_ADMIN") ?? "admin@acme.test");
        async Task<System.Text.Json.JsonElement> Get(string path)
        {
            var r = await page.APIRequest.GetAsync(BaseUrl + path);
            var text = await r.TextAsync();
            output.WriteLine($"GET {path}: {r.Status} {text[..Math.Min(700, text.Length)]}");
            r.Status.Should().Be(200, text);
            return (await r.JsonAsync())!.Value;
        }

        var home = await Get("/api/home");
        home.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "CHAT")
            .GetProperty("metrics").GetProperty("state").GetString().Should().Be("Ok", "summary (P-CHAT-02)");
        var health = await Get("/api/health");
        health.GetProperty("services").EnumerateArray().Should().Contain(s => s.GetProperty("service").GetString() == "CHAT", "health (P-CHAT-03)");

        var leaver = Environment.GetEnvironmentVariable("BA_E2E_CHAT_LEAVER");
        var id = leaver ?? (await Get("/api/users?top=1")).GetProperty("users").GetProperty("value")[0].GetProperty("id").GetString()!;
        var card = await Get("/api/users/" + Uri.EscapeDataString(id) + "/cards/CHAT");
        card.GetProperty("card").GetProperty("state").GetString().Should().Be("Ok", "card (P-CHAT-04)");
        var plan = (await Get("/api/users/" + Uri.EscapeDataString(id) + "/offboarding")).GetRawText();
        plan.Should().Contain("transferTeamOwnership").And.Contain("removeFromTeams", "offboarding steps (P-CHAT-05)");
        // P-CHAT-12: the adoption report counts BlueChat in communication, meetings, teamwork and mobility.
        foreach (var period in new[] { "D7", "D30" })
        {
            var adoption = await Get("/api/reports/adoption?period=" + period);
            adoption.GetProperty("sources").EnumerateArray().Single(x => x.GetProperty("system").GetString() == "CHAT").GetProperty("state").GetString().Should().Be("Ok", "adoption report (P-CHAT-12)");
            foreach (var key in new[] { "communication", "meetings", "teamwork", "mobility" })
                adoption.GetProperty("categories").EnumerateArray().Single(c => c.GetProperty("key").GetString() == key).GetProperty("products").EnumerateArray()
                    .Select(x => x.GetString()).Should().Contain("BlueChat", key + " is measured by BlueChat");
            // P-CHAT-13: BlueChat measures connection quality (the dev tenant may have no session, so the numbers may be zero).
            var experience = adoption.GetProperty("experience");
            experience.GetProperty("products").EnumerateArray().Select(x => x.GetString()).Should().Contain("BlueChat", "experience report (P-CHAT-13)");
            experience.GetProperty("sources").EnumerateArray().Should().NotContain(x => x.GetProperty("system").GetString() == "CHAT");
            experience.GetProperty("poorSessions").GetInt64().Should().BeLessThanOrEqualTo(experience.GetProperty("sessions").GetInt64());
        }
        // P-CHAT-14: product feedback (acme has test suggestions on dev); nobody is named unless they allowed contact.
        var feedback = await Get("/api/health/feedback?kind=SUGGESTION");
        feedback.GetProperty("sources").EnumerateArray().Single(x => x.GetProperty("system").GetString() == "CHAT").GetProperty("state").GetString().Should().Be("Ok", "feedback (P-CHAT-14)");
        var chatFeedback = feedback.GetProperty("items").EnumerateArray().Where(x => x.GetProperty("service").GetString() == "CHAT").ToList();
        output.WriteLine($"BlueChat feedback (suggestions, 30 days): {chatFeedback.Count}");
        chatFeedback.Should().NotContain(x => x.GetProperty("item").GetProperty("kind").GetString() != "SUGGESTION"
            || (!x.GetProperty("item").GetProperty("contactAllowed").GetBoolean() && x.GetProperty("item").GetProperty("user").ValueKind != System.Text.Json.JsonValueKind.Null),
            "the kind filter holds and nobody is named without consent");

        // A real run needs BlueChat's own test person: only the product step, no BlueID step. BlueChat answers 200 at once (no operation).
        if (leaver is not null)
        {
            var csrf = (await page.Context.CookiesAsync([BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            await page.Context.SetExtraHTTPHeadersAsync([new("X-BA-CSRF", csrf)]);
            var input = new
            {
                directory = Array.Empty<string>(),
                products = new[] { new { product = "CHAT", steps = new[] { new { id = "removeFromTeams", parameters = new Dictionary<string, object>() } } } },
            };
            var path = "/api/users/" + Uri.EscapeDataString(leaver) + "/offboarding";
            var preview = await page.APIRequest.PostAsync(BaseUrl + path + "/preview", new() { DataObject = input });
            var previewText = await preview.TextAsync();
            output.WriteLine($"POST preview: {preview.Status} {previewText}");
            preview.Status.Should().Be(200, previewText);
            previewText.Should().NotContain("WOULD_FAIL", "SKIPPED when the person is in no team");
            var run = await page.APIRequest.PostAsync(BaseUrl + path, new() { DataObject = input });
            var runText = await run.TextAsync();
            output.WriteLine($"POST offboarding: {run.Status} {runText}");
            run.Status.Should().Be(202, runText);
            var opId = (await run.JsonAsync())!.Value.GetProperty("id").GetString();
            System.Text.Json.JsonElement op = default;
            for (var i = 0; i < 60; i++)
            {
                op = await Get("/api/operations/" + opId);
                if (op.GetProperty("state").GetString() is not ("Queued" or "Running")) break;
                await Task.Delay(1000);
            }
            output.WriteLine("operation: " + op.GetRawText());
            op.GetProperty("state").GetString().Should().Be("Succeeded", op.GetRawText());
        }
        await page.Context.CloseAsync();
    }

    [BlueOfficeDevFact]
    public async Task BlueOffices_admin_contract_answers_for_real()
    {
        // P-OFFICE-01…11 (BlueOffice 7ca4c2fe, 2026-12-07): checks against BlueOffice's dev /blueadmin/v1.
        var page = await SignInAsync(Environment.GetEnvironmentVariable("BA_E2E_OFFICE_ADMIN") ?? "admin@acme.test");
        async Task<System.Text.Json.JsonElement> Get(string path)
        {
            var r = await page.APIRequest.GetAsync(BaseUrl + path);
            var text = await r.TextAsync();
            output.WriteLine($"GET {path}: {r.Status} {text[..Math.Min(700, text.Length)]}");
            r.Status.Should().Be(200, text);
            return (await r.JsonAsync())!.Value;
        }

        var home = await Get("/api/home");
        home.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "OFFICE")
            .GetProperty("metrics").GetProperty("state").GetString().Should().Be("Ok", "summary (P-OFFICE-02)");
        var health = await Get("/api/health");
        health.GetProperty("services").EnumerateArray().Should().Contain(s => s.GetProperty("service").GetString() == "OFFICE", "health (P-OFFICE-03)");
        var id = (await Get("/api/users?top=1")).GetProperty("users").GetProperty("value")[0].GetProperty("id").GetString()!;
        var card = await Get("/api/users/" + Uri.EscapeDataString(id) + "/cards/OFFICE");
        card.GetProperty("card").GetProperty("state").GetString().Should().Be("Ok", "card (P-OFFICE-04)");
        var settings = (await Get("/api/settings/services/OFFICE")).GetRawText();
        settings.Should().Contain("vbaMacros", "settings (P-OFFICE-08)");
        var plan = (await Get("/api/users/" + Uri.EscapeDataString(id) + "/offboarding")).GetRawText();
        plan.Should().Contain("transferDocuments").And.Contain("revokeSharingLinks", "offboarding steps (P-OFFICE-05)");
        // P-OFFICE-12: the adoption report counts BlueOffice in content collaboration (BlueOffice has no mobility column: no mobile app).
        foreach (var period in new[] { "D7", "D30" })
        {
            var adoption = await Get("/api/reports/adoption?period=" + period);
            adoption.GetProperty("sources").EnumerateArray().Single(x => x.GetProperty("system").GetString() == "OFFICE").GetProperty("state").GetString().Should().Be("Ok", "adoption report (P-OFFICE-12)");
            foreach (var key in new[] { "contentCollaboration" })
                adoption.GetProperty("categories").EnumerateArray().Single(c => c.GetProperty("key").GetString() == key).GetProperty("products").EnumerateArray()
                    .Select(x => x.GetString()).Should().Contain("BlueOffice", key + " is measured by BlueOffice");
        }
        // P-OFFICE-13: product feedback answers (dev may have none); nobody is named unless they allowed contact.
        var feedback = await Get("/api/health/feedback?kind=PROBLEM");
        feedback.GetProperty("sources").EnumerateArray().Single(x => x.GetProperty("system").GetString() == "OFFICE").GetProperty("state").GetString().Should().Be("Ok", "feedback (P-OFFICE-13)");
        feedback.GetProperty("items").EnumerateArray().Where(x => x.GetProperty("service").GetString() == "OFFICE")
            .Should().NotContain(x => x.GetProperty("item").GetProperty("kind").GetString() != "PROBLEM"
                || (!x.GetProperty("item").GetProperty("contactAllowed").GetBoolean() && x.GetProperty("item").GetProperty("user").ValueKind != System.Text.Json.JsonValueKind.Null),
                "the kind filter holds and nobody is named without consent (the list may be empty on dev)");
        await page.Context.CloseAsync();
    }

    /// <summary>
    /// Long run (about 15 minutes; set <c>BA_E2E_LONG=1</c>): product tokens rotate the session's refresh token; once the directory
    /// token needs refreshing (15-minute tokens), BlueAdmin still reads BlueID with the latest one.
    /// </summary>
    [BlueIdDevLongFact]
    [Trait("Category", "E2E-BlueID-Long")]
    public async Task A_refused_product_token_does_not_end_the_session()
    {
        var page = await SignInAsync("admin@bluemail.test");
        var me = await page.APIRequest.GetAsync(BaseUrl + "/api/me");
        me.Ok.Should().BeTrue();
        var users = await (await page.APIRequest.GetAsync(BaseUrl + "/api/users?top=1")).JsonAsync();
        var id = users!.Value.GetProperty("users").GetProperty("value")[0].GetProperty("id").GetString()!;
        var card = await page.APIRequest.GetAsync(BaseUrl + "/api/users/" + Uri.EscapeDataString(id) + "/cards/MAIL");
        output.WriteLine($"MAIL card: {card.Status} {await card.TextAsync()}");
        card.Status.Should().NotBe(401, "a product token never ends the session");

        await Task.Delay(TimeSpan.FromMinutes(14.5)); // past the directory token's refresh point (900 s less a 60 s margin)
        var later = await page.APIRequest.GetAsync(BaseUrl + "/api/users?top=1");
        var body = await later.TextAsync();
        output.WriteLine($"Users after 14.5 min: {later.Status} {body[..Math.Min(300, body.Length)]}");
        later.Status.Should().Be(200, body);
        (await later.JsonAsync())!.Value.GetProperty("users").GetProperty("ok").GetBoolean().Should().BeTrue("the directory token was refreshed with the same session");
        await page.Context.CloseAsync();
    }
}
