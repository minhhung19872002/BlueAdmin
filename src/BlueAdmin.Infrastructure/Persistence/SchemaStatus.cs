using System.Data;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Infrastructure.Persistence;

/// <summary>
/// Migrations of this build against those applied to the database (docs/06 section 6): what an upgrade will apply (<see cref="Pending"/>)
/// and what a newer build applied that this one does not know (<see cref="Unknown"/> — an older image on a newer schema).
/// </summary>
public sealed record SchemaStatus(IReadOnlyList<string> Known, IReadOnlyList<string> Applied, IReadOnlyList<string> Pending, IReadOnlyList<string> Unknown)
{
    /// <summary>Migration history table (schema <c>public</c>).</summary>
    public const string HistoryTable = "__ef_migrations";

    public static async Task<SchemaStatus> ReadAsync(BlueAdminDbContext db, CancellationToken ct = default)
    {
        var known = db.Database.GetMigrations().ToList();
        // A first install has no history table yet: asking for applied migrations would log a failed query.
        var applied = await HistoryExistsAsync(db, ct)
            ? (await db.Database.GetAppliedMigrationsAsync(ct)).ToList()
            : [];
        var appliedSet = applied.ToHashSet(StringComparer.Ordinal);
        var knownSet = known.ToHashSet(StringComparer.Ordinal);
        return new SchemaStatus(
            known,
            applied,
            known.Where(m => !appliedSet.Contains(m)).ToList(),
            applied.Where(m => !knownSet.Contains(m)).ToList());
    }

    private static async Task<bool> HistoryExistsAsync(BlueAdminDbContext db, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        var opened = conn.State != ConnectionState.Open;
        if (opened) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT to_regclass('public.{HistoryTable}') IS NOT NULL";
            return await cmd.ExecuteScalarAsync(ct) is true;
        }
        finally
        {
            if (opened) await conn.CloseAsync();
        }
    }
}

/// <summary>The database was migrated by a newer build; starting this one could read or write tables it does not understand.</summary>
public sealed class SchemaNewerThanBuildException(IReadOnlyList<string> unknown)
    : InvalidOperationException(
        "The database holds migrations this build does not know: " + string.Join(", ", unknown) +
        ". Restore the backup taken before the upgrade (deploy/upgrade.sh rollback), or set BA_ALLOWNEWERSCHEMA=true " +
        "if those migrations only added tables or columns (docs/06-van-hanh.md section 6).")
{
    public IReadOnlyList<string> Unknown { get; } = unknown;
}
