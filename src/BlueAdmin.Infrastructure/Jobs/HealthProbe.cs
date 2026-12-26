using System.Diagnostics;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Health;
using BlueAdmin.Infrastructure.Sessions;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Infrastructure.Jobs;

/// <summary>
/// Automatic probing (spec 6.8): asks every product's <c>/blueadmin/v1/health</c> with BlueAdmin's app token (contract 13), stores the
/// component results, and opens/closes an auto-detected incident after <see cref="IAppSettings.AutoIncidentAfter"/> bad/good rounds in a row.
/// BlueID's row comes from its public <c>GET /health/status</c> (contract 1.23 section 2, request B-09). BlueID gives the app token the role
/// AdminCenter.Read only for a tenant (contract 3.5), so each product is asked for one tenant it serves (<c>/internal/v1/tenants</c>).
/// </summary>
public sealed class HealthProbe(IBlueAdminDb db, IProductAdmin products, IDownstream downstream, IClock clock, IAppSettings settings, IEmailSender email, ITextResources text, IPublicUrl publicUrl)
{
    public const string Reachability = "_reachability";

    /// <summary>One process at a time, as every job here: two at once would open the same incident, or send the same emails, twice.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        await using var turn = await db.TryLockAsync("health-probe", ct);
        if (turn is null) return;
        var now = clock.UtcNow;
        await ProbeBlueIdAsync(now, ct);
        var tenants = await ServedTenantsAsync(ct);
        foreach (var p in products.Products)
        {
            var sw = Stopwatch.StartNew();
            var tenant = tenants.FirstOrDefault(t => t.Skus.Any(p.Skus.Contains))?.Id ?? tenants.FirstOrDefault()?.Id;
            var health = await products.GetHealthAsync(p.Key, CallIdentity.App, tenant, ct);
            var latency = (int)sw.ElapsedMilliseconds;
            if (health.IsOk)
            {
                foreach (var c in health.Value!.Components ?? [])
                {
                    db.ProbeResults.Add(new ProbeResult { Service = p.Key, Component = c.Key, Message = c.Label, CheckedAt = now, LatencyMs = latency, Status = Map(c.Status) });
                }
                db.ProbeResults.Add(new ProbeResult { Service = p.Key, Component = Reachability, CheckedAt = now, LatencyMs = latency, Status = ComponentStatus.Operational });
            }
            else if (health.Reason == TokenOutcome.BlueIdUnreachable)
            {
                // The product was never asked (no token from BlueID): its state is unknown, and BlueID's row shows the outage.
            }
            else if (health.State is SourceState.Unavailable or SourceState.Incompatible)
            {
                // No answer at all: the service is down as far as admins can tell.
                db.ProbeResults.Add(new ProbeResult { Service = p.Key, Component = Reachability, CheckedAt = now, LatencyMs = latency, Status = ComponentStatus.Interrupted, Message = health.ErrorCode ?? health.Reason });
            }
        }
        db.ProbeResults.Add(new ProbeResult { Service = ServiceKeys.Admin, Component = "app", CheckedAt = now, LatencyMs = 0, Status = ComponentStatus.Operational });
        await db.SaveChangesAsync(ct);

