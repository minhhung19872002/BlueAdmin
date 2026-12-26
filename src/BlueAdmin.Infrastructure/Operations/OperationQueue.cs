using System.Collections.Concurrent;
using System.Threading.Channels;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Domain.Operations;
using BlueAdmin.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BlueAdmin.Infrastructure.Operations;

internal sealed record QueuedWork(Guid OperationId, AdminSnapshot Admin, Func<IServiceProvider, Guid, CancellationToken, Task> Work);

/// <summary>
/// In-process queue of admin operations. Each runs in its own DI scope with <see cref="AmbientAdmin"/> set, so calls keep the
/// admin's delegated tokens and every write is still audited under that admin. Progress is in <c>ops.operations</c>.
/// </summary>
public sealed class OperationQueue : BackgroundService, IOperationQueue
{
    private readonly Channel<QueuedWork> _channel = Channel.CreateUnbounded<QueuedWork>(new UnboundedChannelOptions { SingleReader = false });
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<OperationQueue> _log;
    private const int Workers = 4;

    /// <summary>Operations this process has, waiting or running: it says so in their rows every <see cref="Beat"/>.</summary>
    private readonly ConcurrentDictionary<Guid, bool> _mine = new();

    public TimeSpan Beat { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>An operation nobody spoke for this long is interrupted: its process stopped, or could not write how it ended.</summary>
    public TimeSpan Lease { get; init; } = TimeSpan.FromMinutes(2);

    public OperationQueue(IServiceScopeFactory scopes, ILogger<OperationQueue> log)
    {
        _scopes = scopes;
        _log = log;
    }

    public void Enqueue(Guid operationId, AdminSnapshot admin, Func<IServiceProvider, Guid, CancellationToken, Task> work)
    {
        _mine[operationId] = true;
        if (!_channel.Writer.TryWrite(new QueuedWork(operationId, admin, work))) throw new InvalidOperationException("operation queue closed");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.WhenAll(Enumerable.Range(0, Workers).Select(_ => WorkAsync(stoppingToken)).Append(WatchAsync(stoppingToken)));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is stopping: waiting for work ends here. Left to the host, every restart would log a fatal failure.
        }
        finally
        {
            await TryAsync(StopMineAsync, "The operations this process leaves could not be marked as interrupted");
        }
    }

    private async Task WatchAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            await TryAsync(() => BeatAsync(stoppingToken), "The running operations could not be looked after");
            await Task.Delay(Beat, stoppingToken);
        }
    }

    private async Task TryAsync(Func<Task> run, string problem)
    {
        try
        {
            await run();
        }
        catch (Npgsql.PostgresException ex) when (ex.SqlState is "42P01" or "42703")
        {
            // First start before the migration: there is nothing to look after yet.
        }
#pragma warning disable CA1031 // The database was away: the next beat tries again.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            _log.LogWarning(ex, "{Problem}", problem);
        }
    }

    private async Task WorkAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            AmbientAdmin.Current = item.Admin;
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                await item.Work(scope.ServiceProvider, item.OperationId, stoppingToken);
                _mine.TryRemove(item.OperationId, out _);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // A failing operation must not stop the worker; the operation row records the failure.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _log.LogError(ex, "Operation {OperationId} failed", item.OperationId);
                await TryFailAsync(item.OperationId);
                _mine.TryRemove(item.OperationId, out _);
            }
            finally
            {
                AmbientAdmin.Current = null;
            }
        }
    }

    /// <summary>What made the operation fail (the database away) can stop its row from saying so; the worker must outlive that too.</summary>
    private async Task TryFailAsync(Guid id)
    {
        try
        {
            await FailAsync(id);
        }
#pragma warning disable CA1031 // As above: whatever it is, the next operation still needs a worker.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.LogError(ex, "Operation {OperationId} could not be marked as failed", id);
        }
    }

    private async Task FailAsync(Guid id)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>();
        var op = await db.Operations.FirstOrDefaultAsync(o => o.Id == id);
        if (op is null) return;
        op.State = op.Done > 0 ? OperationState.PartiallySucceeded : OperationState.Failed;
        op.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
    }

    /// <summary>Says which operations are alive, and marks the ones without a sign as interrupted (their pending items stay visible).</summary>
    private async Task BeatAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>();
        var now = DateTimeOffset.UtcNow;
        var mine = _mine.Keys.ToList();
        if (mine.Count > 0) await db.Operations.Where(o => mine.Contains(o.Id)).ExecuteUpdateAsync(s => s.SetProperty(o => o.HeartbeatAt, now), ct);
        var silent = now - Lease;
        await InterruptAsync(db.Operations.Where(o => (o.HeartbeatAt ?? o.CreatedAt) < silent), now, ct);
    }

    private async Task StopMineAsync()
    {
        var mine = _mine.Keys.ToList();
        if (mine.Count == 0) return;
        await using var scope = _scopes.CreateAsyncScope();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await InterruptAsync(scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>().Operations.Where(o => mine.Contains(o.Id)), DateTimeOffset.UtcNow, limit.Token);
    }

    private static Task<int> InterruptAsync(IQueryable<Operation> which, DateTimeOffset now, CancellationToken ct) =>
        which.Where(o => o.State == OperationState.Queued || o.State == OperationState.Running)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.State, OperationState.Interrupted).SetProperty(o => o.FinishedAt, now), ct);
}
