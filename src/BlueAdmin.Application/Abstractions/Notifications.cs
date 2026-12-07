namespace BlueAdmin.Application.Abstractions;

/// <summary>Sends plain-text email (digests, incident notices, support replies). Never throws for a delivery failure: answers false.</summary>
public interface IEmailSender
{
    bool Enabled { get; }

    Task<bool> SendAsync(IReadOnlyList<string> to, string subject, string body, CancellationToken ct);
}

/// <summary>
/// Mails to the people of one organization (digests, billing reminders, shared posts): from the organization's own address through BlueMail
/// when it chose one (A-068, admin contract 9.1), else — and when BlueMail cannot — from the platform's address through <see cref="IEmailSender"/>.
/// </summary>
public interface IOrgMailer
{
    bool Enabled { get; }

    Task<bool> SendAsync(string tenantId, IReadOnlyList<string> to, string subject, string body, CancellationToken ct);
}

/// <summary>Display strings for server-written text (emails, auto-detected incidents), read from the web's translation files (one source of strings).</summary>
public interface ITextResources
{
    string Get(string? locale, string key, IReadOnlyDictionary<string, string>? args = null);
}
