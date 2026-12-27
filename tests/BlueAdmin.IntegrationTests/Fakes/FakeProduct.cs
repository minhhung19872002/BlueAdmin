using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BlueAdmin.IntegrationTests.Fakes;

public enum FakeProductMode
{
    Normal,

    /// <summary>Every endpoint answers 500.</summary>
    Broken,

    /// <summary>Every endpoint waits 5 s (BlueAdmin times out at 3 s).</summary>
    Slow,

    /// <summary>The product has not implemented the admin contract (404 without code).</summary>
    NotImplemented,

    /// <summary>The next request answers 429 with Retry-After: 1, then the product is Normal again.</summary>
    RateLimitedOnce,

    /// <summary>Contract 2.0 (other MAJOR).</summary>
    NextMajor,
}

/// <summary>
/// Test-only product implementing admin contract 1.0 (docs/05-hop-dong-quan-tri.md): token on behalf of the admin with the product
/// admin scope, its own role check, envelope, BlueAdmin-Contract header, ETag/412, dry run, idempotent offboarding.
/// </summary>
public sealed class FakeProduct(FakeBlueId blueId, string key, string resource, string scope, string adminRole) : IAsyncDisposable
{
    private WebApplication? _app;
    public string Key { get; } = key;
    public string Resource { get; } = resource;
    public string Scope { get; } = scope;
    public string BaseUrl { get; private set; } = "";
    public FakeProductMode Mode { get; set; } = FakeProductMode.Normal;
    public TimeSpan ProvisionDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// The <c>adoption</c> report (contract 10.3) per tenant: the categories measured and, per sub, active days in each. A tenant without
    /// an entry gets a default: MAIL measures communication, CHAT communication/meetings/teamwork/mobility, DRIVE does not provide it (404).
    /// Pages hold two people, so paging is exercised.
    /// </summary>
    public ConcurrentDictionary<string, (string[] Categories, Dictionary<string, Dictionary<string, int>> Users)> Adoption { get; } = new();

    /// <summary>The optional <c>lastActivityDate</c> column of <c>adoption</c> (contract 10.3) per tenant: sub → day.</summary>
    public ConcurrentDictionary<string, Dictionary<string, string>> LastActivity { get; } = new();

    /// <summary>Add-ins (P-OFFICE-15): null = turned off at BlueOffice (<c>addins_disabled</c>).</summary>
    public ConcurrentDictionary<string, FakeAddin>? Addins { get; set; } = new();

    public sealed class FakeAddin
    {
        public JsonElement Manifest { get; set; }
        public bool Enabled { get; set; } = true;
        public bool Trusted { get; set; }
        public string Mode { get; set; } = "EVERYONE";
        public List<string> Users { get; set; } = [];
        public List<string> Groups { get; set; } = [];
        public int Version { get; set; } = 1;
    }

    /// <summary>The mail side of groups (P-MAIL-22): a group not listed answers <c>group_not_found</c>.</summary>
    public ConcurrentDictionary<string, FakeMailGroup> MailGroups { get; } = new();

    /// <summary>What the product opened for collaboration groups (contract 5.4 and 10.6): state, address, and the numbers of the group report.</summary>
    public ConcurrentDictionary<string, (string State, string? Url, Dictionary<string, object?> Counts)> GroupParts { get; } = new();

    public sealed class FakeMailGroup
    {
        public bool? CopyToMembers { get; set; }
        public bool AllowExternalSenders { get; set; }
        public string WhoCanPost { get; set; } = "ANYONE";
        public List<string> Contacts { get; set; } = [];
        public int Version { get; set; } = 1;
    }

    /// <summary>Accounts whose card is the one BlueMail 845b1d4 gives a shared mailbox (P-MAIL-21).</summary>
    public ConcurrentDictionary<string, bool> SharedMailboxes { get; } = new();

    /// <summary>Where the BlueSite of each organization is, when it has an address of its own.</summary>
    public ConcurrentDictionary<string, string> SiteAddress { get; } = new();

    /// <summary>Tenant → the <c>experience</c> report's daily (sessions, poorSessions) per day back from yesterday (contract 10.4).
    /// Without an entry BlueChat measures 20 sessions a day with 1 poor and the others do not provide the report.</summary>
    public ConcurrentDictionary<string, (int Sessions, int Poor)[]> Experience { get; } = new();

    /// <summary>Sessions by address range (contract 10.4, groupBy=network) per tenant; only BlueChat groups by network.</summary>
    public ConcurrentDictionary<string, (string? Network, int Sessions, int Poor)[]> ExperienceByNetwork { get; } = new();

    /// <summary>Survey answers (contract 10.5) per tenant: days ago, topic, promoters, passives, detractors. A tenant without an entry: 404.</summary>
    public ConcurrentDictionary<string, (int DaysAgo, string? Topic, int Promoters, int Passives, int Detractors)[]> Nps { get; } = new();

    /// <summary>People with a mailbox, as mailboxUsage reports them (BlueMail only).</summary>
    public ConcurrentBag<string> Mailboxes { get; } = [];

    /// <summary>
    /// Tenant → feedback people sent (contract 11.1), newest first. Without an entry BlueMail has two pieces (one person allowed contact)
    /// and the others do not provide the endpoint. The fake always sends <c>user</c>, so BlueAdmin's own hiding is tested.
    /// </summary>
    public ConcurrentDictionary<string, List<(string Id, DateTimeOffset At, string Kind, int? Rating, string Text, bool Contact, string? UserId)>> Feedback { get; } = new();

    /// <summary>Notification mails taken (admin contract 9.1, MAIL only): tenant, from, name, recipients, subject.</summary>
    public ConcurrentQueue<(string Tid, string From, string? Name, string[] To, string Subject)> NotificationMails { get; } = new();

    /// <summary>Off = the product has no /notifications/mail yet (404, as before P-MAIL-16).</summary>
    public bool TakesNotifications { get; set; } = true;

    /// <summary>sub → (state, since).</summary>
    public ConcurrentDictionary<string, (string State, DateTimeOffset Since)> Provisioning { get; } = new();
    public ConcurrentDictionary<string, Dictionary<string, JsonElement>> Cards { get; } = new();
    public Dictionary<string, JsonElement> Settings { get; } = new() { ["externalSharing"] = JsonSerializer.SerializeToElement("ONLY_ORG"), ["quotaGb"] = JsonSerializer.SerializeToElement(50) };
    public int SettingsVersion { get; private set; } = 1;
    public ConcurrentDictionary<string, string> OffboardingRuns { get; } = new();

    public sealed class FakeContact
    {
        public string Id { get; init; } = Guid.NewGuid().ToString("N");
        public string TenantId { get; init; } = "";
        public Dictionary<string, JsonElement> Fields { get; } = new(StringComparer.Ordinal);
        public int Version { get; set; } = 1;
        public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
        public string Etag => "\"c" + Version + "\"";
    }

    /// <summary>Organisation mail contacts (BlueMail P-MAIL-12).</summary>
    public ConcurrentDictionary<string, FakeContact> Contacts { get; } = new();

    public sealed class FakeSite
    {
        public string Id { get; init; } = Guid.NewGuid().ToString("N");
        public string TenantId { get; init; } = "";
        public string Name { get; set; } = "";
        public string Alias { get; init; } = "";
        public List<string> Owners { get; set; } = [];
        public long UsedBytes { get; init; } = 5L * 1024 * 1024;
        public long? QuotaBytes { get; set; } = 25L * 1024 * 1024 * 1024;
        public string? ExternalSharing { get; set; }
        public bool Deleted { get => DeletedAt is not null; set => DeletedAt = value ? DateTimeOffset.UtcNow : null; }
        public DateTimeOffset? DeletedAt { get; set; }
        public string? DeletedBy { get; set; }
        public string? GroupId { get; init; }

        /// <summary>A retention policy keeps it: no last day, no deleting for good.</summary>
        public bool OnHold { get; set; }
        public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
        public int Version { get; set; } = 1;
        public string Etag => "\"site" + Version + "\"";
    }

    /// <summary>BlueDrive shared spaces (P-DRIVE-12); a delete is soft.</summary>
    public ConcurrentDictionary<string, FakeSite> Sites { get; } = new();

    /// <summary>False = a BlueDrive from before deleted sites: <c>status</c> is ignored, no <c>deletedAt</c>, no restore.</summary>
    public bool HasDeletedSites { get; set; } = true;

    private object SiteDto(FakeSite x) => HasDeletedSites ? new
    {
        id = x.Id, name = x.Name, url = "https://drive.blue.test/sites/" + x.Alias, owners = x.Owners, storageUsedBytes = x.UsedBytes, storageQuotaBytes = x.QuotaBytes,
        externalSharing = x.ExternalSharing, effectiveExternalSharing = x.ExternalSharing ?? "EXISTING_GUESTS", createdAt = x.CreatedAt, lastActivityAt = x.CreatedAt, etag = x.Etag,
        deletedAt = x.DeletedAt, groupId = x.GroupId, deletedBy = x.DeletedBy, restoreUntil = x.OnHold ? null : x.DeletedAt?.AddDays(93),
    } : new
    {
        id = x.Id, name = x.Name, url = "https://drive.blue.test/sites/" + x.Alias, owners = x.Owners, storageUsedBytes = x.UsedBytes, storageQuotaBytes = x.QuotaBytes,
        externalSharing = x.ExternalSharing, effectiveExternalSharing = x.ExternalSharing ?? "EXISTING_GUESTS", createdAt = x.CreatedAt, lastActivityAt = x.CreatedAt, etag = x.Etag,
    };


    public sealed class FakeMigrationConnection
    {
        public string Id { get; init; } = Guid.NewGuid().ToString("N");
        public string TenantId { get; init; } = "";
        public string Kind { get; init; } = "M365";
        public string Name { get; set; } = "";
        public string? DirectoryId { get; set; }
        public string? ClientId { get; set; }
        public string? ClientEmail { get; init; }
        public string? Secret { get; set; }
        public string? SecretExpiresAt { get; set; }
        public object? Check { get; set; }
        public DateTimeOffset? CheckedAt { get; set; }
        public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
        public int Version { get; set; } = 1;
        public string Etag => "\"m" + Version + "\"";
    }

    public sealed class FakeMigrationPerson
    {
        public string Source { get; init; } = "";
        public string Target { get; init; } = "";
        public string Status { get; set; } = "NOT_STARTED";
        public string? JobId { get; set; }
    }

