using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Health;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Health;

public sealed record ComponentDto(string Key, string? Label, string Status, int? LatencyMs, DateTimeOffset CheckedAt);

public sealed record ServiceHealthDto(string Service, string? Name, string Status, int OpenIncidents, IReadOnlyList<ComponentDto> Components, DateTimeOffset? CheckedAt);

public sealed record IncidentUpdateDto(DateTimeOffset At, string Text, string Status);

public sealed record IncidentDto(Guid Id, string Service, string Title, string Status, string Classification, string Impact, DateTimeOffset StartAt,
    DateTimeOffset? EndAt, bool AutoDetected, bool IsOpen, DateTimeOffset LastUpdatedAt, IReadOnlyList<IncidentUpdateDto> Updates, IReadOnlyList<string>? AffectedTenants);

public sealed record HealthDto(IReadOnlyList<ServiceHealthDto> Services, IReadOnlyList<IncidentDto> Open, IReadOnlyList<IncidentDto> History, DateTimeOffset GeneratedAt);

public static class HealthRules
{
    public static readonly TimeSpan HistoryWindow = TimeSpan.FromDays(30);

    /// <summary>Services shown: BlueID, BlueAdmin and every configured product.</summary>
    public static IReadOnlyList<(string Key, string? Name)> Services(IProductAdmin products) =>
        [(ServiceKeys.Id, null), .. products.Products.Select(p => (p.Key, (string?)p.Name)), (ServiceKeys.Admin, null)];

    public static IQueryable<Incident> Published(IQueryable<Incident> q, DateTimeOffset now) =>
        q.Where(i => i.DeletedAt == null && (i.PublishAt == null || i.PublishAt <= now));

    public static IncidentDto ToDto(Incident i, string? locale, bool operatorView = false) => new(
        i.Id, i.Service, i.Title.Resolve(locale), i.Status.ToString(), i.Classification.ToString(), i.Impact.Resolve(locale), i.StartAt, i.EndAt,
        i.AutoDetected, i.IsOpen, i.Updates.Count > 0 ? i.Updates.Max(u => u.At) : i.StartAt,
        i.Updates.OrderByDescending(u => u.At).Select(u => new IncidentUpdateDto(u.At, u.Text.Resolve(locale), u.Status.ToString())).ToList(),
        operatorView ? i.AffectedTenants : null);

    private static int Rank(string s) => s switch { "Interrupted" => 3, "Degraded" => 2, "Advisory" => 1, _ => 0 };

    public static string Worst(IEnumerable<string> statuses) => statuses.DefaultIfEmpty("Operational").MaxBy(Rank)!;

    public static string FromIncident(Incident i) =>
        i.Classification == IncidentClassification.Advisory ? "Advisory" : i.Status == IncidentStatus.ServiceInterrupted ? "Interrupted" : "Degraded";

    /// <summary>Health of every service as one tenant sees it: incidents that apply to it, plus the latest automatic probes.</summary>
    public static async Task<HealthDto> BuildAsync(IBlueAdminDb db, IProductAdmin products, IClock clock, string? tenantId, string? locale, int probeIntervalSeconds, bool operatorView, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var since = now - HistoryWindow;
        var incidents = (await Published(db.Incidents.AsNoTracking(), now)
                .Where(i => i.EndAt == null || i.EndAt >= since || i.StartAt >= since)
                .OrderByDescending(i => i.StartAt).Take(500).ToListAsync(ct))
            .Where(i => tenantId is null || i.AppliesTo(tenantId)).ToList();
        var fresh = now - TimeSpan.FromSeconds(Math.Max(probeIntervalSeconds, 30) * 3);
        var probes = await db.ProbeResults.AsNoTracking().Where(p => p.CheckedAt >= fresh).ToListAsync(ct);
        var rows = Services(products).Select(s =>
        {
            var latest = probes.Where(p => p.Service == s.Key).GroupBy(p => p.Component).Select(g => g.MaxBy(p => p.CheckedAt)!).OrderBy(p => p.Component, StringComparer.Ordinal).ToList();
            var open = incidents.Where(i => i.Service == s.Key && i.IsOpen).ToList();
            var status = Worst(open.Select(FromIncident).Concat(latest.Select(p => p.Status == ComponentStatus.Operational ? "Operational" : p.Status.ToString())));
            return new ServiceHealthDto(s.Key, s.Name, status, open.Count,
                latest.Select(p => new ComponentDto(p.Component, p.Message, p.Status.ToString(), p.LatencyMs, p.CheckedAt)).ToList(),
                latest.Count > 0 ? latest.Max(p => p.CheckedAt) : null);
        }).ToList();
        return new HealthDto(rows,
            incidents.Where(i => i.IsOpen).Select(i => ToDto(i, locale, operatorView)).ToList(),
            incidents.Where(i => !i.IsOpen).Select(i => ToDto(i, locale, operatorView)).ToList(),
            now);
    }
}

