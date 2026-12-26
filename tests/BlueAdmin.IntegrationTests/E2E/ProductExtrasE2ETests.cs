using System.Text.Json;
using System.Text.RegularExpressions;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Playwright;

namespace BlueAdmin.IntegrationTests.E2E;

internal static class ExtrasChecks
{
    public static ILocator Button(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex($"(^| ){Regex.Escape(name)}$") });

    /// <summary>The dialog on top fits, the page has no serious axe finding, and a screenshot is kept where BA_E2E_SHOTS says.</summary>
    public static async Task LookAsync(IPage page, string name, bool dialog = true)
    {
        await PageWaits.IdleAsync(page, name);
        await page.WaitForFunctionAsync("() => document.getAnimations().every((a) => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
        if (Environment.GetEnvironmentVariable("BA_E2E_SHOTS") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            await page.ScreenshotAsync(new() { Path = Path.Combine(dir, $"{name}-{page.ViewportSize!.Width}.png"), FullPage = !dialog });
        }
        (await page.EvaluateAsync<string[]>(dialog ? DirectoryPanelsLayoutE2ETests.FaultsScript : ResponsiveLayoutE2ETests.MeasureScript)).Should().BeEmpty(name);
        (await AdminFlowsE2ETests.SeriousAxeViolationsAsync(page)).Should().BeEmpty(name);
    }
}

/// <summary>A group's mail settings kept by BlueMail (P-MAIL-22), and what is said while BlueMail does not have a part yet.</summary>
[Collection(E2ECollection.Name)]
[Trait("Category", "E2E")]
public sealed class GroupMailE2ETests(E2EFixture fx)
{
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task Outside_senders_and_mail_contacts_of_a_group_are_changed_on_its_mail_tab(int width, int height)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "Dealers " + tag, "DISTRIBUTION");
        group.Mail = $"dealers{tag}@acme.test";
        var contact = new FakeProduct.FakeContact { TenantId = BlueAdminFixture.TenantA };
        contact.Fields["displayName"] = JsonSerializer.SerializeToElement("Dealer " + tag);
        contact.Fields["email"] = JsonSerializer.SerializeToElement($"{tag}@dealer.example");
        fx.Mail.Contacts[contact.Id] = contact;
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        page.SetDefaultTimeout(20_000);
        try
        {
            async Task OpenAsync()
            {
                await page.GotoAsync($"{fx.BaseUrl}/groups/{group.Id}");
                await page.GetByRole(AriaRole.Tab, new() { Name = "Mail", Exact = true }).ClickAsync();
            }
            await OpenAsync();
            await page.GetByText("Not supported yet by BlueMail").WaitForAsync();

            fx.Mail.Extended = true;
            var mail = fx.Mail.GroupMail[group.Id] = new FakeProduct.FakeGroupMail { WhoCanPost = "MEMBERS" };
            mail.Others.Add("typed@partner.example");
            await OpenAsync();
            await page.GetByRole(AriaRole.Switch, new() { Name = "Let people outside the organization email this group" }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Switch, new() { Name = "Let people outside the organization email this group" })).ToBeCheckedAsync();
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Find a mail contact" }).FillAsync(tag);
            await page.Locator(".ant-select-item-option-content", new() { HasText = "Dealer " + tag }).ClickAsync();
            await ExtrasChecks.Button(page, "Add contact").ClickAsync();
            await page.GetByText($"{tag}@dealer.example", new() { Exact = true }).WaitForAsync();
            await page.GetByText("only members may write").WaitForAsync();
            mail.Contacts.Should().Equal(contact.Id);
            mail.AllowExternalSenders.Should().BeTrue();
            await ExtrasChecks.LookAsync(page, "group-mail");

            await ExtrasChecks.Button(page, $"Remove Dealer {tag}").ClickAsync();
            await page.GetByRole(AriaRole.Tooltip).GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
            await page.GetByText("No mail contacts in this group").WaitForAsync();
            mail.Contacts.Should().BeEmpty();
        }
        finally
        {
            fx.Mail.Extended = false;
            await page.Context.CloseAsync();
        }
    }
}