    public sealed class FakeMigrationBatch
    {
        public string Id { get; init; } = Guid.NewGuid().ToString("N");
        public string TenantId { get; init; } = "";
        public string ConnectionId { get; init; } = "";
        public string Name { get; init; } = "";
        public List<string> Workloads { get; init; } = [];
        public List<FakeMigrationPerson> People { get; init; } = [];
        public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
        public int Runs { get; set; }
        public DateTimeOffset? MailSince { get; init; }
        public DateTimeOffset? LastRunAt { get; set; }
    }

    /// <summary>BlueMail migration from Microsoft 365 / Google Workspace (P-MAIL-13). The fake keeps the secret only to know it is there.</summary>
    public ConcurrentDictionary<string, FakeMigrationConnection> MigrationConnections { get; } = new();

    public ConcurrentDictionary<string, FakeMigrationBatch> MigrationBatches { get; } = new();

    /// <summary>The error report of every job.</summary>
    public string MigrationErrorsCsv { get; set; } = "folder,subject,error\r\nInbox,Hello,message_too_large\r\n";

    private static object ConnectionDto(FakeMigrationConnection x) => new
    {
        id = x.Id, kind = x.Kind, name = x.Name, directoryId = x.DirectoryId, clientId = x.ClientId, clientEmail = x.ClientEmail, hasSecret = x.Secret is not null,
        secretExpiresAt = x.SecretExpiresAt, createdAt = x.CreatedAt, checkedAt = x.CheckedAt, check = x.Check, etag = x.Etag,
    };

    private static string BatchStatus(FakeMigrationBatch b) =>
        b.People.Any(p => p.Status is "RUNNING" or "QUEUED") ? "RUNNING"
        : b.People.All(p => p.Status == "NOT_STARTED") ? "NOT_STARTED"
        : b.People.All(p => p.Status == "DONE") ? "DONE"
        : b.People.All(p => p.Status == "FAILED") ? "FAILED"
        : b.People.All(p => p.Status == "CANCELLED") ? "CANCELLED" : "PARTIAL";

    private object BatchItem(FakeMigrationBatch b) => new
    {
        id = b.Id, name = b.Name, connectionId = b.ConnectionId, kind = MigrationConnections.TryGetValue(b.ConnectionId, out var c) ? c.Kind : "M365", workloads = b.Workloads,
        status = BatchStatus(b),
        counts = new
        {
            users = b.People.Count, queued = b.People.Count(p => p.Status == "QUEUED"), running = b.People.Count(p => p.Status == "RUNNING"), done = b.People.Count(p => p.Status == "DONE"),
            failed = b.People.Count(p => p.Status == "FAILED"), cancelled = b.People.Count(p => p.Status == "CANCELLED"), notStarted = b.People.Count(p => p.Status == "NOT_STARTED"),
        },
        runs = b.Runs, lastRunAt = b.LastRunAt, createdAt = b.CreatedAt, mailSince = b.MailSince,
    };

    // As BlueMail answers GET /migration/batches/{id} (P-MAIL-13): the batch, then one row per person with the report of the latest job.
    private object BatchDetail(FakeMigrationBatch b) => new
    {
        batch = BatchItem(b),
        users = b.People.Select(p => new
        {
            sourceAddress = p.Source, userId = blueId.Data.Users.Values.FirstOrDefault(u => string.Equals(u.Upn, p.Target, StringComparison.OrdinalIgnoreCase))?.Id,
            targetEmail = p.Target, jobId = p.JobId, status = p.Status,
            total = p.JobId is null ? 0 : 13, imported = p.JobId is null ? 0 : 12, skipped = 0, failed = p.JobId is null ? 0 : 1, error = (string?)null, current = (string?)null,
            report = new
            {
                workloads = p.JobId is null ? [] : b.Workloads.ToDictionary(w => w, w => (object)new { imported = w == "MAIL" ? 12 : 3, updated = 0, skipped = 0, failed = w == "MAIL" ? 1 : 0, error = w == "SIGNATURES" ? "signatures_not_available" : null }),
                unmapped = p.JobId is null || !b.Workloads.Contains("RULES") ? [] : new object[] { new { workload = "RULES", item = "Forward to partner", reason = "forward_not_verified" } },
                unmappedTotal = p.JobId is null || !b.Workloads.Contains("RULES") ? 0 : 1,
            },
            startedAt = p.JobId is null ? (DateTimeOffset?)null : b.LastRunAt, finishedAt = p.JobId is null ? (DateTimeOffset?)null : b.LastRunAt,
        }).ToList(),
    };


    private static readonly Dictionary<string, int> ContactLimits = new(StringComparer.Ordinal)
    {
        ["displayName"] = 256, ["email"] = 320, ["givenName"] = 128, ["familyName"] = 128, ["company"] = 256, ["jobTitle"] = 256, ["phone"] = 64, ["hiddenFromDirectory"] = 0,
    };

    private static object ContactDto(FakeContact c)
    {
        string? S(string k) => c.Fields.TryGetValue(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new
        {
            id = c.Id, displayName = S("displayName"), email = S("email"), givenName = S("givenName"), familyName = S("familyName"),
            company = S("company"), jobTitle = S("jobTitle"), phone = S("phone"),
            hiddenFromDirectory = c.Fields.TryGetValue("hiddenFromDirectory", out var h) && h.ValueKind == JsonValueKind.True,
            createdAt = c.CreatedAt, etag = c.Etag,
        };
    }

    /// <summary>Checks fields as BlueMail does; null when fine, else the error to answer.</summary>
    private IResult? CheckContact(JsonElement body, string tid, string? selfId, bool create)
    {
        if (body.ValueKind != JsonValueKind.Object) return Fail(400, "validation_failed");
        foreach (var p in body.EnumerateObject())
        {
            if (!ContactLimits.TryGetValue(p.Name, out var max)) return Fail(400, "validation_failed", p.Name);
            var ok = p.Name == "hiddenFromDirectory"
                ? p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False
                : p.Value.ValueKind == JsonValueKind.Null && p.Name is not ("displayName" or "email") || p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Length <= max;
            if (!ok) return Fail(400, "validation_failed", p.Name);
        }
        foreach (var required in create ? new[] { "displayName", "email" } : [])
        {
            if (!body.TryGetProperty(required, out _)) return Fail(400, "validation_failed", required);
        }
        if (body.TryGetProperty("email", out var e))
        {
            var email = e.GetString()!.Trim().ToLowerInvariant();
            var at = email.IndexOf('@');
            if (at < 1 || at == email.Length - 1 || email.Count(ch => ch == '@') != 1) return Fail(400, "email_invalid", "email");
            var domain = email[(at + 1)..];
            if (blueId.Data.Tenants.TryGetValue(tid, out var tenant) && tenant.Domains.Any(d => string.Equals(d.Name, domain, StringComparison.OrdinalIgnoreCase))) return Fail(400, "email_internal_domain", "email");
            if (Contacts.Values.Any(c => c.TenantId == tid && c.Id != selfId && c.Fields.TryGetValue("email", out var x) && x.GetString() == email)) return Fail(409, "contact_email_taken", "email");
        }
        return null;
    }
    public List<(string Sub, string Step, JsonElement Parameters)> ExecutedSteps { get; } = [];
    /// <summary>Called as a step runs, so a test can see what BlueID held at that moment.</summary>
    public Action<string, string>? OnStepExecuted { get; set; }

    /// <summary>People with nothing to wipe: <c>wipeData</c> is SKIPPED with the product's own code and sentence.</summary>
    public HashSet<string> NothingToWipe { get; } = [];
    private int _calls;

    public int Calls => _calls;

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        _app.Use(async (ctx, next) =>
        {
            Interlocked.Increment(ref _calls);
            switch (Mode)
            {
                case FakeProductMode.Broken:
                    ctx.Response.StatusCode = 500;
                    return;
                case FakeProductMode.Slow:
                    await Task.Delay(TimeSpan.FromSeconds(5), ctx.RequestAborted);
                    break;
                case FakeProductMode.NotImplemented:
                    ctx.Response.StatusCode = 404;
                    return;
                case FakeProductMode.RateLimitedOnce:
                    Mode = FakeProductMode.Normal;
                    ctx.Response.StatusCode = 429;
                    ctx.Response.Headers.RetryAfter = "1";
                    await ctx.Response.WriteAsJsonAsync(new { success = false, data = (object?)null, message = "rate_limited", errors = new[] { new { code = "rate_limited", field = (string?)null } } });
                    return;
            }
            ctx.Response.Headers["BlueAdmin-Contract"] = Mode == FakeProductMode.NextMajor ? "2.0" : "1.0";
            await next(ctx);
        });
        Map(_app);
        await _app.StartAsync();
        BaseUrl = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First().TrimEnd('/');
        blueId.ProductResources[Resource] = Scope;
        blueId.LicenseChanged += OnLicenseChanged;
    }

    public async ValueTask DisposeAsync()
    {
        blueId.LicenseChanged -= OnLicenseChanged;
        if (_app is not null) await _app.DisposeAsync();
    }

    private void OnLicenseChanged(FakeUser user, string sku, bool added)
    {
        if (!sku.StartsWith(Key.ToLowerInvariant() + ".", StringComparison.Ordinal)) return;
        if (!added)
        {
            Provisioning[user.Id] = ("NOT_LICENSED", DateTimeOffset.UtcNow);
            return;
        }
        // Provisioning takes a moment at a real product: "sent" is not "done" (spec lesson 4).
        Provisioning[user.Id] = ("PENDING", DateTimeOffset.UtcNow);
        _ = Task.Delay(ProvisionDelay).ContinueWith(_ => Provisioning[user.Id] = ("PROVISIONED", DateTimeOffset.UtcNow), TaskScheduler.Default);
    }

    private static IResult Ok(object data, HttpContext ctx, string? etag = null, int status = 200)
    {
        if (etag is not null) ctx.Response.Headers.ETag = etag;
        return Results.Json(new { success = true, data, message = (string?)null, errors = Array.Empty<object>() }, statusCode: status);
    }

    private static IResult Fail(int status, string code, string? field = null) =>
        Results.Json(new { success = false, data = (object?)null, message = code, errors = new[] { new { code, field } } }, statusCode: status);