        await AutoIncidentAsync(ServiceKeys.Id, now, ct);
        foreach (var p in products.Products) await AutoIncidentAsync(p.Key, now, ct);
        await db.ProbeResults.Where(r => r.CheckedAt < now.AddDays(-7)).ExecuteDeleteAsync(ct);
    }

    private async Task ProbeBlueIdAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!downstream.IsConfigured(Systems.BlueId)) return;
        var sw = Stopwatch.StartNew();
        var health = await downstream.SendAsync(new DownstreamRequest
        {
            System = Systems.BlueId, Method = HttpMethod.Get, Path = "/health/status",
            Identity = CallIdentity.Anonymous, Timeout = TimeSpan.FromSeconds(3),
        }, ct);
        var latency = (int)sw.ElapsedMilliseconds;
        // 200 = healthy or degraded, 503 = unhealthy (contract section 2); anything else is no answer at all.
        var status = health.IsOk ? ReadBlueIdStatus(health.Value!.Data) : null;
        if (status is not null)
        {
            foreach (var (name, state) in status.Value.Components)
            {
                db.ProbeResults.Add(new ProbeResult { Service = ServiceKeys.Id, Component = name, CheckedAt = now, LatencyMs = latency, Status = MapBlueId(state) });
            }
        }
        db.ProbeResults.Add(new ProbeResult
        {
            Service = ServiceKeys.Id, Component = Reachability, CheckedAt = now, LatencyMs = latency,
            Status = status is { Overall: var overall } && overall != "unhealthy" ? ComponentStatus.Operational : ComponentStatus.Interrupted,
            Message = status is not null ? (status.Value.Overall == "unhealthy" ? "unhealthy" : null)
                : health.HttpStatus == 503 ? "unhealthy" : health.ErrorCode ?? health.Reason ?? health.HttpStatus?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
    }

    private static (string Overall, List<(string Name, string Status)> Components)? ReadBlueIdStatus(System.Text.Json.JsonElement root)
    {
        if (root.ValueKind != System.Text.Json.JsonValueKind.Object || !root.TryGetProperty("status", out var s) || s.ValueKind != System.Text.Json.JsonValueKind.String) return null;
        var components = new List<(string, string)>();
        if (root.TryGetProperty("components", out var cs) && cs.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var c in cs.EnumerateArray())
            {
                if (c.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name && c.TryGetProperty("status", out var cst)) components.Add((name, cst.GetString() ?? ""));
            }
        }
        return (s.GetString()!, components);
    }

    /// <summary>BlueID's states (contract section 2); an unknown one counts as degraded, as for products.</summary>
    public static ComponentStatus MapBlueId(string? status) => status switch
    {
        "healthy" => ComponentStatus.Operational,
        "unhealthy" => ComponentStatus.Interrupted,
        _ => ComponentStatus.Degraded,
    };

    private sealed record ServedTenant(string Id, IReadOnlyList<string> Skus);

    /// <summary>Tenants BlueID serves BlueAdmin (contract 10; 1.23: every active or trial tenant); empty when BlueID does not answer.</summary>
    private async Task<IReadOnlyList<ServedTenant>> ServedTenantsAsync(CancellationToken ct)
    {
        if (!downstream.IsConfigured(Systems.BlueId)) return [];
        var page = await downstream.SendAsync(new DownstreamRequest
        {
            System = Systems.BlueId, Method = HttpMethod.Get, Path = "/internal/v1/tenants?top=200",
            Identity = CallIdentity.App, Scope = "internal.tenants.read", Timeout = TimeSpan.FromSeconds(3),
        }, ct);
        if (!page.IsOk) return [];
        var data = page.Value!.Data;
        if (data.ValueKind != System.Text.Json.JsonValueKind.Object || !data.TryGetProperty("items", out var items) || items.ValueKind != System.Text.Json.JsonValueKind.Array) return [];
        return items.EnumerateArray()
            .Where(t => t.TryGetProperty("id", out _))
            .Select(t => new ServedTenant(t.GetProperty("id").GetString()!,
                t.TryGetProperty("subscriptions", out var subs) && subs.ValueKind == System.Text.Json.JsonValueKind.Array
                    ? subs.EnumerateArray().Select(s => s.TryGetProperty("sku", out var k) ? k.GetString() ?? "" : "").ToList()
                    : []))
            .ToList();
    }

    public static ComponentStatus Map(string? status) => status switch
    {
        "OPERATIONAL" => ComponentStatus.Operational,
        "INTERRUPTED" => ComponentStatus.Interrupted,
        _ => ComponentStatus.Degraded,
    };

    private async Task AutoIncidentAsync(string service, DateTimeOffset now, CancellationToken ct)
    {
        var n = settings.AutoIncidentAfter;
        var rounds = await db.ProbeResults.AsNoTracking().Where(r => r.Service == service && r.Component == Reachability)
            .OrderByDescending(r => r.CheckedAt).Take(n).ToListAsync(ct);
        if (rounds.Count < n) return;
        var roundTimes = rounds.Select(r => r.CheckedAt).ToList();
        var components = await db.ProbeResults.AsNoTracking().Where(r => r.Service == service && roundTimes.Contains(r.CheckedAt)).ToListAsync(ct);
        bool Down(DateTimeOffset at) => components.Any(c => c.CheckedAt == at && c.Status == ComponentStatus.Interrupted);
        var allDown = roundTimes.All(Down);
        var allUp = roundTimes.All(at => components.Where(c => c.CheckedAt == at).All(c => c.Status == ComponentStatus.Operational));
        var open = await db.Incidents.FirstOrDefaultAsync(i => i.Service == service && i.AutoDetected && i.DeletedAt == null
            && i.Status != IncidentStatus.Resolved && i.Status != IncidentStatus.PostIncidentReport && i.Status != IncidentStatus.FalsePositive, ct);
        var args = new Dictionary<string, string> { ["service"] = service == ServiceKeys.Id ? text.Get(null, "systems.ID") : products.Find(service)?.Name ?? service };
        if (allDown && open is null)
        {
            var incident = new Incident
            {
                Service = service, AutoDetected = true, Classification = IncidentClassification.Incident, Status = IncidentStatus.ServiceInterrupted,
                StartAt = rounds.Min(r => r.CheckedAt), Title = IncidentNotices.Localized(text, "health.auto.title", args), Impact = IncidentNotices.Localized(text, "health.auto.impact", args),
                Updates = [new IncidentUpdate { At = now, Status = IncidentStatus.ServiceInterrupted, Text = IncidentNotices.Localized(text, "health.auto.opened", args) }],
            };
            db.Incidents.Add(incident);
            await db.SaveChangesAsync(ct);
            await IncidentNotices.NotifyAsync(db, email, text, publicUrl.Value, incident, now, ct);
        }
        else if (allUp && open is not null)
        {
            open.Status = IncidentStatus.Resolved;
            open.EndAt = now;
            open.UpdatedAt = now;
            open.Updates = [.. open.Updates, new IncidentUpdate { At = now, Status = IncidentStatus.Resolved, Text = IncidentNotices.Localized(text, "health.auto.resolved", args) }];
            await db.SaveChangesAsync(ct);
            await IncidentNotices.NotifyAsync(db, email, text, publicUrl.Value, open, now, ct);
        }
    }
}

