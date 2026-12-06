using System.Collections.Concurrent;
using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>Keeps sent emails in memory (tests only).</summary>
public sealed class RecordingEmailSender : IEmailSender
{
    public sealed record Sent(IReadOnlyList<string> To, string Subject, string Body);

    public ConcurrentQueue<Sent> Messages { get; } = new();

    public bool Enabled => true;

    public Task<bool> SendAsync(IReadOnlyList<string> to, string subject, string body, CancellationToken ct)
    {
        Messages.Enqueue(new Sent(to.ToList(), subject, body));
        return Task.FromResult(true);
    }

    public IEnumerable<Sent> To(string address) => Messages.Where(m => m.To.Contains(address, StringComparer.OrdinalIgnoreCase));
}
