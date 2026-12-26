using System.Text.RegularExpressions;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Playwright;

namespace BlueAdmin.IntegrationTests.E2E;

/// <summary>Panels and dialogs of people, groups, units and roles on a phone, with long names and addresses: nothing is cut off or covered.</summary>
[Collection(E2ECollection.Name)]
public sealed class DirectoryPanelsLayoutE2ETests(E2EFixture fx)
{
    /// <summary>What is wrong in the panel or dialog on top. A drawer clips what does not fit, so the page itself does not scroll sideways.</summary>
    internal const string FaultsScript = """
        () => {
          const faults = [];
          const box = [...document.querySelectorAll('[role=dialog]')].filter((e) => e.getBoundingClientRect().width > 0).at(-1);
          const edge = Math.min(document.documentElement.clientWidth, box.getBoundingClientRect().right);
          for (const el of box.querySelectorAll('*')) {
            const r = el.getBoundingClientRect();
            // A table scrolls sideways on purpose; a tab bar has its own "more" button.
            if (r.width < 2 || r.height < 2 || el.closest('.ba-table-scroll, .ant-tabs-nav')) continue;
            if (r.right > edge + 1) faults.push(`cut off at ${Math.round(r.right)} of ${edge}: ${el.tagName} ${(el.innerText || el.className).toString().slice(0, 50)}`);
          }
          // Text can run out of a box that itself fits.
          const texts = document.createTreeWalker(box, NodeFilter.SHOW_TEXT);
          for (let n = texts.nextNode(); n; n = texts.nextNode()) {
            const s = getComputedStyle(n.parentElement);
            if (s.textOverflow === 'ellipsis' || n.parentElement.closest('.ba-table-scroll, .ant-tabs-nav, .ant-select')) continue;
            const range = document.createRange();
            range.selectNodeContents(n);
            const right = Math.max(0, ...[...range.getClientRects()].filter((r) => r.height > 2).map((r) => r.right));
            if (right > edge + 1) faults.push(`text runs out at ${Math.round(right)} of ${edge}: ${n.data.slice(0, 50)}`);
          }
          const title = box.querySelector('.ant-modal-title'), cross = box.querySelector('.ant-modal-close');
          if (title && cross) {
            const range = document.createRange();
            range.selectNodeContents(title);
            const c = cross.getBoundingClientRect();
            if ([...range.getClientRects()].some((t) => t.right > c.left && t.left < c.right && t.bottom > c.top && t.top < c.bottom)) faults.push('title under the cross');
          }
          for (const el of box.querySelectorAll('td input[type=text]')) {
            if (el.getBoundingClientRect().width < 100) faults.push('box too narrow to type in: ' + el.getAttribute('aria-label'));
          }
          return faults;
        }
        """;

    [Fact]
    public async Task Fits_long_names_and_addresses_on_a_phone()
    {
        const string longName = "Nguyễn Thị Minh Khai (Kinh doanh miền Bắc)";
        var tag = Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var tenant = BlueAdminFixture.TenantA;
        var person = data.AddUser(tenant, $"{tag}.nguyenthiminhkhai.phongkinhdoanhmienbac@acme.test", longName);
        person.Aliases.Add($"{tag}.khai@acme.test");
        var group = data.AddGroup(tenant, "Sales north " + tag);
        group.Members.Add(("user", person.Id));
        group.Owners.Add(person.Id);
        var unit = new Fakes.FakeOrgUnit { TenantId = tenant, Name = "Branch " + tag };
        data.OrgUnits[unit.Id] = unit;
        person.OrgUnitId = unit.Id;
        person.AdminRoles.Add("HELPDESK_ADMIN");
        person.ScopedAdminRoles.Add(("HELPDESK_ADMIN", unit.Id));

        var page = await fx.SignInAsync(fx.GlobalAdmin, 375, 812);
        page.SetDefaultTimeout(20_000);
        var faults = new List<string>();
        async Task CheckAsync(string where, ILocator shown)
        {
            await shown.First.WaitForAsync();
            // Measured once the panel has slid in.
            await page.WaitForFunctionAsync("() => document.getAnimations().every((a) => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
            faults.AddRange((await page.EvaluateAsync<string[]>(FaultsScript)).Select(f => $"{where}: {f}"));
        }

        // An icon before the text is part of the name.
        ILocator Button(string name) => page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex($"(^| ){Regex.Escape(name)}$") });
        try
        {
            await page.GotoAsync($"{fx.BaseUrl}/groups/{group.Id}");
            await page.GetByRole(AriaRole.Tab, new() { Name = "Members" }).ClickAsync();
            await CheckAsync("group members", Button("Add member"));

            await page.GotoAsync($"{fx.BaseUrl}/roles/org-units");
            await Button(unit.Name).ClickAsync();
            await CheckAsync("unit", page.GetByText(person.Upn));

            await page.GotoAsync($"{fx.BaseUrl}/roles");
            await Button("Helpdesk administrator").ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Assigned" }).ClickAsync();
            await CheckAsync("people with a role", page.GetByRole(AriaRole.Dialog).GetByText(person.Upn));

            foreach (var (open, title) in new[] { ("Manage groups", "Groups for "), ("Manage roles", "Admin roles for "), ("Manage email addresses", "Email addresses of "), ("Reset password", "Reset password for ") })
            {
                await page.GotoAsync($"{fx.BaseUrl}/users/{person.Id}");
                await Button(open).ClickAsync();
                await CheckAsync(open, page.GetByRole(AriaRole.Dialog, new() { Name = title + longName }));
            }

            await page.GotoAsync($"{fx.BaseUrl}/users");
            await Button("Add multiple users").ClickAsync();
            await Button("Add a row").ClickAsync();
            await CheckAsync("import", page.GetByLabel("User name 2"));
            string.Join("\n", faults).Should().BeEmpty();
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task Breaks_the_text_of_a_table_cell_between_words()
    {
        fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, $"{Guid.NewGuid().ToString("N")[..8]}@acme.test", "Trần Văn Bình");
        var page = await fx.SignInAsync(fx.VietnameseAdmin, 375, 812);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/users");
            var cell = page.GetByRole(AriaRole.Cell, new() { Name = "Chưa có giấy phép", Exact = true }).GetByText("Chưa có giấy phép").First;
            await cell.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });
            var broken = await cell.EvaluateAsync<string[]>("""
                (el) => [...el.firstChild.data.matchAll(/\S+/g)].filter((m) => {
                  const range = document.createRange();
                  range.setStart(el.firstChild, m.index);
                  range.setEnd(el.firstChild, m.index + m[0].length);
                  return new Set([...range.getClientRects()].map((r) => Math.round(r.top))).size > 1;
                }).map((m) => m[0])
                """);
            broken.Should().BeEmpty();
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }
}
