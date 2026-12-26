using System.Collections.Concurrent;
using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>Keeps sent emails in memory (tests only).</summary>
public sealed class RecordingEmailSender : IEmailSender
{
    public sealed record Sent(IReadOnlyList<string> To, string Subject, string Body);

    public ConcurrentQueue<Sent> Messages { get; } = new();

    public bool Enabled => true;

    /// <summary>Emails with this text in the subject or body are not sent (the relay refuses them).</summary>
    public string? Refuses { get; set; }

    public Task<bool> SendAsync(IReadOnlyList<string> to, string subject, string body, CancellationToken ct)
    {
        if (Refuses is { } refused && (subject.Contains(refused, StringComparison.Ordinal) || body.Contains(refused, StringComparison.Ordinal))) return Task.FromResult(false);
        Messages.Enqueue(new Sent(to.ToList(), subject, body));
        return Task.FromResult(true);
    }

    public IEnumerable<Sent> To(string address) => Messages.Where(m => m.To.Contains(address, StringComparer.OrdinalIgnoreCase));
}
