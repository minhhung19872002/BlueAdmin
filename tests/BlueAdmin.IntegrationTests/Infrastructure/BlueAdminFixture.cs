using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueAdmin.Api;
using BlueAdmin.IntegrationTests.Fakes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace BlueAdmin.IntegrationTests.Infrastructure;

/// <summary>
/// One BlueAdmin process for a test collection: real PostgreSQL and Valkey (Testcontainers), the test-only fake BlueID and three
/// fake products implementing admin contract 1.0 (MAIL, CHAT, DRIVE).
/// </summary>
public class BlueAdminFixture : IAsyncLifetime
{
    public const string TenantA = "tenant-acme";
    public const string TenantB = "tenant-other";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private readonly RedisContainer _valkey = new RedisBuilder("valkey/valkey:8-alpine").Build();

    public FakeBlueId BlueId { get; } = new();
    public FakeProduct Mail { get; private set; } = null!;
    public FakeProduct Chat { get; private set; } = null!;
    public FakeProduct Drive { get; private set; } = null!;

    /// <summary>BlueOffice, only where the tests need it (<see cref="WithOffice"/>).</summary>
    public FakeProduct? Office { get; private set; }
    protected virtual bool WithOffice => false;
    public FakeBillingGateway Billing { get; private set; } = null!;
    public WebApplication App { get; private set; } = null!;
    public TestServer Server { get; private set; } = null!;
    public string ConnectionString => _postgres.GetConnectionString();

    /// <summary>E2E: BlueAdmin on a real HTTP port (Kestrel) serving the built web, for a real browser; otherwise an in-memory test server.</summary>
    protected virtual bool RealServer => false;

    protected virtual string LogLevel => "Warning";

    /// <summary>Warnings and errors of the server, so a test or a page that fails can be traced to its cause.</summary>
    public string ServerLog => _serverLog ??= Path.Combine(Path.GetTempPath(), (RealServer ? "blueadmin-e2e-" : "blueadmin-test-") + Guid.NewGuid().ToString("N")[..8] + ".log");

    private string? _serverLog;

    /// <summary>A one-pixel PNG.</summary>
    public static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    /// <summary>Drops the cached answers of BlueID (or another system) after a test changed its data directly; a change made through BlueAdmin does so itself.</summary>
    public Task ForgetAnswersAsync(string tenantId, string system = "ID") =>
        App.Services.GetRequiredService<BlueAdmin.Infrastructure.Integrations.Downstream.IDownstreamCache>().BumpAsync(tenantId, system, default);

    /// <summary>Freezes this fixture's own Valkey while <paramref name="run"/> runs, as when it does not answer for a moment.</summary>
    public async Task WithoutValkeyAsync(Func<Task> run)
    {
        await _valkey.PauseAsync();
        try
        {
            await run();
        }
        finally
        {
            await _valkey.UnpauseAsync();
        }
    }

    /// <summary>Address a browser opens (E2E only).</summary>
    public string BaseUrl { get; private set; } = "";