    /// <summary>
    /// A refused field. BlueChat and BlueDrive answer with a list that opens with <c>validation_failed</c> and no field, then one entry a
    /// field (docs/05, 3.1); BlueMail and BlueOffice with that one code and the field.
    /// </summary>
    private IResult Refuse(string code, string field, string shortCode = "validation_failed") => !ListsErrors
        ? Fail(400, shortCode, field)
        : Results.Json(new { success = false, data = (object?)null, message = code, errors = new[] { new { code = "validation_failed", field = (string?)null }, new { code, field = (string?)field } } }, statusCode: 400);

    private bool ListsErrors => Key is "CHAT" or "DRIVE";

    /// <summary>BlueDrive knows no guests and nobody it has not copied yet: 404 where docs/05 5.1 asks for an empty card (P-DRIVE-19).</summary>
    private bool Unknown(string sub, string? tid) =>
        !blueId.Data.Users.TryGetValue(sub, out var u) || u.TenantId != tid || (Key == "DRIVE" && u.AccountType == "GUEST");

    /// <summary>People whose e-mail the product does not know: their report rows have a name and no address.</summary>
    public HashSet<string> WithoutAddress { get; } = [];

    private int _refusedTokens;

    /// <summary>Bearer tokens this product refused (wrong audience, signature or expiry).</summary>
    public int RefusedTokens => _refusedTokens;

    /// <summary>Tenant and scope of every app token presented (BlueID contract 1.23, 3.5: a tenant, no scope).</summary>
    public List<(string Tid, string? Scope)> AppCalls { get; } = [];

    private async Task<(string? Sub, string? Tid, IResult? Error)> AuthAsync(HttpContext ctx, bool allowApp = false)
    {
        var jwt = await blueId.ValidateAccessTokenAsync(ctx.Request.Headers.Authorization, Resource);
        if (jwt is null)
        {
            if (!string.IsNullOrEmpty(ctx.Request.Headers.Authorization)) Interlocked.Increment(ref _refusedTokens);
            return (null, null, Fail(401, "unauthorized"));
        }
        if (jwt.TryGetClaim("idtyp", out var idtyp) && idtyp.Value == "app")
        {
            // App token (contract 13): only where the endpoint allows it, with role AdminCenter.Read.
            lock (AppCalls) AppCalls.Add((jwt.GetClaim("tid").Value, jwt.TryGetClaim("scp", out var scp) ? scp.Value : null));
            return allowApp && FakeBlueId.Values(jwt, "roles").Contains("AdminCenter.Read") ? (jwt.Subject, null, null) : (null, null, Fail(403, "forbidden"));
        }
        if (!jwt.GetClaim("scp").Value.Split(' ').Contains(Scope)) return (null, null, Fail(403, "insufficient_scope"));
        // The product decides itself (contract 2.3): its admin role, or global admin when BlueID emits it (B-05). BlueDrive does not know
        // the tenant-wide DRIVE_ADMIN yet (P-DRIVE-20).
        var roles = FakeBlueId.Values(jwt, "roles");
        var adminRoles = FakeBlueId.Values(jwt, "bid_admin_roles");
        if (!roles.Contains(adminRole) && !adminRoles.Contains("GLOBAL_ADMIN") && (Key == "DRIVE" || !adminRoles.Contains(Key + "_ADMIN"))) return (null, null, Fail(403, "forbidden"));
        return (jwt.Subject, jwt.GetClaim("tid").Value, null);
    }

    /// <summary>People on one page of the adoption and mailbox reports: two, so readers have to follow the cursor (contract 10.2).</summary>
    public int ReportPage { get; set; } = 2;

    /// <summary>People on one page of the usage report: everyone, unless a test wants pages.</summary>
    public int UsagePage { get; set; } = int.MaxValue;

    /// <summary>Feedback, or contacts, that go on for ever: more than any export takes.</summary>
    public bool EndlessFeedback { get; set; }
    public bool EndlessContacts { get; set; }

    /// <summary>The activeUsers report has a null count and a cursor that never ends.</summary>
    public bool ActiveUsersBroken { get; set; }

    public sealed record FakeAuditEntry(string Id, DateTimeOffset OccurredAt, string Action, string TargetName, bool BySystem = false);

    /// <summary>The product's own audit log (contract 11); tests add entries.</summary>
    public List<FakeAuditEntry> AuditLog { get; } = [];

    private string Lang(HttpContext ctx) => ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("vi", StringComparison.Ordinal) ? "vi" : "en";

    private string L(HttpContext ctx, string en, string vi) => Lang(ctx) == "vi" ? vi : en;

    private void Map(WebApplication app)
    {
        var g = app.MapGroup("/blueadmin/v1");

        g.MapGet("/summary", async ctx =>
        {
            var (sub, _, err) = await AuthAsync(ctx, true);
            await (sub is null ? err! : Ok(new
            {
                product = Key,
                metrics = new[] { new { key = "accounts", labelKey = Key + ".summary.accounts", label = L(ctx, "Accounts", "Tài khoản"), value = Provisioning.Count, unit = "count" } },
                actions = new object[]
                {
                    new { code = Key + "_DOMAIN_RECORD_MISSING", severity = "WARNING", titleKey = Key + ".action.dns", title = L(ctx, "A DNS record is missing", "Thiếu một bản ghi DNS"), count = 1, deepLink = BaseUrl + "/admin/domains", target = new { type = "domain", id = "acme.test" } },
                    // BlueDrive's own storage page is where the organization's storage is looked after, not its profile.
                    new { code = Key + "_TENANT_STORAGE_NEAR_LIMIT", severity = "INFO", titleKey = Key + ".action.storage", title = L(ctx, "Storage is nearly full", "Sắp hết dung lượng"), count = 1, deepLink = BaseUrl + "/admin/storage-stats", target = new { type = "tenant", id = "t" } },
                }.Take(Key == "DRIVE" ? 2 : 1),
                generatedAt = DateTimeOffset.UtcNow,
            }, ctx)).ExecuteAsync(ctx);
        });

        g.MapGet("/health", async ctx =>
        {
            var (sub, _, err) = await AuthAsync(ctx, true);
            await (sub is null ? err! : Ok(new
            {
                status = "OPERATIONAL",
                components = new[] { new { key = "api", labelKey = Key + ".health.api", label = "API", status = "OPERATIONAL", checkedAt = DateTimeOffset.UtcNow } },
                checkedAt = DateTimeOffset.UtcNow,
            }, ctx)).ExecuteAsync(ctx);
        });

        g.MapGet("/users/{sub}/card", async (HttpContext ctx, string sub) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (Unknown(sub, tid)) return Fail(404, "user_not_found");
            return Ok(Card(ctx, sub), ctx, CardEtag(sub));
        });