public sealed record GetServiceHealth : IRequest<HealthDto>;

public sealed class GetServiceHealthHandler(IBlueAdminDb db, IProductAdmin products, IClock clock, ICurrentAdmin admin, IAppSettings settings)
    : IRequestHandler<GetServiceHealth, HealthDto>
{
    public Task<HealthDto> Handle(GetServiceHealth request, CancellationToken ct) =>
        HealthRules.BuildAsync(db, products, clock, admin.TenantId, admin.Locale, settings.ProbeIntervalSeconds, false, ct);
}

public sealed record GetIncident(Guid Id) : IRequest<IncidentDto>;

public sealed class GetIncidentHandler(IBlueAdminDb db, IClock clock, ICurrentAdmin admin) : IRequestHandler<GetIncident, IncidentDto>
{
    public async Task<IncidentDto> Handle(GetIncident r, CancellationToken ct)
    {
        var i = await HealthRules.Published(db.Incidents.AsNoTracking(), clock.UtcNow).FirstOrDefaultAsync(x => x.Id == r.Id, ct);
        if (i is null || !i.AppliesTo(admin.TenantId)) throw AppException.NotFound("incident_not_found");
        return HealthRules.ToDto(i, admin.Locale);
    }
}

/// <summary>Settings the features read (from BlueAdmin options).</summary>
public interface IAppSettings
{
    int ProbeIntervalSeconds { get; }

    /// <summary>Consecutive failed probes before an incident is opened automatically (and successful ones before it closes).</summary>
    int AutoIncidentAfter { get; }

    /// <summary>Re-authentication window for sensitive changes (spec 8, <c>max_age</c>).</summary>
    int SensitiveMaxAgeSeconds { get; }

    /// <summary>BlueID's platform administration page (tenants and plans stay there, spec 7).</summary>
    string? PlatformAdminUrl { get; }

    /// <summary>BlueID's tenant admin portal, listed among the specialist admin centers (spec 6.11).</summary>
    string? BlueIdAdminUrl { get; }
}

/// <summary>Emails the admins who asked for incident notices (spec 6.8) when an incident affecting their tenant opens, changes or ends.</summary>
public static class IncidentNotices
{
    public static async Task NotifyAsync(IBlueAdminDb db, IEmailSender email, ITextResources text, string publicUrl, Incident incident, CancellationToken ct)
    {
        if (!email.Enabled) return;
        var subscribers = await db.DigestPrefs.AsNoTracking().Where(p => p.IncidentEmails && p.Email != null && p.DeletedAt == null).ToListAsync(ct);
        foreach (var p in subscribers.Where(p => p.TenantId is not null && incident.AppliesTo(p.TenantId)))
        {
            var args = new Dictionary<string, string>
            {
                ["title"] = incident.Title.Resolve(p.Locale),
                ["service"] = incident.Service,
                ["status"] = text.Get(p.Locale, "health.incidentStatus." + incident.Status),
                ["impact"] = incident.Impact.Resolve(p.Locale),
                ["update"] = incident.Updates.OrderByDescending(u => u.At).FirstOrDefault()?.Text.Resolve(p.Locale) ?? "",
                ["link"] = publicUrl.TrimEnd('/') + "/health/incidents/" + incident.Id,
            };
            await email.SendAsync([p.Email!, .. p.ExtraEmails], text.Get(p.Locale, "email.incident.subject", args), text.Get(p.Locale, "email.incident.body", args), ct);
        }
    }

    public static LocalizedText Localized(ITextResources text, string key, IReadOnlyDictionary<string, string>? args = null) =>
        new(new Dictionary<string, string> { ["en"] = text.Get("en", key, args), ["vi"] = text.Get("vi", key, args) });
}
