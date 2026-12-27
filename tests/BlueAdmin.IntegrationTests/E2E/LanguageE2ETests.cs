using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.IntegrationTests.Fakes;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BlueAdmin.IntegrationTests.E2E;

/// <summary>
/// docs/11 M-020: each admin has their own language and time zone, English is the default, and no page mixes the two languages.
/// Runs in an organization of its own, whose names are in neither language, so what is found is text of the interface or the server.
/// </summary>
[Collection(E2ECollection.Name)]
[Trait("Category", "E2E")]
public sealed class LanguageE2ETests(E2EFixture fx)
{
    private const string Tenant = "tenant-zorblatt";

    /// <summary>Test data of the fakes that has one language only: what people and other systems typed, not interface text.</summary>
    private static readonly string[] Data = ["Blue platform", "Zorblatt", "Quillon", "Test provider", "Anyone", "Only organisation", "Customers, deals and quotes for small teams.",
        "Large attachments do not open", "Search is fast", "General · web", "Admin of https", "Reader of https", "passkey", /* columns of a CSV file */ "displayName", "familyName", "company", "phone", "hiddenFromDirectory"];

    private int _opened;

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Changes_language_and_time_zone_from_the_account_menu(int width, int height)
    {
        var admin = Seed("GLOBAL_ADMIN");
        admin.TimeZone = "UTC";
        // Deleted in the evening of 9 March in UTC: the next day in Vietnam.
        var gone = fx.BlueId.Data.AddUser(Tenant, $"gone{Guid.NewGuid():N}@zorblatt.test", "Quillon Vex");
        gone.DeletedAt = new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date.AddDays(-3), TimeSpan.Zero).AddHours(20);
        string Day(int add, string lang) => gone.DeletedAt.Value.AddDays(add).ToString(lang == "vi" ? "d MMM, yyyy" : "MMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo(lang == "vi" ? "vi-VN" : "en-US"));
        var page = await fx.SignInAsync(admin, width, height);
        var dialogTitle = new Dictionary<string, string> { ["en"] = "Language and time zone", ["vi"] = "Ngôn ngữ và múi giờ" };
        async Task<ILocator> OpenDialogAsync(string lang)
        {
            await page.Locator("header .ant-dropdown-trigger").First.ClickAsync(); // the gear; on a phone the account menu
            await page.GetByRole(AriaRole.Menuitem, new() { Name = dialogTitle[lang] }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = dialogTitle[lang] });
            await dialog.WaitForAsync();
            return dialog;
        }
        async Task PickAsync(ILocator dialog, string label, string option, string? search = null)
        {
            var box = dialog.GetByLabel(label, new() { Exact = true });
            await box.ClickAsync();
            if (search is not null) await box.FillAsync(search);
            await page.Locator(".ant-select-dropdown:visible .ant-select-item-option", new() { HasText = option }).First.ClickAsync();
        }
        async Task ExpectAsync(string lang, string heading, string when)
        {
            await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 }).First).ToHaveTextAsync(heading);
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", lang);
            await Expect(page).ToHaveTitleAsync(heading + " – BlueAdmin");
            await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Quillon Vex" }).First).ToContainTextAsync(when);
        }
        try
        {
            // A new admin has no preference: English, whatever the browser and BlueID say.
            await page.GotoAsync(fx.BaseUrl + "/users/deleted");
            await ExpectAsync("en", "Deleted users", Day(0, "en"));

            // Cancelled: nothing is saved and nothing changes.
            var writes = 0;
            page.Request += (_, r) => { if (r.Method == "PUT" && r.Url.EndsWith("/api/me/prefs", StringComparison.Ordinal)) writes++; };
            var dialog = await OpenDialogAsync("en");
            (await AdminFlowsE2ETests.SeriousAxeViolationsAsync(page)).Should().BeEmpty($"WCAG 2.1 AA on the dialog at {width} px");
            await PickAsync(dialog, "Language", "Tiếng Việt");
            await PickAsync(dialog, "Time zone", "Asia/Ho Chi Minh", "Ho Chi");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
            await dialog.WaitForAsync(new() { State = WaitForSelectorState.Detached });
            await ExpectAsync("en", "Deleted users", Day(0, "en"));
            dialog = await OpenDialogAsync("en");
            await Expect(dialog.GetByText("English", new() { Exact = true }).First).ToBeVisibleAsync();
            await Expect(dialog.GetByText("(GMT+00:00) UTC", new() { Exact = true }).First).ToBeVisibleAsync();
            writes.Should().Be(0);

            // Saved: the page on screen changes without a reload.
            await PickAsync(dialog, "Language", "Tiếng Việt");
            await PickAsync(dialog, "Time zone", "Asia/Ho Chi Minh", "Ho Chi");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await ExpectAsync("vi", "Người dùng đã xoá", Day(1, "vi"));
            await Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);

            await page.ReloadAsync();
            await ExpectAsync("vi", "Người dùng đã xoá", Day(1, "vi"));

            // A new sign-in, in a browser that knows nothing of it.
            fx.BlueId.NextUserUpn = admin.Upn;
            await using var other = await fx.Browser.NewContextAsync(new() { ViewportSize = new() { Width = width, Height = height }, Locale = "en-US", TimezoneId = "America/New_York" });
            var first = page;
            page = await other.NewPageAsync();
            await page.GotoAsync(fx.BaseUrl + "/users/deleted");
            await ExpectAsync("vi", "Người dùng đã xoá", Day(1, "vi"));
            dialog = await OpenDialogAsync("vi");
            (await AdminFlowsE2ETests.SeriousAxeViolationsAsync(page)).Should().BeEmpty($"WCAG 2.1 AA on the dialog in Vietnamese at {width} px");
            await PickAsync(dialog, "Ngôn ngữ", "English");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Lưu" }).ClickAsync();
            await ExpectAsync("en", "Deleted users", Day(1, "en"));
            await page.ReloadAsync();
            await ExpectAsync("en", "Deleted users", Day(1, "en"));
            page = first;
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>What the server writes (a post of the message center) follows the language at once, on the first page after signing in, and on the signed-out page.</summary>
    [Fact]
    public async Task Text_from_the_server_and_the_signed_out_page_follow_the_language()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        await PostAsync(tag);
        var page = await fx.SignInAsync(Seed("GLOBAL_ADMIN"));
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/messages");
            await page.GetByText("Purple teapots " + tag).First.WaitForAsync(new() { Timeout = 20_000 });
            await page.Locator("header .ant-dropdown-trigger").First.ClickAsync(); // the gear; on a phone the account menu
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Language and time zone" }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog).GetByLabel("Language", new() { Exact = true }).ClickAsync();
            await page.Locator(".ant-select-dropdown:visible .ant-select-item-option", new() { HasText = "Tiếng Việt" }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await page.GetByText("Ấm trà tím " + tag).First.WaitForAsync(new() { Timeout = 20_000 });
            (await page.GetByText("Purple teapots " + tag).CountAsync()).Should().Be(0);

            // Every request of a freshly opened page asks in the admin's language, the first ones too.
            var asked = new ConcurrentBag<string>();
            page.Request += (_, r) => { if (r.Url.Contains("/api/", StringComparison.Ordinal) && !r.Url.EndsWith("/api/me", StringComparison.Ordinal)) asked.Add(r.Headers.GetValueOrDefault("x-ba-locale", "none") + " " + new Uri(r.Url).AbsolutePath); };
            await page.GotoAsync(fx.BaseUrl + "/");
            await PageWaits.HeadingAsync(page, "/", fx.ServerLog);
            await PageWaits.IdleAsync(page, "/", fx.ServerLog);
            asked.Should().NotBeEmpty().And.OnlyContain(x => x.StartsWith("vi ", StringComparison.Ordinal));

            await page.GotoAsync(fx.BaseUrl + "/signed-out");
            await Expect(page.GetByText("Bạn đã đăng xuất")).ToBeVisibleAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "vi");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>
    /// Every page, with what its buttons, menus, filters and pickers open, in one language: no text, name for screen readers, tooltip,
    /// placeholder or tab title in the other one. Nothing is changed on the way: the browser refuses every write, so error texts show too.
    /// </summary>
    [Theory]
    [InlineData("en")]
    [InlineData("vi")]
    public async Task No_page_mixes_languages(string lang)
    {
        var found = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var admin = Seed("GLOBAL_ADMIN");
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (post, incident) = await PostAsync(tag);
        var page = await SignInAsync(admin, lang);
        try
        {
            var support = await SendAsync(page, "POST", "/api/support/requests", new
            {
                title = "Zorblatt " + tag, description = "Zorblatt.", service = "MAIL", severity = "B", contact = new { name = "Quillon", email = admin.Upn },
            });
            var group = fx.BlueId.Data.Groups.Values.First(g => g.TenantId == Tenant).Id;
            var user = fx.BlueId.Data.Users.Values.First(u => u.TenantId == Tenant && u.AdminRoles.Count == 0 && u.DeletedAt is null).Id;
            var supportId = support.GetProperty("id").GetString();
            await RefuseWritesAsync(page);
            string[] details = ["/users/" + user, "/groups/" + group, "/messages/" + post, "/support/" + supportId, "/setup/domains/zorblatt.test", "/settings/services/DRIVE", "/health/incidents/" + incident, "/no-such-page"];
            await CrawlAsync(page, [.. ResponsiveLayoutE2ETests.Paths, .. details], found);
            await ShellAsync(page, found);
            await EmptyAndFailedAsync(page, found);

            var op = await SignInAsync(Seed(Application.Security.AdminRoles.PlatformOperator, "tenant-platform"), lang);
            try
            {
                await RefuseWritesAsync(op);
                await CrawlAsync(op, ["/operator", "/operator/catalog", "/operator/incidents", "/operator/posts", "/operator/support", "/operator/feedback", "/operator/support/" + supportId], found);
            }
            finally
            {
                await op.Context.CloseAsync();
            }
            foreach (var path in new[] { "/signed-out", "/signin-error?code=blueid_unreachable" })
            {
                await page.GotoAsync(fx.BaseUrl + path);
                await page.GetByRole(AriaRole.Link).First.WaitForAsync();
                await ScanAsync(page, path, found);
            }
        }
        finally
        {
            await page.Context.CloseAsync();
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await File.WriteAllLinesAsync(Path.Combine(shots, $"language-{lang}-{_opened}.txt"), found.Select(f => f.Key + "   <- " + f.Value).Order(StringComparer.Ordinal));
        }
        _opened.Should().BeGreaterThan(200, "the check is worth something only when it opens what the pages offer");
        found.Select(f => f.Key + "   <- " + f.Value).Order(StringComparer.Ordinal).Should().BeEmpty($"every page is in one language ({lang})");
    }

    /// <summary>What the panels and dialogs of the pages open in turn: a second dialog, a question, a menu. Writes are refused as above.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("vi")]
    public async Task No_dialog_opened_from_another_mixes_languages(string lang)
    {
        var found = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var opened = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        var page = await SignInAsync(Seed("GLOBAL_ADMIN"), lang);
        try
        {
            var group = fx.BlueId.Data.Groups.Values.First(g => g.TenantId == Tenant).Id;
            var user = fx.BlueId.Data.Users.Values.First(u => u.TenantId == Tenant && u.AdminRoles.Count == 0 && u.DeletedAt is null).Id;
            await RefuseWritesAsync(page);
            // Panels open from their own address; the dialogs come from their buttons.
            foreach (var path in new[] { "/users/" + user, "/groups/" + group })
            {
                await OpenAsync(page, path);
                await page.Locator(".ant-drawer-open:visible").First.WaitForAsync(new() { Timeout = 20_000 });
                await InnerButtonsAsync(page, path, opened, found);
            }
        }
        finally
        {
            await page.Context.CloseAsync();
        }
        _nested.Should().BeGreaterThan(3, "the check is worth something only when dialogs open dialogs");
        found.Select(f => f.Key + "   <- " + f.Value).Order(StringComparer.Ordinal).Should().BeEmpty($"every dialog is in one language ({lang})");
    }

    /// <summary>The later steps of the wizards, which open only after the one before is filled in, up to the page that says it is done.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("vi")]
    public async Task No_wizard_step_mixes_languages(string lang)
    {
        var found = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var page = await SignInAsync(Seed("GLOBAL_ADMIN"), lang);
        using var texts = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "web", "src", "i18n", lang + ".json")));
        try
        {
            foreach (var (path, section, steps) in new[] { ("/users", "users", 4), ("/groups", "groups", 3) })
            {
                await OpenAsync(page, path);
                await page.GetByRole(AriaRole.Button, new() { Name = texts.RootElement.GetProperty(section).GetProperty("add").GetString(), Exact = true }).First.ClickAsync();
                var wizard = page.Locator(".ba-wizard");
                await wizard.WaitForAsync(new() { Timeout = 20_000 });
                await wizard.Locator("#displayName").FillAsync("Quillon " + tag);
                if (section == "users") await wizard.Locator("#userNameLocalPart").FillAsync("quillon." + tag);
                var seen = 0;
                for (; seen < 8 && await wizard.Locator(".ba-wizard-footer .ant-btn-primary").CountAsync() > 0; seen++)
                {
                    await ScanAsync(page, $"{path} wizard step {seen + 1}", found);
                    var before = await wizard.InnerTextAsync();
                    await wizard.Locator(".ba-wizard-footer .ant-btn-primary").ClickAsync();
                    await page.WaitForFunctionAsync("t => document.querySelector('.ba-wizard')?.innerText !== t && !document.querySelector('.ba-wizard .ant-btn-loading')", before, new() { Timeout = 20_000 });
                }
                seen.Should().BeGreaterThanOrEqualTo(steps, $"every step of the wizard at {path} opened");
                await ScanAsync(page, path + " wizard done", found);
            }
        }
        finally
        {
            await page.Context.CloseAsync();
        }
        found.Select(f => f.Key + "   <- " + f.Value).Order(StringComparer.Ordinal).Should().BeEmpty($"every step is in one language ({lang})");
    }

    private FakeUser Seed(string role, string tenant = Tenant)
    {
        var data = fx.BlueId.Data;
        if (!data.Tenants.ContainsKey(Tenant))
        {
            data.AddTenant(Tenant, "Zorblatt", "zorblatt.test").ServicePlans["mail.standard"] = [("zb", "Zorblatt")];
            var unit = new FakeOrgUnit { TenantId = Tenant, Name = "Zorblatt" };
            data.OrgUnits[unit.Id] = unit;
            var person = data.AddUser(Tenant, "person@zorblatt.test", "Quillon Marsh");
            person.Licenses.Add("mail.standard");
            person.OrgUnitId = unit.Id;
            data.AddUser(Tenant, "guest@zorblatt.test", "Quillon Guss").AccountType = "GUEST";
            data.AddUser(Tenant, "gone@zorblatt.test", "Quillon Gorm").DeletedAt = DateTimeOffset.UtcNow.AddDays(-1);
            data.AddGroup(Tenant, "Zorblatt Alfa").Members.Add(("user", person.Id));
            data.AddGroup(Tenant, "Zorblatt Delta", "MICROSOFT365");
            data.AddSignIn(person, DateTimeOffset.UtcNow.AddHours(-1));
            data.AddSignIn(person, DateTimeOffset.UtcNow.AddHours(-2), "FAILURE", "invalid_password");
            data.AddAudit(Tenant, DateTimeOffset.UtcNow.AddHours(-1), "USER_CREATED", person, "User", person.Id);
        }
        return data.AddUser(tenant, $"q{Guid.NewGuid():N}@zorblatt.test", "Quillon Brisk", role);
    }

    /// <summary>A post and an incident of the operator, each in both languages.</summary>
    private async Task<(string Post, string Incident)> PostAsync(string tag)
    {
        var op = await fx.SignInAsync(fx.Operator);
        try
        {
            var text = new Dictionary<string, string> { ["en"] = "Purple teapots " + tag, ["vi"] = "Ấm trà tím " + tag };
            var post = await SendAsync(op, "POST", "/api/operator/posts", new { title = text, body = text, category = "PlanForChange", services = new[] { "MAIL" }, tags = new[] { "ADMIN_IMPACT" }, actBy = DateTimeOffset.UtcNow.AddDays(30) });
            var incident = await SendAsync(op, "POST", "/api/operator/incidents", new { service = "MAIL", classification = "Incident", status = "ServiceDegraded", title = text, impact = text });
            return (post.GetProperty("id").GetString()!, incident.GetProperty("id").GetString()!);
        }
        finally
        {
            await op.Context.CloseAsync();
        }
    }

    private async Task<IPage> SignInAsync(FakeUser user, string lang)
    {
        user.Locale = lang;
        var page = await fx.SignInAsync(user);
        // The first page after the first sign-in was in English; the products' answers to it are kept for a moment.
        foreach (var system in new[] { "ID", "MAIL", "CHAT", "DRIVE" }) await fx.ForgetAnswersAsync(user.TenantId, system);
        var i18n = Path.Combine(RepositoryRoot(), "web", "src", "i18n");
        await page.Context.AddInitScriptAsync("window.__other = (" + ScanScript + ")(" + await File.ReadAllTextAsync(Path.Combine(i18n, "en.json")) + "," + await File.ReadAllTextAsync(Path.Combine(i18n, "vi.json")) + ","
            + JsonSerializer.Serialize(lang) + "," + JsonSerializer.Serialize(await DataAsync(lang)) + ");");
        return page;
    }

    /// <summary>Names in the directory and what operators and admins of other tests typed in one language only.</summary>
    private async Task<IEnumerable<string>> DataAsync(string lang)
    {
        using var scope = fx.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IBlueAdminDb>();
        var posts = await db.Posts.AsNoTracking().Select(p => new { p.Title, p.Body }).ToListAsync();
        var incidents = await db.Incidents.AsNoTracking().Select(p => new { p.Title, p.Impact }).ToListAsync();
        var requests = await db.SupportRequests.AsNoTracking().Select(p => p.Title).ToListAsync();
        var data = fx.BlueId.Data;
        return posts.SelectMany(p => new[] { p.Title, p.Body }).Concat(incidents.SelectMany(p => new[] { p.Title, p.Impact }))
            .Where(x => !x.ContainsKey(lang)).SelectMany(x => x.Values).Concat(requests)
            .Concat(data.Tenants.Values.Select(t => t.Name)).Concat(data.Users.Values.Where(u => u.TenantId == Tenant).Select(u => u.DisplayName))
            .Concat(Data).Where(x => x.Length > 3).Distinct();
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "BlueAdmin.slnx"))) dir = dir.Parent;
        return dir.FullName;
    }

    private static Task RefuseWritesAsync(IPage page) => page.Context.RouteAsync("**/api/**", r => r.Request.Method == "GET"
        ? r.ContinueAsync()
        : r.FulfillAsync(new() { Status = 503, ContentType = "application/json", Body = "{\"code\":\"http_503\"}" }));

    private static async Task<JsonElement> SendAsync(IPage page, string method, string path, object body)
    {
        var r = await page.EvaluateAsync<string>("""
            async ([method, path, body]) => {
              const csrf = document.cookie.split('; ').find(c => c.startsWith('__Host-ba-csrf='))?.split('=')[1];
              const r = await fetch(path, { method, headers: { 'Content-Type': 'application/json', 'X-BA-CSRF': csrf }, body });
              const text = await r.text();
              if (!r.ok) throw new Error(path + ' ' + r.status + ' ' + text);
              return text;
            }
            """, new[] { method, path, JsonSerializer.Serialize(body) });
        return JsonDocument.Parse(r).RootElement.Clone();
    }

    private static async Task ScanAsync(IPage page, string where, ConcurrentDictionary<string, string> found)
    {
        await page.WaitForTimeoutAsync(120);
        try
        {
            await page.WaitForFunctionAsync("() => window.__other && !document.querySelector('.ant-spin-spinning, .ant-skeleton-active')", null, new() { Timeout = 4_000 });
        }
        catch (TimeoutException)
        {
            // Something still loads (a read that is retried): what is on screen is checked all the same.
        }
        foreach (var x in await page.EvaluateAsync<string[]>("window.__other()"))
            if (x != "text \"General\"" || !where.StartsWith("/health/feedback", StringComparison.Ordinal)) found.TryAdd(x, where); // the part of the app a person named
    }

    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(fx.BaseUrl + path);
        await PageWaits.HeadingAsync(page, path, fx.ServerLog);
    }

    /// <summary>Three tabs of the same browser share the pages; what several tabs of one page have in common is opened once.</summary>
    private static async Task InTabsAsync(IPage page, IEnumerable<string> paths, Func<IPage, string, Task> run)
    {
        var todo = new ConcurrentQueue<string>(paths);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            var tab = await page.Context.NewPageAsync();
            PageWaits.Watch(tab);
            while (todo.TryDequeue(out var path)) await run(tab, path);
            await tab.CloseAsync();
        }));
    }

    private Task CrawlAsync(IPage page, string[] paths, ConcurrentDictionary<string, string> found)
    {
        var opened = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        return InTabsAsync(page, paths, (tab, path) => CrawlAsync(tab, path, opened, found));
    }

    private async Task CrawlAsync(IPage page, string path, ConcurrentDictionary<string, bool> opened, ConcurrentDictionary<string, string> found)
    {
        await OpenAsync(page, path);
        await ScanAsync(page, path, found);
        var names = await page.EvaluateAsync<string[]>(ControlsScript, "#main");
        var fresh = true;
        foreach (var name in names)
        {
            if (!opened.TryAdd(path.Split('?')[0] + ' ' + name, true)) continue;
            if (!fresh) await OpenAsync(page, path);
            if (!await ClickAsync(page, "#main", name)) continue;
            Interlocked.Increment(ref _opened);
            await ScanAsync(page, path + " > " + name, found);
            var dialog = page.Locator(".ant-modal-wrap:visible, .ant-drawer-open:visible");
            fresh = false;
            if (await dialog.CountAsync() > 0)
            {
                // The lists and pickers in it, then its main button with nothing filled in: what it says about the fields.
                const string box = ".ant-modal-wrap, .ant-drawer-open";
                foreach (var inner in (await page.EvaluateAsync<string[]>(ControlsScript, box)).Where(n => n.StartsWith("select:", StringComparison.Ordinal) || n.StartsWith("picker:", StringComparison.Ordinal) || n.StartsWith("tab:", StringComparison.Ordinal)).Take(8))
                {
                    if (await ClickAsync(page, box, inner)) await ScanAsync(page, $"{path} > {name} > {inner}", found);
                    if (!inner.StartsWith("tab:", StringComparison.Ordinal)) await page.EvaluateAsync("document.activeElement?.blur()");
                }
                var ok = page.Locator(":is(.ant-modal-wrap, .ant-drawer-open) .ant-btn-primary:visible:enabled").Last;
                if (await ok.CountAsync() > 0)
                {
                    try
                    {
                        await ok.ClickAsync(new() { Timeout = 1_000 });
                        await ScanAsync(page, $"{path} > {name} > main button", found);
                    }
                    catch (TimeoutException)
                    {
                        // Covered by something else: nothing more to see.
                    }
                }
                var close = page.Locator(":is(.ant-modal-close, .ant-drawer-close):visible");
                for (var i = await close.CountAsync(); i > 0; i--)
                {
                    try
                    {
                        await close.Last.ClickAsync(new() { Timeout = 1_000 });
                    }
                    catch (TimeoutException)
                    {
                        break;
                    }
                }
                await page.WaitForTimeoutAsync(350); // the closing animation
                fresh = await dialog.CountAsync() == 0 && new Uri(page.Url).PathAndQuery == path;
            }
            else if (new Uri(page.Url).PathAndQuery == path || name.StartsWith("filter:", StringComparison.Ordinal) || name.StartsWith("select:", StringComparison.Ordinal) || name.StartsWith("picker:", StringComparison.Ordinal))
            {
                await page.Keyboard.PressAsync("Escape");
                await page.EvaluateAsync("document.activeElement?.blur()");
                fresh = await page.Locator(":is(.ant-dropdown, .ant-select-dropdown, .ant-picker-dropdown, .ant-popover, .ant-modal-wrap):visible").CountAsync() == 0;
            }
        }
    }

    /// <summary>The buttons of the open panel, tab by tab; the page is opened again whenever one of them led away or left something open.</summary>
    private async Task InnerButtonsAsync(IPage page, string path, ConcurrentDictionary<string, bool> opened, ConcurrentDictionary<string, string> found)
    {
        const string box = ".ant-drawer-open";
        const string layers = ":is(.ant-modal-wrap, .ant-drawer-open, .ant-popover, .ant-dropdown):visible";
        await ScanAsync(page, path, found);
        var tabs = (await page.EvaluateAsync<string[]>(ControlsScript, box)).Where(n => n.StartsWith("tab:", StringComparison.Ordinal)).ToList();
        foreach (var tab in tabs.Count == 0 ? [""] : tabs)
        {
            var fresh = false;
            async Task<bool> ShowAsync()
            {
                await OpenAsync(page, path);
                await page.Locator(".ant-drawer-open:visible").First.WaitForAsync(new() { Timeout = 20_000 });
                if (tab.Length > 0 && !await ClickAsync(page, box, tab)) return false;
                await ScanAsync(page, $"{path} > {tab}", found);
                return true;
            }
            if (!await ShowAsync()) continue;
            fresh = true;
            var depth = await page.Locator(layers).CountAsync();
            foreach (var inner in (await page.EvaluateAsync<string[]>(ControlsScript, box)).Where(n => n.StartsWith("button:", StringComparison.Ordinal) && !Closing.Contains(n["button:".Length..])))
            {
                if (!opened.TryAdd(path.Split('/')[1] + " > " + inner, true)) continue;
                if (!fresh && !await ShowAsync()) break;
                if (!await ClickAsync(page, box, inner)) continue;
                await ScanAsync(page, $"{path} > {tab} > {inner}", found);
                if (await page.Locator(layers).CountAsync() > depth) Interlocked.Increment(ref _nested);
                await page.Keyboard.PressAsync("Escape");
                await page.WaitForTimeoutAsync(350); // the closing animation
                fresh = await page.Locator(layers).CountAsync() == depth && new Uri(page.Url).PathAndQuery == path;
            }
        }
    }

    private static readonly HashSet<string> Closing = new(StringComparer.Ordinal) { "", "Close", "Đóng", "Cancel", "Huỷ" };

    private int _nested;

    private static async Task<bool> ClickAsync(IPage page, string box, string name)
    {
        if (!await page.EvaluateAsync<bool>(MarkScript, new[] { box, name })) return false;
        try
        {
            await page.Locator("[data-scan]").ClickAsync(new() { Timeout = 1_000 });
            return true;
        }
        catch (Exception e) when (e is TimeoutException or PlaywrightException)
        {
            return false; // hidden behind something at this moment
        }
    }

    /// <summary>The parts around the page: notifications, help, the account menu and its dialogs, the search, the phone's menu.</summary>
    private async Task ShellAsync(IPage page, ConcurrentDictionary<string, string> found)
    {
        await OpenAsync(page, "/");
        foreach (var name in await page.EvaluateAsync<string[]>(ControlsScript, "header, .ba-sider"))
        {
            if (!await ClickAsync(page, "header, .ba-sider", name)) continue;
            await ScanAsync(page, "shell > " + name, found);
            foreach (var tab in (await page.EvaluateAsync<string[]>(ControlsScript, ".ant-drawer-open")).Where(n => n.StartsWith("tab:", StringComparison.Ordinal)))
                if (await ClickAsync(page, ".ant-drawer-open", tab)) await ScanAsync(page, $"shell > {name} > {tab}", found);
            await OpenAsync(page, "/");
        }
        // The gear (view and theme only switch; language and shortcuts open something), then the account menu (its last entry signs out).
        foreach (var (menu, i) in new[] { (0, 2), (0, 3), (1, 0) })
        {
            await page.Locator("header .ant-dropdown-trigger").Nth(menu).ClickAsync();
            await ScanAsync(page, "top bar menu " + menu, found);
            await page.Locator(".ant-dropdown:visible .ant-dropdown-menu-item").Nth(i).ClickAsync();
            await ScanAsync(page, $"top bar menu {menu} > {i}", found);
            await OpenAsync(page, "/");
        }
        await page.Locator("header input").First.FillAsync("zorblatt nothing");
        await page.WaitForTimeoutAsync(600);
        await ScanAsync(page, "search", found);
        await page.SetViewportSizeAsync(375, 812);
        await OpenAsync(page, "/");
        await page.Locator("header button").First.ClickAsync();
        await ScanAsync(page, "phone menu", found);
        await OpenAsync(page, "/");
        await page.Locator("header .ant-dropdown-trigger").First.ClickAsync(); // the gear; on a phone the account menu
        await ScanAsync(page, "phone account menu", found);
        await page.SetViewportSizeAsync(1366, 768);
    }

    /// <summary>Lists with nothing in them (an unknown search) and pages whose reads all fail.</summary>
    private async Task EmptyAndFailedAsync(IPage page, ConcurrentDictionary<string, string> found)
    {
        foreach (var path in new[] { "/users", "/groups", "/users/deleted", "/users/guests", "/users/contacts", "/groups/resources", "/groups/shared-mailboxes", "/messages", "/roles", "/settings", "/reports/audit" })
        {
            await OpenAsync(page, path);
            var search = page.Locator("#main input[type=search]:visible, #main .ant-input-search input:visible, #main .ant-input-affix-wrapper input:visible").First;
            if (await search.CountAsync() == 0) continue;
            await search.FillAsync("zorblatt-qqq");
            await search.PressAsync("Enter");
            await page.WaitForTimeoutAsync(500);
            await ScanAsync(page, path + " (nothing found)", found);
        }
        await page.Context.RouteAsync(new Regex("/api/(?!me$)"), r => r.FulfillAsync(new() { Status = 400, ContentType = "application/json", Body = "{\"code\":\"field_invalid\"}" }));
        await InTabsAsync(page, ResponsiveLayoutE2ETests.Paths, async (tab, path) =>
        {
            await tab.GotoAsync(fx.BaseUrl + path);
            // Some of these pages have nothing but the message of what went wrong.
            await tab.Locator("#main :is(h1, [role=alert], .ant-result)").First.WaitForAsync(new() { Timeout = 20_000 });
            await ScanAsync(tab, path + " (failed)", found);
        });
    }

    /// <summary>Things to open inside the boxes given, one per kind and name; of a table only the first row.</summary>
    private const string ControlsScript = """
        (box) => {
          const names = new Set();
          for (const root of document.querySelectorAll(box)) for (const el of root.querySelectorAll('button, .ant-select, .ant-picker, [role=tab], .ant-segmented-item, .ant-table-filter-trigger')) {
            const n = window.__control(el);
            if (n) names.add(n);
          }
          return [...names].slice(0, 45);
        }
        """;

    private const string MarkScript = """
        ([box, name]) => {
          document.querySelectorAll('[data-scan]').forEach((e) => e.removeAttribute('data-scan'));
          for (const root of document.querySelectorAll(box)) for (const el of root.querySelectorAll('button, .ant-select, .ant-picker, [role=tab], .ant-segmented-item, .ant-table-filter-trigger'))
            if (window.__control(el) === name) { el.setAttribute('data-scan', ''); return true; }
          return false;
        }
        """;

    /// <summary>Text on the page in the language that was not chosen.</summary>
    private const string ScanScript = """
        (en, vi, lang, data) => {
          window.__control = (el) => {
            const r = el.getBoundingClientRect();
            if (r.width < 2 || r.height < 2 || el.disabled || el.closest('.ant-pagination, .ba-footer') && el.closest('.ant-pagination')) return null;
            const row = el.closest('tbody tr.ant-table-row');
            if (row && [...row.parentElement.querySelectorAll('tr.ant-table-row')].indexOf(row) > 0) return null;
            const item = el.closest('.ant-list-item');
            if (item && item.previousElementSibling?.classList.contains('ant-list-item')) return null;
            const kind = el.matches('.ant-table-filter-trigger') ? 'filter' : el.matches('.ant-select') ? 'select' : el.matches('.ant-picker') ? 'picker' : el.matches('[role=tab], .ant-segmented-item') ? 'tab' : 'button';
            const name = kind === 'filter' ? el.closest('th')?.innerText : el.getAttribute('aria-label') || el.querySelector('input')?.getAttribute('aria-label') || el.querySelector('input')?.id || el.innerText;
            return kind + ':' + (name || '').trim().replace(/\s+/g, ' ').slice(0, 80);
          };
          const flat = (o) => typeof o === 'string' ? [o] : Object.values(o).flatMap(flat);
          const clean = (s) => s.replace(/<[^>]+>/g, '').replace(/\s+/g, ' ').trim().toLowerCase();
          const antd = { en: ['No data', 'OK', 'Cancel', 'Search', 'Reset', 'Filter menu', 'No filters', 'Select all items', 'Selected items', 'Search in filters', 'Select current page', 'Invert current page', 'Clear all data', 'Select all data', 'Sort', 'Expand row', 'Collapse row', 'Click to sort descending', 'Click to sort ascending', 'Click to cancel sorting', '/ page', 'items/page', 'Go to', 'confirm', 'Page', 'Previous Page', 'Next Page', 'Previous 5 Pages', 'Next 5 Pages', 'Page Size', 'Select date', 'Select time', 'Start date', 'End date', 'Today', 'Now', 'Clear', 'Previous month (PageUp)', 'Next month (PageDown)', 'Last year (Control + left)', 'Next year (Control + right)', 'Choose a month', 'Choose a year', 'Please select', 'Uploading...', 'Remove file', 'Preview file', 'Download file', 'Copy', 'Copied', 'Edit', 'Expand', 'Collapse', 'Close', 'Finish', 'Next', 'Previous', 'Back', 'Loading', 'Loading...', 'close', 'search', 'warning', 'segmented control', 'expanded dropdown', 'select an hour', 'select a minute', 'select a second', 'increase value', 'decrease value', 'More', 'Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa', 'Su'], vi: ['Trang', 'Tìm'] };
          const own = new Set(flat(lang === 'en' ? en : vi).map(clean));
          const other = [...new Set([...flat(lang === 'en' ? vi : en), ...antd[lang === 'en' ? 'vi' : 'en']].map(clean))].filter((s) => s && !own.has(s));
          const exact = new Set(other.filter((s) => !s.includes('{{')));
          const esc = (s) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
          const parts = other.filter((s) => s.includes('{{')).filter((s) => s.replace(/\{\{.*?\}\}/g, '').replace(/[^\p{L}]/gu, '').length >= 3)
            .map((s) => new RegExp('^' + s.split(/\{\{.*?\}\}/).map(esc).join('.+?') + '$', 'u'));
          own.add('ok'); // Ant Design's Vietnamese says OK too
          exact.delete('ok');
          const accents = /[ăâđêôơưàảãáạằẳẵắặầẩẫấậèẻẽéẹềểễếệìỉĩíịòỏõóọồổỗốộờởỡớợùủũúụừửữứựỳỷỹýỵ]/i;
          const words = /\b(the|and|is|are|was|were|not|with|from|your|you|this|that|for|of|has|have|by|all|when|please|cannot|only|select|click|users?|groups?|days?|hours?|minutes?|ago|date|time|page|items?|yes|error|failed|unknown|january|february|march|april|june|july|august|september|october|november|december|monday|tuesday|wednesday|thursday|friday|saturday|sunday|jan|feb|mar|apr|jun|jul|aug|sep|oct|nov|dec|[ap]m)\b/i;
          const hold = [...data].sort((a, b) => b.length - a.length).map((s) => new RegExp(esc(s), 'g'));
          const wrong = (raw) => {
            let s = raw.replace(/\s+/g, ' ').trim();
            for (const h of hold) s = s.replace(h, '');
            s = s.replace(/https?:\/\/\S+|[\w.+-]+@[\w.-]+|\b[\w-]+(\.[\w-]+)+\b/g, '').trim();
            if (lang === 'en') s = s.replaceAll('Tiếng Việt', '');
            else s = s.replaceAll('English', '');
            if (!/\p{L}/u.test(s)) return false;
            if (lang === 'en' ? accents.test(s) : words.test(s)) return true;
            const low = s.toLowerCase();
            return [low, ...low.split(/\s*[·:–—(),|]\s*/)].some((p) => p.length > 1 && exact.has(p)) || parts.some((p) => p.test(low));
          };
          // The audit log's own detail names and values, after the seven facts every entry has: shown as they were recorded.
          const recorded = (el) => {
            const fact = location.pathname === '/reports/audit' && el.closest('.ant-drawer dl > *');
            return fact && [...fact.parentElement.children].filter((x) => x.tagName === fact.tagName).indexOf(fact) >= 7;
          };
          return () => {
            const out = new Set();
            const see = (kind, s) => { if (s && wrong(s)) out.add(kind + ' "' + s.replace(/\s+/g, ' ').trim().slice(0, 160) + '"'); };
            see('title', document.title);
            const walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
            for (let n = walk.nextNode(); n; n = walk.nextNode()) if (!n.parentElement.closest('script, style, noscript, code, pre, textarea, [role=option][aria-label]' /* its label is what is read */) && !recorded(n.parentElement)) see('text', n.data);
            for (const el of document.body.querySelectorAll('*')) for (const a of ['aria-label', 'aria-description', 'aria-roledescription', 'aria-valuetext', 'title', 'placeholder', 'alt', 'data-label']) if (el.hasAttribute(a)) see(a, el.getAttribute(a));
            for (const icon of document.querySelectorAll('.anticon[role=img][aria-label]')) if (icon.getAttribute('aria-label') === icon.querySelector('svg')?.dataset.icon && !icon.hasAttribute('data-part')) out.add('icon called "' + icon.getAttribute('aria-label') + '"');
            return [...out];
          };
        }
        """;
}
