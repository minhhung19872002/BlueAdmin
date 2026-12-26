using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Billing;

/// <summary>Billing notifications (A-047): who gets billing emails, and the reminder before a subscription ends.</summary>
public sealed record BillingNotificationsDto(IReadOnlyList<string> Recipients, bool ExpiryReminders, int DaysBefore, string? Locale, bool EmailEnabled);

public sealed record GetBillingNotifications : IRequest<BillingNotificationsDto>;

public sealed record SaveBillingNotifications(IReadOnlyList<string>? Recipients, bool ExpiryReminders, int DaysBefore, string? Locale) : IRequest<BillingNotificationsDto>;

public static class BillingNotificationRules
{
    public const int MaxRecipients = 10;
    public static readonly int[] Days = [7, 14, 30];
    public static readonly string[] Locales = ["vi", "en"];

    public static BillingNotificationsDto Dto(BillingNotifications n, bool emailEnabled) => new(n.Recipients, n.ExpiryReminders, n.DaysBefore, n.Locale, emailEnabled);
}

public sealed class GetBillingNotificationsHandler(IBlueAdminDb db, ICurrentAdmin admin, IEmailSender email) : IRequestHandler<GetBillingNotifications, BillingNotificationsDto>
{
    public async Task<BillingNotificationsDto> Handle(GetBillingNotifications r, CancellationToken ct)
    {
        var prefs = await db.OrgPrefs.AsNoTracking().FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        return BillingNotificationRules.Dto(prefs?.BillingNotifications ?? new BillingNotifications(), email.Enabled);
    }
}

public sealed class SaveBillingNotificationsHandler(IBlueAdminDb db, ICurrentAdmin admin, IEmailSender email, IActionRecorder recorder)
    : IRequestHandler<SaveBillingNotifications, BillingNotificationsDto>
{
    public async Task<BillingNotificationsDto> Handle(SaveBillingNotifications r, CancellationToken ct)
    {
        var recipients = (r.Recipients ?? []).Select(e => e.Trim()).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (recipients.Count > BillingNotificationRules.MaxRecipients || recipients.Any(e => !EmailRules.IsValid(e))) throw AppException.Invalid("emails_invalid", "recipients");
        if (!BillingNotificationRules.Days.Contains(r.DaysBefore)) throw AppException.Invalid("field_invalid", "daysBefore");
        if (r.Locale is not null && !BillingNotificationRules.Locales.Contains(r.Locale, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "locale");

        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        if (prefs is null)
        {
            prefs = new OrgPrefs { TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.OrgPrefs.Add(prefs);
        }
        // A new instance so EF sees the JSON column change; reminders already sent stay sent.
        prefs.BillingNotifications = new BillingNotifications
        {
            Recipients = recipients, ExpiryReminders = r.ExpiryReminders, DaysBefore = r.DaysBefore, Locale = r.Locale, Sent = prefs.BillingNotifications.Sent,
        };
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("billing.notifications.update", "billingNotifications", admin.TenantId, null, true,
            details: new Dictionary<string, string>
            {
                ["recipients"] = recipients.Count.ToString(CultureInfo.InvariantCulture),
                ["expiryReminders"] = r.ExpiryReminders ? "true" : "false",
                ["daysBefore"] = r.DaysBefore.ToString(CultureInfo.InvariantCulture),
            }, ct: ct);
        return BillingNotificationRules.Dto(prefs.BillingNotifications, email.Enabled);
    }
}

/// <summary>One subscription of a tenant as BlueID's <c>/internal/v1/tenants</c> lists it (contract 10).</summary>
public sealed record TenantSubscription(string Sku, int Seats, DateTimeOffset? ValidTo, bool Trial);

public sealed record TenantSubscriptions(string TenantId, IReadOnlyList<TenantSubscription> Subscriptions);

/// <summary>Sends the reminder before a subscription ends, once per subscription period, to the tenant's billing recipients.</summary>
public static class BillingReminders
{
    public static async Task<int> SendDueAsync(IBlueAdminDb db, IOrgMailer email, ITextResources text, string publicUrl, DateTimeOffset now,
        IReadOnlyList<TenantSubscriptions> tenants, CancellationToken ct)
    {
        if (!email.Enabled || tenants.Count == 0) return 0;
        var ids = tenants.Select(t => t.TenantId).ToList();
        var prefs = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId != null && ids.Contains(o.TenantId)).ToListAsync(ct);
        var sent = 0;
        foreach (var p in prefs)
        {
            var n = p.BillingNotifications;
            if (!n.ExpiryReminders || n.Recipients.Count == 0) continue;
            var subs = tenants.First(t => t.TenantId == p.TenantId).Subscriptions;
            var marks = n.Sent.ToList();
            foreach (var s in subs.Where(s => s.ValidTo is { } end && end > now && end <= now.AddDays(n.DaysBefore)))
            {
                var mark = s.Sku + "|" + s.ValidTo!.Value.ToString("O", CultureInfo.InvariantCulture);
                if (marks.Contains(mark, StringComparer.Ordinal)) continue;
                var args = new Dictionary<string, string>
                {
                    ["sku"] = s.Sku,
                    ["seats"] = s.Seats.ToString(CultureInfo.InvariantCulture),
                    ["date"] = s.ValidTo.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["days"] = Math.Max(1, (int)Math.Ceiling((s.ValidTo.Value - now).TotalDays)).ToString(CultureInfo.InvariantCulture),
                    ["url"] = publicUrl.TrimEnd('/') + "/billing/licenses",
                };
                var kind = s.Trial ? "trial" : "renewal";
                if (await email.SendAsync(p.TenantId!, n.Recipients, text.Get(n.Locale, $"email.billing.{kind}.subject", args), text.Get(n.Locale, $"email.billing.{kind}.body", args), ct))
                {
                    marks.Add(mark);
                    sent++;
                    await RememberAsync(db, p.TenantId!, mark, now, ct);
                }
            }
        }
        return sent;
    }

    /// <summary>
    /// Email by email, so a run that breaks off sends none again; on the settings as they are now, which an admin may have saved since.
    /// Keeps only marks of periods not yet over, so the list stays short.
    /// </summary>
    private static async Task RememberAsync(IBlueAdminDb db, string tenantId, string mark, DateTimeOffset now, CancellationToken ct)
    {
        var n = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == tenantId).Select(o => o.BillingNotifications).FirstAsync(ct);
        n.Sent = n.Sent.Append(mark).Where(m => DateTimeOffset.TryParse(m[(m.IndexOf('|', StringComparison.Ordinal) + 1)..], CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) && end > now).ToList();
        await db.OrgPrefs.Where(o => o.TenantId == tenantId).ExecuteUpdateAsync(s => s.SetProperty(o => o.BillingNotifications, n), ct);
    }
}
