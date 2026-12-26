using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using Microsoft.Playwright;

namespace BlueAdmin.IntegrationTests.E2E;

/// <summary>
/// End-to-end (spec 9): BlueAdmin on a real HTTP port serving the built web, the fake BlueID and fake products on theirs, and a real
/// Chrome driven by Playwright. Needs the web build (cd web &amp;&amp; npm run build) and Chrome (or BA_E2E_CHANNEL=chromium after
/// "playwright install chromium").
/// </summary>
public class E2EFixture : BlueAdminFixture
{
    protected override bool RealServer => true;

    public IPlaywright Playwright { get; private set; } = null!;
    public IBrowser Browser { get; private set; } = null!;
    public FakeUser VietnameseAdmin { get; private set; } = null!;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        VietnameseAdmin = BlueId.Data.AddUser(TenantA, "quantri@acme.test", "Quản Trị Viên", "GLOBAL_ADMIN");
        VietnameseAdmin.Locale = "vi";
        VietnameseAdmin.TimeZone = "Asia/Ho_Chi_Minh";
        Playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("BA_E2E_CHANNEL") ?? "chrome";
        Browser = await Playwright.Chromium.LaunchAsync(new() { Channel = channel == "chromium" ? null : channel, Headless = true });
    }

    public override async Task DisposeAsync()
    {
        if (Browser is not null) await Browser.DisposeAsync();
        Playwright?.Dispose();
        await base.DisposeAsync();
    }

    /// <summary>Opens BlueAdmin as <paramref name="user"/>: the app sends the browser to BlueID (fake) and back, as in production.</summary>
    public async Task<IPage> SignInAsync(FakeUser user, int width = 1366, int height = 768, bool dark = false)
    {
        BlueId.NextUserUpn = user.Upn;
        var context = await Browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = width, Height = height },
            Locale = user.Locale,
            TimezoneId = user.TimeZone,
            ReducedMotion = ReducedMotion.Reduce,
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
        });
        var page = await context.NewPageAsync();
        PageWaits.Watch(page);
        await page.GotoAsync(BaseUrl + "/");
        await PageWaits.HeadingAsync(page, "/ after signing in", ServerLog);
        if (user.Locale?.StartsWith("vi", StringComparison.Ordinal) == true)
        {
            // English is the default whatever the browser or BlueID profile says; a Vietnamese admin picks Vietnamese in settings.
            await page.EvaluateAsync(@"async () => {
                const csrf = document.cookie.split('; ').find(c => c.startsWith('__Host-ba-csrf='))?.split('=')[1];
                const me = await (await fetch('/api/me')).json();
                const r = await fetch('/api/me/prefs', { method: 'PUT', headers: { 'Content-Type': 'application/json', 'X-BA-CSRF': csrf },
                  body: JSON.stringify({ ...me.prefs, locale: 'vi' }) });
                if (!r.ok) throw new Error('prefs ' + r.status);
            }");
            await page.ReloadAsync();
            await PageWaits.HeadingAsync(page, "/ after signing in", ServerLog);
        }
        return page;
    }
}

/// <summary>The same with BlueOffice installed.</summary>
public sealed class OfficeE2EFixture : E2EFixture
{
    protected override bool WithOffice => true;
}

[CollectionDefinition(Name)]
public sealed class OfficeE2ECollection : ICollectionFixture<OfficeE2EFixture>
{
    public const string Name = "E2E with BlueOffice";
}

[CollectionDefinition(Name)]
public sealed class E2ECollection : ICollectionFixture<E2EFixture>
{
    public const string Name = "E2E";
}
