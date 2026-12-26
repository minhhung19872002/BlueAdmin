using System.Text.RegularExpressions;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Settings;

/// <summary>
/// "Send email notifications from your domain" (A-068): the address on a verified domain of the organization that its notification mails
/// come from, sent by BlueMail (admin contract 9.1, request P-MAIL-16). Empty = the platform's address.
/// </summary>
public sealed record NotificationSenderDto(
    string? Address,
    string? DisplayName,
    SourceDto<IReadOnlyList<string>> Domains,
    bool MailConfigured,
    DateTimeOffset? LastAttemptAt,
    bool? LastOk,
    string? LastError,
    bool CanEdit);

public sealed record GetNotificationSender : IRequest<NotificationSenderDto>;

public sealed record SetNotificationSender(string? Address, string? DisplayName) : IRequest<NotificationSenderDto>;

public static partial class NotificationSenderRules
{
    public const int NameMax = 64;

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9._+-]{0,62}[A-Za-z0-9])?$")]
    public static partial Regex LocalPart();

    public static async Task<NotificationSenderDto> DtoAsync(NotificationSender s, IBlueIdAdmin blueIdAdmin, IProductAdmin products, ICurrentAdmin admin, CancellationToken ct)
    {
        var domains = (await blueIdAdmin.ListDomainsAsync(ct)).Map(list => (IReadOnlyList<string>)list.Where(d => d.Verified).Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal).ToList());
        return new NotificationSenderDto(s.Address, s.DisplayName, SourceDto.From(Systems.BlueId, domains), products.Find("MAIL")?.BaseUrl is not null,
            s.LastAttemptAt, s.LastOk, s.LastError, admin.Has(Permission.OrgProfileWrite));
    }
}

public sealed class GetNotificationSenderHandler(IBlueAdminDb db, IBlueIdAdmin blueIdAdmin, IProductAdmin products, ICurrentAdmin admin)
    : IRequestHandler<GetNotificationSender, NotificationSenderDto>
{
    public async Task<NotificationSenderDto> Handle(GetNotificationSender r, CancellationToken ct)
    {
        var s = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.NotificationSender).FirstOrDefaultAsync(ct) ?? new NotificationSender();
        return await NotificationSenderRules.DtoAsync(s, blueIdAdmin, products, admin, ct);
    }
}

public sealed class SetNotificationSenderHandler(IBlueAdminDb db, IBlueIdAdmin blueIdAdmin, IProductAdmin products, ICurrentAdmin admin, IActionRecorder recorder)
    : IRequestHandler<SetNotificationSender, NotificationSenderDto>
{
    public async Task<NotificationSenderDto> Handle(SetNotificationSender r, CancellationToken ct)
    {
        var address = string.IsNullOrWhiteSpace(r.Address) ? null : r.Address.Trim().ToLowerInvariant();
        var name = string.IsNullOrWhiteSpace(r.DisplayName) ? null : r.DisplayName.Trim();
        if (name is { Length: > NotificationSenderRules.NameMax } || name?.Any(char.IsControl) == true) throw AppException.Invalid("field_invalid", "displayName");
        if (address is not null)
        {
            var at = address.IndexOf('@', StringComparison.Ordinal);
            if (at <= 0 || at != address.LastIndexOf('@') || !NotificationSenderRules.LocalPart().IsMatch(address[..at])) throw AppException.Invalid("field_invalid", "address");
            // Only a domain the organization proved it owns at BlueID: anything else would let it mail as someone else.
            var domains = (await blueIdAdmin.ListDomainsAsync(ct)).OrThrow();
            var domain = address[(at + 1)..];
            if (!domains.Any(d => d.Verified && string.Equals(d.Name, domain, StringComparison.OrdinalIgnoreCase))) throw AppException.Invalid("sender_domain_unverified", "address");
        }

        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        if (prefs is null)
        {
            prefs = new OrgPrefs { TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.OrgPrefs.Add(prefs);
        }
        var changed = prefs.NotificationSender.Address != address;
        prefs.NotificationSender = new NotificationSender
        {
            Address = address,
            DisplayName = address is null ? null : name,
            // A new address starts without history; the same one keeps how its last send went.
            LastAttemptAt = changed ? null : prefs.NotificationSender.LastAttemptAt,
            LastOk = changed ? null : prefs.NotificationSender.LastOk,
            LastError = changed ? null : prefs.NotificationSender.LastError,
        };
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("setting.notificationSender.update", "setting", "notificationSender", address ?? "platform", true,
            details: new Dictionary<string, string> { ["address"] = address ?? "platform" }, ct: ct);
        return await NotificationSenderRules.DtoAsync(prefs.NotificationSender, blueIdAdmin, products, admin, ct);
    }
}

/// <summary>A test notification to the signed-in admin's own address, through the same path as real ones (from the organization's address when set).</summary>
public sealed record SendTestNotification : IRequest<NotificationSenderDto>;

public sealed class SendTestNotificationHandler(IBlueAdminDb db, IBlueIdAdmin blueIdAdmin, IProductAdmin products, ICurrentAdmin admin, IOrgMailer mailer,
    ITextResources text, IActionRecorder recorder) : IRequestHandler<SendTestNotification, NotificationSenderDto>
{
    public async Task<NotificationSenderDto> Handle(SendTestNotification r, CancellationToken ct)
    {
        var to = admin.Email ?? admin.UserPrincipalName;
        if (string.IsNullOrWhiteSpace(to) || !Messages.EmailRules.IsValid(to)) throw AppException.Invalid("email_missing", "email");
        if (!mailer.Enabled) throw new AppException(503, "email_not_configured");
        var sent = await mailer.SendAsync(admin.TenantId, [to], text.Get(admin.Locale, "email.senderTest.subject"), text.Get(admin.Locale, "email.senderTest.body"), ct);
        var s = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.NotificationSender).FirstOrDefaultAsync(ct) ?? new NotificationSender();
        await recorder.RecordAsync("setting.notificationSender.test", "setting", "notificationSender", s.Address ?? "platform", sent, sent ? null : "email_failed", ct: ct);
        if (!sent) throw new AppException(502, "email_failed");
        return await NotificationSenderRules.DtoAsync(s, blueIdAdmin, products, admin, ct);
    }
}
