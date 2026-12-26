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

    public OperationQueue(IServiceScopeFactory scopes, ILogger<OperationQueue> log)
    {
        _scopes = scopes;
        _log = log;
    }

    public void Enqueue(Guid operationId, AdminSnapshot admin, Func<IServiceProvider, Guid, CancellationToken, Task> work)
    {
        if (!_channel.Writer.TryWrite(new QueuedWork(operationId, admin, work))) throw new InvalidOperationException("operation queue closed");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await MarkInterruptedAsync(stoppingToken);
            await Task.WhenAll(Enumerable.Range(0, Workers).Select(_ => WorkAsync(stoppingToken)));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is stopping: waiting for work ends here. Left to the host, every restart would log a fatal failure.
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

    /// <summary>Operations left running by a previous process are marked interrupted (their pending items stay visible).</summary>
    private async Task MarkInterruptedAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>();
            await db.Operations.Where(o => o.State == OperationState.Queued || o.State == OperationState.Running)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.State, OperationState.Interrupted).SetProperty(o => o.FinishedAt, DateTimeOffset.UtcNow), ct);
        }
        catch (Npgsql.PostgresException ex) when (ex.SqlState == "42P01")
        {
            // Table not created yet (first start before migration): nothing to mark.
        }
    }
}
