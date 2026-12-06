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
/// BlueID's own health endpoint waits for request B-09; until then BlueID is "up" when its discovery document (contract section 2)
/// answers within 3 s, as that request says.
/// </summary>
public sealed class HealthProbe(IBlueAdminDb db, IProductAdmin products, IDownstream downstream, IClock clock, IAppSettings settings, IEmailSender email, ITextResources text, IPublicUrl publicUrl)
{
    public const string Reachability = "_reachability";

    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        await ProbeBlueIdAsync(now, ct);
        foreach (var p in products.Products)
        {
            var sw = Stopwatch.StartNew();
            var health = await products.GetHealthAsync(p.Key, CallIdentity.App, ct);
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
        var discovery = await downstream.SendAsync(new DownstreamRequest
        {
            System = Systems.BlueId, Method = HttpMethod.Get, Path = "/.well-known/openid-configuration",
            Identity = CallIdentity.Anonymous, Timeout = TimeSpan.FromSeconds(3),
        }, ct);
        db.ProbeResults.Add(new ProbeResult
        {
            Service = ServiceKeys.Id, Component = Reachability, CheckedAt = now, LatencyMs = (int)sw.ElapsedMilliseconds,
            Status = discovery.IsOk ? ComponentStatus.Operational : ComponentStatus.Interrupted,
            Message = discovery.IsOk ? null : discovery.ErrorCode ?? discovery.Reason ?? discovery.HttpStatus?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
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
            && i.Status != IncidentStatus.Resolved && i.Status != IncidentStatus.PostIncidentReport, ct);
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
            await IncidentNotices.NotifyAsync(db, email, text, publicUrl.Value, incident, ct);
        }
        else if (allUp && open is not null)
        {
            open.Status = IncidentStatus.Resolved;
            open.EndAt = now;
            open.UpdatedAt = now;
            open.Updates = [.. open.Updates, new IncidentUpdate { At = now, Status = IncidentStatus.Resolved, Text = IncidentNotices.Localized(text, "health.auto.resolved", args) }];
            await db.SaveChangesAsync(ct);
            await IncidentNotices.NotifyAsync(db, email, text, publicUrl.Value, open, ct);
        }
    }
}

/// <summary>Daily/weekly message-center digests (spec 6.8).</summary>
public sealed class DigestJob(IBlueAdminDb db, IEmailSender email, ITextResources text, IPublicUrl publicUrl, IClock clock)
{
    public Task<int> RunAsync(CancellationToken ct) => Digests.SendDueAsync(db, email, text, publicUrl.Value, clock.UtcNow, ct);
}
