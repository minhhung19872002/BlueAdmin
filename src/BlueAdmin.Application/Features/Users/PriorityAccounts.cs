using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Users;

/// <summary>
/// Priority accounts (docs/11 M-074, D22): the people an organization watches more closely, as in the Microsoft 365 admin center. Who they
/// are lives in one private security group at BlueID; BlueAdmin remembers only which group that is.
/// </summary>
public interface IPriorityAccounts
{
    /// <summary>The ids of the priority accounts; empty before the first one is marked and when the group is gone.</summary>
    Task<SourceResult<IReadOnlyList<string>>> IdsAsync(CancellationToken ct);

    /// <summary>The priority accounts matching a user filter (contract 8.2), by name.</summary>
    Task<SourceResult<Page<DirectoryUser>>> PeopleAsync(string? filter, CancellationToken ct);
}

public static class PriorityRules
{
    /// <summary>As the Microsoft 365 admin center.</summary>
    public const int MaxAccounts = 250;

    /// <summary>People marked in one request (one page of the list).</summary>
    public const int MaxPerRequest = 50;
}

public sealed class PriorityAccounts(IBlueAdminDb db, ICurrentAdmin admin, IBlueIdDirectory directory) : IPriorityAccounts
{
    /// <summary>Ids in one filter, so the request line stays short.</summary>
    private const int Chunk = 40;

    public async Task<SourceResult<IReadOnlyList<string>>> IdsAsync(CancellationToken ct)
    {
        var group = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.PriorityGroupId).FirstOrDefaultAsync(ct);
        if (group is null) return SourceResult<IReadOnlyList<string>>.Ok([]);
        var ids = new List<string>();
        string? cursor = null;
        do
        {
            var page = await directory.GroupMembersAsync(group, cursor, ct);
            // Deleted at BlueID, or private and out of this admin's sight.
            if (page.State == SourceState.NotFound) return SourceResult<IReadOnlyList<string>>.Ok([]);
            if (!page.IsOk) return page.Map<IReadOnlyList<string>>(_ => []);
            ids.AddRange(page.Value!.Items.Where(m => string.Equals(m.Type, "user", StringComparison.OrdinalIgnoreCase)).Select(m => m.Id));
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && ids.Count < PriorityRules.MaxAccounts);
        return SourceResult<IReadOnlyList<string>>.Ok(ids.Take(PriorityRules.MaxAccounts).ToList());
    }

    public async Task<SourceResult<Page<DirectoryUser>>> PeopleAsync(string? filter, CancellationToken ct)
    {
        var ids = await IdsAsync(ct);
        if (!ids.IsOk) return ids.Map(_ => new Page<DirectoryUser>([], null));
        var people = new List<DirectoryUser>();
        foreach (var chunk in ids.Value!.Chunk(Chunk))
        {
            var those = "(" + string.Join(" or ", chunk.Select(id => "id eq " + DirectoryFilter.Quote(id))) + ")";
            var page = await directory.ListUsersAsync(new UserQuery { Filter = string.IsNullOrEmpty(filter) ? those : filter + " and " + those, Top = Chunk }, ct);
            if (!page.IsOk) return page;
            people.AddRange(page.Value!.Items);
        }
        return SourceResult<Page<DirectoryUser>>.Ok(new Page<DirectoryUser>(people.OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList(), null, people.Count));
    }
}

public sealed record PriorityAccountsDto(SourceDto<IReadOnlyList<string>> UserIds, int Max, bool CanEdit);

public sealed record GetPriorityAccounts : IRequest<PriorityAccountsDto>;

public sealed class GetPriorityAccountsHandler(IPriorityAccounts priority, ICurrentAdmin admin, IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetPriorityAccounts, PriorityAccountsDto>
{
    public async Task<PriorityAccountsDto> Handle(GetPriorityAccounts r, CancellationToken ct) => new(
        SourceDto.From(Systems.BlueId, await priority.IdsAsync(ct)), PriorityRules.MaxAccounts, admin.Has(Permission.GroupsWrite) && blueIdAdmin.AdminApiEnabled);
}

/// <summary>Marks people as priority accounts, or takes the mark off.</summary>
public sealed record ChangePriorityAccounts(IReadOnlyList<string>? UserIds, bool Add) : IRequest<PriorityAccountsDto>;

public sealed class ChangePriorityAccountsHandler(IBlueAdminDb db, ICurrentAdmin admin, IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin,
    IPriorityAccounts priority, ITextResources text, ISender mediator) : IRequestHandler<ChangePriorityAccounts, PriorityAccountsDto>
{
    public async Task<PriorityAccountsDto> Handle(ChangePriorityAccounts r, CancellationToken ct)
    {
        var ids = (r.UserIds ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) throw AppException.Invalid("users_required", "userIds");
        if (ids.Count > PriorityRules.MaxPerRequest) throw AppException.Invalid("too_many_priority_users", "userIds");
        var now = (await priority.IdsAsync(ct)).OrThrow();
        var change = r.Add ? ids.Except(now, StringComparer.Ordinal).ToList() : ids.Intersect(now, StringComparer.Ordinal).ToList();
        if (change.Count == 0) return await mediator.Send(new GetPriorityAccounts(), ct);
        if (r.Add && now.Count + change.Count > PriorityRules.MaxAccounts)
            throw new AppException(409, "priority_accounts_full");

        var group = await GroupAsync(ct);
        foreach (var id in change)
        {
            (r.Add
                ? await directory.AddGroupMemberAsync(group.Id, "user", id, group.DisplayName, ct)
                : await directory.RemoveGroupMemberAsync(group.Id, id, group.DisplayName, ct)).OrThrow();
        }
        return await mediator.Send(new GetPriorityAccounts(), ct);
    }

    /// <summary>The group that holds them; made the first time, and again when someone deleted it.</summary>
    private async Task<DirectoryGroup> GroupAsync(CancellationToken ct)
    {
        if (await KnownAsync(ct) is { } group) return group;
        // One admin at a time: two first marks at once would make two groups, and one list of people would be lost.
        await using var turn = await db.LockAsync("priority-group:" + admin.TenantId, ct);
        if (await KnownAsync(ct) is { } made) return made;
        group = (await blueIdAdmin.CreateGroupAsync(new NewGroup(text.Get(admin.Locale, "users.priority.groupName"), "SECURITY",
            text.Get(admin.Locale, "users.priority.groupDescription"), null, "ASSIGNED", null, "PRIVATE"), ct)).OrThrow();
        await db.ChangeOrgPrefsAsync(admin.TenantId, admin.Sub, prefs => prefs.PriorityGroupId = group.Id, ct);
        return group;
    }

    private async Task<DirectoryGroup?> KnownAsync(CancellationToken ct)
    {
        var known = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.PriorityGroupId).FirstOrDefaultAsync(ct);
        if (known is null) return null;
        var found = await directory.GetGroupAsync(known, ct);
        return found.State == SourceState.NotFound ? null : found.OrThrow();
    }
}
