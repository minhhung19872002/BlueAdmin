using System.Text.Json;
using System.Text.RegularExpressions;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using FluentAssertions;
using Microsoft.Playwright;

namespace BlueAdmin.IntegrationTests.E2E;

[Collection(E2ECollection.Name)]
[Trait("Category", "E2E")]
public sealed class AdminFlowsE2ETests(E2EFixture fx)
{
    private static async Task AssertAccessibleAsync(IPage page, string where) =>
        (await SeriousAxeViolationsAsync(page)).Should().BeEmpty($"WCAG 2.1 AA on {where}");

    /// <summary>Opens a page and waits until it has settled; a timeout names the page, the step and what was on screen.</summary>
    private async Task OpenAsync(IPage page, string path)
    {
        var step = "loading";
        try
        {
            await page.GotoAsync(fx.BaseUrl + path);
            step = "waiting for the page heading";
            await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).First.WaitForAsync(new() { Timeout = 20_000 });
            step = "waiting for its requests to end";
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        }
        catch (TimeoutException e)
        {
            var text = await page.EvaluateAsync<string>("document.body?.innerText ?? ''");
            throw new TimeoutException($"{path}: timed out {step}; the page says: {text[..Math.Min(300, text.Length)]} (server log: {fx.ServerLog})", e);
        }
    }

    /// <summary>Serious and critical WCAG 2.1 AA violations axe finds on the page once it has settled.</summary>
    internal static async Task<List<string>> SeriousAxeViolationsAsync(IPage page)
    {
        await PageWaits.IdleAsync(page, "axe");
        await page.WaitForTimeoutAsync(400); // let entry animations settle so colours are final
        var result = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"] } });
        return result.Violations.Where(v => v.Impact is "serious" or "critical")
            .Select(v => $"{v.Id}: {v.Help} -> {string.Join(" | ", v.Nodes.Take(3).Select(n => n.Html + " :: " + string.Join(";", n.Any.Select(a => a.Message))))}").ToList();
    }

    [Theory]
    [InlineData("en", 1366, 768, false)]
    [InlineData("vi", 375, 812, false)]
    [InlineData("en", 375, 812, true)]
    [InlineData("vi", 1366, 768, true)]
    public async Task Signs_in_through_BlueID_and_home_is_accessible(string lang, int width, int height, bool dark)
    {
        var user = lang == "vi" ? fx.VietnameseAdmin : fx.GlobalAdmin;
        var page = await fx.SignInAsync(user, width, height, dark);
        var heading = page.GetByRole(AriaRole.Heading, new() { Level = 1 });
        (await heading.TextContentAsync()).Should().Be((lang == "vi" ? "Xin chào, " : "Welcome, ") + user.DisplayName);
        (await page.Locator("html").GetAttributeAsync("lang")).Should().StartWith(lang);
        await AssertAccessibleAsync(page, $"home {lang} {width}x{height} {(dark ? "dark" : "light")}");
        await page.GotoAsync(fx.BaseUrl + "/reports");
        await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).WaitForAsync();
        await AssertAccessibleAsync(page, $"reports {lang} {(dark ? "dark" : "light")}");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Adds_a_licensed_user_and_products_provision_them()
    {
        // A suspended subscription keeps its seats at BlueID but cannot be given (contract: SubscriptionStatus).
        var tenant = fx.BlueId.Data.Tenants[Infrastructure.BlueAdminFixture.TenantA];
        tenant.SubscriptionStatus["chat.standard"] = "SUSPENDED";
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await page.GotoAsync(fx.BaseUrl + "/users?add=1");
        var wizard = page.GetByRole(AriaRole.Dialog);
        var local = "e2e" + Guid.NewGuid().ToString("N")[..6];
        await wizard.GetByLabel("Display name").FillAsync("E2E " + local);
        await wizard.GetByLabel("User name", new() { Exact = true }).FillAsync(local);
        await AssertAccessibleAsync(page, "add user wizard");
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByText(new Regex(@"\(mail\.standard\)")).ClickAsync();
        (await wizard.GetByRole(AriaRole.Checkbox, new() { NameRegex = new Regex(@"\(chat\.standard\) · Suspended") }).IsDisabledAsync()).Should().BeTrue();
        tenant.SubscriptionStatus.TryRemove("chat.standard", out _);
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Finish adding" }).ClickAsync();
        await wizard.GetByText($"E2E {local} was added").WaitForAsync();

        var created = fx.BlueId.Data.Users.Values.Single(u => u.Upn.StartsWith(local + "@", StringComparison.Ordinal));
        created.Licenses.Should().Contain("mail.standard");
        fx.Mail.Provisioning.Should().ContainKey(created.Id);
        // BlueID's generated first password is shown once on the last step (contract 1.23 8.7).
        await wizard.GetByText("This password is shown only now").WaitForAsync();
        (await wizard.InnerTextAsync()).Should().Contain(created.AdminSetPassword!);
        await AssertAccessibleAsync(page, "user added");

        await page.GotoAsync(fx.BaseUrl + "/users/" + created.Id);
        var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "E2E " + local });
        await panel.GetByRole(AriaRole.Button, new() { Name = "Change user name" }).ClickAsync();
        var rename = page.GetByRole(AriaRole.Dialog, new() { Name = "Change the user name of E2E " + local });
        await rename.GetByLabel("User name", new() { Exact = true }).FillAsync(local + "new");
        await AssertAccessibleAsync(page, "rename user");
        await rename.GetByRole(AriaRole.Button, new() { Name = "Change" }).ClickAsync();
        await rename.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
        created.Upn.Should().StartWith(local + "new@");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Add_user_recovers_when_BlueID_could_not_list_domains_without_reloading()
    {
        // A fresh admin, so no earlier answer is cached for them; BlueID keeps failing until it "finishes starting".
        var admin = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, "starting" + Guid.NewGuid().ToString("N")[..4] + "@acme.test", "Starting Admin", "GLOBAL_ADMIN");
        admin.Locale = "en";
        fx.BlueId.FailNextDomainReads(int.MaxValue);
        var page = await fx.SignInAsync(admin);
        await page.GotoAsync(fx.BaseUrl + "/users?add=1");
        var wizard = page.GetByRole(AriaRole.Dialog);
        var local = "retry" + Guid.NewGuid().ToString("N")[..6];
        await wizard.GetByLabel("Display name").FillAsync("Retry " + local);
        await wizard.GetByLabel("User name", new() { Exact = true }).FillAsync(local);
        var warning = wizard.GetByRole(AriaRole.Status).Filter(new() { HasText = "not responding" });
        await warning.WaitForAsync();
        await AssertAccessibleAsync(page, "add user wizard, BlueID unavailable");
        fx.BlueId.FailNextDomainReads(0);
        await warning.GetByRole(AriaRole.Button, new() { Name = "Try again" }).ClickAsync();
        await warning.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        (await wizard.GetByLabel("User name", new() { Exact = true }).InputValueAsync()).Should().Be(local, "what the admin typed stays");
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByText(new Regex(@"\(mail\.standard\)")).WaitForAsync();
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Add_user_waits_for_slow_domains_before_Next_so_the_click_is_not_lost()
    {
        // Seen with BlueID dev just started: Next clicked before the domains came, validation failed on the empty domain,
        // then the default domain was filled in and the error vanished — the wizard looked complete but stayed on step 1.
        var admin = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, "quick" + Guid.NewGuid().ToString("N")[..4] + "@acme.test", "Quick Admin", "GLOBAL_ADMIN");
        // Slow from before sign-in, so no fast answer is cached for this admin by the time the wizard asks.
        fx.BlueId.DomainReadDelay = TimeSpan.FromSeconds(2); // under the 3 s read timeout
        try
        {
            var page = await fx.SignInAsync(admin);
            await page.GotoAsync(fx.BaseUrl + "/users?add=1");
            var wizard = page.GetByRole(AriaRole.Dialog);
            var local = "quick" + Guid.NewGuid().ToString("N")[..6];
            await wizard.GetByLabel("Display name").FillAsync("Quick " + local);
            await wizard.GetByLabel("User name", new() { Exact = true }).FillAsync(local);
            await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
            await wizard.GetByText(new Regex(@"\(mail\.standard\)")).WaitForAsync(new() { Timeout = 10_000 });
            await page.Context.CloseAsync();
        }
        finally
        {
            fx.BlueId.DomainReadDelay = TimeSpan.Zero;
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_a_person_to_a_group_and_takes_them_out_from_their_panel(int width, int height)
    {
        // As "Manage groups" on the user's Account tab in the Microsoft 365 admin center: no trip to each group's page.
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, "grp." + Guid.NewGuid().ToString("N")[..8] + "@acme.test", "Group Person");
        var group = fx.BlueId.Data.AddGroup(Infrastructure.BlueAdminFixture.TenantA, "Panel Group " + Guid.NewGuid().ToString("N")[..4]);
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users/" + person.Id);
            var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Group Person" });
            await panel.GetByRole(AriaRole.Button, new() { Name = "Manage groups" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Groups for Group Person" });
            await dialog.GetByRole(AriaRole.Combobox, new() { Name = "Find a group" }).ClickAsync();
            await page.Keyboard.TypeAsync(group.DisplayName);
            // Click this group's own option: Enter could pick another group still listed from before the search came back.
            await page.Locator(".ant-select-dropdown:visible .ant-select-item-option-content").GetByText(group.DisplayName).First.ClickAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"manage groups {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Add to group" }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Remove from " + group.DisplayName }).WaitForAsync(new() { Timeout = 20_000 });
            group.Members.Should().Contain(m => m.Id == person.Id, "BlueID holds the membership; BlueAdmin only asked for it");

            await dialog.GetByRole(AriaRole.Button, new() { Name = "Remove from " + group.DisplayName }).ClickAsync();
            await page.GetByRole(AriaRole.Tooltip).GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync(new() { Timeout = 20_000 });
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Remove from " + group.DisplayName }).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            group.Members.Should().NotContain(m => m.Id == person.Id);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Close" }).First.ClickAsync();
            await dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Assigns_and_removes_an_admin_role_from_the_persons_panel()
    {
        // As "Manage roles" on the user's Account tab in the Microsoft 365 admin center.
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, "role." + Guid.NewGuid().ToString("N")[..8] + "@acme.test", "Role Person");
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users/" + person.Id);
            var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Role Person" });
            await panel.GetByRole(AriaRole.Button, new() { Name = "Manage roles" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Admin roles for Role Person" });
            await AssertAccessibleAsync(page, "manage roles");
            await dialog.GetByRole(AriaRole.Combobox, new() { Name = "Choose a role" }).ClickAsync();
            await page.Keyboard.TypeAsync("Helpdesk");
            await page.Locator(".ant-select-item-option-content").GetByText(new Regex("Helpdesk")).First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
            await page.Keyboard.PressAsync("Enter");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Assign" }).ClickAsync();
            var remove = dialog.GetByRole(AriaRole.Button, new() { Name = "Remove the role Helpdesk administrator" });
            await remove.WaitForAsync(new() { Timeout = 20_000 });
            person.AdminRoles.Should().Equal("HELPDESK_ADMIN");

            await remove.ClickAsync();
            await page.GetByRole(AriaRole.Tooltip).GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync(new() { Timeout = 20_000 });
            await remove.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            person.AdminRoles.Should().BeEmpty();
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Lists_the_holders_of_one_admin_role()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users");
            await page.GetByRole(AriaRole.Tab, new() { Name = "Admins" }).ClickAsync();
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Admin role" }).ClickAsync();
            await page.Keyboard.TypeAsync("Billing");
            await page.Locator(".ant-select-item-option-content").GetByText(new Regex("Billing administrator")).First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
            await page.Keyboard.PressAsync("Enter");
            // Exact cells: one sign-in name can be part of another; and wait for the filtered list to replace the whole admins view.
            await page.GetByRole(AriaRole.Cell, new() { Name = fx.GlobalAdmin.Upn, Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            await page.GetByRole(AriaRole.Cell, new() { Name = fx.BillingAdmin.Upn, Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, "admins by role");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Replaces_a_license_for_selected_people_in_one_step()
    {
        // "Manage product licenses > Replace" of the Microsoft 365 admin center (docs/11 M-071).
        var tag = "swapui" + Guid.NewGuid().ToString("N")[..6];
        var people = Enumerable.Range(0, 2).Select(i => fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, $"{tag}{i}@acme.test", $"Swap {tag} {i}")).ToList();
        people.ForEach(p => p.Licenses.Add("mail.standard"));
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users");
            await page.GetByPlaceholder("Search by name or user name").FillAsync(tag);
            await page.Keyboard.PressAsync("Enter");
            foreach (var p in people) await page.GetByRole(AriaRole.Checkbox, new() { Name = "Select " + p.DisplayName }).CheckAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Manage product licenses" }).ClickAsync();
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Replace a license" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Replace a license" });
            await AssertAccessibleAsync(page, "replace a license");
            async Task PickAsync(string label, string sku)
            {
                await dialog.GetByRole(AriaRole.Combobox, new() { Name = label }).ClickAsync();
                await page.Locator(".ant-select-dropdown:visible .ant-select-item-option-content").GetByText(new Regex(Regex.Escape(sku))).First.ClickAsync();
            }
            await PickAsync("License to remove", "mail.standard");
            await PickAsync("License to assign", "chat.standard");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Apply" }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Completed").WaitForAsync(new() { Timeout = 30_000 });
            people.Should().OnlyContain(p => p.Licenses.Contains("chat.standard") && !p.Licenses.Contains("mail.standard"));
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Narrows_active_users_by_office_sign_in_and_license(int width, int height)
    {
        // docs/11 M-055.
        var tag = "nar" + Guid.NewGuid().ToString("N")[..6];
        var keep = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "a@acme.test", "Narrow " + tag + " A");
        (keep.Office, keep.AccountEnabled) = ("HN-" + tag, false);
        keep.Licenses.Add("drive.standard");
        var drop = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "b@acme.test", "Narrow " + tag + " B");
        drop.Office = "HN-" + tag;
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users");
            await page.GetByRole(AriaRole.Button, new() { Name = "More conditions" }).ClickAsync();
            var office = page.GetByRole(AriaRole.Searchbox, new() { Name = "Office" });
            await office.FillAsync("HN-" + tag);
            await office.PressAsync("Enter");
            await page.GetByText(drop.DisplayName).First.WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Sign-in status" }).ClickAsync();
            await page.Locator(".ant-select-item-option").Filter(new() { HasText = "Sign-in blocked" }).ClickAsync();
            await page.GetByText(drop.DisplayName).First.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            await page.GetByRole(AriaRole.Combobox, new() { Name = "License", Exact = true }).ClickAsync();
            await page.Locator(".ant-select-item-option").Filter(new() { HasText = "drive.standard" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "More conditions (3 in use)" }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText(keep.DisplayName).First.WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"more user filters {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-more-filters.png") });
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Saves_a_filter_of_active_users_and_applies_it_again()
    {
        // "Filter set > New filter", then pick, edit or delete the custom view (docs/11 M-055, M-057).
        var tag = "fui" + Guid.NewGuid().ToString("N")[..6];
        var inDept = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "a@acme.test", "Dept " + tag + " A");
        inDept.Department = "Finance " + tag;
        var outside = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "b@acme.test", "Dept " + tag + " B");
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users");
            var department = page.GetByRole(AriaRole.Searchbox, new() { Name = "Department" });
            await department.FillAsync("Finance " + tag);
            await department.PressAsync("Enter");
            var rowA = page.GetByRole(AriaRole.Row).Filter(new() { HasText = inDept.DisplayName });
            var rowB = page.GetByRole(AriaRole.Row).Filter(new() { HasText = outside.DisplayName });
            await rowA.WaitForAsync(new() { Timeout = 20_000 });

            await page.GetByRole(AriaRole.Button, new() { Name = "Filters" }).ClickAsync();
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Save as a new filter" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Save as a new filter" });
            await dialog.GetByLabel("Filter name").FillAsync("Finance " + tag);
            await AssertAccessibleAsync(page, "save a filter");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            var active = page.GetByRole(AriaRole.Button, new() { Name = "Filter: Finance " + tag });
            await active.WaitForAsync(new() { Timeout = 20_000 });

            await active.ClickAsync();
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Show all (no saved filter)" }).ClickAsync();
            (await department.InputValueAsync()).Should().BeEmpty();
            await page.GetByPlaceholder("Search by name or user name").FillAsync("Dept " + tag);
            await page.Keyboard.PressAsync("Enter");
            await rowB.WaitForAsync(new() { Timeout = 20_000 });

            await page.GetByRole(AriaRole.Button, new() { Name = "Filters" }).ClickAsync();
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Finance " + tag }).ClickAsync();
            await rowB.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            await rowA.WaitForAsync(new() { Timeout = 20_000 });
            (await department.InputValueAsync()).Should().Be("Finance " + tag);

            await active.ClickAsync();
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Delete this filter" }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog, new() { Name = $"Delete the filter Finance {tag}?" }).GetByRole(AriaRole.Button, new() { Name = "Delete this filter" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Filters" }).WaitForAsync(new() { Timeout = 20_000 });
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Adds_people_typed_as_rows_with_licenses_for_every_row()
    {
        // "Add multiple users": rows typed on the page and a Licenses step for all of them (docs/11 M-064, M-066).
        var tag = "rows" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add multiple users" }).ClickAsync();
            var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Add multiple users" });
            for (var i = 0; i < 2; i++) await drawer.GetByRole(AriaRole.Button, new() { Name = "Add a row" }).ClickAsync();
            await drawer.GetByLabel("User name 2", new() { Exact = true }).FillAsync($"{tag}a@acme.test");
            await drawer.GetByLabel("Display name 2", new() { Exact = true }).FillAsync($"Row {tag} A");
            await drawer.GetByLabel("User name 3", new() { Exact = true }).FillAsync($"{tag}b@acme.test");
            await drawer.GetByLabel("Display name 3", new() { Exact = true }).FillAsync($"Row {tag} B");
            (await drawer.GetByRole(AriaRole.Button, new() { Name = "Add 2 users" }).IsDisabledAsync()).Should().BeTrue("typed rows are checked first");

            await drawer.GetByRole(AriaRole.Combobox, new() { Name = "Licenses for every row" }).ClickAsync();
            await page.Locator(".ant-select-dropdown:visible .ant-select-item-option-content").GetByText(new Regex(@"mail\.standard")).First.ClickAsync();
            await page.Keyboard.PressAsync("Escape");
            await AssertAccessibleAsync(page, "typed rows");
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Give to all 2 rows" }).ClickAsync();
            await drawer.GetByText("2 rows ready").WaitForAsync(new() { Timeout = 20_000 });
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Add 2 users" }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Completed").WaitForAsync(new() { Timeout = 30_000 });
            var created = fx.BlueId.Data.Users.Values.Where(u => u.Upn.StartsWith(tag, StringComparison.Ordinal)).ToList();
            created.Should().HaveCount(2).And.OnlyContain(u => u.Licenses.Contains("mail.standard"));
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Searches_roles_and_compares_up_to_three()
    {
        // Search and "Compare roles" of Role assignments in the Microsoft 365 admin center (docs/11 M-139, M-141).
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/roles");
            var search = page.GetByRole(AriaRole.Searchbox, new() { Name = "Search roles" });
            await search.FillAsync("billing");
            await page.GetByRole(AriaRole.Cell, new() { Name = "Billing administrator", Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
            (await page.GetByRole(AriaRole.Cell, new() { Name = "Helpdesk administrator", Exact = true }).CountAsync()).Should().Be(0);
            await search.FillAsync(fx.GlobalAdmin.Upn);
            await page.GetByRole(AriaRole.Cell, new() { Name = "Global administrator", Exact = true }).WaitForAsync();
            (await page.GetByRole(AriaRole.Cell, new() { Name = "Billing administrator", Exact = true }).CountAsync()).Should().Be(0, "a role is also found by who holds it");
            await search.FillAsync("");
            await page.GetByRole(AriaRole.Cell, new() { Name = "Billing administrator", Exact = true }).WaitForAsync();

            var compare = page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Compare roles") });
            (await compare.IsDisabledAsync()).Should().BeTrue("two roles at least");
            await page.GetByRole(AriaRole.Checkbox, new() { Name = "Compare Global administrator" }).CheckAsync();
            await page.GetByRole(AriaRole.Checkbox, new() { Name = "Compare Billing administrator" }).CheckAsync();
            await page.GetByRole(AriaRole.Checkbox, new() { Name = "Compare Helpdesk administrator" }).CheckAsync();
            (await page.GetByRole(AriaRole.Checkbox, new() { Name = "Compare User administrator" }).IsDisabledAsync()).Should().BeTrue("three at most");
            await page.GetByRole(AriaRole.Button, new() { Name = "Compare roles (3 of 3)" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Compare roles" });
            await dialog.GetByRole(AriaRole.Columnheader, new() { Name = "Billing administrator" }).WaitForAsync();
            (await dialog.GetByRole(AriaRole.Img, new() { Name = "Allowed" }).CountAsync()).Should().BeGreaterThan(0);
            (await dialog.GetByRole(AriaRole.Cell, new() { Name = "—", Exact = true }).CountAsync()).Should().BeGreaterThan(0, "Billing administrator cannot do everything the Global administrator can");
            await AssertAccessibleAsync(page, "compare roles");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Moves_selected_people_to_another_domain()
    {
        // "Change domains" for selected people in the Microsoft 365 admin center (docs/11 M-072).
        var tag = "domui" + Guid.NewGuid().ToString("N")[..6];
        var newDomain = tag + ".test";
        fx.BlueId.Data.Tenants[Infrastructure.BlueAdminFixture.TenantA].Domains.Add((newDomain, false, ["email"]));
        await fx.ForgetAnswersAsync(Infrastructure.BlueAdminFixture.TenantA);
        var people = Enumerable.Range(0, 2).Select(i => fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, $"{tag}{i}@acme.test", $"Move {tag} {i}")).ToList();
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users");
            await page.GetByPlaceholder("Search by name or user name").FillAsync(tag);
            await page.Keyboard.PressAsync("Enter");
            foreach (var p in people) await page.GetByRole(AriaRole.Checkbox, new() { Name = "Select " + p.DisplayName }).CheckAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "More actions" }).ClickAsync();
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Change domains" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Change domains" });
            await dialog.GetByRole(AriaRole.Combobox, new() { Name = "New domain" }).ClickAsync();
            await page.Keyboard.TypeAsync(tag);
            await page.Locator(".ant-select-dropdown:visible .ant-select-item-option-content").GetByText(newDomain).First.ClickAsync();
            await AssertAccessibleAsync(page, "change domains");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Apply" }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Completed").WaitForAsync(new() { Timeout = 30_000 });
            people.Select(p => p.Upn).Should().Equal(people.Select((_, i) => $"{tag}{i}@{newDomain}"));
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Resets_a_password_shown_once_and_adds_and_verifies_a_domain()
    {
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, "pw." + Guid.NewGuid().ToString("N")[..8] + "@acme.test", "Password Person");
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await page.GotoAsync(fx.BaseUrl + "/users/" + person.Id);
        var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Password Person" });
        await panel.GetByRole(AriaRole.Button, new() { Name = "Reset password" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Reset password for Password Person" });
        await dialog.GetByText("Let BlueID create a strong password").WaitForAsync();
        await AssertAccessibleAsync(page, "reset password");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Reset password" }).ClickAsync();
        await dialog.GetByText("This password is shown only now").WaitForAsync(new() { Timeout = 20_000 });
        person.AdminSetPassword.Should().NotBeNullOrEmpty();
        (await dialog.InnerTextAsync()).Should().Contain(person.AdminSetPassword!, "BlueID's generated password is shown once (contract 1.23 8.7)");
        person.MustChangePassword.Should().BeTrue();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "I have copied it" }).ClickAsync();
        await dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden });

        var name = "e2e" + Guid.NewGuid().ToString("N")[..6] + ".test";
        await page.GotoAsync(fx.BaseUrl + "/setup/domains");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add domain" }).ClickAsync();
        var addDialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Add domain" });
        await addDialog.GetByLabel("Domain").FillAsync(name);
        await AssertAccessibleAsync(page, "add domain");
        await addDialog.GetByRole(AriaRole.Button, new() { Name = "Use this domain" }).ClickAsync();
        // The domain's page opens with BlueID's TXT record first and a warning until it is verified (contract 1.23, B-03).
        await page.GetByRole(AriaRole.Heading, new() { Name = name }).WaitForAsync(new() { Timeout = 20_000 });
        await page.GetByText("Proves you own the domain").WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, "unverified domain");
        fx.BlueId.Data.PublishedTxt.Add(name);
        await page.GetByRole(AriaRole.Button, new() { Name = "Verify" }).ClickAsync();
        await page.GetByText("The domain is verified").WaitForAsync(new() { Timeout = 20_000 });
        fx.BlueId.Data.Tenants[Infrastructure.BlueAdminFixture.TenantA].Domains.Should().Contain(d => d.Name == name);
        // Filter by status and search, like the admin center's Domains page (A-050).
        await page.GotoAsync(fx.BaseUrl + "/setup/domains");
        var row = page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
        await row.WaitForAsync(new() { Timeout = 20_000 });
        await page.GetByRole(AriaRole.Combobox, new() { Name = "Filter by status" }).ClickAsync();
        await page.Locator(".ant-select-item-option-content").GetByText("Not verified", new() { Exact = true }).ClickAsync();
        await row.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await page.GetByRole(AriaRole.Combobox, new() { Name = "Filter by status" }).ClickAsync();
        await page.Locator(".ant-select-item-option-content").GetByText("All statuses", new() { Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Search domains" }).FillAsync(name[..8]);
        await row.WaitForAsync();
        (await page.Locator(".ant-table-row").CountAsync()).Should().Be(1, "only the domain searched for is listed");
        await AssertAccessibleAsync(page, "domains filtered");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Changes_BlueIDs_MFA_policy_from_the_security_page()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await page.GotoAsync(fx.BaseUrl + "/settings/security?setting=selfServiceReset");
        // Self-service password reset is BlueID's policy since contract 1.25 (B-20).
        await page.GetByRole(AriaRole.Switch, new() { Name = "People can reset their own password" }).WaitForAsync(new() { Timeout = 20_000 });
        await page.GetByText("Members of chosen groups").ClickAsync();
        await page.GetByRole(AriaRole.Combobox, new() { Name = "Groups", Exact = true }).WaitForAsync();
        await AssertAccessibleAsync(page, "self-service reset");
        await page.GotoAsync(fx.BaseUrl + "/settings/security?setting=defaultMfa");
        var required = page.GetByRole(AriaRole.Switch, new() { Name = "Everyone must use multifactor authentication" });
        await required.WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, "security policies");
        await required.ClickAsync();
        var mfaSave = page.GetByRole(AriaRole.Button, new() { Name = "Save" });
        await mfaSave.ClickAsync();
        await page.GetByText("Saved in BlueID").WaitForAsync(new() { Timeout = 20_000 });
        fx.BlueId.Policies[Infrastructure.BlueAdminFixture.TenantA + "/mfa"]["required"]!.GetValue<bool>().Should().BeTrue();
        fx.BlueId.Policies.TryRemove(Infrastructure.BlueAdminFixture.TenantA + "/mfa", out _);
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Limits_guest_invitations_to_partner_domains()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/security?setting=guests");
            var sharing = page.GetByRole(AriaRole.Dialog, new() { Name = "Guest invitations" });
            await sharing.WaitForAsync(new() { Timeout = 20_000 });
            // docs/11 M-132: a choice of its own for group owners while only admins invite.
            await sharing.GetByRole(AriaRole.Checkbox, new() { Name = "Group owners may invite guests to the groups they own" }).CheckAsync();
            await sharing.GetByText("Everyone in the organization (not guests)").ClickAsync();
            await sharing.GetByText("Everyone may already invite guests.").WaitForAsync();
            await sharing.GetByText("Only these domains").ClickAsync();
            var domains = sharing.GetByRole(AriaRole.Combobox, new() { Name = "Domains" });
            await domains.FillAsync("partner.example");
            await domains.PressAsync("Enter");
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, "sharing");
            await sharing.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await page.GetByText("Saved in BlueID").First.WaitForAsync(new() { Timeout = 20_000 });
            var policy = fx.BlueId.Policies[Infrastructure.BlueAdminFixture.TenantA + "/guest-invitations"];
            policy["whoMayInvite"]!.GetValue<string>().Should().Be("MEMBERS");
            policy["ownersMayInvite"]!.GetValue<bool>().Should().BeTrue();
            policy["domainMode"]!.GetValue<string>().Should().Be("ALLOW");
            policy["domains"]!.AsArray().Select(d => d!.GetValue<string>()).Should().Equal("partner.example");
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(Infrastructure.BlueAdminFixture.TenantA + "/guest-invitations", out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Turns_on_pronouns_and_sets_them_on_a_user(int width, int height)
    {
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, "pr." + Guid.NewGuid().ToString("N")[..8] + "@acme.test", "Pronoun Person");
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/security?setting=profileFields");
            var toggle = page.GetByRole(AriaRole.Switch, new() { Name = "Pronouns", Exact = true });
            await toggle.ClickAsync(new() { Timeout = 20_000 });
            await page.GetByText("Saved in BlueID").First.WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"profile fields {width}x{height}");

            await page.GotoAsync(fx.BaseUrl + "/users/" + person.Id);
            var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Pronoun Person" });
            await panel.GetByRole(AriaRole.Button, new() { Name = "Manage contact information" }).ClickAsync(new() { Timeout = 20_000 });
            var contact = page.GetByRole(AriaRole.Dialog, new() { Name = "Manage contact information" });
            await contact.GetByLabel("Pronouns", new() { Exact = true }).FillAsync("they/them");
            await AssertAccessibleAsync(page, $"contact information {width}x{height}");
            await contact.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await page.GetByText("Saved").First.WaitForAsync(new() { Timeout = 20_000 });
            person.Pronouns.Should().Be("they/them");

            // Turning it off warns first, then erases.
            await page.GotoAsync(fx.BaseUrl + "/settings/security?setting=profileFields");
            await page.GetByRole(AriaRole.Switch, new() { Name = "Pronouns", Exact = true }).ClickAsync(new() { Timeout = 20_000 });
            var confirm = page.GetByRole(AriaRole.Dialog).Filter(new() { HasText = "Turn off Pronouns?" });
            await AssertAccessibleAsync(page, $"profile fields off {width}x{height}");
            await confirm.GetByRole(AriaRole.Button, new() { Name = "Turn off and erase" }).ClickAsync();
            await confirm.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            for (var i = 0; i < 50 && person.Pronouns is not null; i++) await Task.Delay(100);
            person.Pronouns.Should().BeNull();
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(Infrastructure.BlueAdminFixture.TenantA + "/profile-fields", out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Sends_notifications_from_an_address_of_the_organizations_domain(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/profile?setting=sender");
            await page.GetByText("Sent from the platform's address").WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Change sender" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Email notifications from your domain" }).Filter(new() { Has = page.GetByRole(AriaRole.Switch, new() { Name = "Use an address of your domain" }) });
            await dialog.GetByRole(AriaRole.Switch, new() { Name = "Use an address of your domain" }).ClickAsync();
            await dialog.GetByLabel("Address", new() { Exact = true }).FillAsync("alerts");
            await dialog.GetByLabel("Display name").FillAsync("Acme IT");
            await AssertAccessibleAsync(page, $"notification sender {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            await page.GetByText("Sent from Acme IT <alerts@acme.test>").WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Send a test to me" }).ClickAsync();
            await page.GetByText("Test sent to your address").WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0); // axe checks resting colors, not the hover state the pointer left behind
            await AssertAccessibleAsync(page, $"organization profile sender {width}x{height}");
        }
        finally
        {
            var csrf = (await page.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            await page.APIRequest.PutAsync(fx.BaseUrl + "/api/settings/notification-sender",
                new() { DataObject = new { address = (string?)null }, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-215: the organization turns the adoption score off; its page says so and comes back when turned on.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Turns_the_adoption_score_off_and_on(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/profile?setting=adoptionScore");
            var toggle = page.GetByRole(AriaRole.Switch, new() { Name = "Adoption score" });
            await toggle.WaitForAsync(new() { Timeout = 20_000 });
            (await toggle.IsCheckedAsync()).Should().BeTrue();
            await page.RunAndWaitForResponseAsync(() => toggle.ClickAsync(),
                r => r.Url.EndsWith("/api/settings/profile/prefs", StringComparison.Ordinal) && r.Request.Method == "PUT");
            await page.Locator("[role=switch][aria-label='Adoption score'][aria-checked='false']").WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"adoption score off {width}x{height}");

            await page.GotoAsync(fx.BaseUrl + "/reports/adoption");
            await page.GetByText("The adoption score is turned off for your organization", new() { Exact = false }).WaitForAsync(new() { Timeout = 20_000 });

            await page.GotoAsync(fx.BaseUrl + "/settings/profile?setting=adoptionScore");
            await page.RunAndWaitForResponseAsync(() => page.GetByRole(AriaRole.Switch, new() { Name = "Adoption score" }).ClickAsync(new() { Timeout = 20_000 }),
                r => r.Url.EndsWith("/api/settings/profile/prefs", StringComparison.Ordinal) && r.Request.Method == "PUT");
            await page.GotoAsync(fx.BaseUrl + "/reports/adoption");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Adoption score", Level = 1 }).WaitForAsync(new() { Timeout = 20_000 });
            (await page.GetByText("The adoption score is turned off for your organization", new() { Exact = false }).CountAsync()).Should().Be(0);
        }
        finally
        {
            var csrf = (await page.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            await page.APIRequest.PutAsync(fx.BaseUrl + "/api/settings/profile/prefs",
                new() { DataObject = new { adoptionScore = true }, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            await page.Context.CloseAsync();
        }
    }

    /// <summary>A-060: "Search all settings" on Org settings finds a setting on any settings page and opens that page.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Searches_all_settings_and_opens_the_one_found(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings");
            var search = page.GetByRole(AriaRole.Searchbox, new() { Name = "Search all settings" });
            await search.FillAsync("password");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Settings found: 2" }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Self-service password reset" }).WaitForAsync();
            await AssertAccessibleAsync(page, $"settings search {width}x{height}");
            await search.FillAsync("no such setting");
            await page.GetByText("No setting matches what you typed.").WaitForAsync();
            await search.FillAsync("PASSWORD policy");
            await page.GetByRole(AriaRole.Button, new() { Name = "Password policy" }).ClickAsync();
            await PageWaits.UrlAsync(page, new Regex(@"/settings/security\?setting=passwordPolicy$"));
            await page.GetByRole(AriaRole.Heading, new() { Name = "Org settings", Level = 1, IncludeHidden = true }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Dialog, new() { Name = "Password policy" }).WaitForAsync(new() { Timeout = 20_000 });

            // docs/11 M-218: Groups stand among the services, with who may add guests.
            await page.GotoAsync(fx.BaseUrl + "/settings");
            await page.GetByRole(AriaRole.Link, new() { Name = "Guests that group owners may add" }).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"services with groups {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-services-groups.png") });
            await page.GetByRole(AriaRole.Link, new() { Name = "Groups", Exact = true }).ClickAsync();
            await PageWaits.UrlAsync(page, new Regex("/groups/policies$"));
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>No page of the admin center scrolls sideways (spec: 375×812 and 1366×768) or fails axe; wide content scrolls inside its own box.</summary>
    [Theory]
    [InlineData(375, 812, false)]
    [InlineData(1366, 768, false)]
    [InlineData(1366, 768, true)]
    [InlineData(375, 812, false, "vi")]
    [InlineData(375, 812, true, "vi")]
    [InlineData(320, 640, false, "vi")] // WCAG 1.4.10 reflow: 320 CSS px, the width of 1280 px at 400 %
    public async Task No_page_scrolls_sideways_or_fails_axe(int width, int height, bool dark, string lang = "en")
    {
        var page = await fx.SignInAsync(lang == "vi" ? fx.VietnameseAdmin : fx.GlobalAdmin, width, height, dark);
        try
        {
            var wide = new List<string>();
            var inaccessible = new List<string>();
            var titles = new Dictionary<string, string>();
            foreach (var path in ResponsiveLayoutE2ETests.Paths)
            {
                await OpenAsync(page, path);
                var widths = await page.EvaluateAsync<int[]>("[document.documentElement.scrollWidth, window.innerWidth]");
                if (widths[0] > widths[1]) wide.Add($"{path} {widths[0]}px");
                // Each page has its own tab title, made from its heading (WCAG 2.4.2).
                titles[path] = await page.TitleAsync();
                // Every page, not only the ones a flow visits, is checked by axe.
                foreach (var v in await SeriousAxeViolationsAsync(page)) inaccessible.Add($"{path}: {v}");
            }
            wide.Should().BeEmpty($"every page fits {width} px wide ({lang})");
            titles.Values.Should().OnlyContain(x => x.EndsWith(" – BlueAdmin", StringComparison.Ordinal), "the tab title names the page and the product");
            titles.Where(x => x.Key != "/settings/services" /* the same page as /settings */ && !x.Key.Contains('?') /* a tab of a page */).GroupBy(x => x.Value).Where(g => g.Count() > 1).Select(g => string.Join(", ", g.Select(x => x.Key)) + " → " + g.Key).Should().BeEmpty("each page has its own title");
            inaccessible.Should().BeEmpty($"WCAG 2.1 AA on every page at {width} px{(dark ? " (dark)" : "")}");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>
    /// The page itself is the same static shell for everyone, so it opens even while the session store does not answer; the app then
    /// shows what is wrong and can retry, instead of a bare error document.
    /// </summary>
    [Fact]
    public async Task A_page_opens_while_the_session_store_does_not_answer()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await fx.WithoutValkeyAsync(async () =>
        {
            var shell = await page.APIRequest.GetAsync(fx.BaseUrl + "/roles", new() { Timeout = 30_000 });
            shell.Status.Should().Be(200);
            (await shell.TextAsync()).Should().Contain("<div id=\"root\">");
            (await page.APIRequest.GetAsync(fx.BaseUrl + "/api/me", new() { Timeout = 30_000 })).Status.Should().Be(503, "a session that cannot be checked is not let in");
        });
        // The session is still good, and still checked where it matters.
        (await page.APIRequest.GetAsync(fx.BaseUrl + "/api/me")).Status.Should().Be(200);
        await page.Context.CloseAsync();
    }

    /// <summary>
    /// A domain's page opened directly (new tab, reload, a link in a mail) is the app like any other page: a domain name has dots,
    /// which ASP.NET's default fallback takes for a file name (BUG-003). A missing static file stays a 404.
    /// </summary>
    [Fact]
    public async Task A_domain_page_opens_from_a_direct_link()
    {
        using var http = new HttpClient();
        var plain = await http.GetAsync(fx.BaseUrl + "/setup/domains/acme");
        var dotted = await http.GetAsync(fx.BaseUrl + "/setup/domains/acme.test");
        plain.StatusCode.Should().Be(System.Net.HttpStatusCode.OK, "the app answers its own pages");
        dotted.StatusCode.Should().Be(System.Net.HttpStatusCode.OK, "a domain's page is a page of the app");
        dotted.Content.Headers.ContentType?.MediaType.Should().Be("text/html");
        (await dotted.Content.ReadAsStringAsync()).Should().Be(await plain.Content.ReadAsStringAsync());
        (await http.GetAsync(fx.BaseUrl + "/assets/no-such-file.js")).StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
    }

    /// <summary>
    /// The pages the list above cannot reach by a fixed path: detail pages (a person, group, post, support request, incident, domain,
    /// product), the operator's area and the sign-in outcome pages — none scrolls sideways at the spec's two sizes, none fails axe.
    /// </summary>
    [Theory]
    [InlineData(375, 812)]
    [InlineData(1366, 768)]
    public async Task No_detail_operator_or_sign_in_page_scrolls_sideways(int width, int height)
    {
        var wide = new List<string>();
        var inaccessible = new List<string>();
        async Task CheckAsync(IPage p, string path)
        {
            await OpenAsync(p, path);
            var widths = await p.EvaluateAsync<int[]>("[document.documentElement.scrollWidth, window.innerWidth]");
            if (widths[0] > widths[1]) wide.Add($"{path} {widths[0]}px");
            foreach (var v in await SeriousAxeViolationsAsync(p)) inaccessible.Add($"{path}: {v}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots)
            {
                // Detail pages carry an id: the picture is named after the section only.
                Directory.CreateDirectory(shots);
                var name = Regex.Replace(path.Split('?')[0][..Math.Max(1, path.Split('?')[0].LastIndexOf('/'))].Trim('/'), "[^a-z]+", "-");
                await p.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-detail-{name}.png") });
            }
        }

        var op = await fx.SignInAsync(fx.Operator, width, height);
        try
        {
            var incident = await SendJsonAsync(op, "POST", "/api/operator/incidents", new
            {
                service = "MAIL", classification = "Incident", status = "ServiceDegraded",
                title = new Dictionary<string, string> { ["en"] = "Delayed delivery of messages sent to large distribution groups across regions" },
                impact = new Dictionary<string, string> { ["en"] = "Some messages arrive late." },
            });
            var post = (await SendJsonAsync(op, "POST", "/api/operator/posts", new
            {
                title = new Dictionary<string, string> { ["en"] = "Retirement of legacy authentication protocols for connected mail clients and scanners" },
                body = new Dictionary<string, string> { ["en"] = "Move devices to modern authentication before the date." },
                category = "PlanForChange", services = new[] { "MAIL" }, tags = new[] { "RETIREMENT", "ADMIN_IMPACT" }, actBy = DateTimeOffset.UtcNow.AddDays(30).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            })).GetProperty("id").GetString();
            foreach (var path in new[] { "/operator", "/operator/catalog", "/operator/incidents", "/operator/posts", "/operator/support", "/operator/feedback" }) await CheckAsync(op, path);
            var admin = await fx.SignInAsync(fx.GlobalAdmin, width, height);
            try
            {
                var support = await SendJsonAsync(admin, "POST", "/api/support/requests", new
                {
                    title = "Shared mailbox permissions do not apply to members of a nested distribution group",
                    description = "Steps: add the group, wait an hour, open the mailbox.", service = "MAIL", severity = "B",
                    contact = new { name = "Global Admin", email = "admin@acme.test" },
                });
                var supportId = support.GetProperty("id").GetString()!;
                await CheckAsync(op, "/operator/support/" + supportId);
                var user = (await SendJsonAsync(admin, "GET", "/api/users?top=1")).GetProperty("users").GetProperty("value")[0].GetProperty("id").GetString();
                var group = (await SendJsonAsync(admin, "POST", "/api/groups", new
                {
                    displayName = "Regional procurement approvers for long-running infrastructure projects " + Guid.NewGuid().ToString("N")[..6],
                    type = "SECURITY", membership = "ASSIGNED",
                })).GetProperty("id").GetString();
                var domain = (await SendJsonAsync(admin, "GET", "/api/domains")).GetProperty("domains").GetProperty("value")[0].GetProperty("name").GetString();
                foreach (var path in new[] { "/users/" + user, "/groups/" + group, "/messages/" + post, "/support/" + supportId, "/setup/domains/" + domain,
                             "/settings/services/DRIVE", "/health/incidents/" + incident.GetProperty("id").GetString() })
                    await CheckAsync(admin, path);
            }
            finally
            {
                await admin.Context.CloseAsync();
            }
        }
        finally
        {
            await op.Context.CloseAsync();
        }

        var outside = await fx.Browser.NewPageAsync(new() { ViewportSize = new() { Width = width, Height = height } });
        try
        {
            foreach (var path in new[] { "/signed-out", "/signin-error?code=blueid_unreachable" }) await CheckAsync(outside, path);
        }
        finally
        {
            await outside.Context.CloseAsync();
        }
        wide.Should().BeEmpty($"every page fits {width} px wide");
        inaccessible.Should().BeEmpty($"WCAG 2.1 AA at {width} px");
    }

    // A call from inside the signed-in page, with the CSRF header the web client sends.
    private static async Task<JsonElement> SendJsonAsync(IPage page, string method, string path, object? body = null)
    {
        var result = await page.EvaluateAsync<JsonElement>("""
            async ([method, path, body]) => {
              const csrf = document.cookie.split('; ').find(c => c.startsWith('__Host-ba-csrf='))?.split('=')[1];
              const r = await fetch(path, { method, headers: { 'Content-Type': 'application/json', ...(csrf ? { 'X-BA-CSRF': csrf } : {}) },
                body: body === null ? undefined : JSON.stringify(body) });
              return { status: r.status, body: await r.text() };
            }
            """, new object?[] { method, path, body });
        var status = result.GetProperty("status").GetInt32();
        var text = result.GetProperty("body").GetString()!;
        status.Should().BeInRange(200, 299, $"{method} {path}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Shows_how_a_script_signs_in_to_the_admin_api(int width, int height)
    {
        var page = await fx.SignInAsync(fx.UserAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/");
            await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).WaitForAsync(new() { Timeout = 20_000 });
            (await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth")).Should().BeTrue("the top bar fits the screen");
            await page.GetByRole(AriaRole.Button, new() { NameRegex = new System.Text.RegularExpressions.Regex(", my account$") }).ClickAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Admin API" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Admin API", Level = 1 }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("blueadmin-cli").First.WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Open the OpenAPI description" }).WaitForAsync();
            (await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth")).Should().BeTrue("the command samples scroll inside their box");
            await AssertAccessibleAsync(page, $"admin api {width}x{height}");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Edits_the_organization_and_its_branding_in_BlueID()
    {
        var tenant = fx.BlueId.Data.Tenants[Infrastructure.BlueAdminFixture.TenantA];
        var name = tenant.Name;
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/profile?setting=branding");
            await page.GetByLabel("Name on the sign-in page").WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, "organization profile");
            var link = (await page.GetByLabel("Privacy statement (https)").BoundingBoxAsync())!;
            (await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).First.BoundingBoxAsync())!.Y.Should().BeGreaterThan(link.Y + link.Height, "Save is below the fields, not beside the last one");
            await page.GotoAsync(fx.BaseUrl + "/settings/profile?setting=organization");
            await page.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync(new() { Timeout = 20_000 });
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Edit organization" });
            await dialog.GetByLabel("Name", new() { Exact = true }).FillAsync("Acme From E2E");
            await dialog.GetByLabel("City").FillAsync("Đà Nẵng");
            await dialog.GetByLabel("Website (https)").FillAsync("https://help.acme.test");
            await AssertAccessibleAsync(page, "edit organization");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            await page.GetByText("Acme From E2E").First.WaitForAsync();
            tenant.Name.Should().Be("Acme From E2E");
            tenant.Profile["city"]!.GetValue<string>().Should().Be("Đà Nẵng");
            tenant.Profile["helpdesk"]!["url"]!.GetValue<string>().Should().Be("https://help.acme.test");
            await page.GetByText("https://help.acme.test").WaitForAsync();

            await page.GotoAsync(fx.BaseUrl + "/settings/profile?setting=branding");
            await page.GetByLabel("Name on the sign-in page").FillAsync("Acme", new() { Timeout = 20_000 });
            var saved = await page.RunAndWaitForResponseAsync(
                () => page.GetByRole(AriaRole.Button, new() { Name = "Save" }).Nth(0).ClickAsync(),
                r => r.Url.EndsWith("/api/settings/profile/branding", StringComparison.Ordinal) && r.Request.Method == "PUT");
            saved.Status.Should().Be(200);
            tenant.Branding["displayName"]!.GetValue<string>().Should().Be("Acme");
        }
        finally
        {
            tenant.Name = name;
            tenant.Profile = [];
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Lists_admins_from_BlueIDs_admin_api()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await page.GotoAsync(fx.BaseUrl + "/users");
        await page.GetByRole(AriaRole.Tab, new() { Name = "Admins" }).ClickAsync();
        await page.GetByRole(AriaRole.Cell, new() { Name = fx.GlobalAdmin.DisplayName }).First.WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, "admins view");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Recommends_BlueID_actions_in_the_admins_language()
    {
        var page = await fx.SignInAsync(fx.VietnameseAdmin);
        await page.GotoAsync(fx.BaseUrl + "/recommendations");
        await page.GetByText("Chưa phải ai cũng dùng xác thực nhiều yếu tố").WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, "recommendations");
        await page.GotoAsync(fx.BaseUrl + "/");
        await page.GetByText("Tỉ lệ dùng xác thực nhiều yếu tố").First.WaitForAsync(new() { Timeout = 20_000 });
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Operator_sees_organizations_from_BlueIDs_platform_api()
    {
        var page = await fx.SignInAsync(fx.Operator);
        await page.GotoAsync(fx.BaseUrl + "/operator");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Organizations" }).WaitForAsync();
        await page.GetByRole(AriaRole.Cell, new() { Name = "Acme", Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
        (await page.Locator("main").InnerTextAsync()).Should().NotContain("\"id\":", "organizations are a table, not raw JSON");
        await AssertAccessibleAsync(page, "operator overview");
        await page.GetByRole(AriaRole.Button, new() { Name = "Change short name: Acme", Exact = true }).ClickAsync();
        var rename = page.GetByRole(AriaRole.Dialog, new() { Name = "Change the short name of Acme" });
        await rename.GetByLabel("Short name").FillAsync("two--hyphens");
        await rename.GetByText("Use 3 to 50 lowercase letters").WaitForAsync();
        await AssertAccessibleAsync(page, "rename organization");
        await rename.GetByLabel("Short name").FillAsync("bluesite");
        await rename.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await page.GetByText("The platform uses that name").WaitForAsync(new() { Timeout = 20_000 });
        if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "operator-rename.png") });
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Invites_a_guest_and_keeps_them_longer()
    {
        var email = "guest" + Guid.NewGuid().ToString("N")[..6] + "@partner.example";
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await page.GotoAsync(fx.BaseUrl + "/users/guests");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Guest users" }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Invite guest" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Invite guest" });
        await dialog.GetByLabel("Email").FillAsync(email);
        await dialog.GetByLabel("Display name").FillAsync("Partner E2E");
        await AssertAccessibleAsync(page, "invite guest");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Send invitation" }).ClickAsync();
        await page.GetByRole(AriaRole.Cell, new() { Name = email }).WaitForAsync(new() { Timeout = 20_000 });
        await page.GetByRole(AriaRole.Cell, new() { Name = "Not accepted yet" }).First.WaitForAsync();
        await AssertAccessibleAsync(page, "guests");
        var guest = fx.BlueId.Data.Users.Values.Single(u => u.Upn == email);
        guest.AccountType.Should().Be("GUEST");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Shows_BlueIDs_failed_sign_ins_report()
    {
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, "failed" + Guid.NewGuid().ToString("N")[..6] + "@acme.test", "Failed Signer");
        fx.BlueId.Data.AddSignIn(person, DateTimeOffset.UtcNow.AddHours(-1), "FAILURE", "invalid_password");
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await page.GotoAsync(fx.BaseUrl + "/reports");
        await page.GetByRole(AriaRole.Combobox, new() { Name = "Choose a report" }).ClickAsync();
        await page.Keyboard.TypeAsync("Failed sign");
        // The report list loads asynchronously: press Enter only once the option is in the list, not on a list still empty.
        await page.Locator(".ant-select-item-option-content").GetByText("Failed sign-ins", new() { Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        await page.GetByRole(AriaRole.Columnheader, new() { Name = "Failures" }).WaitForAsync(new() { Timeout = 20_000 });
        await page.GetByRole(AriaRole.Columnheader, new() { Name = "IP addresses" }).WaitForAsync();
        await page.Context.CloseAsync();
    }

    /// <summary>docs/11 M-250: "Choose columns" hides a column of a product report, and the choice stays for that report.</summary>
    [Fact]
    public async Task Chooses_the_columns_of_a_product_report()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            async Task OpenAsync()
            {
                await page.GotoAsync(fx.BaseUrl + "/reports");
                await page.GetByRole(AriaRole.Combobox, new() { Name = "Choose a report" }).ClickAsync();
                await page.Keyboard.TypeAsync("Failed sign");
                await page.Locator(".ant-select-item-option-content").GetByText("Failed sign-ins", new() { Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
                await page.Keyboard.PressAsync("Enter");
                await page.GetByRole(AriaRole.Columnheader, new() { Name = "Failures" }).WaitForAsync(new() { Timeout = 20_000 });
            }
            await OpenAsync();
            await page.GetByRole(AriaRole.Columnheader, new() { Name = "IP addresses" }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Choose columns" }).ClickAsync();
            await page.GetByRole(AriaRole.Checkbox, new() { Name = "IP addresses" }).UncheckAsync();
            await page.GetByRole(AriaRole.Columnheader, new() { Name = "IP addresses" }).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            await AssertAccessibleAsync(page, "report columns");

            // The report has its own address; "All reports" leads back to the list, where its name is a link.
            page.Url.Should().Contain("report=");
            await page.GetByRole(AriaRole.Link, new() { Name = "All reports" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Failed sign-ins", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Failed sign-ins", Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Columnheader, new() { Name = "Failures" }).WaitForAsync(new() { Timeout = 20_000 });

            await OpenAsync();
            (await page.GetByRole(AriaRole.Columnheader, new() { Name = "IP addresses" }).CountAsync()).Should().Be(0, "the choice is kept for this report");
            await page.GetByRole(AriaRole.Button, new() { Name = "Choose columns" }).ClickAsync();
            await page.GetByRole(AriaRole.Checkbox, new() { Name = "IP addresses" }).CheckAsync();
            await page.GetByRole(AriaRole.Columnheader, new() { Name = "IP addresses" }).WaitForAsync(new() { Timeout = 20_000 });
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-268: the "Usage" tab of a person shows their row of each product's per-person reports.</summary>
    [Fact]
    public async Task Shows_one_persons_usage_in_their_panel()
    {
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, "usage." + Guid.NewGuid().ToString("N")[..6] + "@acme.test", "Usage Person");
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        var csrf = (await page.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        var headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf };
        await page.APIRequest.PutAsync(fx.BaseUrl + "/api/settings/profile/prefs", new() { DataObject = new { concealNames = false }, Headers = headers });
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users/" + person.Id);
            var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Usage Person" });
            await panel.GetByText(person.Upn).First.WaitForAsync(new() { Timeout = 20_000 });
            var section = panel.GetByRole(AriaRole.Combobox, new() { Name = "Section" });
            if (await section.CountAsync() > 0)
            {
                await section.ClickAsync();
                await page.Locator(".ant-select-dropdown:visible .ant-select-item-option-content").GetByText("Usage", new() { Exact = true }).ClickAsync();
            }
            else
            {
                await panel.GetByRole(AriaRole.Tab, new() { Name = "Usage" }).ClickAsync();
            }
            await panel.GetByText("Usage per user").First.WaitForAsync(new() { Timeout = 30_000 });
            await panel.GetByText("Storage").First.WaitForAsync();
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, "user usage");
        }
        finally
        {
            await page.APIRequest.PutAsync(fx.BaseUrl + "/api/settings/profile/prefs", new() { DataObject = new { concealNames = true }, Headers = headers });
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Assigns_an_admin_role_from_the_roles_page()
    {
        var tag = "rolee2e" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Role " + tag);
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await page.GotoAsync(fx.BaseUrl + "/roles");
        await page.GetByRole(AriaRole.Button, new() { Name = "Assign a role" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await AssertAccessibleAsync(page, "assign role"); // before a dropdown opens: Ant Design's open option list is not checked here
        await dialog.GetByRole(AriaRole.Combobox, new() { Name = "Role" }).ClickAsync();
        await page.Keyboard.TypeAsync("Helpdesk");
        await page.Locator(".ant-select-item-option-content").GetByText(new System.Text.RegularExpressions.Regex("Helpdesk")).First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        var picker = dialog.GetByRole(AriaRole.Combobox, new() { Name = "Person" });
        await picker.ClickAsync();
        await page.Keyboard.TypeAsync(tag);
        await page.GetByRole(AriaRole.Option, new() { NameRegex = new System.Text.RegularExpressions.Regex(tag) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Assign" }).ClickAsync();
        await page.GetByText("Role assigned").WaitForAsync(new() { Timeout = 20_000 });
        person.AdminRoles.Should().Equal("HELPDESK_ADMIN");
        await page.GetByText(tag + "@acme.test").First.WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, "roles page");
        (await page.GetByRole(AriaRole.Link, new() { Name = "Export admin list" }).GetAttributeAsync("href")).Should().Be("/api/roles/export");
        // The role's own panel: General, Assigned, Permissions; taking the role away from there.
        await page.GetByRole(AriaRole.Button, new() { Name = "Helpdesk administrator", Exact = true }).ClickAsync();
        var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Helpdesk administrator", Exact = true });
        await AssertAccessibleAsync(page, "role panel");
        await panel.GetByRole(AriaRole.Tab, new() { Name = "Permissions" }).ClickAsync();
        await panel.GetByText("Reset passwords", new() { Exact = true }).WaitForAsync();
        await panel.GetByRole(AriaRole.Tab, new() { Name = "Assigned" }).ClickAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Add people" }).WaitForAsync();
        var take = $"Take Helpdesk administrator away from {tag}@acme.test?";
        await AssertAccessibleAsync(page, "role panel assigned");
        await panel.GetByRole(AriaRole.Button, new() { Name = $"Remove {tag}@acme.test" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = take }).GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
        for (var i = 0; i < 40 && person.AdminRoles.Count > 0; i++) await Task.Delay(250);
        person.AdminRoles.Should().BeEmpty();
        await panel.GetByRole(AriaRole.Button, new() { Name = $"Remove {tag}@acme.test" }).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
        await panel.GetByRole(AriaRole.Button, new() { Name = "Close" }).First.ClickAsync();
        await panel.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        await page.Locator(".ant-segmented-item-label", new() { HasText = "Product roles" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Assign" }).First.WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, "product roles tab");
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Makes_a_group_for_admin_roles_and_gives_it_one(int width, int height)
    {
        var tag = "rg" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        async Task ShotAsync(string name)
        {
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-role-group-{name}.png") });
        }
        await page.GotoAsync(fx.BaseUrl + "/groups");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a group", Exact = true }).ClickAsync(new() { Timeout = 20_000 });
        var wizard = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a group" });
        await wizard.GetByLabel("Name").FillAsync("Holders " + tag);
        var next = wizard.GetByRole(AriaRole.Button, new() { Name = "Next" });
        await next.ClickAsync();
        await wizard.GetByRole(AriaRole.Combobox, new() { Name = "Owners" }).WaitForAsync();
        await next.ClickAsync();
        await wizard.GetByRole(AriaRole.Combobox, new() { Name = "Members" }).WaitForAsync();
        await next.ClickAsync();
        await wizard.GetByRole(AriaRole.Switch, new() { Name = "Admin roles" }).ClickAsync();
        await AssertAccessibleAsync(page, $"group for admin roles {width}x{height}");
        await ShotAsync("switch");
        await next.ClickAsync();
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Create" }).ClickAsync();
        await page.GetByText("Can hold admin roles").WaitForAsync(new() { Timeout = 20_000 });
        var group = fx.BlueId.Data.Groups.Values.Single(g => g.DisplayName == "Holders " + tag);
        group.RoleAssignable.Should().BeTrue();

        await page.GotoAsync(fx.BaseUrl + "/roles");
        await page.GetByRole(AriaRole.Button, new() { Name = "Assign a role" }).ClickAsync(new() { Timeout = 20_000 });
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Assign an admin role" });
        await dialog.GetByRole(AriaRole.Combobox, new() { Name = "Role" }).ClickAsync();
        await page.Keyboard.TypeAsync("Helpdesk");
        await page.Locator(".ant-select-item-option-content").GetByText(new Regex("Helpdesk")).First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        await dialog.GetByText("Group", new() { Exact = true }).First.ClickAsync();
        await dialog.GetByRole(AriaRole.Combobox, new() { Name = "Group" }).ClickAsync();
        await page.Keyboard.TypeAsync("Holders " + tag);
        await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(tag) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        // Groups of the words typed so far are listed first; Enter would take one of them.
        await Assertions.Expect(page.Locator(".ant-select-dropdown:visible .ant-select-item-option").Filter(new() { HasNotText = tag })).ToHaveCountAsync(0, new() { Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        await AssertAccessibleAsync(page, $"role for a group {width}x{height}");
        await ShotAsync("assign");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Assign" }).ClickAsync();
        await page.GetByText("Role assigned").WaitForAsync(new() { Timeout = 20_000 });
        group.AdminRoles.Should().Equal("HELPDESK_ADMIN");
        await page.GetByText($"Holders {tag} (group)").First.WaitForAsync(new() { Timeout = 20_000 });
        group.AdminRoles.Clear();
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Invites_a_customer_that_accepts_and_ends_the_partner(int width, int height)
    {
        var name = "Care " + Guid.NewGuid().ToString("N")[..6];
        async Task ShotAsync(IPage p, string what)
        {
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await p.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-partners-{what}.png") });
        }
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/settings/partners");
        await page.GetByRole(AriaRole.Tab, new() { Name = "Customers" }).ClickAsync(new() { Timeout = 20_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Invite a customer" }).ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Invite a customer" });
        await drawer.GetByLabel("Relationship").FillAsync(name);
        await drawer.GetByRole(AriaRole.Combobox, new() { Name = "Roles" }).ClickAsync();
        foreach (var role in new[] { "User administrator", "Groups administrator" })
        {
            await page.Keyboard.TypeAsync(role);
            await page.Locator(".ant-select-item-option-content").GetByText(role, new() { Exact = true }).First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
            await page.Keyboard.PressAsync("Enter");
        }
        await page.Keyboard.PressAsync("Tab");
        await AssertAccessibleAsync(page, $"invite a customer {width}x{height}");
        await ShotAsync(page, "invite");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Create invitation link" }).ClickAsync();
        var link = await drawer.GetByRole(AriaRole.Textbox, new() { Name = "Invitation link" }).InputValueAsync();
        await AssertAccessibleAsync(page, $"invitation link {width}x{height}");
        await ShotAsync(page, "link");
        var made = fx.BlueId.Partners.All.Values.Single(p => p.Name == name);
        link.Should().EndWith("#" + Uri.EscapeDataString(made.Code));

        var other = await fx.SignInAsync(fx.OtherTenantAdmin, width, height);
        await other.GotoAsync(fx.BaseUrl + "/settings/partners/accept#" + Uri.EscapeDataString(made.Code));
        await other.GetByText(name).WaitForAsync(new() { Timeout = 20_000 });
        other.Url.Should().NotContain("#", "the code does not stay in the address");
        await other.GetByRole(AriaRole.Checkbox, new() { Name = "Groups administrator" }).UncheckAsync();
        await AssertAccessibleAsync(other, $"accept a partner {width}x{height}");
        await ShotAsync(other, "accept");
        await other.GetByRole(AriaRole.Button, new() { Name = "Accept", Exact = true }).ClickAsync();
        await other.WaitForURLAsync("**/settings/partners", new() { Timeout = 20_000 });
        made.Roles.Should().Equal("USER_ADMIN");
        var row = other.GetByRole(AriaRole.Row).Filter(new() { HasText = name });
        await row.GetByRole(AriaRole.Button).First.ClickAsync();
        await other.GetByRole(AriaRole.Button, new() { Name = "Remove User administrator" }).WaitForAsync();
        await AssertAccessibleAsync(other, $"partner panel {width}x{height}");
        await ShotAsync(other, "panel");
        await other.GetByRole(AriaRole.Button, new() { Name = "End the relationship" }).ClickAsync();
        await other.GetByRole(AriaRole.Dialog, new() { NameRegex = new Regex("^End the relationship with") }).GetByRole(AriaRole.Button, new() { Name = "End the relationship" }).ClickAsync();
        await other.GetByText("Relationship ended").WaitForAsync(new() { Timeout = 20_000 });
        (made.Status, made.EndedBy).Should().Be(("ENDED", "CUSTOMER"));
        await other.Context.CloseAsync();
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Someone_of_a_partner_sees_for_whom_they_work()
    {
        var tag = "pw" + Guid.NewGuid().ToString("N")[..6];
        var worker = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Partner Person", "USER_ADMIN");
        worker.Partner = ("rel-" + tag, Guid.NewGuid().ToString(), "Care Company");
        var page = await fx.SignInAsync(worker, 375, 812);
        await page.GotoAsync(fx.BaseUrl + "/users");
        await page.GetByText("You manage this organization for Care Company").WaitForAsync(new() { Timeout = 20_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Return to your organization" }).WaitForAsync();
        await AssertAccessibleAsync(page, "partner session");
        if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, "375x812-partners-session.png") });
        await page.Context.CloseAsync();
    }

    /// <summary>Built-in filters of Active users sit in the Filters menu (docs/11 M-056, M-074).</summary>
    private static async Task PickFilterAsync(IPage page, string name)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = "Filters" }).HoverAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = name }).ClickAsync();
    }

    /// <summary>The look of the Microsoft 365 admin center: the open section of the menu, the trail above the page, Org settings as a list with panels.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Org_settings_are_a_list_and_the_page_shows_where_it_is(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/settings/security");
        var trail = page.GetByRole(AriaRole.Navigation, new() { Name = "Breadcrumb" });
        await trail.GetByText("Org settings").WaitForAsync(new() { Timeout = 20_000 });
        if (width > 991)
        {
            var nav = page.GetByRole(AriaRole.Navigation, new() { Name = "Navigation", Exact = true });
            await nav.GetByText("Org settings").WaitForAsync(new() { Timeout = 20_000 });
        }
        foreach (var tab in new[] { ("security", "Security & privacy"), ("profile", "Organization profile") })
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/" + tab.Item1);
            var list = page.GetByRole(AriaRole.Region, new() { Name = tab.Item2 });
            await list.GetByRole(AriaRole.Button).First.WaitForAsync(new() { Timeout = 20_000 });
            foreach (var name in await list.GetByRole(AriaRole.Button).AllInnerTextsAsync())
            {
                await list.GetByRole(AriaRole.Button, new() { Name = name, Exact = true }).ClickAsync();
                var panel = page.GetByRole(AriaRole.Dialog, new() { Name = name });
                await panel.WaitForAsync(new() { Timeout = 20_000 });
                await AssertAccessibleAsync(page, $"setting {name} {width}x{height}");
                await panel.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
                await panel.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            }
        }
        await trail.GetByRole(AriaRole.Link, new() { Name = "Home" }).ClickAsync();
        await PageWaits.UrlAsync(page, fx.BaseUrl + "/");
        // Home is the start of the trail: none there, once the page has replaced the one before (the address changes first).
        await trail.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
        await page.Context.CloseAsync();
    }

    /// <summary>docs/11 M-061: roles in "Add a user"; an old sign-in goes to BlueID and comes back to the review.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Gives_an_admin_role_while_adding_a_person(int width, int height)
    {
        var tag = "wrole" + Guid.NewGuid().ToString("N")[..6];
        fx.BlueId.AuthAge = TimeSpan.FromMinutes(30);
        IPage page;
        try
        {
            page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        }
        finally
        {
            fx.BlueId.AuthAge = TimeSpan.Zero;
        }
        await page.GotoAsync(fx.BaseUrl + "/users?add=1");
        var wizard = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a user" });
        await wizard.GetByLabel("Display name").FillAsync("Role " + tag);
        await wizard.GetByLabel("User name", new() { Exact = true }).FillAsync(tag);
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByRole(AriaRole.Combobox, new() { Name = "Admin roles" }).ClickAsync();
        await page.Keyboard.TypeAsync("Helpdesk");
        await page.Locator(".ant-select-dropdown:visible .ant-select-item-option-content").GetByText("Helpdesk administrator").First.ClickAsync();
        await page.Keyboard.PressAsync("Escape");
        await AssertAccessibleAsync(page, $"add user roles {width}x{height}");
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByText("Helpdesk administrator").WaitForAsync();
        // The address is the same before and after the trip to BlueID: a mark on the old page tells them apart.
        await page.EvaluateAsync("() => { window.__before = true; }");
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Finish adding" }).ClickAsync();
        await page.WaitForFunctionAsync("() => !window.__before && location.pathname === '/users'", null, new() { Timeout = 20_000 });
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await wizard.GetByText(tag + "@acme.test").WaitForAsync(new() { Timeout = 20_000 });
        await wizard.GetByText("Helpdesk administrator").WaitForAsync(new() { Timeout = 20_000 });
        fx.BlueId.Data.Users.Values.Should().NotContain(u => u.Upn == tag + "@acme.test", "nothing is made before the fresh sign-in");
        await AssertAccessibleAsync(page, $"add user review {width}x{height}");
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Finish adding" }).ClickAsync();
        await wizard.GetByText($"Role {tag} was added").WaitForAsync(new() { Timeout = 20_000 });
        await wizard.GetByText("Role Helpdesk administrator: Done").WaitForAsync();
        fx.BlueId.Data.Users.Values.Single(u => u.Upn == tag + "@acme.test").AdminRoles.Should().Equal("HELPDESK_ADMIN");
        await page.Context.CloseAsync();
    }

    /// <summary>docs/11 M-294.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Tests_the_connection_from_the_browser(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/health/network");
        await page.Locator(".ant-segmented-item-label", new() { HasText = "Connectivity test" }).ClickAsync(new() { Timeout = 20_000 });
        var test = page.GetByRole(AriaRole.Region, new() { Name = "Connectivity test" });
        await test.GetByRole(AriaRole.Button, new() { Name = "Run the test" }).ClickAsync();
        await test.GetByRole(AriaRole.Button, new() { Name = "Run again" }).WaitForAsync(new() { Timeout = 60_000 });
        await test.GetByText(new Regex(@"^[\d.,]+ Mbps")).First.WaitForAsync();
        (await test.GetByRole(AriaRole.Alert).CountAsync()).Should().Be(0);
        await AssertAccessibleAsync(page, $"connectivity test {width}x{height}");
        await page.Context.CloseAsync();
    }

    /// <summary>docs/11 M-075: the panel shows a person's picture, and an admin removes it.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Shows_and_removes_a_persons_photo(int width, int height)
    {
        var tag = "photo" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Person " + tag);
        person.Photo = (Infrastructure.BlueAdminFixture.Png, "image/png");
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/users/" + person.Id);
        var photo = page.GetByAltText("Photo of Person " + tag);
        await photo.WaitForAsync(new() { Timeout = 20_000 });
        await Assertions.Expect(photo).ToHaveJSPropertyAsync("naturalWidth", 1);
        await AssertAccessibleAsync(page, $"user with a photo {width}x{height}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove photo" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = "Remove the photo of Person " + tag + "?" }).GetByRole(AriaRole.Button, new() { Name = "Remove photo" }).ClickAsync();
        await page.GetByText("Photo removed").WaitForAsync(new() { Timeout = 20_000 });
        await Assertions.Expect(photo).ToHaveCountAsync(0);
        person.Photo.Should().BeNull();
    }

    /// <summary>docs/11 M-075: a wide picture is cropped to a square and sent in every size BlueID keeps.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Sets_a_persons_photo_from_a_file(int width, int height)
    {
        var tag = "newphoto" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Person " + tag);
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users/" + person.Id);
            await page.GetByRole(AriaRole.Button, new() { Name = "Add photo" }).WaitForAsync(new() { Timeout = 20_000 });
            var input = page.GetByRole(AriaRole.Dialog, new() { Name = "Person " + tag }).Locator("input[type=file]");
            await input.SetInputFilesAsync(new FilePayload { Name = "notes.png", MimeType = "image/png", Buffer = "not a picture"u8.ToArray() });
            await page.GetByText("This file can't be read as a picture").WaitForAsync(new() { Timeout = 20_000 });
            person.Photo.Should().BeNull();

            var wide = await page.EvaluateAsync<string>("() => { const c = document.createElement('canvas'); c.width = 600; c.height = 300; const g = c.getContext('2d'); g.fillStyle = 'red'; g.fillRect(0, 0, 600, 300); return c.toDataURL('image/png').split(',')[1]; }");
            await input.SetInputFilesAsync(new FilePayload { Name = "portrait.png", MimeType = "image/png", Buffer = Convert.FromBase64String(wide) });
            var photo = page.GetByAltText("Photo of Person " + tag);
            await photo.WaitForAsync(new() { Timeout = 20_000 });
            await Assertions.Expect(photo).ToHaveJSPropertyAsync("naturalWidth", 96);
            await page.GetByRole(AriaRole.Button, new() { Name = "Change photo" }).WaitForAsync();
            person.PhotoSizes.Keys.Should().BeEquivalentTo("48", "96", "240");
            await AssertAccessibleAsync(page, $"user with a new photo {width}x{height}");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Lists_people_with_a_mailbox_and_no_license()
    {
        // One person for both sizes: BlueMail's report, a day old by contract, is kept five minutes.
        var tag = "mbx" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Person " + tag);
        fx.Mail.Mailboxes.Add(person.Id);
        foreach (var (width, height) in new[] { (1366, 768), (375, 812) })
        {
            var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
            await page.GotoAsync(fx.BaseUrl + "/users");
            await PickFilterAsync(page, "Mailbox without a license");
            await page.GetByRole(AriaRole.Button, new() { Name = "Person " + tag }).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"mailbox without a license {width}x{height}");
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Marks_a_priority_account_and_lists_it(int width, int height)
    {
        var tag = "prio" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Person " + tag);
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/users/" + person.Id);
        var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Person " + tag });
        await panel.GetByRole(AriaRole.Button, new() { Name = "Mark as priority account" }).ClickAsync();
        await panel.GetByText("Priority account", new() { Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
        await panel.GetByRole(AriaRole.Button, new() { Name = "Remove priority mark" }).WaitForAsync();
        await AssertAccessibleAsync(page, $"priority account panel {width}x{height}");

        var list = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await list.GotoAsync(fx.BaseUrl + "/users");
        if (width >= 1366)
        {
            await PickFilterAsync(list, "Priority accounts");
            var row = list.GetByRole(AriaRole.Row).Filter(new() { HasText = "Person " + tag });
            await row.GetByText("Priority account", new() { Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(list, "priority accounts view");
            await row.GetByRole(AriaRole.Checkbox).ClickAsync();
            await list.GetByRole(AriaRole.Button, new() { Name = "More actions" }).ClickAsync();
            await list.GetByRole(AriaRole.Menuitem, new() { Name = "Remove priority mark" }).ClickAsync();
            await Assertions.Expect(row).ToHaveCountAsync(0, new() { Timeout = 20_000 });
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Changes_the_address_of_a_distribution_list(int width, int height)
    {
        var tag = "gaddr" + Guid.NewGuid().ToString("N")[..6];
        var group = fx.BlueId.Data.AddGroup(Infrastructure.BlueAdminFixture.TenantA, "List " + tag, "DISTRIBUTION");
        group.Mail = tag + "@acme.test";
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/groups/" + group.Id);
        await page.GetByRole(AriaRole.Button, new() { Name = "Edit group" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Edit group" });
        var address = dialog.GetByRole(AriaRole.Textbox, new() { Name = "Email" });
        (await address.InputValueAsync()).Should().Be(tag);
        await dialog.GetByText("Mail sent to the old address no longer reaches the group.").WaitForAsync();
        await AssertAccessibleAsync(page, $"edit group address {width}x{height}");
        await address.FillAsync(tag + "-new");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await page.GetByText(tag + "-new@acme.test").First.WaitForAsync(new() { Timeout = 20_000 });
        group.Mail.Should().Be(tag + "-new@acme.test");

        // An extra address, added and removed from the General tab (docs/11 M-113).
        var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "List " + tag, Exact = true });
        await panel.GetByRole(AriaRole.Button, new() { Name = "Manage email addresses" }).ClickAsync();
        var addresses = page.GetByRole(AriaRole.Dialog, new() { Name = "Email addresses of List " + tag });
        await addresses.GetByRole(AriaRole.Textbox, new() { Name = "New address" }).FillAsync(tag + "-two");
        await AssertAccessibleAsync(page, $"group addresses {width}x{height}");
        await addresses.GetByRole(AriaRole.Button, new() { Name = "Add address" }).ClickAsync();
        var remove = addresses.GetByRole(AriaRole.Button, new() { Name = $"Remove {tag}-two@acme.test" });
        await remove.WaitForAsync(new() { Timeout = 20_000 });
        group.Aliases.Should().Equal(tag + "-two@acme.test");
        await remove.ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = $"Remove {tag}-two@acme.test?" }).GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
        await remove.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
        group.Aliases.Should().BeEmpty();
    }

    [Fact]
    public async Task Creates_a_group_gives_it_a_licence_and_deletes_it()
    {
        var name = "E2E Group " + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await page.GotoAsync(fx.BaseUrl + "/groups");
        await page.Locator(".ant-segmented-item-label", new() { HasText = "Distribution" }).ClickAsync();
        (await page.GetByRole(AriaRole.Link, new() { Name = "Export" }).GetAttributeAsync("href")).Should().Be("/api/groups/export?type=DISTRIBUTION&search=");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a group" }).First.ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog);
        await drawer.GetByLabel("Group name").FillAsync(name);
        await AssertAccessibleAsync(page, "add group");
        // Basics → Owners → Members → Settings → Review, as in the Microsoft 365 admin center (docs/11 M-109).
        async Task PickPersonAsync(string label, Fakes.FakeUser person)
        {
            await drawer.GetByRole(AriaRole.Combobox, new() { Name = label }).ClickAsync();
            await page.Keyboard.TypeAsync(person.Upn[..person.Upn.IndexOf('@', StringComparison.Ordinal)]);
            await page.Locator(".ant-select-dropdown:visible .ant-select-item-option-content").GetByText(person.Upn).First.ClickAsync(new() { Timeout = 20_000 });
            await page.Keyboard.PressAsync("Tab");
        }
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await PickPersonAsync("Owners", fx.UserAdmin);
        await AssertAccessibleAsync(page, "add group owners");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await PickPersonAsync("Members", fx.PlainUser);
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await drawer.GetByText(fx.UserAdmin.Upn).WaitForAsync();
        await AssertAccessibleAsync(page, "add group review");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Create group" }).ClickAsync();

        // The new group opens in its panel.
        var panel = page.GetByRole(AriaRole.Dialog).Filter(new() { HasText = "Licenses" });
        await panel.WaitForAsync(new() { Timeout = 20_000 });
        var group = fx.BlueId.Data.Groups.Values.Single(g => g.DisplayName == name);
        group.Owners.Should().Equal(fx.UserAdmin.Id);
        group.Members.Should().Contain(m => m.Id == fx.PlainUser.Id);
        await panel.GetByRole(AriaRole.Tab, new() { Name = "Members", Exact = true }).ClickAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Add owner" }).WaitForAsync();
        await AssertAccessibleAsync(page, "group panel members");
        await panel.GetByRole(AriaRole.Tab, new() { Name = "Licenses", Exact = true }).ClickAsync();
        await panel.GetByRole(AriaRole.Switch, new() { Name = "BlueMail mail.standard" }).ClickAsync();
        for (var i = 0; i < 50 && group.Licenses.Count == 0; i++) await Task.Delay(100);
        group.Licenses.Should().Equal("mail.standard");
        await AssertAccessibleAsync(page, "group panel");

        await panel.GetByRole(AriaRole.Button, new() { Name = "Delete group" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).Filter(new() { HasText = "Delete " + name + "?" }).GetByRole(AriaRole.Button, new() { Name = "Delete group" }).ClickAsync();
        for (var i = 0; i < 50 && fx.BlueId.Data.Groups.ContainsKey(group.Id); i++) await Task.Delay(100);
        fx.BlueId.Data.Groups.Should().NotContainKey(group.Id);

        // Deleted groups (contract 1.25, B-19): restore from the list.
        await page.GotoAsync(fx.BaseUrl + "/groups/deleted");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Deleted groups" }).WaitForAsync();
        var restore = page.GetByRole(AriaRole.Button, new() { Name = "Restore " + name, Exact = true });
        await restore.WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, "deleted groups");
        await restore.ClickAsync();
        await page.GetByText(name + " was restored.").WaitForAsync(new() { Timeout = 20_000 });
        fx.BlueId.Data.Groups.Should().ContainKey(group.Id);
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData("en", 1366, 768)]
    [InlineData("vi", 375, 812)]
    public async Task Filters_users_by_domain_and_country_like_the_admin_center(string lang, int width, int height)
    {
        var tag = "flt" + Guid.NewGuid().ToString("N")[..6];
        var abroad = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "a@acme.test", "Abroad " + tag);
        abroad.UsageLocation = "SG";
        fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "h@acme.test", "Home " + tag);
        var page = await fx.SignInAsync(lang == "vi" ? fx.VietnameseAdmin : fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/users");
        var search = page.GetByRole(AriaRole.Searchbox, new() { Name = lang == "vi" ? "Tìm theo tên hoặc tên đăng nhập" : "Search by name or user name" });
        await search.FillAsync(tag);
        await search.PressAsync("Enter");
        await page.GetByRole(AriaRole.Cell, new() { Name = "Home " + tag, Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
        await page.GetByRole(AriaRole.Textbox, new() { Name = lang == "vi" ? "Quốc gia (mã)" : "Country (code)" }).FillAsync("sg");
        await page.GetByRole(AriaRole.Cell, new() { Name = "Home " + tag, Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
        await page.GetByRole(AriaRole.Cell, new() { Name = "Abroad " + tag, Exact = true }).WaitForAsync();
        await page.GetByRole(AriaRole.Combobox, new() { Name = lang == "vi" ? "Tên miền" : "Domain" }).ClickAsync();
        await page.Keyboard.TypeAsync("acme");
        await page.GetByRole(AriaRole.Option, new() { Name = "acme.test" }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        await page.Locator(".ba-filter-select").GetByText("acme.test").WaitForAsync();
        await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).ClickAsync();
        await page.GetByRole(AriaRole.Cell, new() { Name = "Abroad " + tag, Exact = true }).WaitForAsync();
        await AssertAccessibleAsync(page, $"users filtered {lang} {width}x{height}");
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Saves_a_user_template_and_adds_a_person_from_it(int width, int height)
    {
        var tag = "tpl" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/users");
        await page.GetByRole(AriaRole.Button, new() { Name = "User templates" }).ClickAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = "Manage templates" }).ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "User templates" });
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Add a template" }).ClickAsync();
        await drawer.GetByLabel("Template name").FillAsync("Sales " + tag);
        await drawer.GetByLabel("Job title").FillAsync("Sales rep");
        await drawer.GetByLabel("Licenses").ClickAsync();
        await page.Keyboard.TypeAsync("mail.standard");
        await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(@"mail\.standard") }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        await page.Keyboard.PressAsync("Escape");
        await AssertAccessibleAsync(page, $"user template form {width}x{height}");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        var item = drawer.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Sales " + tag });
        await item.WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, $"user templates {width}x{height}");
        await item.GetByRole(AriaRole.Button, new() { Name = "Add a user" }).ClickAsync();

        var wizard = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a user from Sales " + tag });
        await wizard.GetByLabel("Display name").FillAsync("From " + tag);
        await wizard.GetByLabel("User name", new() { Exact = true }).FillAsync(tag);
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        (await wizard.GetByLabel("Job title").InputValueAsync()).Should().Be("Sales rep");
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Finish adding" }).ClickAsync();
        await wizard.GetByText($"From {tag} was added").WaitForAsync(new() { Timeout = 20_000 });
        var created = fx.BlueId.Data.Users.Values.Single(u => u.Upn.StartsWith(tag + "@", StringComparison.Ordinal));
        created.Licenses.Should().Contain("mail.standard");
        created.JobTitle.Should().Be("Sales rep");

        // Done page as in the Microsoft 365 admin center (docs/11 M-063): print, save as template, add another.
        await page.EvaluateAsync("() => { window.__printed = 0; window.print = () => { window.__printed++; }; }");
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Print" }).ClickAsync();
        (await page.EvaluateAsync<int>("() => window.__printed")).Should().Be(1);
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        // The drawer itself is hidden when printing (role queries skip it): look at the printed part directly.
        var printed = page.Locator(".ba-print-area");
        (await printed.GetByText($"From {tag} was added").IsVisibleAsync()).Should().BeTrue("the result is printed");
        (await printed.Locator("button", new() { HasText = "Add another user" }).CountAsync()).Should().Be(1);
        (await printed.Locator("button", new() { HasText = "Add another user" }).IsVisibleAsync()).Should().BeFalse("buttons are not printed");
        await page.EmulateMediaAsync(new() { Media = Media.Screen });

        // "Email the sign-in info": the user name and the address, never the password.
        await wizard.GetByRole(AriaRole.Button, new() { Name = "Email sign-in info" }).ClickAsync();
        var info = page.GetByRole(AriaRole.Dialog, new() { Name = $"Email sign-in info of From {tag}" });
        await info.GetByLabel("Email addresses").FillAsync(tag + "@home.example");
        await page.Keyboard.PressAsync("Enter");
        await AssertAccessibleAsync(page, $"email sign-in info {width}x{height}");
        await info.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
        await page.GetByText("The sign-in info was sent").WaitForAsync(new() { Timeout = 20_000 });

        await wizard.GetByRole(AriaRole.Button, new() { Name = "Save as template" }).ClickAsync();
        var save = page.GetByRole(AriaRole.Dialog, new() { Name = "Save as template" });
        await save.GetByLabel("Template name").FillAsync("Again " + tag);
        await AssertAccessibleAsync(page, $"save as template {width}x{height}");
        await save.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await page.GetByText($"Template Again {tag} was saved").WaitForAsync(new() { Timeout = 20_000 });
        var templates = await page.EvaluateAsync<string>("async () => JSON.stringify(await (await fetch('/api/users/templates')).json())");
        using (var doc = JsonDocument.Parse(templates))
        {
            var saved = doc.RootElement.EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Again " + tag);
            saved.GetProperty("jobTitle").GetString().Should().Be("Sales rep");
            saved.GetProperty("licenses").EnumerateArray().Select(x => x.GetString()).Should().Contain("mail.standard");
        }

        await wizard.GetByRole(AriaRole.Button, new() { Name = "Add another user" }).ClickAsync();
        (await wizard.GetByLabel("Display name").InputValueAsync()).Should().BeEmpty("a new person starts from the first step");
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_edits_and_deletes_a_mail_contact(int width, int height)
    {
        var tag = "ct" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/users/contacts");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Contacts", Level = 1 }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a contact" }).ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a contact" });
        await drawer.GetByLabel("Display name").FillAsync("Partner " + tag);
        await drawer.GetByLabel("Email address").FillAsync(tag + "@partner.example");
        await drawer.GetByLabel("Company").FillAsync("Partner Co");
        await AssertAccessibleAsync(page, $"add contact {width}x{height}");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await drawer.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
        var contact = fx.Mail.Contacts.Values.Single(c => c.Fields["email"].GetString() == tag + "@partner.example");

        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Search contacts" }).FillAsync(tag);
        await page.Keyboard.PressAsync("Enter");
        await page.GetByRole(AriaRole.Cell, new() { Name = "Partner " + tag, Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, $"contacts {width}x{height}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Edit Partner " + tag }).ClickAsync();
        var edit = page.GetByRole(AriaRole.Dialog, new() { Name = "Edit Partner " + tag });
        await edit.GetByLabel("Job title").FillAsync("Buyer");
        await edit.GetByLabel("Company").FillAsync("");
        await edit.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await edit.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
        contact.Fields["jobTitle"].GetString().Should().Be("Buyer");
        contact.Fields.Should().NotContainKey("company");

        await page.GetByRole(AriaRole.Button, new() { Name = "Delete Partner " + tag }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
        await page.GetByRole(AriaRole.Cell, new() { Name = "Partner " + tag, Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
        fx.Mail.Contacts.Should().NotContainKey(contact.Id);

        // Add multiple contacts from a CSV, then export (A-019).
        (await page.GetByRole(AriaRole.Link, new() { Name = "Export contacts" }).GetAttributeAsync("href")).Should().StartWith("/api/contacts/export");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add multiple contacts" }).ClickAsync();
        var bulk = page.GetByRole(AriaRole.Dialog, new() { Name = "Add multiple contacts" });
        var csv = $"displayName,email\r\nBulk {tag},bulk.{tag}@partner.example\r\nNo address {tag},\r\n";
        await bulk.GetByLabel("CSV file").SetInputFilesAsync(new FilePayload { Name = "contacts.csv", MimeType = "text/csv", Buffer = System.Text.Encoding.UTF8.GetBytes(csv) });
        await bulk.GetByRole(AriaRole.Button, new() { Name = "Add contacts" }).ClickAsync();
        await bulk.GetByText("Added: 1. Not added: 1.").WaitForAsync(new() { Timeout = 20_000 });
        await bulk.GetByText("This field is required. (Email address)").WaitForAsync();
        await page.Mouse.MoveAsync(0, 0);
        await AssertAccessibleAsync(page, $"add multiple contacts {width}x{height}");
        fx.Mail.Contacts.Values.Should().Contain(c => c.Fields["email"].GetString() == $"bulk.{tag}@partner.example");
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Resets_passwords_of_several_people_from_the_home_quick_actions(int width, int height)
    {
        var tag = "qa" + Guid.NewGuid().ToString("N")[..6];
        var people = Enumerable.Range(0, 2).Select(i => fx.BlueId.Data.AddUser(BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, $"{tag}{i}@acme.test", $"{tag} person {i}")).ToList();
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/");
        var quick = page.GetByRole(AriaRole.Navigation, new() { Name = "Quick actions" });
        await quick.GetByRole(AriaRole.Button, new() { Name = "Add a user" }).WaitForAsync();
        await AssertAccessibleAsync(page, $"home quick actions {width}x{height}");
        await quick.GetByRole(AriaRole.Button, new() { Name = "Reset password" }).ClickAsync();
        var picker = page.GetByRole(AriaRole.Dialog, new() { Name = "Reset password" });
        foreach (var p in people)
        {
            await picker.GetByLabel("People (up to 40)").ClickAsync();
            await page.Keyboard.TypeAsync(p.DisplayName);
            await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(Regex.Escape(p.DisplayName)) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
            await page.Keyboard.PressAsync("Enter");
        }
        await page.Keyboard.PressAsync("Tab");
        await AssertAccessibleAsync(page, $"pick people {width}x{height}");
        await picker.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        var confirm = page.GetByRole(AriaRole.Dialog, new() { Name = "Reset passwords of 2 people" });
        await confirm.GetByRole(AriaRole.Button, new() { Name = "Reset password" }).ClickAsync();
        await confirm.GetByText("This password is shown only now").WaitForAsync(new() { Timeout = 20_000 });
        var text = await confirm.InnerTextAsync();
        foreach (var p in people)
        {
            p.AdminSetPassword.Should().NotBeNullOrEmpty();
            text.Should().Contain(p.AdminSetPassword!);
        }
        await AssertAccessibleAsync(page, $"passwords shown {width}x{height}");
        // On paper: the passwords, not the page behind them, over as many sheets as the list needs.
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        (await page.Locator("#root").IsVisibleAsync()).Should().BeFalse();
        (await page.GetByText(people[0].AdminSetPassword!).First.IsVisibleAsync()).Should().BeTrue();
        await page.Locator(".ant-modal tbody").EvaluateAsync("b => { const r = b.lastElementChild; for (let i = 0; i < 38; i++) b.appendChild(r.cloneNode(true)); }");
        (await page.Locator(".ant-modal:has(.ba-print-area)").EvaluateAsync<string>("e => getComputedStyle(e).position")).Should().Be("static", "a dialog moved down makes a page break cut through a password");
        var pdf = await page.PdfAsync(new() { Format = "A4" });
        Regex.Count(System.Text.Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b").Should().Be(2, "40 people need a second sheet");
        if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } sheets) await File.WriteAllBytesAsync(Path.Combine(sheets, $"passwords-{width}.pdf"), pdf);
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Lets_outsiders_email_a_group_and_adds_a_contact_to_it(int width, int height)
    {
        // The Email tab of a group (P-MAIL-22; docs/11 M-118, M-120).
        var tag = "gml" + Guid.NewGuid().ToString("N")[..6];
        var contact = new Fakes.FakeProduct.FakeContact { TenantId = Infrastructure.BlueAdminFixture.TenantA };
        contact.Fields["displayName"] = System.Text.Json.JsonSerializer.SerializeToElement("Partner " + tag);
        contact.Fields["email"] = System.Text.Json.JsonSerializer.SerializeToElement(tag + "@partner.example");
        fx.Mail.Contacts[contact.Id] = contact;
        var group = fx.BlueId.Data.AddGroup(Infrastructure.BlueAdminFixture.TenantA, "List " + tag);
        group.Mail = tag + "@acme.test";
        var kept = fx.Mail.MailGroups[group.Id] = new Fakes.FakeProduct.FakeMailGroup();
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/groups/" + group.Id);
            await page.GetByRole(AriaRole.Tab, new() { Name = "Email" }).ClickAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Switch, new() { Name = "Let people outside the organization email this group" }).ClickAsync(new() { Timeout = 20_000 });
            await page.GetByText("Saved").First.WaitForAsync(new() { Timeout = 20_000 });
            kept.AllowExternalSenders.Should().BeTrue();
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Find a contact" }).ClickAsync();
            await page.Keyboard.TypeAsync(tag);
            await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(tag) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
            await page.Keyboard.PressAsync("Enter");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add contact" }).ClickAsync();
            var remove = page.GetByRole(AriaRole.Button, new() { Name = "Remove: Partner " + tag });
            await remove.WaitForAsync(new() { Timeout = 20_000 });
            kept.Contacts.Should().Equal(contact.Id);
            await AssertAccessibleAsync(page, $"group email {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-group-email.png") });
            await remove.ClickAsync();
            await remove.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            kept.Contacts.Should().BeEmpty();
        }
        finally
        {
            fx.Mail.MailGroups.TryRemove(group.Id, out _);
            fx.Mail.Contacts.TryRemove(contact.Id, out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Changes_the_settings_of_a_shared_mailbox(int width, int height)
    {
        // The card BlueMail gives a shared mailbox (P-MAIL-21): forwarding, automatic replies, sent items and who has access (docs/11 M-127 to M-130).
        var tag = "smb" + Guid.NewGuid().ToString("N")[..6];
        var reader = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "r@acme.test", "Reader " + tag);
        var box = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Box " + tag);
        fx.Mail.SharedMailboxes[box.Id] = true;
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users/" + box.Id);
            var panel = page.GetByRole(AriaRole.Dialog, new() { Name = box.DisplayName });
            await panel.GetByText(box.Upn).First.WaitForAsync(new() { Timeout = 20_000 });
            var section = panel.GetByRole(AriaRole.Combobox, new() { Name = "Section" });
            if (await section.CountAsync() > 0)
            {
                await section.ClickAsync();
                await page.Locator(".ant-select-dropdown:visible .ant-select-item-option-content").GetByText("Mail").First.ClickAsync();
            }
            else
            {
                await panel.GetByRole(AriaRole.Tab, new() { NameRegex = new Regex("Mail") }).ClickAsync();
            }
            await panel.GetByRole(AriaRole.Heading, new() { Name = "Sent items" }).WaitForAsync(new() { Timeout = 20_000 });
            await panel.GetByLabel("Keep mail sent as this mailbox").ClickAsync();
            await panel.GetByLabel("Send automatic replies").ClickAsync();
            await panel.GetByLabel("Reply", new() { Exact = true }).FillAsync("We answer within a day.");
            await panel.GetByLabel("Forward to").FillAsync(reader.Upn);
            await panel.GetByLabel("Full access").ClickAsync();
            await page.Keyboard.TypeAsync(reader.DisplayName);
            await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(Regex.Escape(reader.DisplayName)) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
            await page.Keyboard.PressAsync("Enter");
            await page.Keyboard.PressAsync("Tab");
            await AssertAccessibleAsync(page, $"shared mailbox card {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-shared-mailbox.png") });
            await panel.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await page.GetByText("Saved").First.WaitForAsync(new() { Timeout = 20_000 });
            var saved = fx.Mail.Cards[box.Id];
            saved["saveSentAs"].GetBoolean().Should().BeTrue();
            saved["autoReplyMessage"].GetString().Should().Be("We answer within a day.");
            saved["forwardingAddress"].GetString().Should().Be(reader.Upn);
            saved["fullAccess"].EnumerateArray().Select(x => x.GetString()).Should().Equal(reader.Id);
            saved.Should().NotContainKey("quotaBytes", "only what changed is sent");
        }
        finally
        {
            fx.Mail.SharedMailboxes.TryRemove(box.Id, out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_a_shared_mailbox_on_its_own_page(int width, int height)
    {
        var tag = "sm" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/groups/shared-mailboxes");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Shared mailboxes", Level = 1 }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a shared mailbox" }).ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a shared mailbox" });
        await drawer.GetByLabel("Display name").FillAsync("Sales " + tag);
        await drawer.GetByLabel("Email address").FillAsync(tag);
        await AssertAccessibleAsync(page, $"add shared mailbox {width}x{height}");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Add a shared mailbox" }).ClickAsync();
        await PageWaits.UrlAsync(page, new Regex("/users/"));
        var created = fx.BlueId.Data.Users.Values.Single(u => u.Upn.StartsWith(tag + "@", StringComparison.Ordinal));
        created.AccountType.Should().Be("RESOURCE");
        created.ResourceKind.Should().Be("SHARED_MAILBOX");

        await page.GotoAsync(fx.BaseUrl + "/groups/shared-mailboxes");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sales " + tag }).WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, $"shared mailboxes {width}x{height}");
        await page.Context.CloseAsync();
    }

    /// <summary>docs/11 M-273, M-274: a message is written from a template, scheduled, seen by a member in a product and counted.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Writes_schedules_and_stops_an_organizational_message(int width, int height)
    {
        var tag = "note" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/reports/messages");
            await page.GetByRole(AriaRole.Button, new() { Name = "Use a ready-made message" }).ClickAsync();
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Protect your account" }).ClickAsync();
            var editor = page.GetByRole(AriaRole.Dialog, new() { Name = "Message to your people" });
            (await editor.GetByLabel("Title (Vietnamese)").InputValueAsync()).Should().Be("Bảo vệ tài khoản của bạn");
            await editor.GetByLabel("Title (English)").FillAsync("Hello " + tag);
            await AssertAccessibleAsync(page, $"message editor {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-message-editor.png") });
            // Without an app it cannot be scheduled, but it is kept.
            await editor.GetByRole(AriaRole.Button, new() { Name = "Approve and schedule" }).ClickAsync();
            await page.GetByText("Choose at least one app.").WaitForAsync(new() { Timeout = 20_000 });
            await editor.GetByRole(AriaRole.Checkbox, new() { NameRegex = new Regex("^BlueDrive") }).CheckAsync();
            await editor.GetByRole(AriaRole.Button, new() { Name = "Approve and schedule" }).ClickAsync();
            await editor.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            var row = page.GetByRole(AriaRole.Row, new() { NameRegex = new Regex("Hello " + tag) });
            await row.GetByText("Active", new() { Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
            (await row.CountAsync()).Should().Be(1, "saving again after the refusal did not make a second message");
            await AssertAccessibleAsync(page, $"messages {width}x{height}");
            await page.GetByPlaceholder("Search by title").FillAsync("nothing " + tag);
            await page.GetByText("No messages yet").First.WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByPlaceholder("Search by title").FillAsync("hello " + tag);
            await row.WaitForAsync(new() { Timeout = 20_000 });

            using var product = new HttpClient { BaseAddress = new Uri(fx.BaseUrl) };
            product.DefaultRequestHeaders.Authorization = new("Bearer", fx.BlueId.LauncherToken(fx.PlainUser));
            var feed = await product.GetStringAsync("/api/launcher/messages?product=DRIVE&locale=en");
            var id = System.Text.Json.JsonDocument.Parse(feed).RootElement.GetProperty("items").EnumerateArray().Single(m => m.GetProperty("title").GetString() == "Hello " + tag).GetProperty("id").GetString();
            using var body = new StringContent("{\"product\":\"DRIVE\",\"event\":\"CLICKED\"}", System.Text.Encoding.UTF8, "application/json");
            (await product.PostAsync($"/api/launcher/messages/{id}/events", body)).IsSuccessStatusCode.Should().BeTrue();

            await page.ReloadAsync();
            await page.GetByText("Review activity", new() { Exact = true }).ClickAsync(new() { Timeout = 20_000 });
            await page.GetByText("Clickthrough rate").First.WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Img, new() { Name = "Review activity" }).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"messages activity {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } activity) await page.ScreenshotAsync(new() { Path = Path.Combine(activity, $"{width}x{height}-messages-activity.png"), FullPage = true });
            await page.GetByText("Manage messages", new() { Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Hello " + tag }).ClickAsync();
            var pane = page.GetByRole(AriaRole.Dialog, new() { Name = "Hello " + tag });
            await pane.GetByText("Saw it: 1 · Clicked: 1 · Closed it: 0").WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"message pane {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-message-pane.png") });
            await pane.GetByRole(AriaRole.Button, new() { Name = "Stop message" }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog, new() { Name = $"Stop “Hello {tag}”?" }).GetByRole(AriaRole.Button, new() { Name = "Stop message" }).ClickAsync();
            await pane.GetByText("Canceled", new() { Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-123: a room's pane edits its name, size and place, and has no sign-in actions.</summary>
    [Fact]
    public async Task Edits_a_room_without_sign_in_actions()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var room = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, $"room{tag}@acme.test", $"Room {tag}");
        room.AccountType = "RESOURCE";
        room.ResourceKind = "ROOM";
        room.Capacity = 6;
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users/" + room.Id);
            var capacity = page.GetByLabel("Capacity", new() { Exact = true });
            await capacity.WaitForAsync(new() { Timeout = 20_000 });
            (await capacity.InputValueAsync()).Should().Be("6");
            (await page.GetByRole(AriaRole.Button, new() { Name = "Reset password" }).CountAsync()).Should().Be(0);
            (await page.GetByRole(AriaRole.Button, new() { Name = "Reset multifactor authentication" }).CountAsync()).Should().Be(0);
            await capacity.FillAsync("12");
            await page.GetByLabel("Location", new() { Exact = true }).FillAsync("Floor 2");
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, "room pane");
            // The answer says whether it was saved: the notice is gone after three seconds, sooner than a busy machine may look.
            async Task SaveAsync(string button)
            {
                var answer = await page.RunAndWaitForResponseAsync(() => page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).ClickAsync(),
                    r => r.Request.Method == "PATCH" && r.Url.EndsWith("/api/users/" + room.Id, StringComparison.Ordinal), new() { Timeout = 20_000 });
                answer.Status.Should().Be(200, "{0} answered {1}", answer.Request.PostData, await answer.TextAsync());
            }

            await SaveAsync("Save details");
            (room.Capacity, room.Location).Should().Be((12, "Floor 2"));
            // BlueID can't take a capacity away: the field says so and nothing is saved by halves.
            await Assertions.Expect(capacity).ToHaveValueAsync("12", new() { Timeout = 20_000 });
            await capacity.FillAsync("");
            await page.GetByLabel("Location", new() { Exact = true }).FillAsync("Floor 3");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save details", Exact = true }).ClickAsync();
            await page.GetByText("BlueID can't remove a capacity. It is 12 now").WaitForAsync(new() { Timeout = 20_000 });
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "room-capacity.png") });
            (room.Capacity, room.Location).Should().Be((12, "Floor 2"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Manage contact information" }).ClickAsync(new() { Timeout = 20_000 });
            var name = page.GetByLabel("Display name", new() { Exact = true });
            await name.FillAsync($"Room {tag} big");
            // docs/11 M-149: the room's phone is the user's office phone.
            await page.GetByLabel("Office phone", new() { Exact = true }).FillAsync("+84 24 1234 5678");
            await SaveAsync("Save");
            (room.DisplayName, room.BusinessPhone).Should().Be(($"Room {tag} big", "+84 24 1234 5678"));
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Reports_a_service_issue_from_service_health(int width, int height)
    {
        var tag = "issue" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        // Failed once under full-suite load and never alone: on failure keep a screenshot and what was open.
        await WithEvidenceAsync(page, $"report-issue-{width}", async () =>
        {
            await page.GotoAsync(fx.BaseUrl + "/health");
            await page.GetByRole(AriaRole.Button, new() { Name = "Report an issue" }).ClickAsync(new() { Timeout = 20_000 });
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Report an issue" });
            var service = dialog.GetByRole(AriaRole.Combobox, new() { Name = "Service" });
            await service.ClickAsync();
            await service.PressSequentiallyAsync("BlueChat");
            await page.GetByRole(AriaRole.Option, new() { Name = "BlueChat" }).WaitForAsync(new() { State = WaitForSelectorState.Attached });
            await service.PressAsync("Enter");
            await dialog.GetByLabel("Title").FillAsync("Calls drop " + tag);
            await dialog.GetByLabel("What happens").FillAsync("After one minute, for everyone.");
            await AssertAccessibleAsync(page, $"report issue {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
            await PageWaits.UrlAsync(page, new Regex("/support/[^/]+$"));

            await page.GotoAsync(fx.BaseUrl + "/health");
            await page.GetByText("Reported issues", new() { Exact = true }).ClickAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Calls drop " + tag }).WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"reported issues {width}x{height}");
        });
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Sends_a_support_request_from_the_help_panel_on_any_page(int width, int height)
    {
        var tag = "help" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        // This test failed once under full-suite load and never alone: on failure keep a screenshot and what was open.
        await WithEvidenceAsync(page, $"help-panel-{width}", async () =>
        {
        await page.GotoAsync(fx.BaseUrl + "/users");
        // The bell (A-005) opens its own panel; Escape closes it.
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Notifications") }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = "Notifications" }).WaitForAsync();
        await AssertAccessibleAsync(page, $"notifications {width}x{height}");
        await page.Keyboard.PressAsync("Escape");
        await page.GetByRole(AriaRole.Button, new() { Name = "Help & support" }).ClickAsync();
        var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Help & support" });
        await panel.GetByLabel("Describe what you need").FillAsync("reset password");
        await AssertAccessibleAsync(page, $"help panel {width}x{height}");
        await panel.GetByRole(AriaRole.Button, new() { Name = "New request" }).ClickAsync();
        await panel.GetByLabel("Title").FillAsync("Cannot sign in " + tag);
        await panel.GetByLabel("Description").FillAsync("Steps to reproduce " + tag);
        await AssertAccessibleAsync(page, $"help request {width}x{height}");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Submit" }).ClickAsync();
        await PageWaits.UrlAsync(page, new Regex("/support/[^/]+$"));
        await page.GetByText("Cannot sign in " + tag).First.WaitForAsync(new() { Timeout = 20_000 });
        // Request history (A-091): only the requests I opened, and the same rows as CSV.
        await page.GotoAsync(fx.BaseUrl + "/support");
        await page.GetByText("Me", new() { Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Cell, new() { Name = "Cannot sign in " + tag }).First.WaitForAsync(new() { Timeout = 20_000 });
        var export = page.GetByRole(AriaRole.Link, new() { Name = "Export" });
        (await export.GetAttributeAsync("href")).Should().Contain("mine=true");
        await page.Mouse.MoveAsync(0, 0);
        await AssertAccessibleAsync(page, $"support history {width}x{height}");
        });
        await page.Context.CloseAsync();
    }

    /// <summary>
    /// Runs E2E steps; if one fails, saves a screenshot next to the test results (not in the repository) and adds the page's URL
    /// and open dialogs to the error, so a failure seen once under load can be read afterwards.
    /// </summary>
    private static async Task WithEvidenceAsync(IPage page, string name, Func<Task> steps)
    {
        try
        {
            await steps();
        }
        catch (Exception e) when (e is PlaywrightException or TimeoutException or Xunit.Sdk.XunitException)
        {
            var file = Path.Combine(AppContext.BaseDirectory, "e2e-evidence", $"{name}-{DateTime.UtcNow:yyyyMMddHHmmss}.png");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string dialogs;
            try
            {
                await page.ScreenshotAsync(new() { Path = file, FullPage = true });
                dialogs = await page.EvaluateAsync<string>("[...document.querySelectorAll('[role=dialog]')].filter(d => d.offsetParent !== null).map(d => d.getAttribute('aria-label') || d.textContent.slice(0, 40)).join(' | ')");
            }
            catch (PlaywrightException)
            {
                dialogs = "(page not readable)";
            }
            throw new Xunit.Sdk.XunitException($"{e.Message}\nURL: {page.Url}\nOpen dialogs: {dialogs}\nScreenshot: {file}");
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Sets_the_group_naming_and_expiry_policy_and_renews_a_group(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/groups/policies");
        var prefix = page.GetByLabel("Prefix");
        await prefix.WaitForAsync(new() { Timeout = 20_000 });
        await prefix.FillAsync("E2E-");
        await page.GetByRole(AriaRole.Switch, new() { Name = "Groups expire unless renewed" }).ClickAsync();
        await page.GetByLabel("Days a group lasts without renewal").FillAsync("180");
        await page.Mouse.MoveAsync(0, 0);
        await AssertAccessibleAsync(page, $"group policies {width}x{height}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await page.GetByText("Saved").First.WaitForAsync(new() { Timeout = 20_000 });
        await page.GetByText("New groups are named like: E2E-Group name").WaitForAsync();

        var csrf = (await page.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        var headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf };
        var tag = Guid.NewGuid().ToString("N")[..6];
        try
        {
            var created = await page.APIRequest.PostAsync(fx.BaseUrl + "/api/groups", new() { DataObject = new { displayName = "Policy " + tag, type = "SECURITY", membership = "ASSIGNED" }, Headers = headers });
            var group = System.Text.Json.JsonDocument.Parse(await created.TextAsync()).RootElement;
            group.GetProperty("displayName").GetString().Should().Be("E2E-Policy " + tag);
            await page.GotoAsync(fx.BaseUrl + "/groups/" + group.GetProperty("id").GetString());
            await page.GetByText(new Regex("^Expires on ")).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Renew" }).ClickAsync();
            await page.GetByText("Group renewed").WaitForAsync(new() { Timeout = 20_000 });
        }
        finally
        {
            // Back to the default so other tests name groups freely.
            var current = await page.APIRequest.GetAsync(fx.BaseUrl + "/api/groups/policy");
            var etag = current.Headers["etag"];
            await page.APIRequest.PutAsync(fx.BaseUrl + "/api/groups/policy", new()
            {
                DataObject = new { naming = new { prefix = "", suffix = "", blockedWords = Array.Empty<string>() }, expiration = new { enabled = false, days = 365, appliesTo = "ALL", groupIds = Array.Empty<string>() } },
                Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf, ["If-Match"] = etag },
            });
            await page.Context.CloseAsync();
        }
    }

    /// <summary>A-081: BlueAdmin's own actions have names in the audit log; one is found by its name, and its code stays in the details.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Finds_an_action_in_the_audit_log_by_its_name(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            (await SendJsonAsync(page, "PUT", "/api/groups/ownerless-policy", new { membersToNotify = 2 })).GetProperty("membersToNotify").GetInt32().Should().Be(2);
            await page.GotoAsync(fx.BaseUrl + "/reports/audit");
            var action = page.GetByRole(AriaRole.Combobox, new() { NameRegex = new Regex("^Action") });
            await action.FillAsync("ownerless group s");
            var choice = page.Locator(".ant-select-item-option").Filter(new() { HasText = "Updated ownerless group settings" });
            await choice.WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"audit activity list {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-audit-pick.png") });
            await action.PressAsync("ArrowDown");
            await Assertions.Expect(action).ToHaveAttributeAsync("aria-activedescendant", new Regex("_list_0$"));
            await action.PressAsync("Enter");
            await Assertions.Expect(action).ToHaveValueAsync("Updated ownerless group settings");
            await page.RunAndWaitForResponseAsync(() => page.Locator("#main").GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }).ClickAsync(),
                r => r.Url.Contains("/api/audit/search?", StringComparison.Ordinal) && r.Url.Contains("action=group.ownerlessPolicy.update", StringComparison.Ordinal) && r.Status == 200, new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Updated ownerless group settings" }).First.ClickAsync();
            await page.GetByRole(AriaRole.Dialog).GetByText("group.ownerlessPolicy.update", new() { Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"audit details {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-audit-details.png") });
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-133: the ownerless group policy is saved and members of a group nobody owns are emailed.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Emails_members_of_groups_nobody_owns(int width, int height)
    {
        var tag = "Orphan" + Guid.NewGuid().ToString("N")[..6];
        var orphan = fx.BlueId.Data.AddGroup(Infrastructure.BlueAdminFixture.TenantA, tag + " team");
        var member = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag.ToLowerInvariant() + "@acme.test", tag + " Member");
        orphan.Members.Add(("user", member.Id));
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/groups/policies");
            var members = page.GetByLabel("Members to email per group");
            await members.WaitForAsync(new() { Timeout = 20_000 });
            await members.FillAsync("1");
            await page.GetByLabel("Weekly emails per group").FillAsync("4");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save ownerless settings" }).ClickAsync();
            await page.GetByText("Saved").First.WaitForAsync(new() { Timeout = 20_000 });
            await page.ReloadAsync();
            await Assertions.Expect(page.GetByLabel("Weekly emails per group")).ToHaveValueAsync("4", new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Email members now" }).ClickAsync();
            // Nothing is sent before the admin says so.
            var ask = page.GetByRole(AriaRole.Dialog, new() { Name = "Email members of ownerless groups now?" });
            await ask.GetByText("Up to 1 member of each group").WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"ownerless groups question {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-ownerless-ask.png") });
            await ask.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
            await Assertions.Expect(ask).ToBeHiddenAsync(new() { Timeout = 20_000 });
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog, new() { Name = "Email members of ownerless groups" })).ToHaveCountAsync(0);
            await page.GetByRole(AriaRole.Button, new() { Name = "Email members now" }).ClickAsync();
            await ask.GetByRole(AriaRole.Button, new() { Name = "Send emails" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Email members of ownerless groups", Exact = true });
            await dialog.GetByText(orphan.DisplayName).WaitForAsync(new() { Timeout = 30_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"ownerless groups {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Close" }).Last.ClickAsync();
            await page.GetByText(new Regex("^Last emailed ")).WaitForAsync(new() { Timeout = 20_000 });
        }
        finally
        {
            orphan.Owners.Add(fx.UserAdmin.Id);
            var csrf = (await page.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            await page.APIRequest.PutAsync(fx.BaseUrl + "/api/groups/ownerless-policy",
                new() { DataObject = new { membersToNotify = 2 }, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-291, M-293: quality per office; an address range without an office becomes one.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Shows_connection_quality_per_office_and_makes_an_office_of_a_range(int width, int height)
    {
        fx.Chat.ExperienceByNetwork[Infrastructure.BlueAdminFixture.TenantA] = [("203.0.113.0/24", 50, 16), ("198.51.100.0/24", 100, 2), (null, 3, 0)];
        await fx.ForgetAnswersAsync(Infrastructure.BlueAdminFixture.TenantA, "CHAT"); // another test may have opened the page just before
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/health/network");
            await page.GetByText("153 calls and meetings joined, 18 with a poor connection.").WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Add as an office: 203.0.113.0/24" }).ClickAsync();
            var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Add location" });
            await drawer.GetByText("203.0.113.0/24").WaitForAsync();
            await drawer.GetByLabel("Name").FillAsync("Quality HQ");
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await drawer.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            await page.GetByRole(AriaRole.Row, new() { Name = "Quality HQ 50 68% Poor" }).WaitForAsync(new() { Timeout = 20_000 });
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Add as an office: 203.0.113.0/24" })).ToHaveCountAsync(0);
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"network overview {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-network-overview.png"), FullPage = true });
            await page.GetByRole(AriaRole.Button, new() { Name = "Quality HQ" }).ClickAsync();
            var pane = page.GetByRole(AriaRole.Dialog, new() { Name = "Quality HQ" });
            await pane.GetByText("50 calls and meetings joined, 16 with a poor connection.").WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"office pane {width}x{height}");
        }
        finally
        {
            fx.Chat.ExperienceByNetwork.TryRemove(Infrastructure.BlueAdminFixture.TenantA, out _);
            var csrf = (await page.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            await page.APIRequest.PutAsync(fx.BaseUrl + "/api/health/network/locations",
                new() { DataObject = new { locations = Array.Empty<object>() }, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-292: adds an office with its subnets, then imports another from a CSV file.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_office_locations_and_imports_them_from_a_file(int width, int height)
    {
        var tag = "Office" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/health/network?tab=locations");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add location" }).ClickAsync();
            var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Add location" });
            await drawer.GetByLabel("Name").FillAsync(tag + " HQ");
            await drawer.GetByLabel("City").FillAsync("Hanoi");
            var subnets = drawer.GetByRole(AriaRole.Combobox, new() { Name = "Subnets" });
            await subnets.FillAsync("10.77.0.0/16");
            await subnets.PressAsync("Enter");
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            var table = page.GetByRole(AriaRole.Region, new() { Name = "Locations" });
            await table.GetByText(tag + " HQ").WaitForAsync(new() { Timeout = 20_000 });
            await table.GetByText("10.77.0.0/16").WaitForAsync();

            await page.Locator(".ba-commands input[type=file]").SetInputFilesAsync(new FilePayload
            {
                Name = "locations.csv", MimeType = "text/csv",
                Buffer = System.Text.Encoding.UTF8.GetBytes($"name,city,subnets{'\n'}{tag} Branch,Saigon,10.78.0.0/16;10.79.0.0/16{'\n'}"),
            });
            await table.GetByText(tag + " Branch").WaitForAsync(new() { Timeout = 20_000 });
            await table.GetByText("10.79.0.0/16").WaitForAsync();
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"network locations {width}x{height}");
        }
        finally
        {
            var csrf = (await page.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            await page.APIRequest.PutAsync(fx.BaseUrl + "/api/health/network/locations",
                new() { DataObject = new { locations = Array.Empty<object>() }, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-282, M-284, M-285: shows the message ID column, finds a post by it and answers "Was this helpful?".</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Finds_a_message_by_its_ID_and_says_it_helped(int width, int height)
    {
        var op = await fx.SignInAsync(fx.Operator);
        var title = "Helped " + Guid.NewGuid().ToString("N")[..6];
        string id;
        try
        {
            var csrf = (await op.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var created = await op.APIRequest.PostAsync(fx.BaseUrl + "/api/operator/posts", new()
            {
                DataObject = new { title = new Dictionary<string, string> { ["en"] = title }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "StayInformed", tags = new[] { "FEATURE_UPDATE" } },
                Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf },
            });
            created.Ok.Should().BeTrue(await created.TextAsync());
            id = System.Text.Json.JsonDocument.Parse(await created.TextAsync()).RootElement.GetProperty("id").GetString()!;
        }
        finally
        {
            await op.Context.CloseAsync();
        }
        var code = "MC" + Guid.Parse(id).ToString("N")[..8].ToUpperInvariant();
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/messages");
            var search = page.GetByPlaceholder("Search messages");
            await search.WaitForAsync(new() { Timeout = 20_000 });
            await search.FillAsync(code);
            await search.PressAsync("Enter");
            var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = title });
            await row.GetByText(code).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Choose columns" }).ClickAsync();
            await page.GetByRole(AriaRole.Checkbox, new() { Name = "Tags" }).CheckAsync();
            await row.GetByText("Feature update").WaitForAsync(new() { Timeout = 10_000 });
            await page.Keyboard.PressAsync("Escape");
            await row.GetByRole(AriaRole.Button, new() { Name = title, Exact = true }).ClickAsync();
            var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = title });
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Yes" }).ClickAsync();
            await drawer.Locator("[aria-pressed='true']").GetByText("Yes").WaitForAsync(new() { Timeout = 20_000 });
            await drawer.GetByRole(AriaRole.Button, new() { Name = "No", Exact = true }).ClickAsync();
            await drawer.GetByRole(AriaRole.Checkbox, new() { Name = "This change isn't relevant to my organization" }).CheckAsync(new() { Timeout = 20_000 });
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Send feedback" }).ClickAsync();
            await page.WaitForFunctionAsync("id => fetch('/api/messages/' + id).then(r => r.json()).then(p => p.notRelevant)", id, new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"message helpful {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-message-feedback.png") });
            await page.GotoAsync(fx.BaseUrl + "/messages");
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Timing of change" }).ClickAsync(new() { Timeout = 20_000 });
            await page.Locator(".ant-select-dropdown:visible .ant-select-item-option-content").GetByText("Choose dates").ClickAsync();
            await page.Locator(".ant-picker-range").WaitForAsync(new() { Timeout = 10_000 });
            await page.WaitForTimeoutAsync(400);
            await AssertAccessibleAsync(page, $"message filters {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-message-filters.png") });
        }
        finally
        {
            await page.EvaluateAsync("() => localStorage.removeItem('ba-message-columns')");
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-279…M-285: rollout status and sorting, the reading pane's commands, preferences; origin and range on Service health.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Reads_posts_one_after_another_and_sees_issues_to_act_on(int width, int height)
    {
        var tag = "Pane " + Guid.NewGuid().ToString("N")[..6];
        var op = await fx.SignInAsync(fx.Operator, width, height);
        string? incident = null;
        try
        {
            var csrf = (await op.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            async Task<string> Send(string path, object body)
            {
                var r = await op.APIRequest.PostAsync(fx.BaseUrl + path, new() { DataObject = body, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
                r.Ok.Should().BeTrue(await r.TextAsync());
                return System.Text.Json.JsonDocument.Parse(await r.TextAsync()).RootElement.GetProperty("id").GetString()!;
            }
            static Dictionary<string, string> En(string text) => new() { ["en"] = text };
            foreach (var s in new[] { "alpha", "beta" })
                await Send("/api/operator/posts", new { title = En($"{tag} {s}"), body = En("Body"), category = "PlanForChange", services = new[] { "MAIL" }, tags = new[] { "NEW_FEATURE" }, rolloutStartAt = DateTimeOffset.UtcNow.AddDays(-1), rolloutEndAt = DateTimeOffset.UtcNow.AddDays(6) });
            incident = await Send("/api/operator/incidents", new { service = "MAIL", classification = "Advisory", origin = "Organization", status = "Investigating", title = En($"{tag} connector"), impact = En("Your connector refuses mail."), affectedTenants = new[] { Infrastructure.BlueAdminFixture.TenantA } });

            var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
            try
            {
                await page.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"], new() { Origin = fx.BaseUrl });
                await page.GotoAsync(fx.BaseUrl + "/messages");
                var search = page.GetByPlaceholder("Search messages");
                await search.FillAsync(tag, new() { Timeout = 20_000 });
                await search.PressAsync("Enter");
                await page.GetByRole(AriaRole.Row).Filter(new() { HasText = tag + " alpha" }).GetByText("Rolling out").WaitForAsync(new() { Timeout = 20_000 });
                await page.GetByRole(AriaRole.Columnheader, new() { Name = "Title" }).ClickAsync();
                await page.WaitForFunctionAsync("t => { const r = [...document.querySelectorAll('.ant-table-tbody tr')].map(x => x.innerText).filter(x => x.includes(t)); return r.length === 2 && r[0].includes('alpha'); }", tag, new() { Timeout = 20_000 });
                await page.Mouse.MoveAsync(0, 0);
                await AssertAccessibleAsync(page, $"messages sorted {width}x{height}");
                await page.GetByRole(AriaRole.Button, new() { Name = tag + " alpha", Exact = true }).ClickAsync();
                var first = page.GetByRole(AriaRole.Dialog, new() { Name = tag + " alpha" });
                await first.GetByRole(AriaRole.Button, new() { Name = "Copy link" }).ClickAsync(new() { Timeout = 20_000 });
                await page.GetByText("Link copied").WaitForAsync(new() { Timeout = 20_000 });
                (await page.EvaluateAsync<string>("() => navigator.clipboard.readText()")).Should().Be(page.Url);
                await first.GetByRole(AriaRole.Button, new() { Name = "Next message" }).ClickAsync();
                var second = page.GetByRole(AriaRole.Dialog, new() { Name = tag + " beta" });
                await second.GetByText("New feature").WaitForAsync(new() { Timeout = 20_000 });
                await second.GetByText("Active users in the last 30 days").WaitForAsync(new() { Timeout = 20_000 });
                await AssertAccessibleAsync(page, $"message pane {width}x{height}");
                if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-message-pane.png") });
                await second.GetByRole(AriaRole.Button, new() { Name = "Mark as unread" }).ClickAsync();
                await second.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
                await page.Locator(".ba-unread", new() { HasText = tag + " beta" }).WaitForAsync(new() { Timeout = 20_000 });
                await page.GetByRole(AriaRole.Button, new() { Name = "Preferences" }).ClickAsync();
                await page.GetByRole(AriaRole.Switch, new() { Name = "Email me about each major update" }).WaitForAsync(new() { Timeout = 20_000 });
                await AssertAccessibleAsync(page, $"message preferences {width}x{height}");

                await page.GotoAsync(fx.BaseUrl + "/health");
                await page.GetByRole(AriaRole.Heading, new() { Name = "Issues for your organization to act on" }).WaitForAsync(new() { Timeout = 20_000 });
                await page.GetByRole(AriaRole.Button, new() { Name = tag + " connector" }).ClickAsync();
                await page.GetByText("Found in your environment").WaitForAsync(new() { Timeout = 20_000 });
                await AssertAccessibleAsync(page, $"incident origin {width}x{height}");
                if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-incident-origin.png") });
                await page.GotoAsync(fx.BaseUrl + "/health");
                await page.GetByText("Issue history").ClickAsync(new() { Timeout = 20_000 });
                await page.GetByText("Last 7 days").ClickAsync();
                await AssertAccessibleAsync(page, $"issue history {width}x{height}");
            }
            finally
            {
                await page.Context.CloseAsync();
            }
            await Send($"/api/operator/incidents/{incident}/updates", new { status = "FalsePositive", text = En("No problem.") });
        }
        finally
        {
            await op.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-018: "Give feedback" at the foot of a page; the operators read it on their own page.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Gives_feedback_from_any_page_and_operators_read_it(int width, int height)
    {
        var text = "Footer feedback " + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/groups");
            await page.GetByRole(AriaRole.Button, new() { Name = "Give feedback" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Give feedback about the admin center" });
            await dialog.GetByLabel("Your feedback").FillAsync(text);
            await dialog.GetByRole(AriaRole.Radio).Nth(3).ClickAsync();
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"give feedback {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
            await page.GetByText("Thanks for your feedback").WaitForAsync(new() { Timeout = 20_000 });
        }
        finally
        {
            await page.Context.CloseAsync();
        }
        var op = await fx.SignInAsync(fx.Operator, width, height);
        try
        {
            await op.GotoAsync(fx.BaseUrl + "/operator/feedback");
            var row = op.GetByRole(AriaRole.Row).Filter(new() { HasText = text });
            await row.GetByText("/groups").WaitForAsync(new() { Timeout = 20_000 });
            await op.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(op, $"admin feedback list {width}x{height}");
        }
        finally
        {
            await op.Context.CloseAsync();
        }
    }

    /// <summary>A-100: operators open an incident in its panel, add the update that resolves it, and delete a post from the post's panel.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Operator_resolves_an_incident_and_deletes_a_post_from_their_panels(int width, int height)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.Operator, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/operator/incidents");
            await page.GetByRole(AriaRole.Button, new() { Name = "New incident" }).ClickAsync();
            var create = page.GetByRole(AriaRole.Dialog, new() { Name = "New incident" });
            await create.GetByLabel("Title (English)").FillAsync("Slow mail " + tag);
            await create.GetByLabel("User impact (English)").FillAsync("Mail arrives late");
            await create.GetByRole(AriaRole.Button, new() { Name = "Publish" }).ClickAsync();
            // Every organization sees it: publishing asks first.
            await page.GetByRole(AriaRole.Dialog, new() { Name = $"Publish “Slow mail {tag}”?" }).GetByRole(AriaRole.Button, new() { Name = "Publish" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Slow mail " + tag }).ClickAsync(new() { Timeout = 20_000 });
            var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Slow mail " + tag }).First;
            await panel.GetByText("Mail arrives late").First.WaitForAsync();
            await AssertAccessibleAsync(page, $"operator incident panel {width}x{height}");
            await panel.GetByRole(AriaRole.Button, new() { Name = "Add update" }).ClickAsync();
            var update = page.GetByRole(AriaRole.Dialog).Filter(new() { Has = page.GetByLabel("Update (English)") });
            await update.GetByRole(AriaRole.Combobox, new() { Name = "Status" }).ClickAsync();
            await page.Locator(".ant-select-item-option-content").GetByText("Resolved", new() { Exact = true }).ClickAsync();
            await update.GetByLabel("Update (English)").FillAsync("Fixed " + tag);
            await update.GetByRole(AriaRole.Button, new() { Name = "Publish" }).ClickAsync();
            await panel.GetByText("Fixed " + tag).WaitForAsync(new() { Timeout = 20_000 });
            (await panel.GetByRole(AriaRole.Button, new() { Name = "Add update" }).CountAsync()).Should().Be(0, "a resolved incident takes no more updates here");
            await panel.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Slow mail " + tag }).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            await page.GetByText("History (30 days)").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Slow mail " + tag }).WaitForAsync();

            await page.GotoAsync(fx.BaseUrl + "/operator/posts");
            await page.GetByRole(AriaRole.Button, new() { Name = "New post" }).ClickAsync();
            var post = page.GetByRole(AriaRole.Dialog, new() { Name = "New post" });
            await post.GetByLabel("Title (English)").FillAsync("Old news " + tag);
            await post.GetByLabel("Body (English)").FillAsync("Body");
            await post.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Old news " + tag }).ClickAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Dialog, new() { Name = "Edit post" }).GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
            await page.Locator(".ant-modal-confirm").GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Old news " + tag }).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>A-071: the message center filters by relevance and by timing of change.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Filters_the_message_center_by_relevance_and_timing(int width, int height)
    {
        var op = await fx.SignInAsync(fx.Operator);
        var title = "Timing " + Guid.NewGuid().ToString("N")[..6];
        try
        {
            var csrf = (await op.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var created = await op.APIRequest.PostAsync(fx.BaseUrl + "/api/operator/posts", new()
            {
                DataObject = new { title = new Dictionary<string, string> { ["en"] = title }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "PlanForChange", services = new[] { "ID" }, actBy = DateTimeOffset.UtcNow.AddDays(5) },
                Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf },
            });
            created.Ok.Should().BeTrue(await created.TextAsync());
        }
        finally
        {
            await op.Context.CloseAsync();
        }
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/messages");
            var post = page.GetByText(title);
            await post.WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Timing of change" }).ClickAsync();
            await page.Locator(".ant-select-item-option-content").GetByText("No action date", new() { Exact = true }).ClickAsync();
            await post.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Timing of change" }).ClickAsync();
            await page.Locator(".ant-select-item-option-content").GetByText("Act within 30 days", new() { Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Relevance" }).ClickAsync();
            await page.Locator(".ant-select-item-option-content").GetByText("High: a service you have, action needed", new() { Exact = true }).ClickAsync();
            await post.WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"message center filters {width}x{height}");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>A-051: the setup guide filters by progress, searches, and keeps the admin's favorite steps across sign-ins.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Marks_a_setup_step_as_favorite_and_filters_the_guide(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/setup");
            var stars = page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Favorite: ") });
            await stars.First.WaitForAsync(new() { Timeout = 20_000 });
            var steps = await stars.CountAsync();
            var name = (await stars.Nth(1).GetAttributeAsync("aria-label"))!;
            // docs/11 M-245, M-244: the MFA step is listed and the whole guide exports to CSV.
            await page.GetByText("Turn on multifactor authentication", new() { Exact = true }).WaitForAsync();
            var download = await page.RunAndWaitForDownloadAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "Export progress" }).ClickAsync());
            download.SuggestedFilename.Should().Be("setup-progress.csv");
            var bytes = await File.ReadAllBytesAsync((await download.PathAsync())!);
            bytes.Take(3).Should().Equal([(byte)0xEF, (byte)0xBB, (byte)0xBF], "a BOM so spreadsheet apps read accents");
            var csv = System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            csv.Should().StartWith("Step,Status,Details\r\n").And.Contain("Turn on multifactor authentication,To do,");
            csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length.Should().Be(steps + 1, "one row per step plus the header");
            await page.Locator(".ant-segmented-item-label").GetByText("Favorites", new() { Exact = true }).ClickAsync();
            await page.GetByText("No favorites yet.", new() { Exact = false }).WaitForAsync();
            await page.Locator(".ant-segmented-item-label").GetByText("All", new() { Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = name }).ClickAsync();
            await page.Locator($"[aria-label='{name}'][aria-pressed='true']").WaitForAsync(new() { Timeout = 20_000 });
            await page.ReloadAsync();
            await page.Locator($"[aria-label='{name}'][aria-pressed='true']").WaitForAsync(new() { Timeout = 20_000 });
            await page.Locator(".ant-segmented-item-label").GetByText("Favorites", new() { Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = name }).WaitForAsync();
            (await stars.CountAsync()).Should().Be(1, "only the favorite step is shown");
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"setup favorites {width}x{height}");
            await page.Locator(".ant-segmented-item-label").GetByText("All", new() { Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Searchbox, new() { Name = "Search setup steps" }).FillAsync("zzz no such step");
            await page.GetByText("No step matches.").WaitForAsync();
            await page.GetByRole(AriaRole.Searchbox, new() { Name = "Search setup steps" }).FillAsync("");
            var todo = 0;
            await page.Locator(".ant-segmented-item-label").GetByText("To do", new() { Exact = true }).ClickAsync();
            todo = await stars.CountAsync();
            await page.Locator(".ant-segmented-item-label").GetByText("Done", new() { Exact = true }).ClickAsync();
            (todo + await stars.CountAsync()).Should().Be(steps, "each step is either to do or done");
        }
        finally
        {
            var csrf = (await page.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var me = (await (await page.APIRequest.GetAsync(fx.BaseUrl + "/api/me")).JsonAsync())!.Value.GetProperty("prefs");
            var prefs = System.Text.Json.Nodes.JsonNode.Parse(me.GetRawText())!.AsObject();
            prefs["favoriteSetupSteps"] = new System.Text.Json.Nodes.JsonArray();
            await page.APIRequest.PutAsync(fx.BaseUrl + "/api/me/prefs", new() { DataObject = prefs, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            await page.Context.CloseAsync();
        }
    }

    /// <summary>A-040: Your products filters by status (each SKU under exactly one) and exports to CSV.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Filters_products_by_status_and_exports_them(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/billing");
            var rows = page.Locator(".ant-table-row");
            await rows.First.WaitForAsync(new() { Timeout = 20_000 });
            var all = await rows.CountAsync();
            (await page.GetByRole(AriaRole.Link, new() { Name = "Export products" }).GetAttributeAsync("href")).Should().Be("/api/billing/licenses/export");
            // M-154: the people who hold a product's license.
            (await page.GetByRole(AriaRole.Link, new() { Name = "Export users of BlueMail (mail.standard)" }).GetAttributeAsync("href")).Should().StartWith("/api/users/export?view=licensed&sku=mail.standard");
            var filter = page.GetByRole(AriaRole.Combobox, new() { Name = "Filter by status" });
            var sum = 0;
            foreach (var status in new[] { "Active", "Trial", "Ending soon", "Suspended or expired", "Not bought", "Status not available" })
            {
                await filter.ClickAsync();
                await page.Locator(".ant-select-item-option-content").GetByText(status, new() { Exact = true }).ClickAsync();
                await page.Locator(".ant-select-dropdown").WaitForAsync(new() { State = WaitForSelectorState.Hidden });
                sum += await rows.CountAsync();
            }
            sum.Should().Be(all, "every product line has exactly one status");
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"products filtered {width}x{height}");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Turns_on_license_auto_claim_for_a_product()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/billing/licenses");
            await page.Locator(".ant-segmented-item-label", new() { HasText = "Auto-claim policy" }).ClickAsync(new() { Timeout = 20_000 });
            var toggle = page.GetByRole(AriaRole.Switch, new() { Name = "Give licenses automatically" });
            await toggle.WaitForAsync(new() { Timeout = 20_000 });
            await toggle.ClickAsync();
            var skus = page.GetByRole(AriaRole.Combobox, new() { Name = "Licenses to give (one per product)" });
            await skus.ClickAsync();
            await skus.PressSequentiallyAsync("chat.standard");
            await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(@"chat\.standard") }).WaitForAsync(new() { State = WaitForSelectorState.Attached });
            await skus.PressAsync("Enter");
            await skus.PressAsync("Escape");
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, "auto-claim");
            await page.Locator(".ant-card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Auto-claim policy" }) })
                .GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await page.GetByText("Saved").First.WaitForAsync(new() { Timeout = 20_000 });
            var policy = fx.BlueId.Policies[Infrastructure.BlueAdminFixture.TenantA + "/license-auto-claim"];
            policy["enabled"]!.GetValue<bool>().Should().BeTrue();
            policy["rules"]!.AsArray().Select(r => r!["sku"]!.GetValue<string>()).Should().Equal("chat.standard");
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(Infrastructure.BlueAdminFixture.TenantA + "/license-auto-claim", out _);
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-166: Assign on a licence line gives it to people and groups at once; M-162: Reactivate opens a renewal for a lapsed one.</summary>
    [Fact]
    public async Task Assigns_a_license_from_its_line_and_reactivates_a_lapsed_subscription()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var tenant = data.Tenants[Infrastructure.BlueAdminFixture.TenantA];
        var person = data.AddUser(Infrastructure.BlueAdminFixture.TenantA, $"lic{tag}@acme.test", $"Licence {tag}");
        var group = data.AddGroup(Infrastructure.BlueAdminFixture.TenantA, $"Licence group {tag}");
        tenant.SubscriptionStatus["chat.standard"] = "SUSPENDED";
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/billing/licenses");
            var mailRow = page.Locator(".ant-table-row").Filter(new() { HasText = "mail.standard" });
            await mailRow.GetByRole(AriaRole.Button, new() { Name = "Assign", Exact = true }).ClickAsync(new() { Timeout = 20_000 });
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Assign mail.standard" });
            var people = dialog.GetByRole(AriaRole.Combobox, new() { Name = "People" });
            await people.ClickAsync();
            await people.PressSequentiallyAsync("lic" + tag);
            await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(tag) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
            await people.PressAsync("Enter");
            await people.PressAsync("Tab");
            var groups = dialog.GetByRole(AriaRole.Combobox, new() { Name = "Groups" });
            await groups.ClickAsync();
            await groups.PressSequentiallyAsync("Licence group " + tag);
            await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex("Licence group " + tag) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
            await groups.PressAsync("Enter");
            await groups.PressAsync("Escape");
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, "assign licence");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Assign", Exact = true }).ClickAsync();
            await page.GetByText("Assigned to 1 group.").WaitForAsync(new() { Timeout = 20_000 });
            for (var i = 0; i < 40 && !person.Licenses.Contains("mail.standard"); i++) await Task.Delay(250);
            person.Licenses.Should().Contain("mail.standard");
            group.Licenses.Should().Contain("mail.standard");
            await page.GetByRole(AriaRole.Button, new() { Name = "Close" }).Last.ClickAsync();

            var chatRow = page.Locator(".ant-table-row").Filter(new() { HasText = "chat.standard" });
            await chatRow.GetByRole(AriaRole.Button, new() { Name = "Reactivate" }).ClickAsync(new() { Timeout = 20_000 });
            var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Reactivate" });
            await drawer.GetByText("Renew", new() { Exact = true }).WaitForAsync(new() { Timeout = 10_000 });
            (await drawer.GetByLabel("Seats", new() { Exact = true }).InputValueAsync()).Should().Be("10");
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Send request" }).ClickAsync();
            await drawer.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
        }
        finally
        {
            tenant.SubscriptionStatus.TryRemove("chat.standard", out _);
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-301: the security workspace shows BlueID's MFA coverage, failed sign-ins and the security policy changes made here.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_and_removes_an_extra_address_of_a_shared_mailbox(int width, int height)
    {
        // docs/11 M-079, M-124.
        var tag = "box" + Guid.NewGuid().ToString("N")[..6];
        var box = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Box " + tag);
        box.AccountType = "RESOURCE";
        box.ResourceKind = "SHARED_MAILBOX";
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users/" + box.Id);
            await page.GetByRole(AriaRole.Button, new() { Name = "Manage email addresses" }).ClickAsync(new() { Timeout = 20_000 });
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Email addresses of Box " + tag });
            await dialog.GetByLabel("New address", new() { Exact = true }).FillAsync(tag + ".sales");
            await AssertAccessibleAsync(page, $"email addresses {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Add address" }).ClickAsync();
            var remove = dialog.GetByRole(AriaRole.Button, new() { Name = $"Remove {tag}.sales@acme.test" });
            await remove.WaitForAsync(new() { Timeout = 20_000 });
            box.Aliases.Should().Equal(tag + ".sales@acme.test");
            await remove.ClickAsync();
            await page.GetByRole(AriaRole.Dialog, new() { Name = $"Remove {tag}.sales@acme.test?" }).GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
            await remove.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            box.Aliases.Should().BeEmpty();
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task A_unit_admin_sees_and_edits_only_the_people_of_the_unit(int width, int height)
    {
        // docs/11 M-146.
        var tag = "unit" + Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var unit = new Fakes.FakeOrgUnit { TenantId = Infrastructure.BlueAdminFixture.TenantA, Name = "Sales " + tag };
        data.OrgUnits[unit.Id] = unit;
        var admin = data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "a@acme.test", "Admin " + tag);
        admin.ScopedAdminRoles.Add(("USER_ADMIN", unit.Id));
        var person = data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "p@acme.test", "Person " + tag);
        person.OrgUnitId = unit.Id;
        var page = await fx.SignInAsync(admin, width, height);
        try
        {
            await PageWaits.UrlAsync(page, new Regex("/users$"));
            await page.GetByText("Your admin role covers only the people of: Sales " + tag).WaitForAsync(new() { Timeout = 20_000 });
            var row = page.GetByRole(AriaRole.Button, new() { Name = "Person " + tag });
            await row.WaitForAsync(new() { Timeout = 20_000 });
            (await page.GetByRole(AriaRole.Row).CountAsync()).Should().Be(2, "the header and the one person of the unit");
            await AssertAccessibleAsync(page, $"unit admin users {width}x{height}");

            // Adding someone: only to the unit, without licenses or roles.
            await page.GetByRole(AriaRole.Button, new() { Name = "Add a user" }).ClickAsync();
            var wizard = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a user" });
            await wizard.GetByLabel("Display name").FillAsync("New " + tag);
            await wizard.GetByRole(AriaRole.Textbox, new() { Name = "User name" }).FillAsync(tag + "n");
            await wizard.GetByText("Sales " + tag).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"unit admin add user {width}x{height}");
            await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
            await wizard.GetByLabel("Job title").FillAsync("Seller");
            await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
            await AssertAccessibleAsync(page, $"unit admin add user review {width}x{height}");
            await wizard.GetByRole(AriaRole.Button, new() { Name = "Finish adding" }).ClickAsync();
            await wizard.GetByText($"New {tag} was added").WaitForAsync(new() { Timeout = 20_000 });
            var added = data.Users.Values.Single(u => u.Upn == tag + "n@acme.test");
            (added.OrgUnitId, added.JobTitle).Should().Be((unit.Id, "Seller"));
            await wizard.Locator(".ant-result-extra").GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
            await row.ClickAsync();
            var manage = page.GetByRole(AriaRole.Dialog, new() { Name = "Person " + tag }).GetByRole(AriaRole.Button, new() { Name = "Manage contact information" });
            await manage.WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"unit admin person {width}x{height}");
            await manage.ClickAsync();
            var title = page.GetByRole(AriaRole.Dialog, new() { Name = "Manage contact information" }).GetByLabel("Job title", new() { Exact = true });
            await title.FillAsync("Lead");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            for (var i = 0; i < 40 && person.JobTitle != "Lead"; i++) await Task.Delay(250);
            person.JobTitle.Should().Be("Lead");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task A_unit_groups_admin_adds_a_group_to_their_unit(int width, int height)
    {
        // docs/11 M-144 (BlueID contract 1.48).
        var tag = "ug" + Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var unit = new Fakes.FakeOrgUnit { TenantId = Infrastructure.BlueAdminFixture.TenantA, Name = "Sales " + tag };
        data.OrgUnits[unit.Id] = unit;
        var admin = data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "a@acme.test", "Admin " + tag);
        admin.ScopedAdminRoles.Add(("GROUPS_ADMIN", unit.Id));
        data.AddGroup(Infrastructure.BlueAdminFixture.TenantA, tag + " elsewhere", "SECURITY", "ASSIGNED");
        var page = await fx.SignInAsync(admin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/groups");
            await page.GetByText("Your admin role covers only the groups of: Sales " + tag).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Add a group" }).ClickAsync();
            var wizard = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a group" });
            await wizard.GetByLabel("Group name").FillAsync(tag + " team");
            await wizard.GetByLabel("Administrative unit").ClickAsync();
            await page.Locator(".ant-select-item-option").Filter(new() { HasText = "Sales " + tag }).ClickAsync();
            await AssertAccessibleAsync(page, $"unit admin add group {width}x{height}");
            for (var i = 0; i < 4; i++) await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
            await wizard.GetByText("Sales " + tag).WaitForAsync(new() { Timeout = 20_000 });
            await wizard.Locator("button.ant-btn-primary").Last.ClickAsync();
            var panel = page.GetByRole(AriaRole.Dialog, new() { Name = tag + " team" });
            await panel.GetByText("Sales " + tag).WaitForAsync(new() { Timeout = 20_000 });
            (await panel.GetByRole(AriaRole.Tab).CountAsync()).Should().Be(2, "licenses are given for the whole organization");
            await AssertAccessibleAsync(page, $"unit admin group {width}x{height}");
            data.Groups.Values.Single(g => g.DisplayName == tag + " team").OrgUnitId.Should().Be(unit.Id);
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Turns_apps_of_a_license_off_for_a_person_and_adds_a_platform_domain(int width, int height)
    {
        // docs/11 M-084 (BlueID contract 1.54) and M-195 (1.55).
        var tag = Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var tenant = data.Tenants[Infrastructure.BlueAdminFixture.TenantA];
        var before = tenant.Domains.ToList();
        var person = data.AddUser(Infrastructure.BlueAdminFixture.TenantA, $"apps{tag}@acme.test", "Apps " + tag);
        person.Licenses.Add("mail.standard");
        tenant.ServicePlans["mail.standard"] = [("mail.webmail", "Webmail"), ("mail.sync", "Phone sync")];
        data.PlatformSuffix = "blue.example";
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        async Task ShotAsync(string name)
        {
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-{name}.png") });
        }

        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users/" + person.Id);
            if (width > 600)
            {
                await page.GetByRole(AriaRole.Tab, new() { Name = "Licenses and apps" }).ClickAsync(new() { Timeout = 20_000 });
            }
            else
            {
                // Tabs that do not fit are a select.
                var view = page.GetByRole(AriaRole.Dialog).Locator(".ba-view-select");
                await view.ClickAsync(new() { Timeout = 20_000 });
                await page.Locator(".ant-select-item-option", new() { HasText = "Licenses and apps" }).ClickAsync();
            }

            var sync = page.GetByRole(AriaRole.Checkbox, new() { Name = "Phone sync" });
            await sync.WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("2 of 2 apps on").WaitForAsync();
            await AssertAccessibleAsync(page, $"apps of a license {width}x{height}");
            await sync.ClickAsync();
            await page.GetByText("1 of 2 apps on").WaitForAsync(new() { Timeout = 20_000 });
            person.DisabledPlans["mail.standard"].Should().Equal("mail.sync");
            await ShotAsync("license-apps");

            await page.GotoAsync(fx.BaseUrl + "/setup/domains");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add a platform domain" }).ClickAsync(new() { Timeout = 20_000 });
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a platform domain" });
            await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Name" }).FillAsync("acme" + tag);
            await AssertAccessibleAsync(page, $"add a platform domain {width}x{height}");
            await ShotAsync("platform-domain");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
            var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = $"acme{tag}.blue.example" });
            await row.GetByText("Fallback").WaitForAsync(new() { Timeout = 20_000 });
            await row.GetByRole(AriaRole.Button).ClickAsync();
            await page.GetByText("Your organization always keeps it").WaitForAsync(new() { Timeout = 20_000 });
            (await page.GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).CountAsync()).Should().Be(0, "the fallback cannot be removed");
            await AssertAccessibleAsync(page, $"fallback domain {width}x{height}");
            await ShotAsync("fallback-domain");
        }
        finally
        {
            tenant.ServicePlans.Clear();
            data.PlatformSuffix = null;
            tenant.PlatformDomains.Clear();
            tenant.FallbackDomain = null;
            tenant.Domains.Clear();
            tenant.Domains.AddRange(before);
            data.Users.TryRemove(person.Id, out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Shows_the_planned_changes_of_a_subscription(int width, int height)
    {
        // docs/11 M-163 (BlueID contract 1.50).
        var tenant = fx.BlueId.Data.Tenants[Infrastructure.BlueAdminFixture.TenantA];
        var end = new DateTimeOffset(2027, 6, 30, 5, 0, 0, TimeSpan.Zero);
        tenant.ScheduledChanges["mail.standard"] =
        [
            new { id = "1", kind = "SEATS", effectiveAt = end.AddMonths(-3), seats = 50, toSku = (string?)null, status = "PENDING", failureCode = (string?)null },
            new { id = "2", kind = "SKU", effectiveAt = end.AddMonths(-2), seats = (int?)null, toSku = "mail.premium", status = "FAILED", failureCode = "subscription_exists" },
            new { id = "3", kind = "PRICE", effectiveAt = end.AddMonths(-1), seats = (int?)null, toSku = (string?)null, status = "PENDING", failureCode = (string?)null },
            new { id = (string?)null, kind = "END", effectiveAt = end, seats = (int?)null, toSku = (string?)null, status = "PENDING", failureCode = (string?)null },
        ];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/billing");
            var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "mail.standard" });
            await row.GetByText("Scheduled changes").WaitForAsync(new() { Timeout = 20_000 });
            (await row.GetByText(": 50 seats").CountAsync()).Should().Be(1);
            (await row.GetByText("The organization already has that subscription.").CountAsync()).Should().Be(1);
            (await row.GetByText("change planned").CountAsync()).Should().Be(1, "a kind this version does not know still shows its date");
            (await row.GetByText("Jun 30, 2027").CountAsync()).Should().Be(0, "the end is the subscription's own date");
            await AssertAccessibleAsync(page, $"scheduled changes {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-scheduled-changes.png") });
        }
        finally
        {
            tenant.ScheduledChanges.Clear();
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_a_theme_for_a_group(int width, int height)
    {
        // docs/11 M-237 (BlueID contract 1.51).
        var tag = "th" + Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var tenant = data.Tenants[Infrastructure.BlueAdminFixture.TenantA];
        var group = data.AddGroup(Infrastructure.BlueAdminFixture.TenantA, tag + " sales", "SECURITY", "ASSIGNED");
        tenant.Themes.Clear();
        tenant.Themes.Add(new Fakes.FakeTheme { Name = tag + " first", AccentColor = "#0b4f2a", GroupIds = [group.Id] });
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/profile?setting=themes");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add a theme" }).ClickAsync(new() { Timeout = 20_000 });
            var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a theme" });
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await drawer.GetByText("Choose 1 to 20 groups.").WaitForAsync(new() { Timeout = 20_000 });
            await drawer.GetByLabel("Theme name").FillAsync(tag + " second");
            await drawer.Locator(".ant-color-picker-trigger").ClickAsync();
            await page.Locator(".ant-color-picker-hex-input input").FillAsync("ffd700");
            await drawer.GetByText("White text is hard to read on this color").WaitForAsync(new() { Timeout = 20_000 });
            await page.Locator(".ant-color-picker-hex-input input").FillAsync("7a1f3d");
            await drawer.GetByLabel("Theme name").ClickAsync();
            await drawer.GetByRole(AriaRole.Combobox, new() { Name = "Groups" }).FillAsync(tag);
            await page.Locator(".ant-select-item-option").Filter(new() { HasText = tag + " sales" }).ClickAsync();
            await drawer.GetByLabel("Theme name").ClickAsync();
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            var saved = page.GetByRole(AriaRole.Dialog, new() { Name = tag + " second" });
            await saved.GetByText("PNG, at most 256 KB").WaitForAsync(new() { Timeout = 20_000 });
            tenant.Themes.Single(x => x.Name == tag + " second").AccentColor.Should().Be("#7a1f3d");
            await saved.Locator("input[type=file]").Nth(1).SetInputFilesAsync(new FilePayload { Name = "dark.png", MimeType = "image/png", Buffer = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0] });
            await saved.GetByRole(AriaRole.Button, new() { Name = "Remove Logo for dark backgrounds" }).WaitForAsync(new() { Timeout = 20_000 });
            tenant.Themes.Single(x => x.Name == tag + " second").HasDarkLogo.Should().BeTrue();
            await AssertAccessibleAsync(page, $"theme {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-theme.png") });
            await saved.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
            var ordered = await page.RunAndWaitForResponseAsync(
                () => page.GetByRole(AriaRole.Button, new() { Name = $"Move {tag} second up" }).ClickAsync(), r => r.Url.EndsWith("/themes/order", StringComparison.Ordinal));
            ordered.Status.Should().Be(204);
            tenant.Themes[0].Name.Should().Be(tag + " second");
            await AssertAccessibleAsync(page, $"themes {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } list) await page.ScreenshotAsync(new() { Path = Path.Combine(list, $"{width}x{height}-themes.png") });
        }
        finally
        {
            tenant.Themes.Clear();
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Chooses_the_fields_of_the_profile_card(int width, int height)
    {
        // docs/11 M-224 (BlueID contract 1.52).
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/security?setting=profileCard");
            var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Profile card" });
            await drawer.GetByText("The card shows the usual fields.").WaitForAsync(new() { Timeout = 20_000 });
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Remove Office", Exact = true }).ClickAsync();
            await drawer.GetByRole(AriaRole.Combobox, new() { Name = "Add a field" }).ClickAsync();
            await page.Locator(".ant-select-item-option").Filter(new() { HasText = "Cost center" }).ClickAsync();
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Move Cost center up" }).ClickAsync();
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await page.GetByText("Saved in BlueID").First.WaitForAsync(new() { Timeout = 20_000 });
            await drawer.GetByText("The card shows the usual fields.").WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            var fields = fx.BlueId.Policies[Infrastructure.BlueAdminFixture.TenantA + "/profile-card"]["fields"]!.AsArray().Select(f => f!.GetValue<string>()).ToList();
            fields.Should().NotContain("office");
            fields[^2..].Should().Equal("extensions.costCenter", "mobilePhone");
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"profile card {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-profile-card.png") });
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Use the usual fields" }).ClickAsync();
            await drawer.GetByText("The card shows the usual fields.").WaitForAsync(new() { Timeout = 20_000 });
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(Infrastructure.BlueAdminFixture.TenantA + "/profile-card", out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Answers_a_license_request_and_lists_license_errors(int width, int height)
    {
        // docs/11 M-169, M-170.
        var tag = "lic" + Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var person = data.AddUser(Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Asker " + tag);
        person.Licenses.Add("drive.standard");
        var request = new Fakes.FakeLicenseRequest { UserId = person.Id, Sku = "mail.standard", Reason = "I answer customers " + tag };
        data.LicenseRequests[request.Id] = request;
        var tenant = data.Tenants[Infrastructure.BlueAdminFixture.TenantA];
        var seats = tenant.Seats["mail.standard"];
        tenant.Seats["mail.standard"] = 1000;
        tenant.SubscriptionStatus["drive.standard"] = "SUSPENDED";
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/billing/licenses?tab=requests");
            await page.GetByText("I answer customers " + tag).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"license requests {width}x{height}");
            await page.GetByRole(AriaRole.Button, new() { Name = $"Share the request of Asker {tag} for mail.standard" }).ClickAsync();
            var share = page.GetByRole(AriaRole.Dialog, new() { Name = $"Share the request of Asker {tag}" });
            await share.GetByRole(AriaRole.Combobox, new() { Name = "Email addresses" }).ClickAsync();
            await page.Keyboard.TypeAsync(tag + "@partner.example ");
            await AssertAccessibleAsync(page, $"share license request {width}x{height}");
            await share.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
            await page.GetByText("Request shared").WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = $"Approve mail.standard for Asker {tag}" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = $"Approve the request of Asker {tag}?" });
            await dialog.GetByLabel("Message to the person (optional)").FillAsync("Welcome");
            await AssertAccessibleAsync(page, $"approve license request {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
            await page.GetByText("I answer customers " + tag).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            (request.Status, request.DecisionMessage).Should().Be(("APPROVED", "Welcome"));
            person.Licenses.Should().Contain("mail.standard");

            // docs/11 M-170: the organization's own process instead.
            await page.GetByRole(AriaRole.Button, new() { Name = "Connect your request process" }).ClickAsync();
            var own = page.GetByRole(AriaRole.Dialog, new() { Name = "Use your request process" });
            await own.GetByRole(AriaRole.Checkbox).CheckAsync();
            await own.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await own.GetByText("Enter a message of at most 1000 characters.").WaitForAsync(new() { Timeout = 20_000 });
            await own.GetByLabel("Message").FillAsync("Ask the IT desk " + tag);
            await AssertAccessibleAsync(page, $"own request process {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-own-process.png") });
            await own.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await page.GetByText("You're using your own license request process").WaitForAsync(new() { Timeout = 20_000 });
            await own.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await AssertAccessibleAsync(page, $"own request process on {width}x{height}");
            await page.GetByRole(AriaRole.Button, new() { Name = "Change your request process" }).ClickAsync();
            await own.GetByRole(AriaRole.Checkbox).UncheckAsync();
            await own.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Connect your request process" }).WaitForAsync(new() { Timeout = 20_000 });

            await page.GotoAsync(fx.BaseUrl + "/billing/licenses?tab=errors");
            var row = page.GetByRole(AriaRole.Row, new() { NameRegex = new Regex("Asker " + tag) });
            await row.GetByText("The subscription is suspended. Reactivate it.").WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"license errors {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-license-errors.png") });
            tenant.SubscriptionStatus.TryRemove("drive.standard", out _);
            await page.GetByRole(AriaRole.Button, new() { Name = "Check again" }).ClickAsync();
            await row.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
        }
        finally
        {
            tenant.Seats["mail.standard"] = seats;
            tenant.SubscriptionStatus.TryRemove("drive.standard", out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Approves_a_support_session_before_the_operator_opens_it(int width, int height)
    {
        // docs/11 M-231 (BlueID contract 1.47): the switch, the operator's request, the approval, and the link that opens the session.
        var tag = "Lockbox " + Guid.NewGuid().ToString("N")[..6];
        var admin = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        IPage? desk = null;
        try
        {
            await admin.GotoAsync(fx.BaseUrl + "/settings/security?setting=supportAccess");
            var toggle = admin.GetByRole(AriaRole.Switch, new() { Name = "A global admin approves support sessions first" });
            await toggle.ClickAsync(new() { Timeout = 20_000 });
            await admin.GetByText("the session opens only after a global admin approves it", new() { Exact = false }).WaitForAsync(new() { Timeout = 20_000 });
            var csrf = (await admin.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var created = await admin.APIRequest.PostAsync(fx.BaseUrl + "/api/support/requests", new()
            {
                DataObject = new { title = tag, description = "Please look", service = "MAIL", severity = "C", contact = new { name = "Admin", email = "admin@acme.test", preferredLanguage = "en" } },
                Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf },
            });
            created.Status.Should().Be(201, await created.TextAsync());

            desk = await fx.SignInAsync(fx.Operator, width, height);
            await desk.GotoAsync(fx.BaseUrl + "/operator/support");
            await desk.GetByText(tag).First.ClickAsync(new() { Timeout = 20_000 });
            await desk.GetByLabel("User ID").FillAsync(fx.HelpdeskAdmin.Id);
            await desk.GetByLabel("Reason", new() { Exact = true }).FillAsync("Check the mailbox");
            await desk.GetByRole(AriaRole.Button, new() { Name = "Open support session" }).ClickAsync();
            await desk.GetByText("The organization approves support sessions first.", new() { Exact = false }).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(desk, $"support session waiting {width}x{height}");

            await admin.ReloadAsync();
            var row = admin.GetByRole(AriaRole.Row, new() { NameRegex = new Regex("Check the mailbox.*Approve") }).First;
            await row.WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(admin, $"support access {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await admin.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-support-access.png") });
            await row.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
            await admin.Locator(".ant-modal-confirm").GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
            await admin.GetByText("Session approved").WaitForAsync(new() { Timeout = 20_000 });

            await desk.ReloadAsync();
            var start = desk.GetByRole(AriaRole.Button, new() { Name = "Start session" });
            await start.ClickAsync(new() { Timeout = 20_000 });
            var go = desk.GetByRole(AriaRole.Link, new() { Name = "Go to the session" });
            await go.WaitForAsync(new() { Timeout = 20_000 });
            (await go.GetAttributeAsync("href")).Should().StartWith(fx.BlueId.Issuer + "support/");
            await AssertAccessibleAsync(desk, $"support session ready {width}x{height}");
        }
        finally
        {
            fx.BlueId.Data.SupportApproval.TryRemove(Infrastructure.BlueAdminFixture.TenantA, out _);
            fx.BlueId.Data.SupportRequests.Clear();
            await admin.Context.CloseAsync();
            if (desk is not null) await desk.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Nudges_support_and_follows_the_timeline(int width, int height)
    {
        // docs/11 M-188: the reason form, the status and the timeline, and the operator desk that answers.
        var tag = "Nudge " + Guid.NewGuid().ToString("N")[..6];
        var admin = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        IPage? desk = null;
        try
        {
            await admin.GotoAsync(fx.BaseUrl + "/support");
            var csrf = (await admin.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            var created = await admin.APIRequest.PostAsync(fx.BaseUrl + "/api/support/requests", new()
            {
                DataObject = new { title = tag, description = "Please look", service = "MAIL", severity = "C", contact = new { name = "Admin", email = "admin@acme.test", preferredLanguage = "en" } },
                Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf },
            });
            created.Status.Should().Be(201, await created.TextAsync());
            await admin.ReloadAsync();
            await admin.GetByRole(AriaRole.Button, new() { Name = tag }).ClickAsync(new() { Timeout = 20_000 });
            await admin.GetByRole(AriaRole.Button, new() { Name = "Nudge support" }).ClickAsync(new() { Timeout = 20_000 });
            var form = admin.GetByRole(AriaRole.Dialog, new() { Name = "Nudge support" });
            await form.GetByText("Something else").ClickAsync();
            await form.GetByRole(AriaRole.Button, new() { Name = "Send nudge" }).ClickAsync();
            await form.GetByText("Required", new() { Exact = false }).First.WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(admin, $"nudge form {width}x{height}");
            await form.GetByLabel("Details for support").FillAsync("The board meets at noon.");
            await form.Locator("input[type=file]").SetInputFilesAsync(new FilePayload { Name = "trace.txt", MimeType = "text/plain", Buffer = "trace"u8.ToArray() });
            await form.GetByText("trace.txt").WaitForAsync();
            await form.GetByRole(AriaRole.Button, new() { Name = "Send nudge" }).ClickAsync();
            await admin.GetByText("Number of nudges").WaitForAsync(new() { Timeout = 20_000 });

            desk = await fx.SignInAsync(fx.Operator, width, height);
            await desk.GotoAsync(fx.BaseUrl + "/operator/support");
            await desk.GetByRole(AriaRole.Switch, new() { Name = "Nudged" }).ClickAsync(new() { Timeout = 20_000 });
            await desk.GetByRole(AriaRole.Button, new() { Name = tag }).ClickAsync(new() { Timeout = 20_000 });
            await desk.GetByRole(AriaRole.Button, new() { Name = "Acknowledge nudge" }).ClickAsync(new() { Timeout = 20_000 });
            await desk.GetByRole(AriaRole.Button, new() { Name = "Mark nudge as actioned" }).WaitForAsync(new() { Timeout = 20_000 });
            await desk.GetByText("Nudge acknowledged").First.WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(desk, $"nudge desk {width}x{height}");
            await desk.GetByRole(AriaRole.Button, new() { Name = "Escalate to engineering" }).ClickAsync();
            var escalate = desk.GetByRole(AriaRole.Dialog, new() { Name = "Escalate to engineering" });
            await escalate.GetByLabel("Engineering reference").FillAsync("ENG-42");
            await escalate.GetByLabel("Note for the organization").FillAsync("Handed to the mail team.");
            await AssertAccessibleAsync(desk, $"escalate {width}x{height}");
            await escalate.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await desk.GetByRole(AriaRole.Button, new() { Name = "Update escalation" }).WaitForAsync(new() { Timeout = 20_000 });

            await admin.ReloadAsync();
            await admin.GetByRole(AriaRole.Button, new() { Name = "Nudge timeline" }).ClickAsync(new() { Timeout = 20_000 });
            await admin.GetByText("The board meets at noon.").WaitForAsync(new() { Timeout = 20_000 });
            await admin.Locator(".ant-timeline").GetByText("trace.txt").WaitForAsync(new() { Timeout = 20_000 });
            await admin.GetByRole(AriaRole.Button, new() { Name = "Escalation timeline" }).ClickAsync();
            await admin.GetByText("Handed to the mail team.").WaitForAsync(new() { Timeout = 20_000 });
            await admin.GetByText("ENG-42").WaitForAsync();
            await admin.GetByText(new Regex("^Acknowledged by ")).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(admin, $"nudge timeline {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await admin.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-nudge.png") });
        }
        finally
        {
            await admin.Context.CloseAsync();
            if (desk is not null) await desk.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Turns_notifications_on_and_off_for_this_device()
    {
        // docs/11 M-021. The browser's push service is not reached: subscribing is replaced; what sw.js does with a message is in web/src/__tests__/sw.test.ts.
        var page = await fx.SignInAsync(fx.GlobalAdmin, 375, 812);
        try
        {
            await page.Context.GrantPermissionsAsync(["notifications"], new() { Origin = fx.BaseUrl });
            await page.AddInitScriptAsync(@"(() => {
                let current = null;
                const b = (n, first) => { const a = new Uint8Array(n).fill(1); if (first) a.set(first); return a.buffer; };
                const point = Uint8Array.from(atob('BCVxsr7N/eNgVRqvHtD0zTZsEc6+VV+JvLexhqUzORcxaOzi6+AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4='), c => c.charCodeAt(0));
                PushManager.prototype.getSubscription = async () => current;
                PushManager.prototype.subscribe = async (o) => current = {
                    endpoint: 'https://fcm.googleapis.com/fcm/send/e2e-' + crypto.randomUUID(),
                    options: { applicationServerKey: o.applicationServerKey.buffer },
                    getKey: (k) => k === 'auth' ? b(16) : point.buffer,
                    unsubscribe: async () => { current = null; return true; },
                };
            })()");
            await page.ReloadAsync();
            await page.EvaluateAsync("async () => { await navigator.serviceWorker.ready; }");
            await page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Notifications: ") }).ClickAsync();
            var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Notifications" });
            var toggle = drawer.GetByRole(AriaRole.Switch, new() { Name = "Notifications on this device" });
            await toggle.ClickAsync(new() { Timeout = 20_000 });
            await Assertions.Expect(toggle).ToBeCheckedAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, "notifications on this device");
            (await SendJsonAsync(page, "GET", "/api/notifications/push")).GetProperty("endpoints").GetArrayLength().Should().Be(1);

            await toggle.ClickAsync();
            await Assertions.Expect(toggle).Not.ToBeCheckedAsync(new() { Timeout = 20_000 });
            (await SendJsonAsync(page, "GET", "/api/notifications/push")).GetProperty("endpoints").GetArrayLength().Should().Be(0);
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>On a phone a card's title wraps next to its link instead of being cut, and the catalog's app column stays readable.</summary>
    [Fact]
    public async Task Card_titles_and_the_catalog_are_readable_on_a_phone()
    {
        var page = await fx.SignInAsync(fx.VietnameseAdmin, 375, 812);
        try
        {
            await OpenAsync(page, "/security");
            var cut = await page.EvaluateAsync<string[]>("[...document.querySelectorAll('.ant-card-head-title')].filter(e => e.scrollWidth > e.clientWidth + 1).map(e => e.textContent)");
            cut.Should().BeEmpty("no card title is cut");
            await OpenAsync(page, "/settings/apps?tab=catalog");
            var name = page.GetByRole(AriaRole.Cell, new() { NameRegex = new Regex("^Partner CRM") });
            await name.WaitForAsync(new() { Timeout = 20_000 });
            (await name.BoundingBoxAsync())!.Width.Should().BeGreaterThan(150);
            await OpenAsync(page, "/setup/domains/acme.test");
            var value = page.GetByRole(AriaRole.Cell, new() { NameRegex = new Regex("mx.mail.blue.test") });
            await value.WaitForAsync(new() { Timeout = 20_000 });
            (await value.BoundingBoxAsync())!.Width.Should().BeGreaterThan(150);
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Security_page_gathers_mfa_failed_sign_ins_and_policy_changes()
    {
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, $"sec{Guid.NewGuid().ToString("N")[..6]}@acme.test", "Security Probe");
        fx.BlueId.Data.AddSignIn(person, DateTimeOffset.UtcNow.AddHours(-1), "FAILURE", "invalid_password");
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/");
            await page.GetByRole(AriaRole.Button, new() { Name = "Show all" }).ClickAsync();
            await page.GetByRole(AriaRole.Navigation).GetByText("Security", new() { Exact = true }).First.ClickAsync();
            await PageWaits.UrlAsync(page, fx.BaseUrl + "/security");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Multifactor authentication", Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("members have a second step", new() { Exact = false }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Heading, new() { Name = "Failed sign-ins, last 7 days" }).WaitForAsync();
            await page.GetByText("4 members (20%) have no second step.").WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Row, new() { NameRegex = new Regex("^Authenticator app 11") }).WaitForAsync();
            await page.GetByRole(AriaRole.Row, new() { NameRegex = new Regex("^Acme HR 0 Never") }).WaitForAsync(new() { Timeout = 20_000 });
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, "security.png"), FullPage = true });
            await page.GetByText("People with failed sign-ins").WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Heading, new() { Name = "Security policy changes, last 30 days" }).WaitForAsync();
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, "security page");
            await page.GetByRole(AriaRole.Button, new() { Name = "Security settings" }).ClickAsync();
            await PageWaits.UrlAsync(page, fx.BaseUrl + "/settings/security");
        }
        finally
        {
            fx.BlueId.Data.Users.TryRemove(person.Id, out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Reads_product_feedback_without_names_unless_people_allowed_contact(int width, int height)
    {
        // A-103 (contract 11.1): BlueMail's fake sends two pieces; only the person who allowed contact is named.
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/health/feedback");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Product feedback", Level = 1 }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("Large attachments do not open").WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("Did not allow contact").WaitForAsync();
            await page.GetByText("BlueDrive does not collect feedback yet").WaitForAsync();
            await AssertAccessibleAsync(page, $"feedback {width}x{height}");
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Type" }).ClickAsync();
            await page.Locator(".ant-select-item-option-content").GetByText("Praise", new() { Exact = true }).ClickAsync();
            await page.GetByText("Large attachments do not open").WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Search is fast" }).ClickAsync();
            var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Feedback" });
            await panel.GetByText("Praise", new() { Exact = true }).WaitForAsync();
            await AssertAccessibleAsync(page, $"feedback details {width}x{height}");
            await panel.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
            await page.Locator(".ant-segmented-item-label", new() { HasText = "Insights" }).ClickAsync();
            await page.GetByText("Average rating").WaitForAsync();
            await AssertAccessibleAsync(page, $"feedback insights {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-feedback.png") });
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-251: the report of every person's activity, reached from the list of reports.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Lists_active_users_by_person(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/reports");
            await page.GetByRole(AriaRole.Link, new() { Name = "View more: BlueMail" }).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"usage cards {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-usage-cards.png"), FullPage = true });
            await page.GetByRole(AriaRole.Link, new() { Name = "Active users by person" }).ClickAsync(new() { Timeout = 20_000 });
            var table = page.GetByRole(AriaRole.Region, new() { Name = "Active users by person" });
            await table.GetByText("BlueChat: days active").First.WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("BlueDrive does not provide activity per person yet").WaitForAsync();
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-active-by-person.png"), FullPage = true });
            await AssertAccessibleAsync(page, $"active users by person {width}x{height}");
            await page.GetByRole(AriaRole.Button, new() { Name = "Choose columns" }).ClickAsync();
            await page.GetByRole(AriaRole.Checkbox, new() { Name = "BlueChat: days active" }).UncheckAsync();
            await Assertions.Expect(table.GetByText("BlueChat: days active")).ToHaveCountAsync(0);
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Shows_the_adoption_score_per_category(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/reports/adoption");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Adoption score", Level = 1 }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Heading, new() { Name = "Communication" }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("BlueDrive does not provide adoption data yet").WaitForAsync();
            await page.GetByText("No app measures this yet").First.WaitForAsync();
            await page.GetByText("7 days", new() { Exact = true }).ClickAsync();
            await page.GetByText("Measured by BlueChat").First.WaitForAsync(new() { Timeout = 20_000 });
            // Technology experience (contract 10.4): BlueChat's 20 sessions a day, 1 poor → 95 %.
            await page.GetByRole(AriaRole.Heading, new() { Name = "Technology experience: connection quality" }).WaitForAsync();
            await page.GetByText("133 of 140 sessions had good quality (7 poor)").WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Heading, new() { Name = "Score history" }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText(new System.Text.RegularExpressions.Regex("^\\d+ of 400 points$")).WaitForAsync();
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-adoption-history.png"), FullPage = true });
            await AssertAccessibleAsync(page, $"adoption {width}x{height}");
            // docs/11 M-271: the details of a category, for the same period, and back by the trail.
            await page.GetByRole(AriaRole.Link, new() { Name = "View details: Communication" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Communication", Level = 1 }).WaitForAsync(new() { Timeout = 20_000 });
            page.Url.Should().EndWith("/reports/adoption/communication?period=D7");
            foreach (var section in new[] { "Primary insight", "Trend", "By app", "How often", "By group", "How can I impact my score?" })
                await page.GetByRole(AriaRole.Heading, new() { Name = section, Level = 2 }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("Office", new() { Exact = true }).ClickAsync();
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-adoption-category.png"), FullPage = true });
            await AssertAccessibleAsync(page, $"adoption category {width}x{height}");
            await page.GetByRole(AriaRole.Navigation, new() { Name = "Breadcrumb" }).GetByRole(AriaRole.Link, new() { Name = "Adoption score" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Adoption score", Level = 1 }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("Actions", new() { Exact = true }).ClickAsync();
            var action = page.GetByRole(AriaRole.Heading, new() { NameRegex = new System.Text.RegularExpressions.Regex("^Raise ") }).First;
            await action.Or(page.GetByText("Nothing to do.", new() { Exact = false })).First.WaitForAsync(new() { Timeout = 20_000 });
            if (await action.IsVisibleAsync()) await page.GetByRole(AriaRole.Link, new() { Name = "Check licenses" }).First.WaitForAsync();
            await AssertAccessibleAsync(page, $"adoption actions {width}x{height}");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>A section of a panel: a tab, or the same choice in a select where the tabs do not fit.</summary>
    private static async Task OpenTabAsync(IPage page, ILocator panel, string name)
    {
        var tab = panel.GetByRole(AriaRole.Tab, new() { Name = name, Exact = true });
        var select = panel.Locator(".ba-view-select");
        await tab.Or(select).First.WaitForAsync(new() { Timeout = 20_000 });
        if (await select.CountAsync() == 0)
        {
            await tab.ClickAsync();
            return;
        }
        await select.ClickAsync();
        await page.Locator(".ant-select-item-option").Filter(new() { HasTextString = name }).First.ClickAsync();
    }

    /// <summary>docs/11 M-104, M-119, M-131 and M-260: a collaboration group from the wizard, what the products opened for it, and its activity.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_a_collaboration_group_and_reads_its_apps_and_activity(int width, int height)
    {
        var tid = Infrastructure.BlueAdminFixture.TenantA;
        var tag = "team" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.BlueId.Data.AddUser(tid, tag + "@acme.test", "Team Admin", "GLOBAL_ADMIN"), width, height);
        var shots = Environment.GetEnvironmentVariable("BA_E2E_SHOTS");
        string? id = null;
        Func<bool, Task>? showNames = null;
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/groups");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add a group" }).ClickAsync(new() { Timeout = 20_000 });
            var wizard = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a group" });
            await wizard.GetByLabel("Collaboration", new() { Exact = true }).ClickAsync();
            await wizard.GetByLabel("Group name").FillAsync(tag);
            await AssertAccessibleAsync(page, $"add collaboration group {width}x{height}");
            if (shots is { Length: > 0 }) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-group-kind.png") });
            for (var i = 0; i < 3; i++) await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
            await wizard.GetByRole(AriaRole.Textbox, new() { Name = "Email" }).FillAsync(tag);
            await wizard.GetByRole(AriaRole.Switch, new() { Name = "Guests" }).ClickAsync();
            await AssertAccessibleAsync(page, $"collaboration group settings {width}x{height}");
            await wizard.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
            await wizard.GetByText("Guests can be added").WaitForAsync();
            await wizard.GetByRole(AriaRole.Button, new() { Name = "Create group" }).ClickAsync();
            var panel = page.GetByRole(AriaRole.Dialog, new() { Name = tag });
            await panel.GetByText("Guests can be added").WaitForAsync(new() { Timeout = 20_000 });
            id = fx.BlueId.Data.Groups.Values.Single(g => g.DisplayName == tag).Id;
            fx.Mail.MailGroups[id] = new Fakes.FakeProduct.FakeMailGroup { CopyToMembers = false };
            fx.Mail.GroupParts[id] = ("PROVISIONED", "https://mail.acme.test/shared", new() { ["mailReceived"] = 7, ["lastActivityDate"] = "2026-12-20" });
            fx.Chat.GroupParts[id] = ("PENDING", null, new() { ["channelMessages"] = 0, ["activeUsers"] = 0 });

            await page.GotoAsync(fx.BaseUrl + "/groups/" + id);
            await OpenTabAsync(page, panel, "Apps");
            await panel.GetByText("Shared mailbox (BlueMail)").WaitForAsync(new() { Timeout = 20_000 });
            await panel.GetByText("Setting up").WaitForAsync();
            await panel.GetByText("Not created").WaitForAsync();
            if (shots is { Length: > 0 }) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-group-apps.png") });
            await AssertAccessibleAsync(page, $"group apps {width}x{height}");
            await OpenTabAsync(page, panel, "Email");
            await panel.GetByRole(AriaRole.Switch, new() { Name = "Send copies of group mail and events to members" }).ClickAsync(new() { Timeout = 20_000 });
            await panel.GetByRole(AriaRole.Switch, new() { Name = "Send copies of group mail and events to members", Checked = true }).WaitForAsync(new() { Timeout = 20_000 });

            // Names in reports are hidden unless the organization shows them.
            var csrf = (await page.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            showNames = show => page.APIRequest.PutAsync(fx.BaseUrl + "/api/settings/profile/prefs", new() { DataObject = new { concealNames = !show }, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } });
            await showNames(true);
            await page.GotoAsync(fx.BaseUrl + "/reports?report=ALL%2FgroupActivity");
            var table = page.GetByRole(AriaRole.Region, new() { Name = "Group activity" });
            await table.GetByRole(AriaRole.Link, new() { Name = tag }).WaitForAsync(new() { Timeout = 20_000 });
            if (shots is { Length: > 0 }) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-group-activity.png"), FullPage = true });
            await AssertAccessibleAsync(page, $"group activity {width}x{height}");
        }
        finally
        {
            if (showNames is not null) await showNames(false);
            if (id is not null)
            {
                fx.Mail.MailGroups.TryRemove(id, out _);
                fx.Mail.GroupParts.TryRemove(id, out _);
                fx.Chat.GroupParts.TryRemove(id, out _);
            }
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-239 and M-290: release preferences for chosen groups, and the survey scores on the feedback insights.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Sets_release_preferences_and_reads_survey_scores(int width, int height)
    {
        var tid = Infrastructure.BlueAdminFixture.TenantA;
        var group = fx.BlueId.Data.AddGroup(tid, "Early " + Guid.NewGuid().ToString("N")[..6]);
        fx.Mail.Nps[tid] = [(1, "Search", 12, 3, 5), (9, "Calendar", 2, 1, 1)];
        var page = await fx.SignInAsync(fx.BlueId.Data.AddUser(tid, $"release{width}-{Guid.NewGuid().ToString("N")[..6]}@acme.test", "Release Admin", "GLOBAL_ADMIN"), width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/profile?setting=releaseTrack");
            await page.GetByLabel("People in the groups I choose early").ClickAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Groups that get new features early" }).FillAsync(group.DisplayName);
            await page.GetByTitle(group.DisplayName).First.ClickAsync(new() { Timeout = 20_000 });
            await page.Keyboard.PressAsync("Tab");
            await AssertAccessibleAsync(page, $"release preferences {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-release.png") });
            await page.RunAndWaitForResponseAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync(), r => r.Url.EndsWith("/release-track", StringComparison.Ordinal) && r.Ok);
            fx.BlueId.Policies[tid + "/release-track"]["groupIds"]!.AsArray().Select(g => g!.GetValue<string>()).Should().Equal(group.Id);

            await page.GotoAsync(fx.BaseUrl + "/health/feedback?tab=insights");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Would people recommend it?" }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Region, new() { Name = "Score by topic" }).GetByText("Too few answers").WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("+33", new() { Exact = true }).First.WaitForAsync();
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-nps.png"), FullPage = true });
            await AssertAccessibleAsync(page, $"survey scores {width}x{height}");
        }
        finally
        {
            fx.Mail.Nps.TryRemove(tid, out _);
            fx.BlueId.Policies.TryRemove(tid + "/release-track", out _);
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Is_an_installable_app_that_opens_offline()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, 375, 812);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/");
            var manifest = await page.APIRequest.GetAsync(fx.BaseUrl + "/manifest.webmanifest");
            manifest.Ok.Should().BeTrue();
            var doc = System.Text.Json.JsonDocument.Parse(await manifest.TextAsync()).RootElement;
            doc.GetProperty("display").GetString().Should().Be("standalone");
            doc.GetProperty("icons").EnumerateArray().Select(i => i.GetProperty("sizes").GetString()).Should().Contain(["192x192", "512x512"]);
            (await page.APIRequest.GetAsync(fx.BaseUrl + "/icons/icon-512.png")).Ok.Should().BeTrue();

            // The service worker takes control, then the shell opens without a network.
            (await page.EvaluateAsync<bool>("async () => { const r = await navigator.serviceWorker.ready; return !!r.active; }")).Should().BeTrue();
            await page.ReloadAsync();
            await page.WaitForFunctionAsync("() => !!navigator.serviceWorker.controller", null, new() { Timeout = 20_000 });
            await page.Context.SetOfflineAsync(true);
            await page.ReloadAsync();
            await page.GetByText("You are offline").WaitForAsync(new() { Timeout = 20_000 });
            await page.Context.SetOfflineAsync(false);
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Keyboard_shortcuts_list_open_pages_and_go_to_search()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/");
            await page.GetByLabel("Search users, groups, settings").WaitForAsync(new() { Timeout = 20_000 });
            await page.Locator("body").ClickAsync(new() { Position = new() { X = 5, Y = 300 } });
            await page.Keyboard.PressAsync("Shift+Slash");
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Keyboard shortcuts" });
            await dialog.WaitForAsync(new() { Timeout = 10_000 });
            await dialog.GetByText("Go to Active users").WaitForAsync();
            await AssertAccessibleAsync(page, "keyboard shortcuts");
            await page.Keyboard.PressAsync("Escape");
            await dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden });

            await page.Keyboard.PressAsync("g");
            await page.Keyboard.PressAsync("u");
            await PageWaits.UrlAsync(page, new Regex("/users$"));
            await page.Keyboard.PressAsync("Slash");
            (await page.EvaluateAsync<string?>("() => document.activeElement?.getAttribute('aria-label')")).Should().Be("Search users, groups, settings");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Shows_directory_sync_status(int width, int height)
    {
        var tid = Infrastructure.BlueAdminFixture.TenantA;
        fx.BlueId.ProvisioningClients[tid] =
        [
            new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = "a1", ["name"] = "Office LDAP", ["kind"] = "agent", ["enabled"] = true, ["passThrough"] = false, ["online"] = false,
                ["lastUsedAt"] = DateTimeOffset.UtcNow.AddHours(-3).ToString("O"), ["lastSyncReport"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["mode"] = "delta", ["startedAt"] = DateTimeOffset.UtcNow.AddMinutes(-2).ToString("O"), ["finishedAt"] = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"), ["intervalSeconds"] = 900,
                    ["users"] = new System.Text.Json.Nodes.JsonObject { ["read"] = 9, ["created"] = 2, ["updated"] = 4, ["unchanged"] = 1, ["disabled"] = 0, ["failed"] = 1 },
                    ["groups"] = new System.Text.Json.Nodes.JsonObject { ["read"] = 1, ["created"] = 0, ["updated"] = 0, ["unchanged"] = 1, ["failed"] = 0 },
                    ["errors"] = new System.Text.Json.Nodes.JsonArray("user ann@acme.test: no mail"),
                },
                ["createdAt"] = DateTimeOffset.UtcNow.AddDays(-3).ToString("O"),
            },
        ];
        fx.BlueId.IdentityProviders[tid] =
        [
            new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = "p1", ["name"] = "Partner IdP", ["type"] = "oidc", ["enabled"] = true, ["jitProvisioning"] = true, ["trustMfa"] = false,
                ["domains"] = new System.Text.Json.Nodes.JsonArray("fed.acme.test"),
                ["certificates"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["thumbprint"] = "AB", ["subject"] = "CN=idp", ["notAfter"] = DateTimeOffset.UtcNow.AddDays(10).ToString("O") }),
            },
        ];
        fx.BlueId.ConnectionProblems[tid] = [new System.Text.Json.Nodes.JsonObject { ["kind"] = "AGENT", ["id"] = "a1", ["name"] = "Office LDAP", ["problem"] = "SILENT", ["since"] = DateTimeOffset.UtcNow.AddDays(-2).ToString("O") }];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/health/directory-sync");
            await page.GetByText("1 connection has stopped working").WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Cell, new() { Name = "Office LDAP" }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByText("Offline").WaitForAsync();
            await page.GetByText("Updated: 4").WaitForAsync();
            await page.GetByText("user ann@acme.test: no mail").WaitForAsync();
            await page.GetByRole(AriaRole.Cell, new() { Name = "fed.acme.test" }).WaitForAsync();
            await page.GetByText(new Regex("^Expires ")).WaitForAsync();
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"directory sync {width}x{height}");
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-directory-sync.png"), FullPage = true });
        }
        finally
        {
            fx.BlueId.ProvisioningClients.TryRemove(tid, out _);
            fx.BlueId.IdentityProviders.TryRemove(tid, out _);
            fx.BlueId.ConnectionProblems.TryRemove(tid, out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Allows_external_access_with_one_partner_organization(int width, int height)
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/cross-tenant");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Partner organizations" }).WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"cross-tenant {width}x{height}");

            await page.GetByRole(AriaRole.Button, new() { Name = "Add an organization" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Add an organization" });
            // What BlueID refuses is said, and the dialog keeps what was chosen.
            await dialog.GetByLabel("Domain of the organization").FillAsync("nobody.example");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await dialog.GetByText("No organization has verified this domain in BlueID.").WaitForAsync(new() { Timeout = 20_000 });
            await dialog.GetByLabel("Domain of the organization").FillAsync("other.test");
            var ext = dialog.GetByRole(AriaRole.Combobox, new() { Name = "External access in (they chat and call your people)" });
            await ext.ClickAsync();
            await ext.PressSequentiallyAsync("Allow");
            await page.GetByRole(AriaRole.Option, new() { Name = "Allow" }).WaitForAsync(new() { State = WaitForSelectorState.Attached });
            await ext.PressAsync("Enter");
            await AssertAccessibleAsync(page, $"add partner {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            await page.GetByRole(AriaRole.Cell, new() { Name = "Other", Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
            var row = fx.BlueId.Policies[Infrastructure.BlueAdminFixture.TenantA + "/cross-tenant"]["partners"]!.AsArray().Single()!;
            row["tenantId"]!.GetValue<string>().Should().Be(Infrastructure.BlueAdminFixture.TenantB);
            row["settings"]!["externalAccessInbound"]!.GetValue<bool>().Should().BeTrue();
            row["settings"]!["directConnectInbound"].Should().BeNull("Default follows the default settings");
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(Infrastructure.BlueAdminFixture.TenantA + "/cross-tenant", out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_an_app_of_another_publisher_and_grants_it_permissions(int width, int height)
    {
        var tid = BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA;
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/apps?tab=controls");
            // M-205: which control works for which kind of app — blocking is for apps of other publishers only.
            var controls = page.GetByRole(AriaRole.Region, new() { Name = "What you can control" });
            var block = controls.GetByRole(AriaRole.Row).Filter(new() { HasText = "Block for everyone" });
            await block.GetByRole(AriaRole.Cell).Nth(3).WaitForAsync(new() { Timeout = 20_000 });
            (await block.GetByRole(AriaRole.Cell).AllInnerTextsAsync()).Skip(1).Should().Equal("No", "No", "Yes", "No");
            (await controls.GetByRole(AriaRole.Columnheader).AllInnerTextsAsync()).Should().Contain("Apps from other publishers");
            await page.GotoAsync(fx.BaseUrl + "/settings/apps?tab=external");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add an app by client ID" }).ClickAsync(new() { Timeout = 20_000 });
            var add = page.GetByRole(AriaRole.Dialog, new() { Name = "Add an app by client ID" });
            await add.GetByLabel("Client ID").FillAsync("partner-crm");
            await AssertAccessibleAsync(page, $"add external app {width}x{height}");
            await add.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
            await add.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });

            await page.GetByRole(AriaRole.Button, new() { Name = "Grant for the organization: Partner CRM" }).ClickAsync(new() { Timeout = 20_000 });
            var grant = page.GetByRole(AriaRole.Dialog, new() { Name = "Grant permissions to Partner CRM" });
            await grant.GetByText("Everyone in the organization").WaitForAsync();
            await AssertAccessibleAsync(page, $"grant consent {width}x{height}");
            await grant.GetByRole(AriaRole.Button, new() { Name = "Grant for the organization" }).ClickAsync();
            await grant.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Revoke permissions of Partner CRM" }).WaitForAsync(new() { Timeout = 20_000 });
            fx.BlueId.Consents.Values.Should().Contain(c => c.TenantId == tid && c.UserId == null && c.Scopes.Contains("openid"));
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"app permissions {width}x{height}");
        }
        finally
        {
            fx.BlueId.ExternalApps.TryRemove(tid, out _);
            foreach (var k in fx.BlueId.Consents.Where(x => x.Value.TenantId == tid).Select(x => x.Key).ToList()) fx.BlueId.Consents.TryRemove(k, out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Lists_an_app_in_the_catalog_and_an_operator_reviews_it(int width, int height)
    {
        // B-30 (BlueID 1.35): the publisher lists its multi-tenant app from the app's panel; a platform operator approves it.
        var tag = Guid.NewGuid().ToString("N")[..6];
        var app = new BlueAdmin.IntegrationTests.Fakes.FakeEnterpriseApp
        {
            TenantId = BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, Kind = "OIDC", Name = "Shared " + tag, ClientId = "shared-" + tag, MultiTenant = true,
        };
        fx.BlueId.EnterpriseApps[app.Id] = app;
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        var op = await fx.SignInAsync(fx.Operator, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/apps");
            await page.GetByRole(AriaRole.Button, new() { Name = app.Name }).ClickAsync(new() { Timeout = 20_000 });
            var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = app.Name });
            await drawer.GetByRole(AriaRole.Heading, new() { Name = "Catalog listing" }).WaitForAsync(new() { Timeout = 20_000 });
            await drawer.GetByRole(AriaRole.Switch, new() { Name = "Show in the catalog" }).ClickAsync();
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Save listing" }).ClickAsync();
            await drawer.GetByText("Choose a category").WaitForAsync();
            await drawer.GetByLabel("Description").FillAsync("Shared tool " + tag);
            await drawer.GetByRole(AriaRole.Combobox, new() { Name = "Category" }).ClickAsync();
            await page.Locator(".ant-select-item-option-content").GetByText("IT", new() { Exact = true }).ClickAsync();
            await drawer.GetByLabel("Website").FillAsync("https://acme.test");
            await drawer.GetByLabel("Privacy statement").FillAsync("https://acme.test/privacy");
            await drawer.GetByLabel("Terms of use").FillAsync("https://acme.test/terms");
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Save listing" }).ClickAsync();
            await drawer.GetByText("Waiting for review").WaitForAsync(new() { Timeout = 20_000 });
            app.Listing!.Status.Should().Be("PENDING_REVIEW");
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"catalog listing {width}x{height}");

            await op.GotoAsync(fx.BaseUrl + "/operator/catalog");
            await op.GetByRole(AriaRole.Heading, new() { Name = "App catalog reviews", Level = 1 }).WaitForAsync(new() { Timeout = 20_000 });
            await op.GetByRole(AriaRole.Heading, new() { Name = app.Name }).WaitForAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(op, $"catalog reviews {width}x{height}");
            await op.GetByRole(AriaRole.Button, new() { Name = "Approve " + app.Name }).ClickAsync();
            await op.GetByRole(AriaRole.Dialog, new() { Name = $"Approve {app.Name} for the catalog?" }).GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
            await op.GetByRole(AriaRole.Heading, new() { Name = app.Name }).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            app.Listing.Status.Should().Be("LISTED");
        }
        finally
        {
            fx.BlueId.EnterpriseApps.TryRemove(app.Id, out _);
            await page.Context.CloseAsync();
            await op.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_an_app_from_the_catalog(int width, int height)
    {
        // B-30 (BlueID 1.35): browse approved apps, see the publisher and what the app asks for, add it.
        var tenant = BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA;
        const string crm = "6f1c0000-0000-4000-8000-000000000001";
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/apps?tab=catalog");
            var card = page.Locator(".ant-card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Get apps" }) });
            await card.GetByText("Verified: partner.example").WaitForAsync(new() { Timeout = 20_000 });
            await card.GetByRole(AriaRole.Combobox, new() { Name = "Category" }).ClickAsync();
            await page.Locator(".ant-select-item-option-content").GetByText("Sales", new() { Exact = true }).ClickAsync();
            await page.Locator(".ant-select-dropdown:not(.ant-select-dropdown-hidden)").WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await card.GetByRole(AriaRole.Button, new() { Name = "Add Partner CRM" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Add Partner CRM to your organization" });
            await dialog.GetByText("directory.read").Last.WaitForAsync();
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"catalog add {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
            await dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            await card.GetByText("Added", new() { Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
            fx.BlueId.ExternalApps[tenant].Should().ContainKey(crm);
            await AssertAccessibleAsync(page, $"catalog {width}x{height}");
        }
        finally
        {
            fx.BlueId.ExternalApps.GetOrAdd(tenant, _ => new()).TryRemove(crm, out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Blocks_an_app_for_everyone_and_unblocks_it(int width, int height)
    {
        // B-29 (BlueID 1.34): block another publisher's app from its row, see it under Blocked apps, unblock it.
        var tag = Guid.NewGuid().ToString("N")[..6];
        var tenant = BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA;
        const string crm = "6f1c0000-0000-4000-8000-000000000001";
        fx.BlueId.ExternalApps.GetOrAdd(tenant, _ => new())[crm] = DateTimeOffset.UtcNow;
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/apps?tab=external");
            await page.GetByRole(AriaRole.Button, new() { Name = "Block Partner CRM" }).ClickAsync(new() { Timeout = 20_000 });
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Block Partner CRM for the whole organization" });
            await dialog.GetByLabel("Reason (optional)").FillAsync("Leaks data " + tag);
            await page.Mouse.MoveAsync(0, 0); // off the button: its hover colour is not what people read
            await AssertAccessibleAsync(page, $"block app {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Block", Exact = true }).ClickAsync();
            await dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            var card = page.Locator(".ant-card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Blocked apps" }) });
            await card.GetByText("Leaks data " + tag).WaitForAsync(new() { Timeout = 20_000 });
            fx.BlueId.BlockedApps[tenant].Should().ContainKey(crm);
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"blocked apps {width}x{height}");

            await card.GetByRole(AriaRole.Button, new() { Name = "Unblock Partner CRM" }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog, new() { Name = "Unblock Partner CRM?" }).GetByRole(AriaRole.Button, new() { Name = "Unblock" }).ClickAsync();
            await card.GetByText("No blocked apps").WaitForAsync(new() { Timeout = 20_000 });
        }
        finally
        {
            fx.BlueId.BlockedApps.TryRemove(tenant, out _);
            fx.BlueId.ExternalApps.GetOrAdd(tenant, _ => new()).TryRemove(crm, out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Approves_and_denies_the_apps_people_asked_for(int width, int height)
    {
        // B-28 (BlueID 1.33): requests people sent from BlueID's consent page, answered in Integrated apps.
        var tag = Guid.NewGuid().ToString("N")[..6];
        var tenant = BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA;
        var asker = fx.BlueId.Data.AddUser(tenant, "ask" + tag + "@acme.test", "Ask " + tag);
        var crm = fx.BlueId.RequestConsent(asker, "6f1c0000-0000-4000-8000-000000000001", ["openid", "Contacts.Read"], "Sync " + tag);
        var tool = fx.BlueId.RequestConsent(asker, "6f1c0000-0000-4000-8000-000000000002", ["Files.Read"], "Reports " + tag);
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/apps?tab=requests");
            var card = page.Locator(".ant-card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Requested apps" }) });
            await card.GetByText("Sync " + tag).WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"requested apps {width}x{height}");

            await card.GetByRole(AriaRole.Button, new() { Name = $"Approve Partner CRM for {asker.Upn}" }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog, new() { Name = "Approve Partner CRM for the whole organization?" }).GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
            await card.GetByText("Sync " + tag).WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            crm.Status.Should().Be("APPROVED");

            await card.GetByRole(AriaRole.Button, new() { Name = $"Deny Their tool for {asker.Upn}" }).ClickAsync();
            var deny = page.GetByRole(AriaRole.Dialog, new() { Name = "Deny Their tool" });
            await deny.GetByLabel("Reason (optional)").FillAsync("Use the reports page " + tag);
            await AssertAccessibleAsync(page, $"deny request {width}x{height}");
            await deny.GetByRole(AriaRole.Button, new() { Name = "Deny" }).ClickAsync();
            await deny.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            tool.Status.Should().Be("DENIED");
            tool.DecisionReason.Should().Be("Use the reports page " + tag);

            await card.Locator(".ant-segmented-item-label", new() { HasText = "Denied" }).ClickAsync();
            await card.GetByText("Use the reports page " + tag).WaitForAsync(new() { Timeout = 20_000 });
        }
        finally
        {
            foreach (var k in fx.BlueId.ConsentRequests.Where(x => x.Value.UserId == asker.Id).Select(x => x.Key).ToList()) fx.BlueId.ConsentRequests.TryRemove(k, out _);
            foreach (var k in fx.BlueId.Consents.Where(x => x.Value.TenantId == tenant && x.Value.UserId is null).Select(x => x.Key).ToList()) fx.BlueId.Consents.TryRemove(k, out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_a_SAML_app_and_assigns_it_to_a_user(int width, int height)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var name = "Payroll " + tag;
        var person = fx.BlueId.Data.AddUser(BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, "pay" + tag + "@acme.test", "Pay " + tag);
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/apps");
            await page.GetByRole(AriaRole.Heading, new() { Name = "BlueID as identity provider" }).WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"integrated apps {width}x{height}");

            await page.GetByRole(AriaRole.Button, new() { Name = "Add a SAML app" }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a SAML app" });
            await dialog.GetByLabel("Name").FillAsync(name);
            await dialog.GetByText("Enter by hand").ClickAsync();
            await dialog.GetByLabel("Entity ID").FillAsync($"https://pay{tag}.example/sp");
            await dialog.GetByLabel("Reply URL (ACS)").FillAsync($"https://pay{tag}.example/acs");
            await AssertAccessibleAsync(page, $"add SAML app {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
            await dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });

            await page.GetByRole(AriaRole.Button, new() { Name = name }).ClickAsync();
            var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = name });
            await drawer.GetByText("Nobody is assigned").WaitForAsync(new() { Timeout = 20_000 });
            var picker = drawer.GetByRole(AriaRole.Combobox, new() { Name = "User to assign" });
            await picker.ClickAsync();
            await picker.PressSequentiallyAsync("Pay " + tag);
            await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex("pay" + tag) }).WaitForAsync(new() { State = WaitForSelectorState.Attached });
            await picker.PressAsync("Enter");
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Assign", Exact = true }).ClickAsync();
            await drawer.GetByRole(AriaRole.Cell, new() { Name = person.Upn, Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"SAML app drawer {width}x{height}");
            fx.BlueId.EnterpriseApps.Values.Single(x => x.Name == name).Assignments.Values.Should().ContainSingle(x => x.UserId == person.Id);

            // SCIM push to the app (the token is write-only), then edit the app's sign-out address.
            await drawer.GetByLabel("SCIM endpoint (https)").FillAsync($"https://pay{tag}.example/scim");
            await drawer.GetByLabel("Bearer token of the app").FillAsync("token-" + tag);
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Save provisioning" }).ClickAsync();
            await drawer.GetByText($"On: sending to https://pay{tag}.example/scim").WaitForAsync(new() { Timeout = 20_000 });
            fx.BlueId.EnterpriseApps.Values.Single(x => x.Name == name).ProvisioningToken.Should().Be("token-" + tag);
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
            var edit = page.GetByRole(AriaRole.Dialog, new() { Name = "Edit " + name });
            await edit.GetByLabel("Single logout URL (optional)").FillAsync($"https://pay{tag}.example/slo");
            await AssertAccessibleAsync(page, $"edit SAML app {width}x{height}");
            await edit.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await edit.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            fx.BlueId.EnterpriseApps.Values.Single(x => x.Name == name).SloUrl.Should().Be($"https://pay{tag}.example/slo");
        }
        finally
        {
            foreach (var app in fx.BlueId.EnterpriseApps.Values.Where(x => x.Name == name).ToList()) fx.BlueId.EnterpriseApps.TryRemove(app.Id, out _);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Sets_the_idle_timeout_and_is_warned_before_being_signed_out(int width, int height)
    {
        var tag = "idle" + Guid.NewGuid().ToString("N")[..6];
        var admin = fx.BlueId.Data.AddUser(BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Idle " + tag, "GLOBAL_ADMIN");
        var page = await fx.SignInAsync(admin, width, height);
        await page.Clock.InstallAsync();
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/security?setting=idle");
            var select = page.GetByRole(AriaRole.Combobox, new() { Name = "Idle session timeout" });
            await select.WaitForAsync(new() { Timeout = 20_000 });
            await select.ClickAsync();
            await select.PressSequentiallyAsync("15");
            await page.GetByRole(AriaRole.Option, new() { Name = "15 minutes" }).WaitForAsync(new() { State = WaitForSelectorState.Attached });
            await select.PressAsync("Enter");
            await page.GetByText("Saved").First.WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"idle timeout {width}x{height}");

            await page.ReloadAsync();
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Idle session timeout" }).WaitForAsync(new() { Timeout = 20_000 });
            await page.Clock.RunForAsync((long)TimeSpan.FromMinutes(14.5).TotalMilliseconds);
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Still there?" });
            await dialog.WaitForAsync(new() { Timeout = 10_000 });
            await AssertAccessibleAsync(page, $"idle warning {width}x{height}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Stay signed in" }).ClickAsync();
            await dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await page.Clock.RunForAsync((long)TimeSpan.FromMinutes(16).TotalMilliseconds);
            await PageWaits.UrlAsync(page, new Regex("/signed-out|/signout|/connect/endsession|/logout"));
        }
        finally
        {
            await page.Context.CloseAsync();
            var reset = await fx.SignInAsync(fx.GlobalAdmin, 1366, 768);
            await reset.GotoAsync(fx.BaseUrl + "/");
            var csrf = (await reset.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
            (await reset.APIRequest.PutAsync(fx.BaseUrl + "/api/settings/idle-timeout", new() { DataObject = new { minutes = (int?)null }, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } })).Ok.Should().BeTrue();
            await reset.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Finds_a_product_in_the_marketplace_and_asks_to_buy_it(int width, int height)
    {
        var page = await fx.SignInAsync(fx.BillingAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/billing/marketplace");
        await page.GetByRole(AriaRole.Heading, new() { Name = "BlueMail" }).WaitForAsync(new() { Timeout = 20_000 });
        await page.Mouse.MoveAsync(0, 0);
        await AssertAccessibleAsync(page, $"marketplace {width}x{height}");
        await page.GetByText("Products you own", new() { Exact = true }).ClickAsync();
        await page.GetByLabel("Search products").FillAsync("chat");
        await page.GetByRole(AriaRole.Heading, new() { Name = "BlueMail" }).WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        await page.GetByRole(AriaRole.Button, new() { Name = "Details of BlueChat" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Buy", Exact = true }).ClickAsync();
        await PageWaits.UrlAsync(page, new Regex(@"/billing\?buy=chat\.standard"));
        await page.GetByRole(AriaRole.Dialog).GetByText("chat.standard").WaitForAsync(new() { Timeout = 20_000 });
        // docs/11 M-161: a cancellation asks for the subscription code again.
        var drawer = page.GetByRole(AriaRole.Dialog);
        await drawer.GetByRole(AriaRole.Combobox, new() { Name = "Request" }).ClickAsync();
        await page.Locator(".ant-select-item-option-content").GetByText("Cancel subscription", new() { Exact = true }).ClickAsync();
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Send request" }).ClickAsync();
        await drawer.GetByText("Type the subscription code exactly to confirm").WaitForAsync(new() { Timeout = 10_000 });
        await drawer.GetByLabel("Type chat.standard to confirm").FillAsync("chat.standard");
        await page.Mouse.MoveAsync(0, 0);
        await AssertAccessibleAsync(page, $"cancel subscription {width}x{height}");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Send request" }).ClickAsync();
        await drawer.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Buys_licenses_online_and_has_invoices_emailed(int width, int height)
    {
        const string tenant = BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA;
        var to = $"ap-{Guid.NewGuid().ToString("N")[..6]}@acme.test";
        fx.Billing.Prices[tenant] = [("chat.standard", "MONTHLY", 50_000), ("chat.standard", "ANNUAL", 500_000)];
        var page = await fx.SignInAsync(fx.BillingAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/billing/notifications");
            var send = page.GetByRole(AriaRole.Combobox, new() { Name = "Send invoices to" });
            await send.FillAsync(to);
            await send.PressAsync("Enter");
            await page.GetByRole(AriaRole.Switch, new() { Name = "Email new invoices" }).ClickAsync();
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"invoice emails {width}x{height}");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save invoice emails" }).ClickAsync();
            await page.GetByText("Saved").First.WaitForAsync(new() { Timeout = 20_000 });
            fx.Billing.Delivery[tenant].Should().BeEquivalentTo(new { Enabled = true, Recipients = new[] { to }, AttachPdf = true });

            await page.GotoAsync(fx.BaseUrl + "/billing?buy=chat.standard");
            var drawer = page.GetByRole(AriaRole.Dialog);
            await drawer.GetByLabel("Licenses to buy").FillAsync("3");
            await drawer.GetByText(new Regex("Total: .*150,000")).WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"buy online {width}x{height}");
            await drawer.GetByRole(AriaRole.Button, new() { Name = "Continue at Test provider" }).ClickAsync();
            await PageWaits.UrlAsync(page, new Regex("/portal/checkout"));
            fx.Billing.Checkouts.Should().Contain(c => c.Tid == tenant && c.Sku == "chat.standard" && c.Seats == 3 && c.Frequency == "MONTHLY");
        }
        finally
        {
            fx.Billing.Prices.TryRemove(tenant, out _);
            fx.Billing.Delivery.TryRemove(tenant, out _);
        }
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Pays_an_invoice_and_changes_payment_methods_and_recurring_billing(int width, int height)
    {
        const string tenant = BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA;
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (id, one, two, sku) = ("in_pay_" + tag, "pm_" + tag + "_1", "pm_" + tag + "_2", "sku." + tag);
        var before = fx.Billing.Methods.Values.Where(m => m.TenantId == tenant).ToList();
        fx.Billing.Invoices[id] = new BlueAdmin.IntegrationTests.Fakes.FakeBillingGateway.FakeInvoice(id, tenant, "PAY-" + tag, DateTimeOffset.UtcNow.AddDays(-1), "OPEN", 2_200_000);
        fx.Billing.Methods[one] = new BlueAdmin.IntegrationTests.Fakes.FakeBillingGateway.FakeMethod(one, tenant, "visa", "1" + tag[..3], true);
        fx.Billing.Methods[two] = new BlueAdmin.IntegrationTests.Fakes.FakeBillingGateway.FakeMethod(two, tenant, "mastercard", "2" + tag[..3]);
        fx.Billing.Recurring[(tenant, sku)] = new BlueAdmin.IntegrationTests.Fakes.FakeBillingGateway.FakeRecurring(tenant, sku);
        var page = await fx.SignInAsync(fx.BillingAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/billing/bills");
            await page.GetByText("Recurring billing", new() { Exact = true }).ClickAsync();
            var renew = page.GetByRole(AriaRole.Switch, new() { Name = "Recurring billing of " + sku });
            await renew.WaitForAsync(new() { Timeout = 20_000 });
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"recurring billing {width}x{height}");
            await renew.ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Turn off" }).ClickAsync();
            await page.GetByText("No more charges").First.WaitForAsync(new() { Timeout = 20_000 });
            fx.Billing.Recurring[(tenant, sku)].AutoRenew.Should().BeFalse();

            await page.GetByText("Payment methods", new() { Exact = true }).ClickAsync();
            var (first, second) = ("visa ending in 1" + tag[..3], "mastercard ending in 2" + tag[..3]);
            await page.GetByRole(AriaRole.Button, new() { Name = "Set as default: " + second }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Remove " + first }).ClickAsync(new() { Timeout = 20_000 });
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Region, new() { Name = "Payment methods" }).GetByText(first).WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });
            fx.Billing.Methods.Should().NotContainKey(one);
            fx.Billing.Methods[two].IsDefault.Should().BeTrue();

            await page.GetByText("Invoices", new() { Exact = true }).First.ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Pay now: invoice PAY-" + tag }).ClickAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Radio, new() { Name = "Another amount" }).CheckAsync();
            await page.GetByLabel("Amount (VND)").FillAsync("700000");
            await page.Mouse.MoveAsync(0, 0);
            await AssertAccessibleAsync(page, $"pay invoice {width}x{height}");
            await page.GetByRole(AriaRole.Button, new() { Name = "Continue at Test provider" }).ClickAsync();
            await PageWaits.UrlAsync(page, new Regex("/portal/pay"));
            fx.Billing.PaymentSessions.Should().Contain(p => p.Invoice == id && p.Amount == 700_000);
        }
        finally
        {
            fx.Billing.Invoices.TryRemove(id, out _);
            foreach (var m in new[] { one, two }) fx.Billing.Methods.TryRemove(m, out _);
            foreach (var m in before) fx.Billing.Methods[m.Id] = m;
            fx.Billing.Recurring.TryRemove((tenant, sku), out _);
        }
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Reads_invoices_and_goes_to_the_providers_page_for_payment_methods(int width, int height)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var id = "in_e2e_" + tag;
        fx.Billing.Invoices[id] = new BlueAdmin.IntegrationTests.Fakes.FakeBillingGateway.FakeInvoice(id, BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, "E2E-" + tag, DateTimeOffset.UtcNow.AddDays(-3), "OPEN", 2_200_000);
        var page = await fx.SignInAsync(fx.BillingAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/billing/bills");
        var table = page.GetByRole(AriaRole.Region, new() { Name = "Invoices" });
        await table.GetByText("E2E-" + tag).WaitForAsync(new() { Timeout = 20_000 });
        await page.Mouse.MoveAsync(0, 0);
        await AssertAccessibleAsync(page, $"bills {width}x{height}");

        var status = page.GetByRole(AriaRole.Combobox, new() { Name = "Status" });
        await status.ClickAsync();
        await status.PressSequentiallyAsync("Paid");
        await page.GetByRole(AriaRole.Option, new() { Name = "Paid", Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await status.PressAsync("Enter");
        await status.PressAsync("Escape");
        await table.GetByText("E2E-" + tag).WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 20_000 });

        await page.GetByText("Payment methods", new() { Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a payment method at Test provider" }).WaitForAsync(new() { Timeout = 20_000 });
        await page.Mouse.MoveAsync(0, 0);
        await AssertAccessibleAsync(page, $"payment methods {width}x{height}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a payment method at Test provider" }).ClickAsync();
        await PageWaits.UrlAsync(page, new Regex("/portal/payment_methods"));

        await page.GotoAsync(fx.BaseUrl + "/billing/accounts");
        await page.GetByText("0100000000").WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, $"billing accounts {width}x{height}");

        await page.GotoAsync(fx.BaseUrl + "/billing/notifications");
        var to = page.GetByRole(AriaRole.Combobox, new() { Name = "Send billing emails to" });
        await to.FillAsync($"finance-{tag}-{width}@acme.test");
        await to.PressAsync("Enter");
        await page.GetByText("14 days before").ClickAsync();
        await page.Mouse.MoveAsync(0, 0);
        await AssertAccessibleAsync(page, $"billing notifications {width}x{height}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await page.GetByText("Saved").First.WaitForAsync(new() { Timeout = 20_000 });
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Simplified_view_shows_everyday_tabs_on_home(int width, int height)
    {
        var tag = "simple" + Guid.NewGuid().ToString("N")[..6];
        var admin = fx.BlueId.Data.AddUser(BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Simple " + tag, "GLOBAL_ADMIN");
        var page = await fx.SignInAsync(admin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/");
        // The header switch is hidden on a phone: the preference is saved as the switch does.
        var csrf = (await page.Context.CookiesAsync([fx.BaseUrl])).Single(c => c.Name == "__Host-ba-csrf").Value;
        (await page.APIRequest.PutAsync(fx.BaseUrl + "/api/me/prefs", new() { DataObject = new { simplifiedView = true }, Headers = new Dictionary<string, string> { ["X-BA-CSRF"] = csrf } })).Ok.Should().BeTrue();
        await page.ReloadAsync();
        var tasks = page.GetByRole(AriaRole.Region, new() { Name = "Everyday tasks" });
        await tasks.GetByRole(AriaRole.Link, new() { NameRegex = new Regex("^All users") }).WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, $"simplified users {width}x{height}");
        foreach (var (tab, expect) in new[] { ("Teams & groups", "All groups"), ("Products", "All products"), ("Upcoming changes", "Open the message center"), ("Setup", "Open the setup guide") })
        {
            await tasks.GetByText(tab, new() { Exact = true }).ClickAsync();
            await tasks.GetByRole(AriaRole.Link, new() { Name = expect }).WaitForAsync(new() { Timeout = 20_000 });
        }
        // docs/11 M-005: the Teams tab links to BlueChat's admin page to create a chat space.
        await tasks.GetByText("Teams & groups", new() { Exact = true }).ClickAsync();
        await tasks.GetByRole(AriaRole.Link, new() { Name = "Create a chat space in BlueChat" }).WaitForAsync(new() { Timeout = 20_000 });
        // docs/11 M-008: the Learn tab opens a how-to with a link to the page where it is done.
        await tasks.GetByText("Learn", new() { Exact = true }).ClickAsync();
        await tasks.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Assign licenses") }).ClickAsync();
        await tasks.GetByRole(AriaRole.Link, new() { Name = "Open Licenses" }).WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, $"simplified learn {width}x{height}");
        await tasks.GetByText("Setup", new() { Exact = true }).ClickAsync();
        await AssertAccessibleAsync(page, $"simplified setup {width}x{height}");
        await page.Context.CloseAsync();
    }

    /// <summary>docs/11 M-001, M-016: the menu starts with the everyday entries, "Show all" opens the rest under the headings an admin knows.</summary>
    [Fact]
    public async Task Navigation_starts_short_and_shows_all_in_the_admin_center_order()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/");
            var nav = page.GetByRole(AriaRole.Navigation, new() { Name = "Navigation" });
            async Task<string[]> EntriesAsync() => [.. (await nav.Locator(".ant-menu-root > .ant-menu-item, .ant-menu-root > .ant-menu-submenu, .ant-menu-item-group .ant-menu-item").AllInnerTextsAsync()).Select(x => x.Trim())];
            var more = page.GetByRole(AriaRole.Button, new() { Name = "Show all" });
            await more.WaitForAsync(new() { Timeout = 20_000 });
            (await EntriesAsync()).Should().Equal("Home", "Users", "Teams & groups", "Marketplace", "Billing", "Setup");
            await more.ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Show less" }).WaitForAsync();
            (await EntriesAsync()).Should().Equal("Home", "Recommended actions", "Users", "Teams & groups", "Roles", "Resources", "Marketplace", "Billing", "Support", "Settings", "Setup", "Reports", "Health", "Security", "All admin centers");
            await AssertAccessibleAsync(page, "the whole navigation");
            await page.GetByRole(AriaRole.Button, new() { Name = "Settings of this admin center" }).ClickAsync();
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Language and time zone" }).WaitForAsync();
            await AssertAccessibleAsync(page, "the gear of the top bar");
            await page.Keyboard.PressAsync("Escape");

            // A page off the short list keeps its section in it.
            await page.GetByRole(AriaRole.Button, new() { Name = "Show less" }).ClickAsync();
            await page.GotoAsync(fx.BaseUrl + "/health");
            await nav.GetByRole(AriaRole.Menuitem, new() { Name = "Message center" }).WaitForAsync(new() { Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Dark mode" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Light mode" }).WaitForAsync();
            await AssertAccessibleAsync(page, "service health in the dark");
            await page.GetByRole(AriaRole.Button, new() { Name = "Need help?" }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog, new() { Name = "Help & support" }).WaitForAsync();
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>docs/11 M-009: cards are removed, added and dragged in place.</summary>
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Home_cards_are_removed_added_and_moved_in_place(int width, int height)
    {
        var tag = "cards" + Guid.NewGuid().ToString("N")[..6];
        var admin = fx.BlueId.Data.AddUser(BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Cards " + tag, "GLOBAL_ADMIN");
        var page = await fx.SignInAsync(admin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/");
            var titles = page.Locator(".ba-home-cards h2");
            var more = page.GetByRole(AriaRole.Button, new() { Name = "More options: Domains" });
            await more.ClickAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, $"card menu {width}x{height}");
            await page.GetByRole(AriaRole.Menuitem, new() { Name = "Remove" }).ClickAsync();
            await more.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Add cards" }).ClickAsync();
            var pane = page.GetByRole(AriaRole.Dialog, new() { Name = "Add cards" });
            await AssertAccessibleAsync(page, $"add cards {width}x{height}");
            await pane.GetByRole(AriaRole.Button, new() { Name = "Add the card Domains" }).ClickAsync();
            await pane.GetByText("Every card is on your home page.").WaitForAsync(new() { Timeout = 20_000 });
            await pane.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
            await more.WaitForAsync(new() { Timeout = 20_000 });
            if (width >= 1366)
            {
                await titles.GetByText("Service health").DragToAsync(titles.GetByText("Users", new() { Exact = true }));
                await page.WaitForFunctionAsync("() => { const at = (x) => [...document.querySelectorAll('.ba-home-cards h2')].find((h) => h.innerText === x).getBoundingClientRect(); return at('Service health').left < at('Users').left || at('Service health').top < at('Users').top; }", null, new() { Timeout = 20_000 });
                await page.ReloadAsync();
                (await titles.First.InnerTextAsync(new() { Timeout = 20_000 })).Should().Be("Service health", "the order is kept for this admin");
            }
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Customizes_the_navigation_and_shows_only_pinned_entries()
    {
        // Its own admin: the pins are saved per person and would change other tests' rail.
        var tag = "nav" + Guid.NewGuid().ToString("N")[..6];
        var admin = fx.BlueId.Data.AddUser(BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Nav " + tag, "GLOBAL_ADMIN");
        var page = await fx.SignInAsync(admin);
        await page.GotoAsync(fx.BaseUrl + "/");
        var nav = page.GetByRole(AriaRole.Navigation, new() { Name = "Navigation" });
        await page.GetByRole(AriaRole.Button, new() { Name = "Customize navigation" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Customize navigation" });
        await dialog.GetByRole(AriaRole.Checkbox, new() { Name = "Sites" }).CheckAsync();
        await dialog.GetByRole(AriaRole.Checkbox, new() { Name = "Contacts" }).CheckAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Move up: Contacts" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Radio, new() { Name = "Show pinned" }).CheckAsync();
        await AssertAccessibleAsync(page, "customize navigation");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        // "Show all" is there before the pins are saved too.
        await nav.GetByRole(AriaRole.Menuitem, new() { Name = "Contacts" }).WaitForAsync(new() { Timeout = 20_000 });
        (await nav.GetByRole(AriaRole.Menuitem).AllInnerTextsAsync()).Select(x => x.Trim()).Should().Equal("Home", "Contacts", "Sites");
        await page.GetByRole(AriaRole.Button, new() { Name = "Show all" }).ClickAsync();
        await nav.GetByRole(AriaRole.Menuitem, new() { Name = "Users" }).WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, "navigation with pins");
        // Choosing a page with the keyboard moves focus to the page, as a page load would (screen readers read it next).
        await nav.GetByRole(AriaRole.Menuitem, new() { Name = "Contacts" }).FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await PageWaits.UrlAsync(page, new Regex("/users/contacts$"));
        await page.WaitForFunctionAsync("() => document.activeElement?.id === 'main'");
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_a_site_changes_its_sharing_and_deletes_it(int width, int height)
    {
        var tag = "st" + Guid.NewGuid().ToString("N")[..6];
        var owner = fx.BlueId.Data.AddUser(BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Owner " + tag);
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/groups/sites");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Sites", Level = 1 }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a site" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a site" });
        await dialog.GetByLabel("Name").FillAsync("Team " + tag);
        await dialog.GetByRole(AriaRole.Combobox, new() { Name = "Owners" }).ClickAsync();
        await page.Keyboard.TypeAsync(tag);
        await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(tag) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        await page.Keyboard.PressAsync("Tab");
        await AssertAccessibleAsync(page, $"add site {width}x{height}");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Add a site" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Team " + tag }).ClickAsync(new() { Timeout = 20_000 });
        var site = fx.Drive.Sites.Values.Single(x => x.Name == "Team " + tag);
        site.Owners.Should().Equal(owner.Id);
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Team " + tag });
        await drawer.GetByRole(AriaRole.Combobox, new() { Name = "Outside sharing" }).ClickAsync();
        await page.Keyboard.TypeAsync("Existing guests");
        await page.Locator(".ant-select-item-option-content").GetByText("Existing guests", new() { Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        await AssertAccessibleAsync(page, $"site {width}x{height}");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await page.GetByText("Site Team " + tag + " saved").WaitForAsync(new() { Timeout = 20_000 });
        site.ExternalSharing.Should().Be("EXISTING_GUESTS");
        // The notice stays while the mouse is on it, and on a phone it lies over the buttons.
        await page.Mouse.MoveAsync(0, height - 1);
        await page.GetByText("Site Team " + tag + " saved").WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = "Delete site Team " + tag + "?" }).GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
        await page.GetByText("Site Team " + tag + " deleted").WaitForAsync(new() { Timeout = 20_000 });
        site.Deleted.Should().BeTrue();
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Finds_a_deleted_site_and_restores_it(int width, int height)
    {
        var tag = "ds" + Guid.NewGuid().ToString("N")[..6];
        var owner = fx.BlueId.Data.AddUser(BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", "Owner " + tag);
        BlueAdmin.IntegrationTests.Fakes.FakeProduct.FakeSite Gone(string name) => new() { TenantId = BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, Name = name, Alias = name.ToLowerInvariant().Replace(' ', '-'), Owners = [owner.Id], Deleted = true };
        var site = Gone("Old team " + tag);
        var other = Gone("Other " + tag);
        other.DeletedBy = owner.Id;
        fx.Drive.Sites[site.Id] = site;
        fx.Drive.Sites[other.Id] = other;
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        async Task ShotAsync(string name)
        {
            if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir) await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{width}x{height}-deleted-sites-{name}.png") });
        }
        await page.GotoAsync(fx.BaseUrl + "/groups/sites");
        await page.Locator(".ba-pivot").GetByText("Deleted sites", new() { Exact = true }).ClickAsync();
        await PageWaits.UrlAsync(page, new Regex("tab=deleted$"));
        await page.GetByText(other.Name, new() { Exact = true }).WaitForAsync(new() { Timeout = 20_000 });
        await page.GetByRole(AriaRole.Columnheader, new() { Name = "Can be restored until" }).WaitForAsync();
        var throwaway = Gone("Throwaway " + tag);
        fx.Drive.Sites[throwaway.Id] = throwaway;
        await page.ReloadAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Delete permanently: " + throwaway.Name }).ClickAsync(new() { Timeout = 20_000 });
        var forGood = page.GetByRole(AriaRole.Dialog, new() { Name = "Delete site " + throwaway.Name + " permanently?" });
        await forGood.WaitForAsync();
        fx.Drive.Sites.ContainsKey(throwaway.Id).Should().BeTrue("nothing happens before the confirmation");
        await AssertAccessibleAsync(page, $"delete site for good {width}x{height}");
        await forGood.GetByRole(AriaRole.Button, new() { Name = "Delete permanently" }).ClickAsync();
        await page.GetByText("Site " + throwaway.Name + " was deleted permanently").WaitForAsync(new() { Timeout = 20_000 });
        fx.Drive.Sites.ContainsKey(throwaway.Id).Should().BeFalse();
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Search deleted sites" }).FillAsync("old team " + tag);
        await page.Keyboard.PressAsync("Enter");
        await page.GetByText(other.Name, new() { Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
        await page.GetByText("Owner " + tag, new() { Exact = true }).WaitForAsync();
        await AssertAccessibleAsync(page, $"deleted sites {width}x{height}");
        await ShotAsync("list");
        await page.GetByRole(AriaRole.Button, new() { Name = "Restore " + site.Name }).ClickAsync();
        var confirm = page.GetByRole(AriaRole.Dialog, new() { Name = "Restore site " + site.Name + "?" });
        await confirm.WaitForAsync();
        site.Deleted.Should().BeTrue("nothing happens before the confirmation");
        await AssertAccessibleAsync(page, $"restore site {width}x{height}");
        await ShotAsync("confirm");
        await confirm.GetByRole(AriaRole.Button, new() { Name = "Restore" }).ClickAsync();
        await page.GetByText("Site " + site.Name + " restored").WaitForAsync(new() { Timeout = 20_000 });
        site.Deleted.Should().BeFalse();
        await page.GetByText("No deleted sites match your search").WaitForAsync(new() { Timeout = 20_000 });

        fx.Drive.HasDeletedSites = false;
        try
        {
            await page.ReloadAsync();
            await page.GetByText("Not supported yet by BlueDrive").WaitForAsync(new() { Timeout = 20_000 });
            (await page.GetByText("No deleted sites").CountAsync()).Should().Be(0);
            await AssertAccessibleAsync(page, $"deleted sites not supported {width}x{height}");
            await ShotAsync("unsupported");
        }
        finally
        {
            fx.Drive.HasDeletedSites = true;
            fx.Drive.Sites.TryRemove(site.Id, out _);
            fx.Drive.Sites.TryRemove(other.Id, out _);
        }
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Moves_mail_in_from_Microsoft_365_with_a_connection_and_a_batch(int width, int height)
    {
        var tag = "mg" + Guid.NewGuid().ToString("N")[..6];
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/setup/migration");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Data migration", Level = 1 }).WaitForAsync();
        await page.GetByText("Connections", new() { Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add connection" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByLabel("Name").FillAsync("Source " + tag);
        await dialog.GetByLabel("Directory (tenant) ID").FillAsync(Guid.NewGuid().ToString());
        await dialog.GetByLabel("Application (client) ID").FillAsync(Guid.NewGuid().ToString());
        await dialog.GetByLabel("Client secret").FillAsync("made-up-" + tag);
        await AssertAccessibleAsync(page, $"add connection {width}x{height}");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await page.GetByRole(AriaRole.Cell, new() { Name = "Source " + tag }).WaitForAsync(new() { Timeout = 20_000 });
        var connection = fx.Mail.MigrationConnections.Values.Single(c => c.Name == "Source " + tag);
        connection.Secret.Should().Be("made-up-" + tag);
        await AssertAccessibleAsync(page, $"connections {width}x{height}");

        await page.GetByText("Batches", new() { Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add batch" }).ClickAsync();
        dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByRole(AriaRole.Combobox, new() { Name = "Connection" }).ClickAsync();
        await page.Keyboard.TypeAsync(tag);
        await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(tag) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        // Enter closes a single select's list; an Escape after it would reach the modal and close it when the list is already gone.
        await page.Locator(".ant-select-dropdown:visible").WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
        await dialog.GetByLabel("Name").FillAsync("Wave " + tag);
        await dialog.GetByLabel("People").FillAsync("source,target\n" + tag + "@source.example," + fx.GlobalAdmin.Upn);
        await dialog.GetByLabel("Start now").UncheckAsync();
        await AssertAccessibleAsync(page, $"add batch {width}x{height}");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Add batch" }).ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Wave " + tag });
        await drawer.GetByText("Not started").First.WaitForAsync(new() { Timeout = 20_000 });
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Start" }).ClickAsync();
        await drawer.GetByText("Done").First.WaitForAsync(new() { Timeout = 20_000 });
        await page.Mouse.MoveAsync(0, 0); // off the button: its hover colour is not what people read
        await AssertAccessibleAsync(page, $"batch {width}x{height}");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Delete batch" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = "Delete batch Wave " + tag + "?" }).GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
        await page.GetByText("Batch Wave " + tag + " deleted").WaitForAsync(new() { Timeout = 20_000 });
        fx.Mail.MigrationBatches.Values.Should().NotContain(b => b.Name == "Wave " + tag);
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Adds_an_administrative_unit_and_puts_a_person_in_it(int width, int height)
    {
        var tag = "au" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(BlueAdmin.IntegrationTests.Infrastructure.BlueAdminFixture.TenantA, tag + "@acme.test", tag + " Member");
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        await page.GotoAsync(fx.BaseUrl + "/roles/org-units");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Administrative units", Level = 1 }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a unit" }).ClickAsync();
        var add = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a unit" });
        await add.GetByLabel("Name").FillAsync("Branch " + tag);
        await AssertAccessibleAsync(page, $"add unit {width}x{height}");
        await add.GetByRole(AriaRole.Button, new() { Name = "Add a unit" }).ClickAsync();

        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Branch " + tag });
        await drawer.GetByLabel("People to add").ClickAsync();
        await page.Keyboard.TypeAsync(person.DisplayName);
        await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(Regex.Escape(person.DisplayName)) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        await page.Keyboard.PressAsync("Tab");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Remove " + person.DisplayName }).WaitForAsync(new() { Timeout = 20_000 });
        var unit = fx.BlueId.Data.OrgUnits.Values.Single(o => o.Name == "Branch " + tag);
        person.OrgUnitId.Should().Be(unit.Id);
        // docs/11 M-144: a group for the unit's admins to manage.
        var group = fx.BlueId.Data.AddGroup(Infrastructure.BlueAdminFixture.TenantA, tag + " Team", "SECURITY", "ASSIGNED");
        await drawer.GetByLabel("Find a group").ClickAsync();
        await page.Keyboard.TypeAsync(group.DisplayName);
        await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(Regex.Escape(group.DisplayName)) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
        await page.Keyboard.PressAsync("Enter");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Add group" }).ClickAsync();
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Remove " + group.DisplayName }).WaitForAsync(new() { Timeout = 20_000 });
        group.OrgUnitId.Should().Be(unit.Id);
        await AssertAccessibleAsync(page, $"unit drawer {width}x{height}");
        if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-unit-drawer.png") });
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Restores_a_deleted_user_from_the_deleted_users_page()
    {
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, "del." + Guid.NewGuid().ToString("N")[..8] + "@acme.test", "Deleted Person");
        person.DeletedAt = DateTimeOffset.UtcNow;
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await page.GotoAsync(fx.BaseUrl + "/users/deleted");
        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Deleted Person" });
        await row.WaitForAsync(new() { Timeout = 20_000 });
        await AssertAccessibleAsync(page, "deleted users");
        (await page.GetByRole(AriaRole.Link, new() { Name = "Export deleted users" }).GetAttributeAsync("href")).Should().Be("/api/users/deleted/export");
        await row.GetByRole(AriaRole.Button, new() { Name = "Restore" }).ClickAsync();
        await page.Locator(".ant-modal-confirm-title").GetByText("Deleted Person is back").WaitForAsync(new() { Timeout = 20_000 });
        // The old password works again, so a new one is offered at once (docs/11 M-100).
        await AssertAccessibleAsync(page, "restored user");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set a new password" }).ClickAsync();
        var password = page.GetByRole(AriaRole.Dialog, new() { Name = "Reset password" });
        await password.GetByRole(AriaRole.Button, new() { Name = "Reset password" }).ClickAsync();
        await page.GetByText("This password is shown only now").WaitForAsync(new() { Timeout = 20_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "I have copied it" }).ClickAsync();
        person.DeletedAt.Should().BeNull();
        await row.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Restores_several_deleted_users_in_one_go()
    {
        // Select several on Deleted users and restore them together, with a result per person (docs/11 M-100).
        var tag = "undel" + Guid.NewGuid().ToString("N")[..6];
        var people = Enumerable.Range(0, 2).Select(i => fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, $"{tag}{i}@acme.test", $"Gone {tag} {i}")).ToList();
        people.ForEach(p => p.DeletedAt = DateTimeOffset.UtcNow);
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users/deleted");
            foreach (var p in people) await page.GetByRole(AriaRole.Checkbox, new() { Name = "Select " + p.DisplayName }).CheckAsync(new() { Timeout = 20_000 });
            await AssertAccessibleAsync(page, "deleted users selected");
            await page.GetByRole(AriaRole.Button, new() { Name = "Restore 2 users" }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Completed").WaitForAsync(new() { Timeout = 30_000 });
            people.Should().OnlyContain(p => p.DeletedAt == null);
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Offboards_a_user_with_preview_then_run()
    {
        var leaver = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, "leaver" + Guid.NewGuid().ToString("N")[..4] + "@acme.test", "Leaving Person");
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        await page.GotoAsync(fx.BaseUrl + "/users/" + leaver.Id);
        await page.GetByRole(AriaRole.Button, new() { Name = "Offboard user" }).ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Offboard Leaving Person" });
        await drawer.GetByRole(AriaRole.Checkbox).First.WaitForAsync();
        // Start from nothing, then choose the destructive MAIL step: it must ask twice before running.
        var ticked = drawer.Locator("input[type=checkbox]:checked");
        while (await ticked.CountAsync() > 0) await ticked.First.UncheckAsync();
        await drawer.GetByRole(AriaRole.Checkbox, new() { Name = "Delete the data now" }).First.CheckAsync();
        // Converting to a shared mailbox (BlueID 1.24) replaces removing licenses and asks who owns the mailbox.
        var removeLicenses = drawer.GetByRole(AriaRole.Checkbox, new() { Name = "Remove licenses" });
        await removeLicenses.CheckAsync();
        await drawer.GetByRole(AriaRole.Checkbox, new() { Name = "Convert to a shared mailbox" }).CheckAsync();
        (await removeLicenses.IsCheckedAsync()).Should().BeFalse();
        await drawer.GetByText("Mailbox owner").WaitForAsync();
        await AssertAccessibleAsync(page, "offboarding");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Preview" }).ClickAsync();
        await drawer.GetByText("Nothing has changed yet").WaitForAsync();
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Run" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = "These steps can't be undone" }).GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = "Run these steps for Leaving Person now? They can't be undone." }).GetByRole(AriaRole.Button, new() { Name = "Run" }).ClickAsync();
        var result = page.GetByRole(AriaRole.Dialog, new() { Name = "Offboard user" });
        await result.GetByRole(AriaRole.Status).GetByText(new Regex("^Completed")).WaitForAsync(new() { Timeout = 30_000 });
        (await result.InnerTextAsync()).Should().Contain("Done");
        await AssertAccessibleAsync(page, "offboarding result");
        fx.Mail.ExecutedSteps.Should().Contain(x => x.Sub == leaver.Id && x.Step == "wipeData");
        leaver.ResourceKind.Should().Be("SHARED_MAILBOX");
        await page.Context.CloseAsync();
    }
}
