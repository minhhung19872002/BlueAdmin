using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Groups;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Domain.Audit;
using BlueAdmin.Domain.Prefs;
using BlueAdmin.Infrastructure.Audit;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueAdmin.Infrastructure.Jobs;

/// <summary>
/// Weekly emails about groups nobody owns (docs/11 M-133, D25), once a day: each such group of an organization that turned them on gets one
/// a week, until it has an owner or the chosen number of weeks is over. Nobody is signed in, so groups are read with BlueAdmin's app token
/// for the tenant (<c>directory.read.all</c>, contract 3.5), which sees private groups too.
/// </summary>
public sealed partial class OwnerlessReminderJob(IBlueAdminDb db, IDownstream downstream, IOrgMailer mailer, ITextResources text, IAdminActionLog audit, IClock clock,
    ILogger<OwnerlessReminderJob> logger)
{
    /// <summary>Most groups of one organization looked through in a run.</summary>
    public const int MaxGroups = 5000;

    /// <summary>A little under a week: the job runs at about the same time every day.</summary>
    private static readonly TimeSpan Week = TimeSpan.FromHours((7 * 24) - 12);

    public Task<int> RunAsync(CancellationToken ct) => RunAsync(clock.UtcNow, ct);

    public async Task<int> RunAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!mailer.Enabled || !downstream.IsConfigured(Systems.BlueId)) return 0;
        await using var turn = await db.TryLockAsync("ownerless-reminders", ct);
        if (turn is null) return 0;
        var all = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId != null).Select(o => new { o.TenantId, o.OwnerlessGroups }).ToListAsync(ct);
        var sent = 0;
        foreach (var org in all.Where(o => o.OwnerlessGroups.Weeks > 0))
        {
            try
            {
                sent += await RemindAsync(org.TenantId!, org.OwnerlessGroups, now, ct);
            }
#pragma warning disable CA1031 // One organization's trouble must not keep the others from their emails; the next run tries it again.
            catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogFailed(ex, org.TenantId!);
            }
        }
        return sent;
    }

    private async Task<int> RemindAsync(string tenant, OwnerlessGroupPolicy policy, DateTimeOffset now, CancellationToken ct)
    {
        var groups = new List<DirectoryGroup>();
        string? cursor = null;
        do
        {
            var page = (await Get(tenant, "/groups?top=200" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)), ct)).As<Page<DirectoryGroup>>();
            if (!page.IsOk)
            {
                LogUnreadable(tenant, page.ErrorCode ?? page.State.ToString());
                return 0;
            }
            groups.AddRange(page.Value!.Items);
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && groups.Count < MaxGroups);

        // Groups that are gone start over if they ever come back; past the cap nothing is known, so nothing is forgotten.
        if (cursor is null)
        {
            var known = groups.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var id in policy.Reminders.Keys.Where(id => !known.Contains(id))) await RememberAsync(tenant, id, null, ct);
        }

        var emailed = 0;
        foreach (var g in groups)
        {
            var before = policy.Reminders.GetValueOrDefault(g.Id);
            var due = before is null || (before.Sent < policy.Weeks && now - before.LastAt >= Week);
            var owners = (await Get(tenant, "/groups/" + Uri.EscapeDataString(g.Id) + "/owners", ct)).As<Page<GroupMember>>();
            if (!owners.IsOk) continue;
            if (owners.Value!.Items.Count > 0)
            {
                if (before is not null) await RememberAsync(tenant, g.Id, null, ct);
                continue;
            }
            if (!due) continue;
            var members = (await Get(tenant, "/groups/" + Uri.EscapeDataString(g.Id) + "/members", ct)).As<Page<GroupMember>>();
            if (!members.IsOk) continue;
            var count = await OwnerlessRules.EmailAsync(mailer, text, tenant, g.DisplayName, members.Value!.Items, policy.MembersToNotify, policy.Note,
                policy.ContactName ?? "", policy.Locale, people => IssueAsync(tenant, g.Id, people, ct), ct);
            if (count.Sent == 0) continue;
            // Kept group by group: a run that stops halfway does not email the same members again.
            await RememberAsync(tenant, g.Id, new OwnerlessReminder((before?.Sent ?? 0) + 1, now), ct);
            emailed++;
        }
        if (emailed == 0) return 0;

        await UpdateAsync(tenant, p => p with { LastNotifiedAt = now, LastGroups = emailed }, ct);
        await audit.AppendAsync(new AdminAction
        {
            TenantId = tenant, ActorSub = "system", Action = "group.ownerless.notify", TargetType = "groups", Target = "ownerless", Result = ActionResult.Success,
            Downstream = new DownstreamCall { System = "ADMIN" },
            Details = new Dictionary<string, string> { ["groups"] = emailed.ToString(CultureInfo.InvariantCulture), ["schedule"] = "weekly" },
        }, ct);
        return emailed;
    }

    private Task<SourceResult<DownstreamResponse>> Get(string tenant, string path, CancellationToken ct) => downstream.SendAsync(new DownstreamRequest
    {
        System = Systems.BlueId, Method = HttpMethod.Get, Path = "/directory/v1" + path, Identity = CallIdentity.App, AppTenant = tenant, Scope = "directory.read.all",
        Timeout = TimeSpan.FromSeconds(10),
    }, ct);

    /// <summary>Links for the members, as the application (contract 1.53): the scope is BlueAdmin's own and covers nothing else.</summary>
    private async Task<SourceResult<OwnerClaims>> IssueAsync(string tenant, string groupId, IReadOnlyList<string> userIds, CancellationToken ct) => (await downstream.SendAsync(new DownstreamRequest
    {
        System = Systems.BlueId, Method = HttpMethod.Post, Path = "/directory/v1/groups/" + Uri.EscapeDataString(groupId) + "/ownerClaims", Identity = CallIdentity.App, AppTenant = tenant,
        Scope = "directory.groups.owner_claims", Body = new { userIds, expiresInDays = OwnerlessRules.LinkDays }, Timeout = TimeSpan.FromSeconds(10),
        Audit = new AuditInfo("group.ownerClaims.issue", "group", groupId, null, new Dictionary<string, string> { ["people"] = userIds.Count.ToString(CultureInfo.InvariantCulture), ["schedule"] = "weekly" }),
    }, ct)).As<OwnerClaims>();

    private Task RememberAsync(string tenant, string groupId, OwnerlessReminder? reminder, CancellationToken ct) => UpdateAsync(tenant, p =>
    {
        var reminders = new Dictionary<string, OwnerlessReminder>(p.Reminders, StringComparer.Ordinal);
        if (reminder is null) reminders.Remove(groupId);
        else reminders[groupId] = reminder;
        return p with { Reminders = reminders };
    }, ct);

    /// <summary>Changes the policy as it is now: an admin may have saved it since the run began.</summary>
    private async Task UpdateAsync(string tenant, Func<OwnerlessGroupPolicy, OwnerlessGroupPolicy> change, CancellationToken ct)
    {
        var current = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == tenant).Select(o => o.OwnerlessGroups).FirstAsync(ct);
        var next = change(current);
        await db.OrgPrefs.Where(o => o.TenantId == tenant).ExecuteUpdateAsync(s => s.SetProperty(o => o.OwnerlessGroups, next), ct);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Groups of tenant {Tenant} could not be read for the ownerless reminders: {Reason}")]
    private partial void LogUnreadable(string tenant, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "The ownerless reminders of tenant {Tenant} failed")]
    private partial void LogFailed(Exception ex, string tenant);
}
