using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Groups;

/// <summary>
/// Group policies (A-023): naming and expiry, kept and applied by BlueID at every door that makes or renames a group (contract 1.28, B-22).
/// BlueAdmin reads and writes the policy and renews groups; it never names or deletes groups by itself.
/// </summary>
public static class GroupPolicyRules
{
    public const int MaxAffix = 50;
    public const int MaxBlockedWords = 1000;
    public const int MaxWordLength = 64;
    public const int MinDays = 30;
    public const int MaxDays = 3650;
    public const int MaxGroups = 500;
    public static readonly string[] Scopes = ["ALL", "GROUPS"];

    /// <summary>Contract 1.28 limits, checked here so the admin sees the field at once; BlueID checks them again.</summary>
    public static GroupPolicy Clean(GroupPolicy? p)
    {
        if (p?.Naming is null || p.Expiration is null) throw AppException.Invalid("policy_value_invalid", p?.Naming is null ? "naming" : "expiration");
        var prefix = p.Naming.Prefix?.Trim() ?? "";
        var suffix = p.Naming.Suffix?.Trim() ?? "";
        if (prefix.Length > MaxAffix) throw AppException.Invalid("policy_value_invalid", "naming.prefix");
        if (suffix.Length > MaxAffix) throw AppException.Invalid("policy_value_invalid", "naming.suffix");
        var words = (p.Naming.BlockedWords ?? []).Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (words.Count > MaxBlockedWords || words.Any(w => w.Length > MaxWordLength)) throw AppException.Invalid("policy_value_invalid", "naming.blockedWords");
        var e = p.Expiration;
        if (e.Days is < MinDays or > MaxDays) throw AppException.Invalid("policy_value_invalid", "expiration.days");
        if (!Scopes.Contains(e.AppliesTo, StringComparer.Ordinal)) throw AppException.Invalid("policy_value_invalid", "expiration.appliesTo");
        var groups = (e.GroupIds ?? []).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.Ordinal).ToList();
        if (e.AppliesTo == "GROUPS" && (groups.Count == 0 || groups.Count > MaxGroups)) throw AppException.Invalid("policy_value_invalid", "expiration.groupIds");
        return new GroupPolicy(new GroupNaming(prefix, suffix, words), new GroupExpirationPolicy(e.Enabled, e.Days, e.AppliesTo, e.AppliesTo == "GROUPS" ? groups : []));
    }

    /// <summary>Names of the parts that changed, for the audit line (no values: blocked words may be sensitive).</summary>
    public static IReadOnlyList<string> Changed(GroupPolicy before, GroupPolicy after)
    {
        var changed = new List<string>();
        if (!string.Equals(before.Naming.Prefix ?? "", after.Naming.Prefix, StringComparison.Ordinal)) changed.Add("naming.prefix");
        if (!string.Equals(before.Naming.Suffix ?? "", after.Naming.Suffix, StringComparison.Ordinal)) changed.Add("naming.suffix");
        if (!(before.Naming.BlockedWords ?? []).SequenceEqual(after.Naming.BlockedWords ?? [], StringComparer.Ordinal)) changed.Add("naming.blockedWords");
        if (before.Expiration.Enabled != after.Expiration.Enabled) changed.Add("expiration.enabled");
        if (before.Expiration.Days != after.Expiration.Days) changed.Add("expiration.days");
        if (before.Expiration.AppliesTo != after.Expiration.AppliesTo || !(before.Expiration.GroupIds ?? []).SequenceEqual(after.Expiration.GroupIds ?? [], StringComparer.Ordinal))
        {
            changed.Add("expiration.groups");
        }
        return changed;
    }
}

public sealed record GroupPolicyDto(SourceDto<GroupPolicy> Policy, string? ETag, bool CanEdit);

public sealed record GetGroupPolicy : IRequest<GroupPolicyDto>;

public sealed class GetGroupPolicyHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetGroupPolicy, GroupPolicyDto>
{
    public async Task<GroupPolicyDto> Handle(GetGroupPolicy request, CancellationToken ct)
    {
        if (!blueIdAdmin.AdminApiEnabled) return new GroupPolicyDto(SourceDto.Awaiting<GroupPolicy>(Systems.BlueId, "B-02"), null, false);
        var doc = await blueIdAdmin.GetGroupPolicyAsync(ct);
        return new GroupPolicyDto(SourceDto.From(Systems.BlueId, doc.Map(d => d.Policy)), doc.IsOk ? doc.Value!.ETag : null, admin.Has(Permission.GroupPoliciesWrite));
    }
}

/// <summary>Saves the whole policy (BlueID's PUT takes it whole); <paramref name="IfMatch"/> keeps two admins from overwriting each other.</summary>
public sealed record SaveGroupPolicy(GroupPolicy? Policy, string? IfMatch) : IRequest<GroupPolicyDto>;

public sealed class SaveGroupPolicyHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<SaveGroupPolicy, GroupPolicyDto>
{
    public async Task<GroupPolicyDto> Handle(SaveGroupPolicy r, CancellationToken ct)
    {
        var policy = GroupPolicyRules.Clean(r.Policy);
        if (string.IsNullOrEmpty(r.IfMatch)) throw new AppException(428, "if_match_required");
        var current = (await blueIdAdmin.GetGroupPolicyAsync(ct)).OrThrow();
        var changed = GroupPolicyRules.Changed(current.Policy, policy);
        if (changed.Count == 0) return new GroupPolicyDto(SourceDto.From(Systems.BlueId, SourceResult<GroupPolicy>.Ok(current.Policy)), current.ETag, true);
        var saved = (await blueIdAdmin.PutGroupPolicyAsync(policy, r.IfMatch, changed, ct)).OrThrow();
        // BlueID 1.28 answers the PUT with an ETag finer than the one its GET gives (seen on dev): the version for the next save is read again.
        var again = await blueIdAdmin.GetGroupPolicyAsync(ct);
        var etag = again.IsOk ? again.Value!.ETag : saved.ETag;
        return new GroupPolicyDto(SourceDto.From(Systems.BlueId, SourceResult<GroupPolicy>.Ok(saved.Policy)), etag, admin.Has(Permission.GroupPoliciesWrite));
    }
}

public sealed record GetGroupExpiration(string Id) : IRequest<SourceDto<GroupExpiration>>;

public sealed class GetGroupExpirationHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetGroupExpiration, SourceDto<GroupExpiration>>
{
    public async Task<SourceDto<GroupExpiration>> Handle(GetGroupExpiration r, CancellationToken ct) =>
        blueIdAdmin.AdminApiEnabled
            ? SourceDto.From(Systems.BlueId, await blueIdAdmin.GetGroupExpirationAsync(r.Id, ct))
            : SourceDto.Awaiting<GroupExpiration>(Systems.BlueId, "B-02");
}

public sealed record RenewGroup(string Id, string? DisplayName) : IRequest<GroupExpiration>;

public sealed class RenewGroupHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<RenewGroup, GroupExpiration>
{
    public async Task<GroupExpiration> Handle(RenewGroup r, CancellationToken ct) => (await blueIdAdmin.RenewGroupAsync(r.Id, r.DisplayName, ct)).OrThrow();
}
