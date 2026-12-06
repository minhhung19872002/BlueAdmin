using BlueAdmin.Application.Abstractions;
using BlueAdmin.Domain.Audit;
using BlueAdmin.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.Infrastructure.Audit;

public interface IAdminActionLog
{
    /// <summary>Appends one row to the tenant's hash chain (D7). Uses its own database scope: the row is written even when the action failed.</summary>
    Task<AdminAction> AppendAsync(AdminAction action, CancellationToken ct);

    /// <summary>Re-computes a chain; returns the first broken sequence number, or null when intact.</summary>
    Task<long?> VerifyAsync(string? tenantId, CancellationToken ct);
}

public sealed class AdminActionLog(IServiceScopeFactory scopes, IClock clock) : IAdminActionLog
{
    public async Task<AdminAction> AppendAsync(AdminAction action, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>();
        var chain = AdminAction.ChainOf(action.TenantId);
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Serialise appends of one chain across every BlueAdmin process (D7).
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({chain}))", ct);
            var last = await db.AdminActions.AsNoTracking()
                .Where(a => a.Chain == chain)
                .OrderByDescending(a => a.Seq)
                .Select(a => new { a.Seq, a.Hash })
                .FirstOrDefaultAsync(ct);
            action.Chain = chain;
            action.Seq = (last?.Seq ?? 0) + 1;
            action.PrevHash = last?.Hash ?? "";
            var at = action.CreatedAt == default ? clock.UtcNow : action.CreatedAt;
            // PostgreSQL keeps microseconds: hash what is stored.
            action.CreatedAt = new DateTimeOffset(at.UtcTicks - (at.UtcTicks % 10), TimeSpan.Zero);
            action.CreatedBy ??= action.ActorSub;
            action.Hash = action.ComputeHash();
            db.AdminActions.Add(action);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        return action;
    }

    public async Task<long?> VerifyAsync(string? tenantId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>();
        var chain = AdminAction.ChainOf(tenantId);
        var prev = "";
        long expected = 1;
        await foreach (var row in db.AdminActions.AsNoTracking().Where(a => a.Chain == chain).OrderBy(a => a.Seq).AsAsyncEnumerable().WithCancellation(ct))
        {
            if (row.Seq != expected || row.PrevHash != prev || row.ComputeHash() != row.Hash) return row.Seq;
            prev = row.Hash;
            expected++;
        }
        return null;
    }
}