/// <summary>Incident emails that could not be sent, and daily/weekly message-center digests (spec 6.8).</summary>
public sealed class DigestJob(IBlueAdminDb db, IOrgMailer email, IEmailSender platformEmail, ITextResources text, IPublicUrl publicUrl, IClock clock)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var sent = await IncidentNotices.RetryAsync(db, platformEmail, text, publicUrl.Value, clock.UtcNow, ct);
        await using var turn = await db.TryLockAsync("digest-emails", ct);
        if (turn is null) return sent;
        return sent + await Digests.SendNoticesAsync(db, email, text, publicUrl.Value, clock.UtcNow, ct) + await Digests.SendDueAsync(db, email, text, publicUrl.Value, clock.UtcNow, ct);
    }
}

/// <summary>The bell on the admins' devices (docs/11 M-021). Looks up to ten seconds back, so rows still being committed are not skipped.</summary>
public sealed class PushJob(IBlueAdminDb db, IPushSender push, ITextResources text, IClock clock)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        await using var turn = await db.TryLockAsync("push-notifications", ct);
        return turn is null ? 0 : await BlueAdmin.Application.Features.Home.PushNotifications.SendDueAsync(db, push, text, clock.UtcNow.AddSeconds(-10), ct);
    }
}

/// <summary>
/// Billing reminders (A-047), once a day: subscriptions of every tenant from BlueID's <c>/internal/v1/tenants</c> (contract 10, app token
/// <c>internal.tenants.read</c>), and an email to the tenant's billing recipients before one ends.
/// </summary>
public sealed class BillingReminderJob(IBlueAdminDb db, IDownstream downstream, IOrgMailer email, ITextResources text, IPublicUrl publicUrl, IClock clock)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        if (!email.Enabled || !downstream.IsConfigured(Systems.BlueId)) return 0;
        await using var turn = await db.TryLockAsync("billing-reminders", ct);
        if (turn is null) return 0;
        var tenants = new List<BlueAdmin.Application.Features.Billing.TenantSubscriptions>();
        string? cursor = null;
        do
        {
            var page = await downstream.SendAsync(new DownstreamRequest
            {
                System = Systems.BlueId, Method = HttpMethod.Get, Path = "/internal/v1/tenants?top=200" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)),
                Identity = CallIdentity.App, Scope = "internal.tenants.read",
            }, ct);
            if (!page.IsOk) return 0;
            var data = page.Value!.Data;
            if (data.ValueKind != System.Text.Json.JsonValueKind.Object || !data.TryGetProperty("items", out var items) || items.ValueKind != System.Text.Json.JsonValueKind.Array) break;
            foreach (var t in items.EnumerateArray())
            {
                if (!t.TryGetProperty("id", out var id) || id.GetString() is not { } tid) continue;
                var subs = t.TryGetProperty("subscriptions", out var s) && s.ValueKind == System.Text.Json.JsonValueKind.Array
                    ? s.EnumerateArray().Select(x => new BlueAdmin.Application.Features.Billing.TenantSubscription(
                        x.TryGetProperty("sku", out var k) ? k.GetString() ?? "" : "",
                        x.TryGetProperty("seats", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.Number ? n.GetInt32() : 0,
                        x.TryGetProperty("validTo", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String && v.TryGetDateTimeOffset(out var end) ? end : null,
                        x.TryGetProperty("trial", out var tr) && tr.ValueKind == System.Text.Json.JsonValueKind.True)).ToList()
                    : [];
                tenants.Add(new(tid, subs));
            }
            cursor = data.TryGetProperty("nextCursor", out var nc) && nc.ValueKind == System.Text.Json.JsonValueKind.String ? nc.GetString() : null;
        }
        while (cursor is not null);
        return await BlueAdmin.Application.Features.Billing.BillingReminders.SendDueAsync(db, email, text, publicUrl.Value, clock.UtcNow, tenants, ct);
    }
}