        g.MapMethods("/users/{sub}/card", ["PATCH"], async (HttpContext ctx, string sub) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (Unknown(sub, tid)) return Fail(404, "user_not_found");
            var ifMatch = ctx.Request.Headers.IfMatch.ToString();
            if (string.IsNullOrEmpty(ifMatch)) return Fail(412, "if_match_required");
            if (ifMatch != CardEtag(sub)) return Fail(412, "etag_mismatch");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var values = body.GetProperty("values");
            foreach (var p in values.EnumerateObject())
            {
                if (p.Name == "usedBytes") return Refuse("field_read_only", "usedBytes");
                if (SharedMailboxes.ContainsKey(sub)) continue;
                if (p.Name != "forwardTo" && p.Name != "quotaGb" && p.Name != "litigationHold") return Refuse("field_unknown", p.Name);
                if (ListsErrors && p.Name == "quotaGb" && (p.Value.ValueKind != JsonValueKind.Number || p.Value.GetInt32() is < 1 or > 1024)) return Refuse("field_invalid", p.Name);
            }
            var card = Cards.GetOrAdd(sub, _ => []);
            foreach (var p in values.EnumerateObject()) card[p.Name] = p.Value.Clone();
            card["__v"] = JsonSerializer.SerializeToElement((card.TryGetValue("__v", out var v) ? v.GetInt32() : 1) + 1);
            return Ok(Card(ctx, sub), ctx, CardEtag(sub));
        });

        g.MapGet("/users/{sub}/provisioning", async (HttpContext ctx, string sub) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (Unknown(sub, tid)) return Fail(404, "user_not_found");
            var (state, since) = Provisioning.TryGetValue(sub, out var p) ? p : ("NOT_LICENSED", DateTimeOffset.UtcNow);
            return Ok(new { state, since, detailKey = (string?)null, detail = (string?)null }, ctx);
        });

        g.MapGet("/users/{sub}/offboarding", async (HttpContext ctx, string sub) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (Key == "DRIVE" && Unknown(sub, tid)) return Fail(404, "user_not_found");
            return Ok(new
            {
                steps = new object[]
                {
                    new { id = "keepData", titleKey = Key + ".off.keep", title = L(ctx, "Keep the data for the manager", "Giữ dữ liệu cho quản lý"), defaultSelected = true, destructive = false, requires = Array.Empty<string>(), conflicts = new[] { "wipeData" },
                          parameters = new[] { new { key = "grantTo", type = "user", labelKey = Key + ".off.grantTo", label = L(ctx, "Give access to", "Cho phép truy cập"), value = (object?)null, editable = true, required = true } } },
                    new { id = "wipeData", titleKey = Key + ".off.wipe", title = L(ctx, "Delete the data now", "Xoá dữ liệu ngay"), defaultSelected = false, destructive = true, requires = Array.Empty<string>(), conflicts = new[] { "keepData" }, parameters = Array.Empty<object>() },
                },
            }, ctx);
        });

        g.MapPost("/users/{sub}/offboarding", async (HttpContext ctx, string sub) =>
        {
            var (caller, _, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var dryRun = body.GetProperty("dryRun").GetBoolean();
            var requestId = body.GetProperty("requestId").GetString()!;
            var steps = body.GetProperty("steps").EnumerateArray().ToList();
            var ids = steps.Select(s => s.GetProperty("id").GetString()!).ToList();
            // BlueDrive rejects the whole request, the dry run too, and names every bad parameter by the step's place (docs/05, 6.2).
            if (Key == "DRIVE")
            {
                var bad = new List<object> { new { code = "validation_failed", field = (string?)null } };
                foreach (var (s, i) in steps.Select((s, i) => (s, i)).Where(x => ids[x.i] == "keepData"))
                {
                    var to = s.TryGetProperty("parameters", out var dp) && dp.ValueKind == JsonValueKind.Object && dp.TryGetProperty("grantTo", out var v) ? v.GetString() : null;
                    if (to is null || to == sub) bad.Add(new { code = to is null ? "field_required" : "field_invalid", field = (string?)$"steps[{i}].parameters.grantTo" });
                }
                if (bad.Count > 1) return Results.Json(new { success = false, data = (object?)null, message = "validation_failed", errors = bad }, statusCode: 400);
            }
            if (ids.Contains("keepData") && ids.Contains("wipeData")) return Fail(409, "step_conflict");
            // Parameter errors reject the whole request with "<step>.<parameter>" (BlueMail P-MAIL-05).
            if (steps.Any(s => s.GetProperty("id").GetString() == "keepData" && s.TryGetProperty("parameters", out var kp) && kp.ValueKind == JsonValueKind.Object
                && kp.TryGetProperty("grantTo", out var gt) && gt.ValueKind == JsonValueKind.String && gt.GetString() == sub)) return Fail(400, "validation_failed", "keepData.grantTo");
            if (!dryRun && OffboardingRuns.ContainsKey(requestId))
            {
                return Ok(new { results = ids.Select(i => new { id = i, status = "SUCCEEDED", messageKey = (string?)null, message = (string?)null }), operation = (object?)null }, ctx);
            }
            var results = new List<object>();
            foreach (var s in steps)
            {
                var id = s.GetProperty("id").GetString()!;
                var parameters = s.TryGetProperty("parameters", out var p) ? p.Clone() : default;
                if (id == "keepData" && (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("grantTo", out _)))
                {
                    results.Add(new { id, status = dryRun ? "WOULD_FAIL" : "FAILED", messageKey = Key + ".off.grantToRequired", message = L(ctx, "Choose who gets access", "Chọn người được truy cập") });
                    continue;
                }
                if (id == "wipeData" && NothingToWipe.Contains(sub))
                {
                    results.Add(new { id, status = "SKIPPED", messageKey = Key + ".off.nothingToWipe", message = L(ctx, "Nothing to wipe", "Không có gì để xoá") });
                    continue;
                }
                if (!dryRun)
                {
                    ExecutedSteps.Add((sub, id, parameters));
                    OnStepExecuted?.Invoke(sub, id);
                }
                results.Add(new { id, status = dryRun ? "WOULD_SUCCEED" : "SUCCEEDED", messageKey = (string?)null, message = (string?)null });
            }
            if (!dryRun) OffboardingRuns[requestId] = sub;
            return Ok(new { results, operation = (object?)null }, ctx);
        });

        g.MapGet("/domains/{domain}/records", async (HttpContext ctx, string domain) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!blueId.Data.Tenants[tid!].Domains.Any(d => d.Name == domain)) return Fail(404, "domain_not_found");
            var check = ctx.Request.Query["check"] == "true";
            return Ok(new
            {
                items = new[]
                {
                    new { id = "mx", type = "MX", name = domain, value = "mx." + Key.ToLowerInvariant() + ".blue.test", priority = (int?)10, ttl = 3600, required = true, purposeKey = Key + ".dns.mx", purpose = L(ctx, "Receive mail", "Nhận thư"),
                          check = check ? new { status = "OK", found = new[] { "10 mx." + Key.ToLowerInvariant() + ".blue.test" }, checkedAt = DateTimeOffset.UtcNow } : null },
                    new { id = "spf", type = "TXT", name = domain, value = "v=spf1 include:spf." + Key.ToLowerInvariant() + ".blue.test -all", priority = (int?)null, ttl = 3600, required = true, purposeKey = Key + ".dns.spf", purpose = "SPF",
                          check = check ? new { status = "MISSING", found = Array.Empty<string>(), checkedAt = DateTimeOffset.UtcNow } : null },
                },
            }, ctx);
        });

        g.MapGet("/reports", async ctx =>
        {
            var (sub, _, err) = await AuthAsync(ctx, true);
            await (sub is null ? err! : Ok(new
            {
                items = new object[]
                {
                    new { name = "activeUsers", titleKey = Key + ".rep.active", title = L(ctx, "Active users", "Người dùng hoạt động"), kind = "DAILY", periods = new[] { "D7", "D30", "D90", "D180" },
                          columns = new object[] { new { key = "date", type = "date", label = L(ctx, "Date", "Ngày") }, new { key = "activeUsers", type = "int", label = L(ctx, "Active users", "Người hoạt động"), chart = true } } },
                    new { name = "usage", titleKey = Key + ".rep.usage", title = L(ctx, "Usage per user", "Mức dùng theo người"), kind = "PER_USER", periods = new[] { "D7", "D30" },
                          columns = new object[] { new { key = "user", type = "user", label = L(ctx, "User", "Người dùng") }, new { key = "bytes", type = "bytes", label = L(ctx, "Storage", "Dung lượng") } } },
                },
            }, ctx)).ExecuteAsync(ctx);
        });

        g.MapGet("/reports/{name}", async (HttpContext ctx, string name) =>
        {
            var (sub, tid, err) = await AuthAsync(ctx, true);
            if (sub is null) return err!;
            var period = ctx.Request.Query["period"].ToString();
            var days = period switch { "D7" => 7, "D30" => 30, "D90" => 90, "D180" => 180, _ => 0 };
            if (days == 0) return Fail(400, "period_unsupported");
            var to = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
            if (name == "activeUsers" && ActiveUsersBroken)
            {
                // Against the contract: a day without a number, and the same cursor again and again.
                return Ok(new { name, period, from = "", to = "", generatedAt = DateTimeOffset.UtcNow, columns = new object[] { new { key = "date", type = "date", label = "Date" }, new { key = "activeUsers", type = "int", label = "Active users" } },
                    rows = new object[] { new { date = to.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), activeUsers = (int?)null } }, nextCursor = "again" }, ctx);
            }
            if (name == "activeUsers")
            {
                var rows = Enumerable.Range(0, days).Select(i => new Dictionary<string, object> { ["date"] = to.AddDays(-i).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), ["activeUsers"] = 10 + (i % 5) }).ToList();
                if (ctx.Request.Headers.Accept.ToString().Contains("text/csv", StringComparison.Ordinal))
                {
                    return Results.Text("﻿Date,Active users\n" + string.Join('\n', rows.Select(r => r["date"] + "," + r["activeUsers"])), "text/csv");
                }
                return Ok(new { name, period, from = to.AddDays(1 - days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), to = to.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), generatedAt = DateTimeOffset.UtcNow,
                    columns = new object[] { new { key = "date", type = "date", label = "Date" }, new { key = "activeUsers", type = "int", label = "Active users", chart = true } }, rows, nextCursor = (string?)null }, ctx);
            }
            if (name == "mailboxUsage" && Key == "MAIL")
            {
                // Two people a page, so readers have to follow the cursor (contract 10.2).
                var owners = Mailboxes.Where(id => blueId.Data.Users.TryGetValue(id, out var u) && u.TenantId == tid).Order(StringComparer.Ordinal).ToList();
                var skip = int.TryParse(ctx.Request.Query["cursor"], out var n) ? n : 0;
                var rows = owners.Skip(skip).Take(ReportPage).Select(id => new Dictionary<string, object> { ["user"] = new { id, displayName = blueId.Data.Users[id].DisplayName, userPrincipalName = blueId.Data.Users[id].Upn }, ["storageUsed"] = 1024L }).ToList();
                return Ok(new { name, period, from = "", to = "", generatedAt = DateTimeOffset.UtcNow, columns = new object[] { new { key = "user", type = "user", label = "User" }, new { key = "storageUsed", type = "bytes", label = "Storage" } }, rows,
                    nextCursor = skip + ReportPage < owners.Count ? (skip + ReportPage).ToString(System.Globalization.CultureInfo.InvariantCulture) : null }, ctx);
            }
            if (name == "groupActivity" && !GroupParts.IsEmpty)
            {
                // One group a page, so readers have to follow the cursor.
                var parts = GroupParts.Where(p => blueId.Data.Groups[p.Key].TenantId == tid).OrderBy(p => p.Key, StringComparer.Ordinal).ToList();
                var at = int.TryParse(ctx.Request.Query["cursor"], out var skip) ? skip : 0;
                var rows = parts.Skip(at).Take(1).Select(p => new Dictionary<string, object?>(p.Value.Counts) { ["group"] = new { id = p.Key, displayName = blueId.Data.Groups[p.Key].DisplayName } }).ToList();
                return Ok(new { name, period, from = "", to = "", generatedAt = DateTimeOffset.UtcNow, columns = new object[] { new { key = "group", type = "group", label = "Group" } }, rows,
                    nextCursor = at + 1 < parts.Count ? (at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : null }, ctx);
            }
            if (name == "usage")
            {
                var users = blueId.Data.Users.Values.Where(u => u.TenantId == tid && u.DeletedAt is null).OrderBy(u => u.Upn, StringComparer.Ordinal).ToList();
                var from = int.TryParse(ctx.Request.Query["cursor"], out var skipped) ? skipped : 0;
                var rows = users.Skip(from).Take(UsagePage).Select(u => new Dictionary<string, object> { ["user"] = new { id = u.Id, displayName = u.DisplayName, userPrincipalName = WithoutAddress.Contains(u.Id) ? null : u.Upn }, ["bytes"] = 1024L * 1024 * (u.Upn.Length) }).ToList();
                return Ok(new { name, period, from = "", to = "", generatedAt = DateTimeOffset.UtcNow, columns = new object[] { new { key = "user", type = "user", label = "User" }, new { key = "bytes", type = "bytes", label = "Storage" } }, rows,
                    nextCursor = users.Count - from > UsagePage ? (from + UsagePage).ToString(System.Globalization.CultureInfo.InvariantCulture) : null }, ctx);
            }
            if (name == "experience")
            {
                if (days > 30) return Fail(400, "period_unsupported");
                if (ctx.Request.Query["groupBy"] == "network" && Key == "CHAT")
                {
                    var byNetwork = ExperienceByNetwork.GetValueOrDefault(tid!) ?? [];
                    return Ok(new
                    {
                        name, period, from = "", to = "", generatedAt = DateTimeOffset.UtcNow, nextCursor = (string?)null,
                        columns = new object[] { new { key = "date", type = "date", label = "Date" }, new { key = "network", type = "string", label = "Network" }, new { key = "sessions", type = "int", label = "Sessions" }, new { key = "poorSessions", type = "int", label = "Poor sessions" } },
                        rows = byNetwork.Select(x => new { date = to.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), network = x.Network, sessions = x.Sessions, poorSessions = x.Poor }),
                    }, ctx);
                }
                (int Sessions, int Poor)[] daily;
                if (Experience.TryGetValue(tid!, out var set)) daily = set;
                else if (Key == "CHAT") daily = Enumerable.Repeat((20, 1), days).ToArray();
                else return Fail(404, "report_not_found");
                var rows = daily.Take(days).Select((x, i) => new Dictionary<string, object>
                {
                    ["date"] = to.AddDays(-i).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), ["sessions"] = x.Sessions, ["poorSessions"] = x.Poor,
                }).ToList();
                var columns = new object[] { new { key = "date", type = "date", label = "Date" }, new { key = "sessions", type = "int", label = "Sessions" }, new { key = "poorSessions", type = "int", label = "Poor sessions" } };
                return Ok(new { name, period, from = "", to = "", generatedAt = DateTimeOffset.UtcNow, columns, rows, nextCursor = (string?)null }, ctx);
            }
            if (name == "nps")
            {
                if (!Nps.TryGetValue(tid!, out var answers)) return Fail(404, "report_not_found");
                return Ok(new
                {
                    name, period, from = "", to = "", generatedAt = DateTimeOffset.UtcNow, nextCursor = (string?)null,
                    columns = new object[] { new { key = "date", type = "date", label = "Date" }, new { key = "topic", type = "string", label = "Topic" }, new { key = "promoters", type = "int", label = "Promoters" }, new { key = "passives", type = "int", label = "Passives" }, new { key = "detractors", type = "int", label = "Detractors" } },
                    rows = answers.Where(x => x.DaysAgo < days).Select(x => new { date = to.AddDays(-x.DaysAgo).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), topic = x.Topic, promoters = x.Promoters, passives = x.Passives, detractors = x.Detractors }),
                }, ctx);
            }
            if (name == "adoption")
            {
                if (days > 30) return Fail(400, "period_unsupported");
                string[] cats;
                Dictionary<string, Dictionary<string, int>> people;
                if (Adoption.TryGetValue(tid!, out var set)) (cats, people) = set;
                else
                {
                    cats = Key switch { "MAIL" => ["communication"], "CHAT" => ["communication", "meetings", "teamwork", "mobility"], _ => [] };
                    if (cats.Length == 0) return Fail(404, "report_not_found");
                    var i = 0;
                    people = blueId.Data.Users.Values.Where(u => u.TenantId == tid && u.DeletedAt is null).OrderBy(u => u.Upn, StringComparer.Ordinal)
                        .ToDictionary(u => u.Id, _ => { i++; return cats.Select((c, k) => (c, (i + k) % 3)).ToDictionary(x => x.c, x => x.Item2); });
                }
                var offset = int.TryParse(ctx.Request.Query["cursor"], out var o) ? o : 0;
                var users = blueId.Data.Users;
                var slice = people.OrderBy(x => x.Key, StringComparer.Ordinal).Skip(offset).Take(ReportPage).ToList();
                var rows = slice.Select(x =>
                {
                    var row = new Dictionary<string, object> { ["user"] = new { id = x.Key, displayName = users.TryGetValue(x.Key, out var u) ? u.DisplayName : x.Key, userPrincipalName = users.TryGetValue(x.Key, out var v) ? v.Upn : x.Key } };
                    foreach (var c in cats) row[c] = x.Value.TryGetValue(c, out var n) ? n : 0;
                    if (LastActivity.TryGetValue(tid!, out var last)) row["lastActivityDate"] = last.GetValueOrDefault(x.Key)!;
                    return row;
                }).ToList();
                var next = offset + ReportPage < people.Count ? (offset + ReportPage).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
                var columns = new object[] { new { key = "user", type = "user", label = "User" } }.Concat(cats.Select(c => (object)new { key = c, type = "int", label = c }))
                    .Concat(LastActivity.ContainsKey(tid!) ? [new { key = "lastActivityDate", type = "date", label = "Last activity" }] : []).ToArray();
                return Ok(new { name, period, from = "", to = "", generatedAt = DateTimeOffset.UtcNow, columns, rows, nextCursor = next }, ctx);
            }
            return Fail(404, "report_not_found");
        });

        g.MapGet("/feedback", async (HttpContext ctx) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!DateTimeOffset.TryParse(ctx.Request.Query["from"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var from)
                || !DateTimeOffset.TryParse(ctx.Request.Query["to"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var to))
                return Fail(400, "validation_failed", "from");
            if (to - from > TimeSpan.FromDays(90)) return Fail(400, "range_too_large", "from");
            List<(string Id, DateTimeOffset At, string Kind, int? Rating, string Text, bool Contact, string? UserId)> all;
            if (Feedback.TryGetValue(tid!, out var set)) all = set;
            else if (Key == "MAIL")
            {
                var someone = blueId.Data.Users.Values.Where(u => u.TenantId == tid && u.DeletedAt is null).OrderBy(u => u.Upn, StringComparer.Ordinal).First();
                var now = DateTimeOffset.UtcNow;
                all = [(Key + "-f1", now.AddDays(-1), "PROBLEM", 2, "Large attachments do not open", true, someone.Id), (Key + "-f2", now.AddDays(-2), "PRAISE", 5, "Search is fast", false, someone.Id)];
            }
            else return Fail(404, "not_found");
            var kind = ctx.Request.Query["kind"].ToString();
            var offset = int.TryParse(ctx.Request.Query["cursor"], out var o) ? o : 0;
            var hits = all.Where(x => x.At >= from && x.At < to && (kind.Length == 0 || x.Kind == kind)).OrderByDescending(x => x.At).ToList();
            var users = blueId.Data.Users;
            if (EndlessFeedback) return Ok(new { items = Array.Empty<object>(), nextCursor = (offset + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) }, ctx);
            var items = hits.Skip(offset).Take(2).Select(x => new
            {
                id = x.Id, submittedAt = x.At, kind = x.Kind, rating = x.Rating, text = x.Text, area = "general", areaLabel = "General", platform = "web", appVersion = "1.0",
                contactAllowed = x.Contact,
                user = x.UserId is not null && users.TryGetValue(x.UserId, out var u) ? new { id = u.Id, displayName = u.DisplayName, userPrincipalName = u.Upn } : null,
            }).ToList();
            return Ok(new { items, nextCursor = offset + 2 < hits.Count ? (offset + 2).ToString(System.Globalization.CultureInfo.InvariantCulture) : null }, ctx);
        });

        g.MapGet("/contacts", async (HttpContext ctx) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            var search = ctx.Request.Query["search"].ToString();
            var top = int.TryParse(ctx.Request.Query["top"], out var t) ? t : 100;
            if (top is < 1 or > 500) return Fail(400, "validation_failed", "top");
            var skip = int.TryParse(ctx.Request.Query["cursor"], out var c) ? c : 0;
            var all = Contacts.Values.Where(x => x.TenantId == tid)
                .Where(x => search.Length == 0 || x.Fields.Values.Any(v => v.ValueKind == JsonValueKind.String && v.GetString()!.Contains(search, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(x => x.Fields["displayName"].GetString(), StringComparer.Ordinal).ToList();
            if (EndlessContacts && all.Count > 0)
                return Ok(new { items = Enumerable.Repeat(ContactDto(all[0]), top), nextCursor = (skip + top).ToString(System.Globalization.CultureInfo.InvariantCulture) }, ctx);
            var page = all.Skip(skip).Take(top).Select(ContactDto).ToList();
            return Ok(new { items = page, nextCursor = skip + top < all.Count ? (skip + top).ToString(System.Globalization.CultureInfo.InvariantCulture) : null }, ctx);
        });

        IResult MailGroupResult(HttpContext ctx, string id, FakeMailGroup m) => Ok(new
        {
            id, name = blueId.Data.Groups[id].DisplayName, email = blueId.Data.Groups[id].Mail, allowExternalSenders = m.AllowExternalSenders, whoCanPost = m.WhoCanPost, moderated = false,
            contacts = m.Contacts.Select(c => Contacts[c]).Select(c => new { id = c.Id, displayName = c.Fields["displayName"].GetString(), email = c.Fields["email"].GetString() }),
            otherExternalMembers = Array.Empty<string>(), copyToMembers = m.CopyToMembers, collaboration = m.CopyToMembers is not null,
            state = GroupParts.TryGetValue(id, out var part) ? part.State : null, url = GroupParts.TryGetValue(id, out var where) ? where.Url : null, etag = "\"g" + m.Version + "\"",
        }, ctx, "\"g" + m.Version + "\"");
        g.MapGet("/groups/{id}", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            return MailGroups.TryGetValue(id, out var m) && blueId.Data.Groups[id].TenantId == tid ? MailGroupResult(ctx, id, m)
                : GroupParts.TryGetValue(id, out var part) && blueId.Data.Groups[id].TenantId == tid
                    ? Ok(new { id, collaboration = true, state = part.State, url = part.Url, storageUsed = part.Counts.GetValueOrDefault("storageUsed") }, ctx)
                    : Fail(404, "group_not_found");
        });
        g.MapMethods("/groups/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!MailGroups.TryGetValue(id, out var m) || blueId.Data.Groups[id].TenantId != tid) return Fail(404, "group_not_found");
            if (ctx.Request.Headers.IfMatch.ToString() != "\"g" + m.Version + "\"") return Fail(412, "etag_mismatch");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            if (body.TryGetProperty("contacts", out var list))
            {
                var ids = list.EnumerateArray().Select(x => x.GetString()!).ToList();
                if (ids.Any(x => !Contacts.TryGetValue(x, out var c) || c.TenantId != tid)) return Fail(400, "validation_failed", "contacts");
                m.Contacts = ids;
            }
            if (body.TryGetProperty("copyToMembers", out var copy))
            {
                if (m.CopyToMembers is null) return Fail(400, "validation_failed", "copyToMembers");
                m.CopyToMembers = copy.GetBoolean();
            }
            if (body.TryGetProperty("allowExternalSenders", out var allow)) m.AllowExternalSenders = allow.GetBoolean();
            m.Version++;
            return MailGroupResult(ctx, id, m);
        });

        if (Key == "OFFICE")
        {
            object AddinDto(string id, FakeAddin a) => new
            {
                id, name = a.Manifest.GetProperty("name").GetProperty("en").GetString(), publisher = "Example", description = (string?)null, version = a.Manifest.GetProperty("version").GetString(),
                hosts = new[] { "DOCUMENT" }, permissions = a.Manifest.GetProperty("permissions"), allowedOrigins = a.Manifest.GetProperty("allowedOrigins"), trusted = a.Trusted, enabled = a.Enabled,
                assignment = new
                {
                    mode = a.Mode,
                    users = a.Users.Select(x => new { id = x, displayName = blueId.Data.Users[x].DisplayName }),
                    groups = a.Groups.Select(x => new { id = x, displayName = blueId.Data.Groups[x].DisplayName }),
                },
                updatedAt = DateTimeOffset.UtcNow, etag = "\"a" + a.Version + "\"",
            };
            // The manifest and the settings of a write, or the refusal.
            IResult? ApplyAddin(JsonElement body, string? id, FakeAddin a)
            {
                if (body.TryGetProperty("manifest", out var text))
                {
                    try { a.Manifest = JsonDocument.Parse(text.GetString()!).RootElement.Clone(); }
                    catch (JsonException) { return Fail(400, "manifest_invalid", ""); }
                    if (!a.Manifest.TryGetProperty("version", out _)) return Fail(400, "manifest_invalid", "version");
                    if (id is not null && a.Manifest.GetProperty("id").GetString() != id) return Fail(400, "manifest_mismatch");
                }
                if (body.TryGetProperty("enabled", out var enabled)) a.Enabled = enabled.GetBoolean();
                if (body.TryGetProperty("trusted", out var trusted)) a.Trusted = trusted.GetBoolean();
                if (body.TryGetProperty("assignment", out var to))
                {
                    a.Mode = to.GetProperty("mode").GetString()!;
                    a.Users = to.GetProperty("users").EnumerateArray().Select(x => x.GetString()!).ToList();
                    a.Groups = to.GetProperty("groups").EnumerateArray().Select(x => x.GetString()!).ToList();
                }
                return null;
            }
            g.MapGet("/addins", async (HttpContext ctx) =>
            {
                var (caller, _, err) = await AuthAsync(ctx);
                if (caller is null) return err!;
                return Addins is null ? Fail(409, "addins_disabled") : Ok(new { items = Addins.Select(x => AddinDto(x.Key, x.Value)) }, ctx);
            });
            g.MapPost("/addins", async (HttpContext ctx) =>
            {
                var (caller, _, err) = await AuthAsync(ctx);
                if (caller is null) return err!;
                var a = new FakeAddin();
                if (ApplyAddin(await ctx.Request.ReadFromJsonAsync<JsonElement>(), null, a) is { } bad) return bad;
                var id = a.Manifest.GetProperty("id").GetString()!;
                return Addins!.TryAdd(id, a) ? Ok(AddinDto(id, a), ctx, null, 201) : Fail(409, "addin_exists");
            });
            g.MapMethods("/addins/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
            {
                var (caller, _, err) = await AuthAsync(ctx);
                if (caller is null) return err!;
                if (!Addins!.TryGetValue(id, out var a)) return Fail(404, "addin_not_found");
                if (ctx.Request.Headers.IfMatch.ToString() != "\"a" + a.Version + "\"") return Fail(412, "etag_mismatch");
                if (ApplyAddin(await ctx.Request.ReadFromJsonAsync<JsonElement>(), id, a) is { } bad) return bad;
                a.Version++;
                return Ok(AddinDto(id, a), ctx);
            });
            g.MapDelete("/addins/{id}", async (HttpContext ctx, string id) =>
            {
                var (caller, _, err) = await AuthAsync(ctx);
                if (caller is null) return err!;
                return Addins!.TryRemove(id, out _) ? Results.NoContent() : Fail(404, "addin_not_found");
            });
        }

        g.MapGet("/contacts/{id}", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            return Contacts.TryGetValue(id, out var x) && x.TenantId == tid ? Ok(ContactDto(x), ctx, x.Etag) : Fail(404, "contact_not_found");
        });

        g.MapPost("/notifications/mail", async (HttpContext ctx) =>
        {
            if (Key != "MAIL" || !TakesNotifications) return Results.NotFound();
            var jwt = await blueId.ValidateAccessTokenAsync(ctx.Request.Headers.Authorization, Resource);
            if (jwt is null || !jwt.TryGetClaim("idtyp", out var idtyp) || idtyp.Value != "app" || !FakeBlueId.Values(jwt, "roles").Contains("AdminCenter.Read")) return Fail(403, "forbidden");
            var body = await ctx.Request.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var from = body.GetProperty("from").GetProperty("address").GetString()!;
            var name = body.GetProperty("from").TryGetProperty("name", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String ? n.GetString() : null;
            var to = body.GetProperty("to").EnumerateArray().Select(x => x.GetString()!).ToArray();
            if (to.Length is 0 or > 100) return Fail(400, "field_invalid", "to");
            var domain = from[(from.IndexOf('@', StringComparison.Ordinal) + 1)..];
            if (!blueId.Data.Tenants.TryGetValue(jwt.GetClaim("tid").Value, out var tenant) || !tenant.Domains.Any(d => string.Equals(d.Name, domain, StringComparison.OrdinalIgnoreCase))) return Fail(422, "sender_domain_not_allowed", "from.address");
            NotificationMails.Enqueue((jwt.GetClaim("tid").Value, from, name, to, body.GetProperty("subject").GetString()!));
            return Ok(new { id = Guid.NewGuid().ToString() }, ctx, status: 202);
        });
        g.MapPost("/contacts", async (HttpContext ctx) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            if (CheckContact(body, tid!, null, true) is { } bad) return bad;
            var x = new FakeContact { TenantId = tid! };
            foreach (var p in body.EnumerateObject()) x.Fields[p.Name] = p.Name == "email" ? JsonSerializer.SerializeToElement(p.Value.GetString()!.Trim().ToLowerInvariant()) : p.Value.Clone();
            Contacts[x.Id] = x;
            return Ok(ContactDto(x), ctx, x.Etag, 201);
        });

        g.MapMethods("/contacts/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!Contacts.TryGetValue(id, out var x) || x.TenantId != tid) return Fail(404, "contact_not_found");
            var ifMatch = ctx.Request.Headers.IfMatch.ToString();
            if (string.IsNullOrEmpty(ifMatch)) return Fail(412, "if_match_required");
            if (ifMatch != x.Etag) return Fail(412, "etag_mismatch");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            if (CheckContact(body, tid!, id, false) is { } bad) return bad;
            foreach (var p in body.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.Null) x.Fields.Remove(p.Name);
                else x.Fields[p.Name] = p.Name == "email" ? JsonSerializer.SerializeToElement(p.Value.GetString()!.Trim().ToLowerInvariant()) : p.Value.Clone();
            }
            x.Version++;
            return Ok(ContactDto(x), ctx, x.Etag);
        });

        g.MapDelete("/contacts/{id}", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!Contacts.TryGetValue(id, out var x) || x.TenantId != tid) return Fail(404, "contact_not_found");
            Contacts.TryRemove(id, out _);
            return Results.NoContent();
        });

        g.MapGet("/migration/connections", async (HttpContext ctx) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            return Ok(new { items = MigrationConnections.Values.Where(x => x.TenantId == tid).OrderBy(x => x.Name, StringComparer.Ordinal).Select(ConnectionDto).ToList(), nextCursor = (string?)null }, ctx);
        });

        g.MapGet("/migration/connections/{id}", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            return MigrationConnections.TryGetValue(id, out var x) && x.TenantId == tid ? Ok(ConnectionDto(x), ctx, x.Etag) : Fail(404, "migration_connection_not_found");
        });

        g.MapPost("/migration/connections", async (HttpContext ctx) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            string? S(string k) => body.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var name = S("name")!.Trim();
            if (MigrationConnections.Values.Any(x => x.TenantId == tid && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) return Fail(409, "migration_connection_name_taken", "name");
            var kind = S("kind")!;
            if (kind == "M365" && !Guid.TryParse(S("directoryId"), out _)) return Fail(400, "field_invalid", "directoryId");
            var x = new FakeMigrationConnection
            {
                TenantId = tid!, Kind = kind, Name = name, DirectoryId = S("directoryId"), ClientId = S("clientId"),
                Secret = S("secret") ?? S("serviceAccountKey"), SecretExpiresAt = S("secretExpiresAt"),
                ClientEmail = kind == "GOOGLE" ? "importer@source.example" : null,
            };
            MigrationConnections[x.Id] = x;
            return Ok(ConnectionDto(x), ctx, x.Etag, 201);
        });

        g.MapMethods("/migration/connections/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!MigrationConnections.TryGetValue(id, out var x) || x.TenantId != tid) return Fail(404, "migration_connection_not_found");
            var ifMatch = ctx.Request.Headers.IfMatch.ToString();
            if (string.IsNullOrEmpty(ifMatch)) return Fail(412, "if_match_required");
            if (ifMatch != x.Etag) return Fail(412, "etag_mismatch");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            foreach (var p in body.EnumerateObject())
            {
                var v = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : null;
                switch (p.Name)
                {
                    case "name": x.Name = v!.Trim(); break;
                    case "directoryId": x.DirectoryId = v; break;
                    case "clientId": x.ClientId = v; break;
                    case "secret" or "serviceAccountKey": if (!string.IsNullOrEmpty(v)) x.Secret = v; break;
                    case "secretExpiresAt": x.SecretExpiresAt = v; break;
                }
            }
            x.Version++;
            return Ok(ConnectionDto(x), ctx, x.Etag);
        });

        g.MapDelete("/migration/connections/{id}", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!MigrationConnections.TryGetValue(id, out var x) || x.TenantId != tid) return Fail(404, "migration_connection_not_found");
            if (MigrationBatches.Values.Any(b => b.ConnectionId == id)) return Fail(409, "migration_connection_in_use");
            MigrationConnections.TryRemove(id, out _);
            return Results.NoContent();
        });

        g.MapDelete("/migration/connections/{id}/secret", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!MigrationConnections.TryGetValue(id, out var x) || x.TenantId != tid) return Fail(404, "migration_connection_not_found");
            x.Secret = null;
            x.Version++;
            return Ok(ConnectionDto(x), ctx, x.Etag);
        });

        g.MapPost("/migration/connections/{id}/check", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!MigrationConnections.TryGetValue(id, out var x) || x.TenantId != tid) return Fail(404, "migration_connection_not_found");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            if (x.Secret is null) return Fail(409, "migration_secret_missing");
            var test = body.TryGetProperty("testAddress", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            // The fake source refuses every app: as the real check does without a real Entra app.
            x.Check = new { signedIn = false, signInError = "migration_app_refused", canReadUsers = (bool?)null, canReadMail = (bool?)null, canReadCalendar = (bool?)null, canReadContacts = (bool?)null, canReadRules = (bool?)null, testedAddress = test, detail = (string?)null };
            x.CheckedAt = DateTimeOffset.UtcNow;
            return Ok(ConnectionDto(x), ctx, x.Etag);
        });

        g.MapGet("/migration/batches", async (HttpContext ctx) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            return Ok(new { items = MigrationBatches.Values.Where(x => x.TenantId == tid).OrderByDescending(x => x.CreatedAt).Select(BatchItem).ToList(), nextCursor = (string?)null }, ctx);
        });

        g.MapGet("/migration/batches/{id}", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            return MigrationBatches.TryGetValue(id, out var b) && b.TenantId == tid ? Ok(BatchDetail(b), ctx) : Fail(404, "migration_batch_not_found");
        });

        g.MapPost("/migration/batches", async (HttpContext ctx) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var connectionId = body.GetProperty("connectionId").GetString()!;
            if (!MigrationConnections.TryGetValue(connectionId, out var c) || c.TenantId != tid) return Fail(400, "field_invalid", "connectionId");
            var users = body.GetProperty("users").EnumerateArray().Select(u => (Source: u.GetProperty("source").GetString()!, Target: u.GetProperty("target").GetString()!)).ToList();
            var addresses = blueId.Data.Users.Values.Where(u => u.TenantId == tid && u.DeletedAt is null).Select(u => u.Upn).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < users.Count; i++)
            {
                if (!addresses.Contains(users[i].Target)) return Fail(400, "migration_target_not_found", $"users[{i}].target");
                if (users.Take(i).Any(u => string.Equals(u.Source, users[i].Source, StringComparison.OrdinalIgnoreCase))) return Fail(400, "duplicate_in_batch", $"users[{i}].source");
            }
            var start = !body.TryGetProperty("start", out var s) || s.ValueKind != JsonValueKind.False;
            DateTimeOffset? mailSince = body.TryGetProperty("mailSince", out var ms) && ms.ValueKind == JsonValueKind.String ? DateTimeOffset.Parse(ms.GetString()!, System.Globalization.CultureInfo.InvariantCulture) : null;
            if (mailSince > DateTimeOffset.UtcNow) return Fail(400, "field_invalid", "mailSince");
            var b = new FakeMigrationBatch
            {
                TenantId = tid!, ConnectionId = connectionId, Name = body.GetProperty("name").GetString()!.Trim(), MailSince = mailSince,
                Workloads = body.GetProperty("workloads").EnumerateArray().Select(w => w.GetString()!).ToList(),
                People = users.Select(u => new FakeMigrationPerson { Source = u.Source, Target = u.Target, Status = start ? "QUEUED" : "NOT_STARTED" }).ToList(),
            };
            MigrationBatches[b.Id] = b;
            return Ok(BatchDetail(b), ctx, null, 201);
        });

        g.MapPost("/migration/batches/{id}/run", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!MigrationBatches.TryGetValue(id, out var b) || b.TenantId != tid) return Fail(404, "migration_batch_not_found");
            if (!MigrationConnections.TryGetValue(b.ConnectionId, out var c)) return Fail(409, "migration_connection_missing");
            if (c.Secret is null) return Fail(409, "migration_secret_missing");
            var busy = b.People.Where(p => p.Status is "QUEUED" or "RUNNING").Select(p => p.Source).ToList();
            var started = 0;
            foreach (var p in b.People.Where(p => p.Status is not ("QUEUED" or "RUNNING")))
            {
                // The fake finishes at once: mail comes over, one rule has no BlueMail equivalent.
                p.Status = "DONE";
                p.JobId = Guid.NewGuid().ToString("N");
                started++;
            }
            b.Runs++;
            b.LastRunAt = DateTimeOffset.UtcNow;
            return Ok(new { started, busy }, ctx);
        });

        g.MapPost("/migration/batches/{id}/cancel", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!MigrationBatches.TryGetValue(id, out var b) || b.TenantId != tid) return Fail(404, "migration_batch_not_found");
            var running = b.People.Where(p => p.Status is "QUEUED" or "RUNNING").ToList();
            foreach (var p in running) p.Status = "CANCELLED";
            return Ok(running.Count, ctx);
        });

        g.MapDelete("/migration/batches/{id}", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!MigrationBatches.TryGetValue(id, out var b) || b.TenantId != tid) return Fail(404, "migration_batch_not_found");
            if (b.People.Any(p => p.Status is "QUEUED" or "RUNNING")) return Fail(409, "migration_batch_running");
            MigrationBatches.TryRemove(id, out _);
            return Ok(true, ctx);
        });

        g.MapGet("/migration/batches/{id}/jobs/{jobId}/errors.csv", async (HttpContext ctx, string id, string jobId) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!MigrationBatches.TryGetValue(id, out var b) || b.TenantId != tid || b.People.All(p => p.JobId != jobId)) return Fail(404, "migration_job_not_found");
            return Results.Text(MigrationErrorsCsv, "text/csv");
        });

        g.MapGet("/sites", async (HttpContext ctx) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            var search = ctx.Request.Query["search"].ToString();
            var top = int.TryParse(ctx.Request.Query["top"], out var t) ? t : 50;
            if (top is < 1 or > 200) return Fail(400, "validation_failed", "top");
            var skip = 0;
            if (ctx.Request.Query["cursor"].ToString() is { Length: > 0 } cur && !int.TryParse(cur, out skip)) return Fail(400, "cursor_invalid");
            var status = HasDeletedSites && ctx.Request.Query["status"].ToString() is { Length: > 0 } s ? s : "active";
            if (status is not ("active" or "deleted")) return Refuse("field_invalid", "status");
            var all = Sites.Values.Where(x => x.TenantId == tid && x.Deleted == (status == "deleted"))
                .Where(x => search.Length == 0 || x.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || x.Alias.Contains(search, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.Name, StringComparer.Ordinal).ToList();
            return Ok(new { items = all.Skip(skip).Take(top).Select(SiteDto).ToList(), nextCursor = skip + top < all.Count ? (skip + top).ToString(System.Globalization.CultureInfo.InvariantCulture) : null }, ctx);
        });

        g.MapGet("/sites/{id}", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            return Sites.TryGetValue(id, out var x) && x.TenantId == tid && !x.Deleted ? Ok(SiteDto(x), ctx, x.Etag) : Fail(404, "site_not_found");
        });

        g.MapPost("/sites", async (HttpContext ctx) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var owners = body.GetProperty("owners").EnumerateArray().Select(o => o.GetString()!).ToList();
            if (owners.FirstOrDefault(o => !blueId.Data.Users.TryGetValue(o, out var u) || u.TenantId != tid || u.DeletedAt is not null) is { } missing)
                return Refuse("user_not_found", "owners", "user_not_found");
            var name = body.GetProperty("name").GetString()!;
            if (name.Length is 0 or > 255) return Refuse("field_required", "name");
            var x = new FakeSite { TenantId = tid!, Name = name, Alias = new string(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()), Owners = owners };
            Sites[x.Id] = x;
            return Ok(SiteDto(x), ctx, x.Etag, 201);
        });

        g.MapMethods("/sites/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!Sites.TryGetValue(id, out var x) || x.TenantId != tid || x.Deleted) return Fail(404, "site_not_found");
            var ifMatch = ctx.Request.Headers.IfMatch.ToString();
            if (string.IsNullOrEmpty(ifMatch)) return Fail(412, "if_match_required");
            if (ifMatch != x.Etag) return Fail(412, "etag_mismatch");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            if (body.TryGetProperty("storageQuotaBytes", out var q) && q.GetInt64() < 100L * 1024 * 1024) return Refuse("field_invalid", "storageQuotaBytes");
            if (body.TryGetProperty("owners", out var o)
                && o.EnumerateArray().Any(v => !blueId.Data.Users.TryGetValue(v.GetString()!, out var u) || u.TenantId != tid)) return Refuse("user_not_found", "owners", "user_not_found");
            if (body.TryGetProperty("name", out var n) && n.GetString()!.Length is 0 or > 255) return Refuse("field_invalid", "name");
            if (x.GroupId is not null && o.ValueKind == JsonValueKind.Array) return Fail(409, "site_managed_by_group");
            if (n.ValueKind == JsonValueKind.String) x.Name = n.GetString()!;
            if (q.ValueKind == JsonValueKind.Number) x.QuotaBytes = q.GetInt64();
            if (body.TryGetProperty("externalSharing", out var s)) x.ExternalSharing = s.ValueKind == JsonValueKind.Null ? null : s.GetString();
            if (o.ValueKind == JsonValueKind.Array) x.Owners = o.EnumerateArray().Select(v => v.GetString()!).ToList();
            x.Version++;
            return Ok(SiteDto(x), ctx, x.Etag);
        });

        g.MapDelete("/sites/{id}", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!Sites.TryGetValue(id, out var x) || x.TenantId != tid || x.Deleted) return Fail(404, "site_not_found");
            if (x.GroupId is not null) return Fail(409, "site_managed_by_group");
            x.Deleted = true;
            x.DeletedBy = caller;
            return Ok(new { id, deleted = true }, ctx);
        });

        g.MapPost("/sites/{id}/purge", async (HttpContext ctx, string id) =>
        {
            if (!HasDeletedSites) return Results.StatusCode(404);
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!Sites.TryGetValue(id, out var x) || x.TenantId != tid || !x.Deleted) return Fail(404, "site_not_found");
            if (x.OnHold) return Fail(409, "site_on_hold");
            Sites.TryRemove(id, out _);
            return Ok(new { id, purged = true }, ctx);
        });

        g.MapPost("/sites/{id}/restore", async (HttpContext ctx, string id) =>
        {
            if (!HasDeletedSites) return Results.StatusCode(404);
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!Sites.TryGetValue(id, out var x) || x.TenantId != tid || !x.Deleted) return Fail(404, "site_not_found");
            x.Deleted = false;
            return Ok(SiteDto(x), ctx, x.Etag);
        });

        g.MapGet("/settings", async ctx =>
        {
            var (sub, _, err) = await AuthAsync(ctx);
            await (sub is null ? err! : Ok(SettingsDoc(ctx), ctx, "\"s" + SettingsVersion + "\"")).ExecuteAsync(ctx);
        });

        g.MapMethods("/settings", ["PATCH"], async (HttpContext ctx) =>
        {
            var (sub, _, err) = await AuthAsync(ctx);
            if (sub is null) return err!;
            var ifMatch = ctx.Request.Headers.IfMatch.ToString();
            if (string.IsNullOrEmpty(ifMatch)) return Fail(412, "if_match_required");
            if (ifMatch != "\"s" + SettingsVersion + "\"") return Fail(412, "etag_mismatch");
            var values = (await ctx.Request.ReadFromJsonAsync<JsonElement>()).GetProperty("values");
            foreach (var p in values.EnumerateObject())
            {
                if (!Settings.ContainsKey(p.Name)) return Refuse("field_unknown", p.Name);
                if (p.Name == "quotaGb" && (p.Value.ValueKind != JsonValueKind.Number || p.Value.GetInt32() is < 1 or > 1024)) return Refuse("field_invalid", p.Name);
            }
            foreach (var p in values.EnumerateObject()) Settings[p.Name] = p.Value.Clone();
            SettingsVersion++;
            return Ok(SettingsDoc(ctx), ctx, "\"s" + SettingsVersion + "\"");
        });

        g.MapGet("/audit", async (HttpContext ctx) =>
        {
            var (sub, _, err) = await AuthAsync(ctx);
            if (sub is null) return err!;
            var q = ctx.Request.Query;
            if (!DateTimeOffset.TryParse(q["from"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var from)
                || !DateTimeOffset.TryParse(q["to"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var to)) return Fail(400, "validation_failed", "from");
            if (to - from > TimeSpan.FromDays(90)) return Fail(400, "range_too_large", "from");
            var top = int.TryParse(q["top"], out var t) ? t : 100;
            var text = q["q"].ToString();
            // BlueChat gives the entries of the system for an actor it has never seen (P-CHAT-20).
            var actor = q["actor"].ToString();
            bool ByActor(FakeAuditEntry a) => actor.Length == 0 || (a.BySystem ? Key == "CHAT" && actor != sub : actor == sub);
            var items = AuditLog.Where(a => a.OccurredAt >= from && a.OccurredAt < to && ByActor(a))
                .Where(a => string.IsNullOrEmpty(text) || a.Action.Contains(text, StringComparison.OrdinalIgnoreCase) || a.TargetName.Contains(text, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(a => a.OccurredAt).Take(top)
                .Select(a => new { id = a.Id, occurredAt = a.OccurredAt, actor = new { type = a.BySystem ? "system" : "user", id = a.BySystem ? null : sub, displayName = a.BySystem ? "BlueChat" : "Admin" }, action = a.Action, actionLabel = "Settings changed",
                    target = new { type = "setting", id = a.TargetName, displayName = a.TargetName }, result = "SUCCESS", ip = "203.0.113.5", details = new Dictionary<string, string> { ["n"] = a.Id } })
                .ToList();
            return Ok(new { items, nextCursor = (string?)null }, ctx);
        });

        g.MapGet("/links", async ctx =>
        {
            var (sub, tid, err) = await AuthAsync(ctx);
            await (sub is null ? err! : Ok(new
            {
                items = new object[]
                {
                    new { key = "site_admin", label = "BlueSite", url = (SiteAddress.TryGetValue(tid!, out var own) ? own : BaseUrl) + "/sites" },
                    new { key = "admin_center", labelKey = Key + ".link.admin", label = Key + " admin center", url = BaseUrl + "/admin" },
                    new { key = "user_settings", labelKey = Key + ".link.user", label = "User settings", urlTemplate = BaseUrl + "/admin/users/{sub}" },
                },
            }, ctx)).ExecuteAsync(ctx);
        });
    }

    /// <summary>BlueChat and BlueDrive write every member of a descriptor, the unset ones as null (docs/05, 3.3).</summary>
    private object Limits(int min, int max) => ListsErrors
        ? new { min, max, maxLength = (int?)null, minLength = (int?)null, pattern = (string?)null, options = (object?)null, maxItems = (int?)null }
        : new { min, max };

    private string CardEtag(string sub) => "\"c" + (Cards.TryGetValue(sub, out var c) && c.TryGetValue("__v", out var v) ? v.GetInt32() : 1) + "\"";

    private object Card(HttpContext ctx, string sub)
    {
        var card = Cards.GetOrAdd(sub, _ => []);
        if (SharedMailboxes.ContainsKey(sub)) return SharedMailboxCard(ctx, sub, card);
        var (state, _) = Provisioning.TryGetValue(sub, out var p) ? p : ("NOT_LICENSED", DateTimeOffset.UtcNow);
        return new
        {
            product = Key,
            etag = CardEtag(sub),
            titleKey = Key + ".card.title", title = Key,
            status = new { state, labelKey = Key + ".state." + state, label = state },
            groups = new[] { new { key = "main", labelKey = Key + ".card.main", label = L(ctx, "General", "Chung") } },
            fields = new object[]
            {
                new { key = "usedBytes", type = "bytes", labelKey = Key + ".card.used", label = L(ctx, "Used", "Đã dùng"), value = 1048576L, editable = false, group = "main" },
                new { key = "quotaGb", type = "int", labelKey = Key + ".card.quota", label = L(ctx, "Quota (GB)", "Hạn mức (GB)"), value = card.TryGetValue("quotaGb", out var q) ? q : JsonSerializer.SerializeToElement(50), editable = true, group = "main", constraints = Limits(1, 1024) },
                new { key = "forwardTo", type = "email", labelKey = Key + ".card.forward", label = L(ctx, "Forward to", "Chuyển tiếp tới"), value = card.TryGetValue("forwardTo", out var f) ? f : JsonSerializer.SerializeToElement<string?>(null), editable = true, group = "main" },
                new { key = "litigationHold", type = "bool", labelKey = Key + ".card.hold", label = L(ctx, "Litigation hold", "Lưu giữ pháp lý"), value = card.TryGetValue("litigationHold", out var h) ? h : JsonSerializer.SerializeToElement(false), editable = true, group = "main", sensitive = true },
                new { key = "future", type = "hologram", labelKey = Key + ".card.future", label = "Future type", value = "x", editable = true, group = "main" },
            },
            links = new[] { new { key = "user_settings", labelKey = Key + ".link.user", label = "Open", url = BaseUrl + "/admin/users/" + sub } },
        };
    }

    private object SharedMailboxCard(HttpContext ctx, string sub, Dictionary<string, JsonElement> card)
    {
        object F(string key, string type, string group, string label, object? value, bool required = false, object? constraints = null, bool editable = true, bool? sensitive = null) => new
        {
            key, type, group, labelKey = "mail.card." + key, label, value = card.TryGetValue(key, out var v) ? type == "users" ? People(v) : v : value, editable, required, sensitive, constraints,
        };
        object People(JsonElement ids) => ids.EnumerateArray().Select(i => i.GetString()!).Select(i => new { id = i, displayName = blueId.Data.Users[i].DisplayName }).ToList();
        object Section(string key, string label) => new { key, labelKey = "mail.card.section." + key, label };
        return new
        {
            product = Key, etag = CardEtag(sub), title = "Mail", status = new { state = "PROVISIONED", label = "Ready" },
            groups = new[]
            {
                Section("mailbox", L(ctx, "Mailbox", "Hộp thư")), Section("forwarding", L(ctx, "Forwarding", "Chuyển tiếp")), Section("autoReply", L(ctx, "Automatic replies", "Trả lời tự động")),
                Section("sentItems", L(ctx, "Sent items", "Thư đã gửi")), Section("access", L(ctx, "Access", "Quyền truy cập")),
            },
            fields = new[]
            {
                F("quotaBytes", "bytes", "mailbox", "Storage limit", 53687091200L, true, new { min = 104857600L, max = 104857600000L }),
                F("storageUsed", "bytes", "mailbox", "Storage used", 1048576L, editable: false),
                F("mailPrograms", "bool", "mailbox", "Mail programs", true, true),
                F("forwardingAddress", "email", "forwarding", "Forward to", null, constraints: new { maxLength = 254 }, sensitive: true),
                F("forwardingKeepCopy", "bool", "forwarding", "Keep a copy", true, true),
                F("autoReplyEnabled", "bool", "autoReply", "Send automatic replies", false, true),
                F("autoReplyMessage", "text", "autoReply", "Reply", null, constraints: new { maxLength = 10000 }),
                F("saveSentAs", "bool", "sentItems", "Keep mail sent as this mailbox", false, true),
                F("saveSentOnBehalf", "bool", "sentItems", "Keep mail sent on its behalf", false, true),
                F("fullAccess", "users", "access", "Full access", Array.Empty<object>(), constraints: new { maxItems = 500 }),
                F("sendAs", "users", "access", "Send as", Array.Empty<object>(), constraints: new { maxItems = 500 }),
                F("sendOnBehalf", "users", "access", "Send on behalf", Array.Empty<object>(), constraints: new { maxItems = 500 }),
            },
            links = Array.Empty<object>(),
        };
    }

    private object SettingsDoc(HttpContext ctx) => new
    {
        product = Key,
        etag = "\"s" + SettingsVersion + "\"",
        sections = new[] { new { key = "sharing", labelKey = Key + ".set.sharing", label = L(ctx, "Sharing", "Chia sẻ") } },
        fields = new object[]
        {
            new { key = "externalSharing", type = "enum", group = "sharing", tags = new[] { "security" }, value = Settings["externalSharing"], editable = true, labelKey = Key + ".set.ext", label = L(ctx, "External sharing", "Chia sẻ ra ngoài"),
                  constraints = new { options = new[] { new { value = "ANYONE", label = "Anyone" }, new { value = "ONLY_ORG", label = "Only organisation" } } } },
            new { key = "quotaGb", type = "int", group = "sharing", value = Settings["quotaGb"], editable = true, labelKey = Key + ".set.quota", label = "Quota", constraints = Limits(1, 1024) },
        },
        links = new[] { new { key = "admin_center", label = "Admin", url = BaseUrl + "/admin" } },
    };
}
