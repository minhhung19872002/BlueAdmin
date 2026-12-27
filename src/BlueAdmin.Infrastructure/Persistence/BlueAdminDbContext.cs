using Microsoft.EntityFrameworkCore.Storage;
using System.Text.Json;
using BlueAdmin.Domain.Audit;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Health;
using BlueAdmin.Domain.Messages;
using BlueAdmin.Domain.Prefs;
using BlueAdmin.Domain.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlueAdmin.Infrastructure.Persistence;

/// <summary>BlueAdmin's own data only (spec section 5). No users, groups, licenses, domains, mailboxes.</summary>
public sealed class BlueAdminDbContext(DbContextOptions<BlueAdminDbContext> options) : DbContext(options), BlueAdmin.Application.Abstractions.IBlueAdminDb
{
    public DbSet<Incident> Incidents => Set<Incident>();
    public DbSet<ProbeResult> ProbeResults => Set<ProbeResult>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostRead> PostReads => Set<PostRead>();
    public DbSet<DigestPrefs> DigestPrefs => Set<DigestPrefs>();
    public DbSet<OrgMessage> OrgMessages => Set<OrgMessage>();
    public DbSet<OrgMessageReceipt> OrgMessageReceipts => Set<OrgMessageReceipt>();
    public DbSet<OrgMessageReader> OrgMessageReaders => Set<OrgMessageReader>();
    public DbSet<SupportRequest> SupportRequests => Set<SupportRequest>();
    public DbSet<SupportMessage> SupportMessages => Set<SupportMessage>();
    public DbSet<SupportAttachmentBlob> SupportAttachmentBlobs => Set<SupportAttachmentBlob>();
    public DbSet<AdminFeedback> AdminFeedback => Set<AdminFeedback>();
    public DbSet<UserPrefs> UserPrefs => Set<UserPrefs>();
    public DbSet<OrgPrefs> OrgPrefs => Set<OrgPrefs>();
    public DbSet<BlueAdmin.Domain.Reports.AdoptionSnapshot> AdoptionSnapshots => Set<BlueAdmin.Domain.Reports.AdoptionSnapshot>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<AdminAction> AdminActions => Set<AdminAction>();
    public DbSet<BlueAdmin.Domain.Operations.Operation> Operations => Set<BlueAdmin.Domain.Operations.Operation>();

