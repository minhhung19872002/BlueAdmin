using FluentAssertions;
using Microsoft.Playwright;

namespace BlueAdmin.IntegrationTests.E2E;

/// <summary>
/// Layout on the four screen sizes the product owner asked for (phone 375×812, tablet 768×1024, laptop 1366×768, desktop 1920×1080),
/// light and dark: no page scrolls sideways, nothing sticks out of the window (unless it sits in its own scrolling box), no button,
/// tag or menu entry spills its text, the page heading is not hidden under the top bar, and the menu collapses on narrow screens.
/// Set BA_E2E_SHOTS to a folder to keep a full-page screenshot of every page.
/// </summary>
[Collection(E2ECollection.Name)]
[Trait("Category", "E2E")]
public sealed class ResponsiveLayoutE2ETests(E2EFixture fx)
{
    internal static readonly string[] Paths = ["/", "/admin-centers", "/api-access", "/billing", "/billing/accounts", "/billing/bills", "/billing/licenses", "/billing/licenses?tab=auto-claim", "/billing/marketplace", "/billing/notifications", "/groups", "/groups/deleted", "/groups/policies", "/groups/resources", "/groups/shared-mailboxes", "/groups/sites", "/groups/sites?tab=deleted", "/health", "/health/directory-sync", "/health/feedback", "/health/network", "/health/network?tab=locations", "/health/network?tab=test", "/messages", "/recommendations", "/reports", "/reports/adoption", "/reports/messages", "/reports/audit", "/reports/experience", "/security", "/roles", "/roles/org-units", "/settings", "/settings/apps", "/settings/apps?tab=catalog", "/settings/apps?tab=external", "/settings/apps?tab=requests", "/settings/apps?tab=controls", "/settings/cross-tenant", "/settings/profile", "/settings/security", "/settings/services", "/setup", "/setup/domains", "/setup/migration", "/support", "/users", "/users/contacts", "/users/deleted", "/users/guests"];

    /// <summary>Layout faults on the page as it is now, each "what: where".</summary>
    internal const string MeasureScript = """
        () => {
          const vw = document.documentElement.clientWidth;
          const faults = [];
          const name = (el) => {
            const id = el.id ? '#' + el.id : '';
            const cls = [...el.classList].filter((c) => !c.startsWith('css-')).slice(0, 2).map((c) => '.' + c).join('');
            const text = (el.innerText || el.getAttribute('aria-label') || '').trim().replace(/\s+/g, ' ').slice(0, 40);
            return `${el.tagName.toLowerCase()}${id}${cls}${text ? ' "' + text + '"' : ''}`;
          };
          const visible = (el, r) => {
            if (r.width < 2 || r.height < 2) return false;
            const s = getComputedStyle(el);
            return s.visibility !== 'hidden' && s.display !== 'none' && s.opacity !== '0' && s.clipPath === 'none' && s.clip === 'auto';
          };
          // Inside a box that scrolls or clips sideways (a table, a tab bar, a drawer): that box handles the overflow.
          const boxed = (el) => {
            for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
              if (/(auto|scroll|hidden|clip)/.test(getComputedStyle(p).overflowX)) return true;
            }
            return false;
          };
          if (document.documentElement.scrollWidth > vw) faults.push(`page scrolls sideways: ${document.documentElement.scrollWidth}px in ${vw}px`);
          for (const el of document.querySelectorAll('body *')) {
            const r = el.getBoundingClientRect();
            if (!visible(el, r)) continue;
            // Partly on screen and partly off (wholly off-screen content, like the skip link, is hidden on purpose).
            if ((r.right > vw + 1 || r.left < -1) && r.right > 0 && r.left < vw && !boxed(el)) faults.push(`outside the window (${Math.round(r.left)}–${Math.round(r.right)}px): ${name(el)}`);
            if (el.matches('button, .ant-btn, .ant-tag, .ant-menu-title-content, .ant-segmented-item-label, .ant-tabs-tab-btn, .ant-badge, .ant-statistic-title')) {
              const s = getComputedStyle(el);
              if (s.textOverflow !== 'ellipsis' && el.scrollWidth > el.clientWidth + 1 && el.clientWidth > 0) faults.push(`text spills out of: ${name(el)}`);
            }
          }
          // Cards are packed by measured height: one that grew after its data came must not cover the next, nor the foot of the page.
          const cards = [...document.querySelectorAll('.ba-home-cards .ant-card, .ba-footer')].map((el) => [name(el), el.getBoundingClientRect()]);
          cards.forEach(([n, a], i) => cards.slice(i + 1).forEach(([m, b]) => {
            if (a.left < b.right - 1 && b.left < a.right - 1 && a.top < b.bottom - 1 && b.top < a.bottom - 1) faults.push(`covers another: ${n} and ${m}`);
          }));
          const texts = [...document.querySelectorAll('svg text')].map((el) => [el.textContent.trim(), el.getBoundingClientRect()]);
          texts.forEach(([n, a], i) => texts.slice(i + 1).forEach(([m, b]) => {
            if (a.left < b.right - 1 && b.left < a.right - 1 && a.top < b.bottom - 4 && b.top < a.bottom - 4) faults.push(`chart text covers another: ${n} and ${m}`);
          }));
          // The page heading must not sit under the top bar.
          const h1 = document.querySelector('h1');
          const bar = document.querySelector('header');
          if (h1 && bar) {
            const a = h1.getBoundingClientRect(), b = bar.getBoundingClientRect();
            const s = getComputedStyle(bar);
            if ((s.position === 'fixed' || s.position === 'sticky') && a.top < b.bottom - 1 && a.bottom > b.top && a.right > b.left && a.left < b.right) faults.push(`heading under the top bar: ${name(h1)}`);
          }
          return [...new Set(faults)].slice(0, 20);
        }
        """;

