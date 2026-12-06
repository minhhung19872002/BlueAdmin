using System.Net.Mail;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlueAdmin.Infrastructure.Notifications;

/// <summary>Plain-text mail through the configured relay (Mailpit in dev). Disabled when no SMTP host is set.</summary>
public sealed class SmtpEmailSender(IOptions<BlueAdminOptions> options, ILogger<SmtpEmailSender> log) : IEmailSender
{
    public bool Enabled => !string.IsNullOrWhiteSpace(options.Value.SmtpHost);

    public async Task<bool> SendAsync(IReadOnlyList<string> to, string subject, string body, CancellationToken ct)
    {
        if (!Enabled || to.Count == 0) return false;
        try
        {
            using var message = new MailMessage { From = new MailAddress(options.Value.MailFrom), Subject = subject.ReplaceLineEndings(" "), Body = body, IsBodyHtml = false };
            foreach (var address in to) message.Bcc.Add(address);
            using var client = new SmtpClient(options.Value.SmtpHost, options.Value.SmtpPort) { DeliveryMethod = SmtpDeliveryMethod.Network };
            await client.SendMailAsync(message, ct);
            return true;
        }
        catch (Exception ex) when (ex is SmtpException or FormatException or InvalidOperationException or IOException)
        {
            log.LogWarning(ex, "Email to {Count} recipients failed", to.Count);
            return false;
        }
    }
}
