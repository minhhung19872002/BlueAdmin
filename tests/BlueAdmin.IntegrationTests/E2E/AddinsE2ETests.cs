using System.Text;
using System.Text.RegularExpressions;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using FluentAssertions;
using Microsoft.Playwright;

namespace BlueAdmin.IntegrationTests.E2E;

/// <summary>Add-ins of BlueOffice (P-OFFICE-15; docs/11 M-203, M-204), with BlueOffice connected.</summary>
public sealed class AddinsE2ETests(OfficeE2EFixture fx) : IClassFixture<OfficeE2EFixture>
{
    private static FilePayload Manifest(string id, string version) => new()
    {
        Name = "manifest.json", MimeType = "application/json",
        Buffer = Encoding.UTF8.GetBytes($$"""{"id":"{{id}}","name":{"en":"Hello {{id}}","vi":"Chào {{id}}"},"version":"{{version}}","permissions":["document.read"],"allowedOrigins":["https://api.example.vn"]}"""),
    };

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Deploys_an_add_in_changes_who_gets_it_and_removes_it(int width, int height)
    {
        var id = "vn.example.a" + width;
        var office = fx.Office!;
        var person = fx.BlueId.Data.AddUser(Infrastructure.BlueAdminFixture.TenantA, $"addin{width}@acme.test", $"Addin{width} Person");
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/addins");
            await page.GetByRole(AriaRole.Button, new() { Name = "Deploy add-in" }).ClickAsync(new() { Timeout = 20_000 });
            var deploy = page.GetByRole(AriaRole.Dialog, new() { Name = "Deploy add-in" });
            await deploy.GetByLabel("Manifest file (.json)", new() { Exact = true }).SetInputFilesAsync(new FilePayload { Name = "x.json", MimeType = "application/json", Buffer = Encoding.UTF8.GetBytes("<OfficeApp/>") });
            await deploy.GetByText("This file is not a valid add-in manifest.").WaitForAsync(new() { Timeout = 10_000 });
            await deploy.GetByLabel("Manifest file (.json)", new() { Exact = true }).SetInputFilesAsync(Manifest(id, "1.0.0"));
            await deploy.GetByText("https://api.example.vn").WaitForAsync(new() { Timeout = 10_000 });
            await CheckAsync(page, "addin-deploy", width, height);
            await deploy.GetByRole(AriaRole.Button, new() { Name = "Deploy", Exact = true }).ClickAsync();
            var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Hello " + id });
            await row.WaitForAsync(new() { Timeout = 20_000 });
            office.Addins![id].Mode.Should().Be("EVERYONE");
            await CheckAsync(page, "addins", width, height);

            await row.GetByRole(AriaRole.Button, new() { Name = "Hello " + id }).ClickAsync();
            var pane = page.GetByRole(AriaRole.Dialog, new() { Name = "Hello " + id });
            await pane.GetByText("Specific users or groups").ClickAsync();
            (await pane.GetByRole(AriaRole.Button, new() { Name = "Update" }).IsDisabledAsync()).Should().BeTrue("nobody is chosen yet");
            await pane.GetByRole(AriaRole.Combobox, new() { Name = "People" }).ClickAsync();
            await page.Keyboard.TypeAsync(person.DisplayName);
            await page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex(Regex.Escape(person.DisplayName)) }).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
            await page.Keyboard.PressAsync("Enter");
            await page.Keyboard.PressAsync("Tab");
            await pane.GetByRole(AriaRole.Switch, new() { Name = "Trust this add-in" }).ClickAsync();
            await pane.GetByLabel("I have an address (URL) for the manifest").CheckAsync();
            await pane.GetByLabel("Manifest address").FillAsync("http://addins.example.vn/hello.json");
            await pane.GetByRole(AriaRole.Button, new() { Name = "Read manifest" }).ClickAsync();
            await pane.GetByText("The address must start with https://").WaitForAsync(new() { Timeout = 10_000 });
            fx.ManifestSite.Files[$"https://addins.example.vn/{id}.json"] = Encoding.UTF8.GetString(Manifest(id, "1.1.0").Buffer);
            await pane.GetByLabel("Manifest address").FillAsync($"https://addins.example.vn/{id}.json");
            await pane.GetByRole(AriaRole.Button, new() { Name = "Read manifest" }).ClickAsync();
            await pane.GetByText("The manifest was read").WaitForAsync(new() { Timeout = 10_000 });
            await CheckAsync(page, "addin-pane", width, height);
            await pane.GetByRole(AriaRole.Button, new() { Name = "Update" }).ClickAsync();
            await pane.GetByText("1.1.0").WaitForAsync(new() { Timeout = 20_000 });
            var kept = office.Addins[id];
            kept.Mode.Should().Be("SPECIFIC");
            kept.Users.Should().Equal(person.Id);
            kept.Trusted.Should().BeTrue();
            (await fx.AuditRowsAsync("addin.update", id)).Should().Contain("Hello " + id);

            await pane.GetByRole(AriaRole.Button, new() { Name = "Remove add-in" }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog, new() { Name = $"Remove Hello {id}?" }).GetByRole(AriaRole.Button, new() { Name = "Remove add-in" }).ClickAsync();
            await row.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 20_000 });
            office.Addins.Should().NotContainKey(id);
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Says_that_add_ins_are_off_at_BlueOffice_and_keeps_others_out()
    {
        var kept = fx.Office!.Addins;
        fx.Office.Addins = null;
        var page = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/settings/addins");
            await page.GetByText("Add-ins are turned off in BlueOffice.").WaitForAsync(new() { Timeout = 20_000 });
        }
        finally
        {
            fx.Office.Addins = kept;
            await page.Context.CloseAsync();
        }
        var other = await fx.SignInAsync(fx.BillingAdmin);
        (await other.EvaluateAsync<int>("async () => (await fetch('/api/addins')).status")).Should().Be(403);
        await other.Context.CloseAsync();
    }

    private static async Task CheckAsync(IPage page, string name, int width, int height)
    {
        // The drawer slides in: axe reads colours half way as too faint.
        await page.WaitForTimeoutAsync(500);
        if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{width}x{height}-{name}.png") });
        var axe = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"] } });
        axe.Violations.Where(v => v.Impact is "serious" or "critical").Select(v => v.Id + ": " + string.Join(" | ", v.Nodes.Select(n => n.Html))).Should().BeEmpty($"WCAG 2.1 AA on {name} {width}x{height}");
    }
}
