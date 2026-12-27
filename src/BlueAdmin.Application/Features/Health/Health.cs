using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Health;
using BlueAdmin.Domain.Messages;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Health;

public sealed record ComponentDto(string Key, string? Label, string Status, int? LatencyMs, DateTimeOffset CheckedAt);

public sealed record ServiceHealthDto(string Service, string? Name, string Status, int OpenIncidents, IReadOnlyList<ComponentDto> Components, DateTimeOffset? CheckedAt);

public sealed record IncidentUpdateDto(DateTimeOffset At, string Text, string Status);

public sealed record IncidentDto(Guid Id, string Service, string Title, string Status, string Classification, string? Impact, DateTimeOffset StartAt,
    DateTimeOffset? EndAt, bool AutoDetected, bool IsOpen, DateTimeOffset LastUpdatedAt, IReadOnlyList<IncidentUpdateDto>? Updates, IReadOnlyList<string>? AffectedTenants, string Origin);

public sealed record HealthDto(IReadOnlyList<ServiceHealthDto> Services, IReadOnlyList<IncidentDto> Open, IReadOnlyList<IncidentDto> History, DateTimeOffset GeneratedAt);

public static class HealthRules
{
    public static readonly TimeSpan HistoryWindow = TimeSpan.FromDays(30);

    /// <summary>Services shown: BlueID, BlueAdmin and every configured product.</summary>
    public static IReadOnlyList<(string Key, string? Name)> Services(IProductAdmin products) =>
        [(ServiceKeys.Id, null), .. products.Products.Select(p => (p.Key, (string?)p.Name)), (ServiceKeys.Admin, null)];

    public static IQueryable<Incident> Published(IQueryable<Incident> q, DateTimeOffset now) =>
        q.Where(i => i.DeletedAt == null && (i.PublishAt == null || i.PublishAt <= now));

    /// <summary><paramref name="row"/>: a row of a list, without the impact and the updates (each up to 4,000 characters): only the opened incident shows them.</summary>
    public static IncidentDto ToDto(Incident i, string? locale, bool operatorView = false, bool row = false) => new(
        i.Id, i.Service, i.Title.Resolve(locale), i.Status.ToString(), i.Classification.ToString(), row ? null : i.Impact.Resolve(locale), i.StartAt, i.EndAt,
        i.AutoDetected, i.IsOpen, i.Updates.Count > 0 ? i.Updates.Max(u => u.At) : i.StartAt,
        row ? null : i.Updates.OrderByDescending(u => u.At).Select(u => new IncidentUpdateDto(u.At, u.Text.Resolve(locale), u.Status.ToString())).ToList(),
        operatorView ? i.AffectedTenants : null, i.Origin.ToString());

    private static int Rank(string s) => s switch { "Interrupted" => 3, "Degraded" => 2, "Advisory" => 1, _ => 0 };

    public static string Worst(IEnumerable<string> statuses) => statuses.DefaultIfEmpty("Operational").MaxBy(Rank)!;

    public static string FromIncident(Incident i) =>
        i.Classification == IncidentClassification.Advisory ? "Advisory" : i.Status == IncidentStatus.ServiceInterrupted ? "Interrupted" : "Degraded";