/// <summary>The Add-ins page (P-OFFICE-15) in an installation that has BlueOffice.</summary>
[Collection(OfficeE2ECollection.Name)]
[Trait("Category", "E2E")]
public sealed class AddinsE2ETests(OfficeE2EFixture fx)
{
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(375, 812)]
    public async Task An_add_in_is_deployed_updated_and_removed(int width, int height)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var id = "test.acme.a" + tag;
        var name = "Lookup " + tag;
        var page = await fx.SignInAsync(fx.GlobalAdmin, width, height);
        page.SetDefaultTimeout(20_000);
        byte[] File(string version, params string[] permissions)
        {
            var m = Phase11AddinsTests.Manifest(id, version, name);
            m["permissions"] = permissions;
            return JsonSerializer.SerializeToUtf8Bytes(m);
        }
        Task ChooseAsync(byte[] file) => page.Locator("input[type=file]").SetInputFilesAsync(new FilePayload { Name = "manifest.json", MimeType = "application/json", Buffer = file });
        try
        {
            await page.GotoAsync($"{fx.BaseUrl}/settings/addins");
            await page.GetByText("Not supported yet by BlueOffice").WaitForAsync();
            await ExtrasChecks.LookAsync(page, "addins-unsupported", dialog: false);

            fx.Office.Extended = true;
            await page.ReloadAsync();
            await ExtrasChecks.Button(page, "Deploy an add-in").ClickAsync();
            await ChooseAsync("{ not json"u8.ToArray());
            await page.GetByText("This is not a valid add-in manifest.").WaitForAsync();
            await ChooseAsync(File("1.0.0", "selection"));
            await page.GetByText("Read what is selected").WaitForAsync();
            await page.GetByRole(AriaRole.Radio, new() { Name = "It appears for them automatically" }).CheckAsync();
            await page.GetByText("You agree to the permissions above").WaitForAsync();
            await ExtrasChecks.LookAsync(page, "addins-review");
            await ExtrasChecks.Button(page, "Deploy").ClickAsync();
            await page.GetByText("Deployed: Everyone in the organization").WaitForAsync();
            await ExtrasChecks.LookAsync(page, "addins-list", dialog: false);

            await ExtrasChecks.Button(page, name).ClickAsync();
            await page.GetByRole(AriaRole.Dialog, new() { Name = name }).GetByText("https://addins.acme.test").WaitForAsync();
            await ExtrasChecks.LookAsync(page, "addins-panel");
            await ExtrasChecks.Button(page, "Update").ClickAsync();
            await ChooseAsync(File("1.1.0", "selection", "write-document"));
            var update = page.GetByRole(AriaRole.Dialog, new() { Name = "Update " + name });
            await update.GetByText("1.0.0 → 1.1.0").WaitForAsync();
            await update.GetByText("New", new() { Exact = true }).WaitForAsync();
            await ExtrasChecks.LookAsync(page, "addins-update");
            await update.GetByRole(AriaRole.Button, new() { Name = "Update", Exact = true }).ClickAsync();
            await page.GetByText($"Add-in {name} updated").WaitForAsync();
            fx.Office.Addins[BlueAdminFixture.TenantA + "/" + id].Mode.Should().Be("DEPLOYED", "an update keeps who has it");

            await ExtrasChecks.Button(page, "Remove").ClickAsync();
            await page.GetByRole(AriaRole.Tooltip).GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
            await page.GetByText("No add-ins").WaitForAsync();
            fx.Office.Addins.Should().NotContainKey(BlueAdminFixture.TenantA + "/" + id);
        }
        finally
        {
            fx.Office.Extended = false;
            await page.Context.CloseAsync();
        }
    }
}