    public virtual async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _valkey.StartAsync(), BlueId.StartAsync());
        Mail = new FakeProduct(BlueId, "MAIL", "https://api.mail.blue.test", "mail.admin", "Mail.Admin");
        Chat = new FakeProduct(BlueId, "CHAT", "https://api.chat.blue.test", "chat.admin", "Chat.Admin");
        Drive = new FakeProduct(BlueId, "DRIVE", "https://api.drive.blue.test", "drive.admin", "Drive.Admin");
        if (WithOffice) Office = new FakeProduct(BlueId, "OFFICE", "https://api.office.blue.test", "office.admin", "Office.Admin");
        Billing = new FakeBillingGateway(BlueId);
        await Task.WhenAll(Mail.StartAsync(), Chat.StartAsync(), Drive.StartAsync(), Billing.StartAsync(), Office?.StartAsync() ?? Task.CompletedTask);
        Seed();

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Db"] = ConnectionString,
            ["Valkey"] = _valkey.GetConnectionString() + ",syncTimeout=12000,asyncTimeout=12000", // a busy build machine is not an outage
            ["BlueId:Issuer"] = BlueId.Issuer,
            ["BlueId:Resource"] = "https://api.admin.blue.test",
            ["BlueId:KeyPem"] = BlueId.ClientKeyPem,
            ["BlueId:KeyId"] = "blueadmin-test",
            ["BlueId:RequireHttpsMetadata"] = "false",
            ["PublicUrl"] = "https://localhost",
            ["Serilog:MinimumLevel:Default"] = LogLevel,
            ["JobsEnabled"] = "false",
            ["AutoIncidentAfter"] = "2",
            ["Billing:BaseUrl"] = Billing.BaseUrl,
            ["Billing:Resource"] = FakeBillingGateway.ResourceId,
            ["Billing:PortalName"] = "Test provider",
        };
        settings["Serilog:WriteTo:0:Name"] = "File";
        settings["Serilog:WriteTo:0:Args:path"] = ServerLog;
        var i = 0;
        foreach (var p in new[] { Mail, Chat, Drive, Office }.OfType<FakeProduct>())
        {
            settings[$"Products:{i}:Key"] = p.Key;
            settings[$"Products:{i}:Name"] = "Blue" + p.Key[0] + p.Key[1..].ToLowerInvariant();
            settings[$"Products:{i}:Resource"] = p.Resource;
            settings[$"Products:{i}:BaseUrl"] = p.BaseUrl;
            settings[$"Products:{i}:AdminCenterUrl"] = p.BaseUrl + "/admin";
            settings[$"Products:{i}:Scope"] = p.Scope;
            settings[$"Products:{i}:Skus:0"] = p.Key.ToLowerInvariant() + ".standard";
            i++;
        }

        App = BlueAdminHost.Build([], b =>
        {
            b.Configuration.AddInMemoryCollection(settings);
            if (RealServer)
            {
                b.WebHost.UseUrls("http://127.0.0.1:0");
                b.Environment.WebRootPath = WebRoot();
                b.Environment.WebRootFileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(WebRoot());
            }
            else
            {
                b.WebHost.UseTestServer();
            }
            b.Environment.EnvironmentName = "Testing";
            b.Services.AddSingleton<BlueAdmin.Application.Abstractions.IEmailSender>(Emails);
            b.Services.AddSingleton<Microsoft.Extensions.Http.IHttpMessageHandlerBuilderFilter>(PushService);
            b.Services.AddSingleton<Microsoft.Extensions.Http.IHttpMessageHandlerBuilderFilter>(ManifestSite);
            b.Services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add(new StopBeforeTheAction()));
            b.Services.AddSingleton<Microsoft.Extensions.Http.IHttpMessageHandlerBuilderFilter>(Calls);
        });
        await BlueAdminHost.MigrateAsync(App);
        await App.StartAsync();
        if (RealServer)
        {
            var address = App.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();
            // "localhost" is a secure context for the browser, so the __Host- (Secure) cookie works over plain HTTP.
            BaseUrl = "http://localhost:" + new Uri(address).Port;
        }
        else
        {
            Server = App.GetTestServer();
        }
    }

    /// <summary>The web build (npm run build) in src/BlueAdmin.Api/wwwroot, found from the test's folder upwards.</summary>
    private static string WebRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "BlueAdmin.Api", "wwwroot");
            if (File.Exists(Path.Combine(candidate, "index.html"))) return candidate;
        }
        throw new InvalidOperationException("Build the web first: cd web && npm run build");
    }

    public virtual async Task DisposeAsync()
    {
        if (App is not null) await App.DisposeAsync();
        await Mail.DisposeAsync();
        await Chat.DisposeAsync();
        await Drive.DisposeAsync();
        if (Office is not null) await Office.DisposeAsync();
        await Billing.DisposeAsync();
        await BlueId.DisposeAsync();
        await _postgres.DisposeAsync();
        await _valkey.DisposeAsync();
    }

    public RecordingEmailSender Emails { get; } = new();

    public FakePushService PushService { get; } = new();
    public FakeManifestSite ManifestSite { get; } = new();

    /// <summary>Every call to BlueID and the products.</summary>
    public DownstreamCalls Calls { get; } = new();

    /// <summary>Runs a job class from the app's container in its own scope, as Hangfire would.</summary>
    /// <summary>Rows of <c>audit.admin_actions</c> with this action and target (every write is one row, D3).</summary>
    /// <summary>Every audit row with this action and target, whole, as JSON text (to check what is and is not kept).</summary>
    public async Task<string> AuditRowsAsync(string action, string target)
    {
        await using var conn = new Npgsql.NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand("SELECT coalesce(json_agg(a)::text, '[]') FROM audit.admin_actions a WHERE action = @a AND target = @t", conn);
        cmd.Parameters.AddWithValue("a", action);
        cmd.Parameters.AddWithValue("t", target);
        return (string)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<long> AuditCountAsync(string action, string target)
    {
        await using var conn = new Npgsql.NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand("SELECT count(*) FROM audit.admin_actions WHERE action = @a AND target = @t", conn);
        cmd.Parameters.AddWithValue("a", action);
        cmd.Parameters.AddWithValue("t", target);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task RunJobAsync<T>(Func<T, Task> run) where T : notnull
    {
        using var scope = App.Services.CreateScope();
        await run(scope.ServiceProvider.GetRequiredService<T>());
    }

    public FakeUser GlobalAdmin { get; private set; } = null!;
    public FakeUser UserAdmin { get; private set; } = null!;
    public FakeUser HelpdeskAdmin { get; private set; } = null!;
    public FakeUser BillingAdmin { get; private set; } = null!;
    public FakeUser PlainUser { get; private set; } = null!;
    public FakeUser OtherTenantAdmin { get; private set; } = null!;
    public FakeUser Operator { get; private set; } = null!;

    private void Seed()
    {
        var data = BlueId.Data;
        data.AddTenant(TenantA, "Acme", "acme.test");
        data.AddTenant(TenantB, "Other", "other.test");
        data.AddTenant("tenant-platform", "Blue platform", "blue.test");
        GlobalAdmin = data.AddUser(TenantA, "admin@acme.test", "Acme Admin", "GLOBAL_ADMIN");
        UserAdmin = data.AddUser(TenantA, "useradmin@acme.test", "User Admin", "USER_ADMIN");
        HelpdeskAdmin = data.AddUser(TenantA, "helpdesk@acme.test", "Helpdesk", "HELPDESK_ADMIN");
        BillingAdmin = data.AddUser(TenantA, "billing@acme.test", "Billing", "BILLING_ADMIN");
        PlainUser = data.AddUser(TenantA, "user@acme.test", "Plain User");
        OtherTenantAdmin = data.AddUser(TenantB, "admin@other.test", "Other Admin", "GLOBAL_ADMIN");
        Operator = data.AddUser("tenant-platform", "admin@blue.test", "Operator", BlueAdmin.Application.Security.AdminRoles.PlatformOperator);
        foreach (var u in data.Users.Values) u.Locale = "en";
    }

    /// <summary>A browser for one person: signs in through the fake BlueID and keeps cookies (HTTPS, as BlueAdmin requires).</summary>
    public async Task<AdminBrowser> SignInAsync(FakeUser user, bool reauth = false, AdminBrowser? existing = null)
    {
        var browser = existing ?? new AdminBrowser(Server);
        await browser.SignInAsync(BlueId, user.Upn, reauth);
        return browser;
    }

    public AdminBrowser Anonymous() => new(Server);

    public T Service<T>() where T : notnull => App.Services.GetRequiredService<T>();
}

[CollectionDefinition(Name)]
public sealed class BlueAdminCollection : ICollectionFixture<BlueAdminFixture>
{
    public const string Name = "BlueAdmin";
}

/// <summary>Cookie-keeping client over the test server; follows only BlueAdmin's own redirects, the BlueID ones by hand.</summary>
public sealed class AdminBrowser : IDisposable
{
    private readonly CookieContainer _cookies = new();
    private readonly HttpClient _client;
    private static readonly HttpClient External = new(new HttpClientHandler { AllowAutoRedirect = false });

    public AdminBrowser(TestServer server)
    {
        _client = new HttpClient(new CookieHandler(_cookies, server.CreateHandler())) { BaseAddress = new Uri("https://localhost") };
    }

    public HttpClient Client => _client;

    public async Task SignInAsync(FakeBlueId blueId, string upn, bool reauth)
    {
        blueId.NextUserUpn = upn;
        var start = await _client.GetAsync("/signin?returnUrl=%2Fusers" + (reauth ? "&reauth=true" : ""));
        if (start.StatusCode != HttpStatusCode.Redirect) throw new InvalidOperationException("signin did not redirect: " + start.StatusCode);
        var authorize = await External.GetAsync(start.Headers.Location);
        var callback = authorize.Headers.Location ?? throw new InvalidOperationException("authorize did not redirect");
        var done = await _client.GetAsync(callback.PathAndQuery);
        LastCallback = done;
        if (done.StatusCode != HttpStatusCode.Redirect) throw new InvalidOperationException("callback failed: " + done.StatusCode + " " + await done.Content.ReadAsStringAsync());
        // First API call issues the CSRF cookie.
        await _client.GetAsync("/api/me");
    }

    public HttpResponseMessage? LastCallback { get; private set; }

    public string? Csrf => _cookies.GetCookies(new Uri("https://localhost/"))["__Host-ba-csrf"]?.Value;

    public Task<HttpResponseMessage> GetAsync(string url) => _client.GetAsync(url);

    public async Task<T> GetJsonAsync<T>(string url)
    {
        var r = await _client.GetAsync(url);
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null, string? ifMatch = null, bool csrf = true)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (csrf && Csrf is { } token) req.Headers.Add("X-BA-CSRF", token);
        if (ifMatch is not null) req.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return _client.SendAsync(req);
    }

    public Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string url, HttpContent content)
    {
        var req = new HttpRequestMessage(method, url) { Content = content };
        if (Csrf is { } token) req.Headers.Add("X-BA-CSRF", token);
        return _client.SendAsync(req);
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Dispose() => _client.Dispose();

    private sealed class CookieHandler(CookieContainer cookies, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var header = cookies.GetCookieHeader(uri);
            if (!string.IsNullOrEmpty(header)) request.Headers.Add("Cookie", header);
            var response = await base.SendAsync(request, ct);
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var v in values) cookies.SetCookies(uri, v);
            }
            return response;
        }
    }
}
