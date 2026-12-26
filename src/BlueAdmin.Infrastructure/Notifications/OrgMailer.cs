using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Prefs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BlueAdmin.Infrastructure.Notifications;

/// <summary>
/// The organization's address through BlueMail (admin contract 9.1) when it chose one; the platform's relay otherwise, and also when BlueMail
/// refuses or is not there — a notification is never lost to the sender choice. The last outcome is kept for the organization profile.
/// </summary>
public sealed class OrgMailer(IBlueAdminDb db, IProductAdmin products, IEmailSender email, IClock clock, IServiceScopeFactory scopes, ILogger<OrgMailer> log) : IOrgMailer
{
    public const string MailProduct = "MAIL";
    private const int Batch = 100;

    private bool MailConfigured => products.Find(MailProduct)?.BaseUrl is not null;

    public bool Enabled => email.Enabled || MailConfigured;

    public async Task<bool> SendAsync(string tenantId, IReadOnlyList<string> to, string subject, string body, CancellationToken ct)
    {
        if (to.Count == 0) return false;
        var sender = await SenderAsync(tenantId, ct);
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
        // Only the outcome, on the sender as it is now: an admin may have saved other settings, or another address, since.
        // In a scope of its own: what the caller has loaded and not saved stays as it is.
        if (await SenderAsync(tenantId, ct) is not null)
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IBlueAdminDb>().ChangeOrgPrefsAsync(tenantId, "system", o =>
            {
                var current = o.NotificationSender;
                if (current.Address != address) return;
                o.NotificationSender = new NotificationSender { Address = address, DisplayName = current.DisplayName, LastAttemptAt = clock.UtcNow, LastOk = error is null, LastError = error };
            }, ct);
        }
        if (error is null) return true;
        log.LogWarning("BlueMail did not send a notification from the organization's address ({Error}); sending from the platform's", error);
        return await email.SendAsync(to, subject, body, ct);
    }

    private Task<NotificationSender?> SenderAsync(string tenantId, CancellationToken ct) =>
        db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == tenantId).Select(o => o.NotificationSender).FirstOrDefaultAsync(ct);

    /// <summary>Code kept when BlueMail has no endpoint for it yet.</summary>
    public const string NotProvided = "not_provided";
}
