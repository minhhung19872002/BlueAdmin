namespace BlueAdmin.Application.Abstractions;

/// <summary>Sends plain-text email (digests, incident notices, support replies). Never throws for a delivery failure: answers false.</summary>
public interface IEmailSender
{
    bool Enabled { get; }

    Task<bool> SendAsync(IReadOnlyList<string> to, string subject, string body, CancellationToken ct);
}

/// <summary>Display strings for server-written text (emails, auto-detected incidents), read from the web's translation files (one source of strings).</summary>
public interface ITextResources
{
    string Get(string? locale, string key, IReadOnlyDictionary<string, string>? args = null);
}