    /// <summary>Health of every service as one tenant sees it: incidents that apply to it, plus the latest automatic probes.</summary>
    public static async Task<HealthDto> BuildAsync(IBlueAdminDb db, IProductAdmin products, IClock clock, string? tenantId, string? locale, int probeIntervalSeconds, bool operatorView, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var since = now - HistoryWindow;
        var recent = Published(db.Incidents.AsNoTracking(), now).Where(i => i.EndAt == null || i.EndAt >= since || i.StartAt >= since);
        if (tenantId is not null)
        {
            // As Incident.AppliesTo.
            var tenant = JsonSerializer.Serialize(new[] { tenantId });
            recent = recent.Where(i => i.AffectedTenants == null || EF.Functions.JsonContains(i.AffectedTenants, tenant));
        }
        var incidents = await recent.OrderByDescending(i => i.StartAt).ToListAsync(ct);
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
            incidents.Where(i => i.IsOpen).Select(i => ToDto(i, locale, operatorView, true)).ToList(),
            incidents.Where(i => !i.IsOpen).Select(i => ToDto(i, locale, operatorView, true)).ToList(),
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

/// <summary>Follow or stop following one incident (docs/11 M-280, "Manage notifications" on the incident page): an email at every update.</summary>
public sealed record WatchIncident(Guid Id, bool Watch) : IRequest<Messages.DigestPrefsDto>, IRetryOnConflict
{
    public const int MaxWatched = 50;
}

public sealed class WatchIncidentHandler(IBlueAdminDb db, IClock clock, ICurrentAdmin admin, IActionRecorder recorder, ISender mediator)
    : IRequestHandler<WatchIncident, Messages.DigestPrefsDto>
{
    public async Task<Messages.DigestPrefsDto> Handle(WatchIncident r, CancellationToken ct)
    {
        var i = await HealthRules.Published(db.Incidents.AsNoTracking(), clock.UtcNow).FirstOrDefaultAsync(x => x.Id == r.Id, ct);
        if (i is null || !i.AppliesTo(admin.TenantId)) throw AppException.NotFound("incident_not_found");
        if (r.Watch && string.IsNullOrEmpty(admin.Email)) throw AppException.Invalid("no_email_address", null);
        var p = await db.DigestPrefs.FirstOrDefaultAsync(x => x.UserSub == admin.Sub && x.TenantId == admin.TenantId, ct);
        if (p is null)
        {
            p = new DigestPrefs { UserSub = admin.Sub, TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.DigestPrefs.Add(p);
        }
        var watched = p.WatchedIncidents.Where(x => x != r.Id).ToList();
        if (r.Watch)
        {
            if (watched.Count >= WatchIncident.MaxWatched) throw AppException.Invalid("too_many_watched", null);
            watched.Add(r.Id);
        }
        p.WatchedIncidents = watched;
        p.Email = admin.Email;
        p.Locale = admin.Locale;
        p.TimeZone = admin.TimeZone;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync(r.Watch ? "health.incident.watch" : "health.incident.unwatch", "incident", r.Id.ToString("D"), i.Title.Resolve("en"), true, ct: ct);
        return await mediator.Send(new Messages.GetDigestPrefs(), ct);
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

    /// <summary>Where people sign in: BlueID's own address, which leads to its sign-in page.</summary>
    string SignInUrl { get; }
}

/// <summary>Emails the admins who asked for incident notices (spec 6.8) when an incident affecting their tenant opens, changes or ends.</summary>
public static class IncidentNotices
{
    /// <summary>How long an email that cannot be sent is tried again (as for digests).</summary>
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(2);

    public static async Task NotifyAsync(IBlueAdminDb db, IEmailSender email, ITextResources text, string publicUrl, Incident incident, DateTimeOffset now, CancellationToken ct)
    {
        if (!email.Enabled) return;
        var prefs = await db.DigestPrefs.Where(p => p.Email != null && p.DeletedAt == null).ToListAsync(ct);
        foreach (var p in prefs.Where(p => Wants(p, incident)))
        {
            var sent = await SendAsync(email, text, publicUrl, p, incident, ct);
            // One that goes out also tells what an earlier failed one would have.
            var others = p.IncidentRetries.Where(x => x.IncidentId != incident.Id).ToList();
            if (sent && others.Count == p.IncidentRetries.Count) continue;
            p.IncidentRetries = sent ? others : [.. others, new IncidentRetry(incident.Id, now)];
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Sends what waits (Hangfire job, every 15 minutes): scheduled incidents that became visible, and for two days what the relay refused.
    /// The incident as it is now, to those who still want it; one process at a time, so nobody gets it twice.
    /// </summary>
    public static async Task<int> RetryAsync(IBlueAdminDb db, IEmailSender email, ITextResources text, string publicUrl, DateTimeOffset now, CancellationToken ct)
    {
        if (!email.Enabled) return 0;
        await using var turn = await db.TryLockAsync("incident-emails", ct);
        if (turn is null) return 0;
        await QueueDueAsync(db, now, ct);
        var sent = 0;
        var waiting = (await db.DigestPrefs.Where(p => p.Email != null && p.DeletedAt == null).ToListAsync(ct)).Where(p => p.IncidentRetries.Count > 0).ToList();
        var ids = waiting.SelectMany(p => p.IncidentRetries).Select(x => x.IncidentId).Distinct().ToList();
        if (ids.Count == 0) return 0;
        var incidents = await HealthRules.Published(db.Incidents.AsNoTracking(), now).Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        foreach (var p in waiting)
        {
            foreach (var retry in p.IncidentRetries)
            {
                if (now - retry.Since < GiveUpAfter && incidents.TryGetValue(retry.IncidentId, out var incident) && Wants(p, incident))
                {
                    if (!await SendAsync(email, text, publicUrl, p, incident, ct)) continue;
                    sent++;
                }
                // Email by email: a run that stops halfway does not send the same ones again.
                p.IncidentRetries = p.IncidentRetries.Where(x => x != retry).ToList();
                await db.SaveChangesAsync(ct);
            }
        }
        return sent;
    }

    /// <summary>Scheduled incidents that became visible: their emails join the ones to send, saved together with "no longer pending", so a crash neither loses nor repeats them.</summary>
    private static async Task QueueDueAsync(IBlueAdminDb db, DateTimeOffset now, CancellationToken ct)
    {
        var due = await HealthRules.Published(db.Incidents, now).Where(i => i.NoticePending).OrderBy(i => i.PublishAt).ToListAsync(ct);
        if (due.Count == 0) return;
        var prefs = await db.DigestPrefs.Where(p => p.Email != null && p.DeletedAt == null).ToListAsync(ct);
        foreach (var incident in due)
        {
            incident.NoticePending = false;
            foreach (var p in prefs.Where(p => Wants(p, incident) && p.IncidentRetries.All(x => x.IncidentId != incident.Id)))
                p.IncidentRetries = [.. p.IncidentRetries, new IncidentRetry(incident.Id, incident.PublishAt ?? now)];
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Admins who get incident emails for this service (docs/11 M-279: empty = every service), and those who follow this incident (M-280).</summary>
    private static bool Wants(DigestPrefs p, Incident incident) => !p.HealthPaused && p.TenantId is not null && incident.AppliesTo(p.TenantId)
        && ((p.IncidentEmails && (p.HealthServices.Count == 0 || p.HealthServices.Contains(incident.Service, StringComparer.Ordinal))
                && (p.HealthKinds.Count == 0 || p.HealthKinds.Contains(incident.Classification.ToString(), StringComparer.Ordinal))) || p.WatchedIncidents.Contains(incident.Id));

    private static Task<bool> SendAsync(IEmailSender email, ITextResources text, string publicUrl, DigestPrefs p, Incident incident, CancellationToken ct)
    {
        var args = new Dictionary<string, string>
        {
            ["title"] = incident.Title.Resolve(p.Locale),
            ["service"] = text.Get(p.Locale, "systems." + incident.Service),
            ["status"] = text.Get(p.Locale, "health.incidentStatus." + incident.Status),
            ["impact"] = incident.Impact.Resolve(p.Locale),
            ["update"] = incident.Updates.OrderByDescending(u => u.At).FirstOrDefault()?.Text.Resolve(p.Locale) ?? "",
            ["link"] = publicUrl.TrimEnd('/') + "/health/incidents/" + incident.Id,
        };
        return email.SendAsync([p.Email!, .. p.ExtraEmails], text.Get(p.Locale, "email.incident.subject", args), text.Get(p.Locale, "email.incident.body", args), ct);
    }

    public static LocalizedText Localized(ITextResources text, string key, IReadOnlyDictionary<string, string>? args = null) =>
        new(new Dictionary<string, string> { ["en"] = text.Get("en", key, args), ["vi"] = text.Get("vi", key, args) });
}
