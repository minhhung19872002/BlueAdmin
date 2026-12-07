using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueAdmin.Infrastructure.Notifications;

/// <summary>
/// The organization's address through BlueMail (admin contract 9.1) when it chose one; the platform's relay otherwise, and also when BlueMail
/// refuses or is not there — a notification is never lost to the sender choice. The last outcome is kept for the organization profile.
/// </summary>
public sealed class OrgMailer(IBlueAdminDb db, IProductAdmin products, IEmailSender email, IClock clock, ILogger<OrgMailer> log) : IOrgMailer
{
    public const string MailProduct = "MAIL";
    private const int Batch = 100;

    private bool MailConfigured => products.Find(MailProduct)?.BaseUrl is not null;

    public bool Enabled => email.Enabled || MailConfigured;

    public async Task<bool> SendAsync(string tenantId, IReadOnlyList<string> to, string subject, string body, CancellationToken ct)
    {
        if (to.Count == 0) return false;
        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == tenantId, ct);
        var sender = prefs?.NotificationSender;
        if (sender?.Address is not { } address || !MailConfigured) return await email.SendAsync(to, subject, body, ct);

        string? error = null;
        foreach (var chunk in to.Chunk(Batch))
        {
            var r = await products.SendNotificationMailAsync(MailProduct, tenantId, address, sender.DisplayName, chunk, subject, body, ct);
            if (r.IsOk) continue;
            // 404 without a code of the contract: BlueMail does not take notifications yet (P-MAIL-16).
            error = r.HttpStatus == 404 && r.ErrorCode is null or "not_found" ? NotProvided : r.ErrorCode ?? r.Reason ?? r.State.ToString();
            break;
        }
        sender.LastAttemptAt = clock.UtcNow;
        sender.LastOk = error is null;
        sender.LastError = error;
        db.OrgPrefs.Update(prefs!);
        await db.SaveChangesAsync(ct);
        if (error is null) return true;
        log.LogWarning("BlueMail did not send a notification from the organization's address ({Error}); sending from the platform's", error);
        return await email.SendAsync(to, subject, body, ct);
    }

    /// <summary>Code kept when BlueMail has no endpoint for it yet.</summary>
    public const string NotProvided = "not_provided";
}