    [Theory]
    [InlineData(375, 812, false, "en")]
    [InlineData(375, 812, true, "en")]
    [InlineData(768, 1024, false, "en")]
    [InlineData(768, 1024, true, "en")]
    [InlineData(1366, 768, false, "en")]
    [InlineData(1366, 768, true, "en")]
    [InlineData(1920, 1080, false, "en")]
    [InlineData(1920, 1080, true, "en")]
    [InlineData(320, 640, false, "vi")] // WCAG 1.4.10 reflow, with the longer Vietnamese labels
    public async Task Every_page_fits_the_screen(int width, int height, bool dark, string lang)
    {
        var shots = Environment.GetEnvironmentVariable("BA_E2E_SHOTS");
        var vi = lang == "vi";
        var navLabel = vi ? "Điều hướng" : "Navigation";
        var page = await fx.SignInAsync(lang == "vi" ? fx.VietnameseAdmin : fx.GlobalAdmin, width, height, dark);
        try
        {
            var faults = new List<string>();
            foreach (var path in Paths)
            {
                await page.GotoAsync(fx.BaseUrl + path);
                await PageWaits.HeadingAsync(page, path, fx.ServerLog);
                await PageWaits.IdleAsync(page, path, fx.ServerLog);
                await page.WaitForTimeoutAsync(250); // entry animations
                foreach (var f in await page.EvaluateAsync<string[]>(MeasureScript)) faults.Add($"{path}: {f}");
                if (!string.IsNullOrEmpty(shots))
                {
                    Directory.CreateDirectory(shots);
                    var file = $"{width}x{height}{(dark ? "-dark" : "")}{(lang == "en" ? "" : "-" + lang)}{(path == "/" ? "-home" : path.Replace('/', '-').Replace("?tab=", "-"))}.png";
                    await page.ScreenshotAsync(new() { Path = Path.Combine(shots, file), FullPage = true });
                }
            }
            faults.Should().BeEmpty($"every page fits {width}×{height}{(dark ? " dark" : "")} ({lang}); found:\n{string.Join("\n", faults)}\n");

            // As in the Microsoft 365 admin center: phones open the menu as a drawer from the top bar; tablets show a rail of icons
            // that expands; wide screens show the whole menu, which folds to the rail.
            await page.GotoAsync(fx.BaseUrl + "/users");
            await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).First.WaitForAsync(new() { Timeout = 20_000 });
            var nav = page.GetByRole(AriaRole.Navigation, new() { Name = vi ? "Điều hướng" : "Navigation", Exact = true });
            async Task<int> NavWidthAsync() => await page.EvaluateAsync<int>($"Math.round(document.querySelector('nav[aria-label=\"{navLabel}\"]').getBoundingClientRect().width)");
            if (width < 768)
            {
                (await nav.IsVisibleAsync()).Should().BeFalse($"the menu is folded away at {width} px");
                await page.GetByRole(AriaRole.Button, new() { Name = vi ? "Mở thanh điều hướng" : "Open navigation" }).ClickAsync();
                await nav.WaitForAsync();
                (await AdminFlowsE2ETests.SeriousAxeViolationsAsync(page)).Should().BeEmpty($"WCAG 2.1 AA with the menu drawer open at {width} px");
                await nav.GetByRole(AriaRole.Menuitem, new() { Name = vi ? "Trang chủ" : "Home" }).ClickAsync();
                await PageWaits.UrlAsync(page, fx.BaseUrl + "/");
                await nav.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            }
            else if (width < 992)
            {
                (await NavWidthAsync()).Should().BeLessThan(64, $"a rail of icons at {width} px");
                (await AdminFlowsE2ETests.SeriousAxeViolationsAsync(page)).Should().BeEmpty($"WCAG 2.1 AA with the rail of icons at {width} px");
                await page.GetByRole(AriaRole.Button, new() { Name = "Expand navigation" }).ClickAsync();
                await page.WaitForFunctionAsync($"() => document.querySelector('nav[aria-label=\"{navLabel}\"]').getBoundingClientRect().width > 200");
            }
            else
            {
                (await NavWidthAsync()).Should().BeGreaterThan(200, $"the whole menu at {width} px");
                await page.GetByRole(AriaRole.Button, new() { Name = "Collapse navigation" }).ClickAsync();
                await page.WaitForFunctionAsync($"() => document.querySelector('nav[aria-label=\"{navLabel}\"]').getBoundingClientRect().width < 64");
                (await page.EvaluateAsync<int>("document.querySelector('h1').getBoundingClientRect().left")).Should().BeLessThan(120, "the page takes the room of the folded menu");
                await page.GetByRole(AriaRole.Button, new() { Name = "Expand navigation" }).ClickAsync();
            }
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    /// <summary>Words cut in two by the end of a table cell's line, ratings on several lines, and card titles that end in "…".</summary>
    private const string CutTextScript = """
        () => {
          const cut = [];
          for (const cell of document.querySelectorAll('.ba-table-scroll .ant-table-cell')) {
            const walk = document.createTreeWalker(cell, NodeFilter.SHOW_TEXT);
            for (let n = walk.nextNode(); n; n = walk.nextNode()) {
              for (const m of n.data.matchAll(/[\p{L}\p{M}]{2,}/gu)) {
                const r = document.createRange();
                r.setStart(n, m.index);
                r.setEnd(n, m.index + m[0].length);
                if (new Set([...r.getClientRects()].map((b) => Math.round(b.top))).size > 1) cut.push(`word broken: ${m[0]}`);
              }
            }
          }
          for (const el of document.querySelectorAll('.ant-card-head-title')) {
            for (const x of [el, ...el.querySelectorAll('*')]) if (x.scrollWidth > x.clientWidth + 1 && x.clientWidth > 0) cut.push(`title cut: ${el.textContent}`);
          }
          for (const r of document.querySelectorAll('.ant-table-cell .ant-rate')) if (new Set([...r.children].map((x) => Math.round(x.getBoundingClientRect().top))).size > 1) cut.push('stars under each other');
          return [...new Set(cut)];
        }
        """;

    [Fact]
    public async Task A_phone_shows_whole_words_in_tables_and_whole_card_titles()
    {
        var page = await fx.SignInAsync(fx.VietnameseAdmin, 375, 812);
        try
        {
            var cut = new List<string>();
            foreach (var path in new[] { "/recommendations", "/health", "/health/feedback", "/security", "/reports/adoption" })
            {
                await page.GotoAsync(fx.BaseUrl + path);
                await PageWaits.HeadingAsync(page, path, fx.ServerLog);
                await PageWaits.IdleAsync(page, path, fx.ServerLog);
                foreach (var c in await page.EvaluateAsync<string[]>(CutTextScript)) cut.Add($"{path}: {c}");
            }
            cut.Should().BeEmpty($"words and titles are whole; found: {string.Join("; ", cut)}");
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task The_services_filter_of_the_audit_log_has_room_for_a_choice()
    {
        var page = await fx.SignInAsync(fx.GlobalAdmin, 1366, 768);
        try
        {
            await page.GotoAsync(fx.BaseUrl + "/reports/audit");
            var box = await page.Locator(".ant-form-item").Filter(new() { HasText = "Services" }).Locator(".ant-select").BoundingBoxAsync();
            box!.Width.Should().BeGreaterThan(150);
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }
}