    public async Task<long> NextSupportNumberAsync(CancellationToken ct)
    {
        var conn = Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await Database.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT nextval('support.request_number')";
        cmd.Transaction = Database.CurrentTransaction?.GetDbTransaction();
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<IAsyncDisposable?> TryLockAsync(string name, CancellationToken ct)
    {
        // A PostgreSQL session lock: the connection stays open until the lock is given back.
        await Database.OpenConnectionAsync(ct);
        var held = false;
        try
        {
            held = await AdvisoryAsync("SELECT pg_try_advisory_lock(hashtextextended(@name, 0))", name, ct);
        }
        finally
        {
            if (!held) await Database.CloseConnectionAsync();
        }
        return held ? new HeldLock(this, name) : null;
    }

    public async Task<OrgPrefs> ChangeOrgPrefsAsync(string tenantId, string by, Action<OrgPrefs> change, CancellationToken ct)
    {
        ChangeTracker.Clear();
        if (!await OrgPrefs.AnyAsync(o => o.TenantId == tenantId, ct))
        {
            OrgPrefs.Add(new OrgPrefs { TenantId = tenantId, CreatedBy = by });
            try
            {
                await SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsConflict(ex))
            {
                // Another first save made it a moment ago.
            }
        }
        return await Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            ChangeTracker.Clear();
            await using var tx = await Database.BeginTransactionAsync(ct);
            // The row lock makes the next change wait and read this one.
            var row = (await OrgPrefs.FromSql($"SELECT * FROM prefs.org_prefs WHERE tenant_id = {tenantId} FOR UPDATE").ToListAsync(ct)).Single();
            change(row);
            await SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return row;
        });
    }

    public bool IsConflict(Exception ex) => IsConflictError(ex);

    public static bool IsConflictError(Exception ex) => ex is DbUpdateConcurrencyException
        || ex is DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation } };

    public void Forget() => ChangeTracker.Clear();

    private async Task<bool> AdvisoryAsync(string sql, string name, CancellationToken ct)
    {
        await using var cmd = Database.GetDbConnection().CreateCommand();
        cmd.CommandText = sql;
        var p = cmd.CreateParameter();
        p.ParameterName = "name";
        p.Value = name;
        cmd.Parameters.Add(p);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    private sealed class HeldLock(BlueAdminDbContext db, string name) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            // A connection that broke took the lock with it.
            if (db.Database.GetDbConnection().State == System.Data.ConnectionState.Open)
                await db.AdvisoryAsync("SELECT pg_advisory_unlock(hashtextextended(@name, 0))", name, CancellationToken.None);
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>PostgreSQL's row version: saving a row someone else saved since it was read is refused, not written over theirs.</summary>
    private static void RowVersion<T>(EntityTypeBuilder<T> e) where T : class => e.Property<uint>("RowVersion").HasColumnName("xmin").IsRowVersion();

    /// <summary>PostgreSQL takes instants in UTC only; an offset is the caller's way of writing one.</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder c) => c.Properties<DateTimeOffset>().HaveConversion<InUtc>();

    private sealed class InUtc() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTimeOffset, DateTimeOffset>(v => v.ToUniversalTime(), v => v);

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Incident>(e =>
        {
            e.ToTable("incidents", "health");
            RowVersion(e);
            e.Property(x => x.Service).HasMaxLength(16);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.Classification).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Origin).HasConversion<string>().HasMaxLength(16);
            Json(e.Property(x => x.Title));
            Json(e.Property(x => x.Impact));
            Json(e.Property(x => x.AffectedTenants));
            Json(e.Property(x => x.Updates));
            e.HasIndex(x => new { x.Service, x.StartAt });
        });
        b.Entity<ProbeResult>(e =>
        {
            e.ToTable("probe_results", "health");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.Service, x.Component, x.CheckedAt });
            // The last few minutes of every service (health page, every minute) and the old ones to delete (every probe).
            e.HasIndex(x => x.CheckedAt);
        });
        b.Entity<Post>(e =>
        {
            e.ToTable("posts", "messages");
            RowVersion(e);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(32);
            Json(e.Property(x => x.Title));
            Json(e.Property(x => x.Body));
            Json(e.Property(x => x.Services));
            Json(e.Property(x => x.Tags));
            Json(e.Property(x => x.Audience));
            e.HasIndex(x => x.PublishedAt);
        });
        b.Entity<PostRead>(e =>
        {
            e.ToTable("reads", "messages");
            e.Property(x => x.FeedbackComment).HasMaxLength(1000);
            e.HasIndex(x => new { x.PostId, x.UserSub }).IsUnique();
        });
        b.Entity<DigestPrefs>(e =>
        {
            e.ToTable("digest_prefs", "messages");
            e.Property(x => x.Frequency).HasConversion<string>().HasMaxLength(16);
            Json(e.Property(x => x.Services));
            Json(e.Property(x => x.ExtraEmails));
            Json(e.Property(x => x.HealthServices));
            Json(e.Property(x => x.HealthKinds));
            Json(e.Property(x => x.WatchedIncidents));
            Json(e.Property(x => x.IncidentRetries));
            Json(e.Property(x => x.NotifiedPosts));
            e.HasIndex(x => new { x.TenantId, x.UserSub }).IsUnique();
        });
        b.Entity<OrgMessage>(e =>
        {
            e.ToTable("org_messages", "messages");
            RowVersion(e);
            Json(e.Property(x => x.Title));
            Json(e.Property(x => x.Body));
            Json(e.Property(x => x.ButtonText));
            e.Property(x => x.ButtonUrl).HasMaxLength(2048);
            Json(e.Property(x => x.Products));
            Json(e.Property(x => x.Groups));
            e.Property(x => x.State).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.Objective).HasMaxLength(24);
            e.HasIndex(x => new { x.TenantId, x.State, x.EndAt });
        });
        b.Entity<OrgMessageReceipt>(e =>
        {
            e.ToTable("org_message_receipts", "messages");
            e.Property(x => x.UserSub).HasMaxLength(128);
            e.Property(x => x.Product).HasMaxLength(16);
            e.HasIndex(x => new { x.MessageId, x.UserSub, x.Product }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.UserSub });
        });
        b.Entity<OrgMessageReader>(e =>
        {
            e.ToTable("org_message_readers", "messages");
            e.Property(x => x.Product).HasMaxLength(16);
            e.HasIndex(x => new { x.TenantId, x.Product }).IsUnique();
        });
        b.HasSequence<long>("request_number", "support");
        b.Entity<SupportRequest>(e =>
        {
            e.ToTable("requests", "support");
            RowVersion(e);
            e.Property(x => x.Severity).HasConversion<string>().HasMaxLength(1);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            Json(e.Property(x => x.Contact));
            Json(e.Property(x => x.Attachments));
            Json(e.Property(x => x.Nudges));
            Json(e.Property(x => x.Escalation));
            e.Property(x => x.EscalationReference).HasMaxLength(100);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Status });
        });
        b.Entity<SupportMessage>(e =>
        {
            e.ToTable("messages", "support");
            e.Property(x => x.AuthorSide).HasConversion<string>().HasMaxLength(16);
            Json(e.Property(x => x.Attachments));
            e.HasIndex(x => x.RequestId);
        });
        b.Entity<SupportAttachmentBlob>(e =>
        {
            e.ToTable("attachment_blobs", "support");
            e.HasIndex(x => x.RequestId);
        });
        b.Entity<UserPrefs>(e =>
        {
            e.ToTable("user_prefs", "prefs");
            Json(e.Property(x => x.HomeLayout));
            Json(e.Property(x => x.PinnedNav));
            Json(e.Property(x => x.DismissedActions));
            Json(e.Property(x => x.FavoriteSetupSteps));
            e.HasIndex(x => new { x.TenantId, x.UserSub }).IsUnique();
        });
        b.Entity<OrgPrefs>(e =>
        {
            e.ToTable("org_prefs", "prefs");
            Json(e.Property(x => x.LauncherTiles));
            Json(e.Property(x => x.ReportPrivacy));
            Json(e.Property(x => x.UserTemplates));
            Json(e.Property(x => x.UserFilters));
            Json(e.Property(x => x.OwnerlessGroups));
            Json(e.Property(x => x.NetworkLocations));
            Json(e.Property(x => x.BillingNotifications));
            Json(e.Property(x => x.NotificationSender));
            e.Property(x => x.PriorityGroupId).HasMaxLength(64);
            e.HasIndex(x => x.TenantId).IsUnique();
        });
        b.Entity<BlueAdmin.Domain.Reports.AdoptionSnapshot>(e =>
        {
            e.ToTable("adoption_snapshots", "reports");
            e.Property(x => x.Period).HasMaxLength(8);
            Json(e.Property(x => x.Categories));
            e.HasIndex(x => new { x.TenantId, x.Period, x.Day }).IsUnique();
        });
        b.Entity<PushSubscription>(e =>
        {
            e.ToTable("push_subscriptions", "prefs");
            e.Property(x => x.Endpoint).HasMaxLength(1000);
            e.Property(x => x.P256dh).HasMaxLength(100);
            e.Property(x => x.Auth).HasMaxLength(40);
            e.Property(x => x.ServerKey).HasMaxLength(100);
            e.HasIndex(x => x.Endpoint).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.UserSub });
        });
        b.Entity<AdminFeedback>(e =>
        {
            e.ToTable("admin_feedback", "support");
            e.Property(x => x.Text).HasMaxLength(2000);
            e.Property(x => x.Page).HasMaxLength(300);
            e.Property(x => x.ContactName).HasMaxLength(200);
            e.Property(x => x.ContactEmail).HasMaxLength(320);
            e.HasIndex(x => x.CreatedAt);
        });
        b.Entity<AdminAction>(e =>
        {
            e.ToTable("admin_actions", "audit");
            e.Property(x => x.Result).HasConversion<string>().HasMaxLength(16);
            Json(e.Property(x => x.Downstream));
            Json(e.Property(x => x.Details));
            e.HasIndex(x => new { x.Chain, x.Seq }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.CreatedAt });
            e.HasIndex(x => new { x.ActorSub, x.CreatedAt });
        });
        b.Entity<BlueAdmin.Domain.Operations.Operation>(e =>
        {
            e.ToTable("operations", "ops");
            e.Property(x => x.State).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Kind).HasMaxLength(64);
            Json(e.Property(x => x.Items));
            Json(e.Property(x => x.Parameters));
            e.Property(x => x.Fingerprint).HasMaxLength(64);
            e.Property(x => x.RunningKey).HasMaxLength(400);
            e.HasIndex(x => new { x.TenantId, x.CreatedAt });
            e.HasIndex(x => x.State);
            e.HasIndex(x => new { x.TenantId, x.RunningKey }).IsUnique().HasFilter("state IN ('Queued', 'Running')");
        });
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Stores the property as jsonb with a deep comparer (values are compared by their JSON).</summary>
    private static void Json<T>(PropertyBuilder<T> property)
    {
        property.HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, JsonOptions),
            v => JsonSerializer.Deserialize<T>(v, JsonOptions)!,
            new ValueComparer<T>(
                (a, c) => JsonSerializer.Serialize(a, JsonOptions) == JsonSerializer.Serialize(c, JsonOptions),
                v => JsonSerializer.Serialize(v, JsonOptions).GetHashCode(StringComparison.Ordinal),
                v => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(v, JsonOptions), JsonOptions)!));
    }

    Task<int> BlueAdmin.Application.Abstractions.IBlueAdminDb.SaveChangesAsync(CancellationToken ct) => SaveChangesAsync(ct);

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in ChangeTracker.Entries<Entity>())
        {
            if (entry.State == EntityState.Added && entry.Entity.CreatedAt == default) entry.Entity.CreatedAt = now;
            if (entry.State == EntityState.Modified) entry.Entity.UpdatedAt = now;
        }
        return base.SaveChangesAsync(cancellationToken);
    }
}
