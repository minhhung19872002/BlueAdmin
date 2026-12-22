using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using BlueAdmin.Domain.Operations;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.Application.Features.Groups;

/// <summary>
/// Ownerless group policy (docs/11 M-133, M-218): BlueAdmin keeps how many members to ask and the admins' note; "Notify members" looks for
/// groups without an owner and emails that many members of each, asking them to take the group on. Making someone an owner stays an
/// admin's step in the group panel: BlueID has no self-service "become owner" for members.
/// </summary>
public static class OwnerlessRules
{
    public const int MaxMembers = 90;
    public const int MaxNote = 1000;
    public const int MaxWeeks = 12;
    public const string NotifyKind = "groups.ownerless.notify";

    /// <summary>Emails up to <paramref name="count"/> members of a group nobody owns; null when none of them has an address, else how many (0: not sent).</summary>
    public static async Task<int?> EmailAsync(IOrgMailer mailer, ITextResources text, string tenantId, string groupName, IEnumerable<GroupMember> members, int count,
        string? note, string contact, string? locale, CancellationToken ct)
    {
        var to = members
            .Where(m => string.Equals(m.Type, "user", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(m.Mail))
            .Select(m => m.Mail!).Distinct(StringComparer.OrdinalIgnoreCase).Take(count).ToList();
        if (to.Count == 0) return null;
        var args = new Dictionary<string, string> { ["group"] = groupName, ["note"] = note ?? "", ["from"] = contact };
        return await mailer.SendAsync(tenantId, to, text.Get(locale, "email.ownerless.subject", args), text.Get(locale, "email.ownerless.body", args), ct) ? to.Count : 0;
    }
}

public sealed record OwnerlessPolicyDto(int MembersToNotify, string? Note, int Weeks, DateTimeOffset? LastNotifiedAt, int LastGroups, bool CanEdit, bool EmailEnabled);

public sealed record GetOwnerlessPolicy : IRequest<OwnerlessPolicyDto>;

public sealed class GetOwnerlessPolicyHandler(IBlueAdminDb db, ICurrentAdmin admin, IOrgMailer mailer) : IRequestHandler<GetOwnerlessPolicy, OwnerlessPolicyDto>
{
    public async Task<OwnerlessPolicyDto> Handle(GetOwnerlessPolicy request, CancellationToken ct)
    {
        var p = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.OwnerlessGroups).FirstOrDefaultAsync(ct)
            ?? new OwnerlessGroupPolicy();
        return new OwnerlessPolicyDto(p.MembersToNotify, p.Note, p.Weeks, p.LastNotifiedAt, p.LastGroups, admin.Has(Permission.GroupPoliciesWrite), mailer.Enabled);
    }
}

public sealed record SaveOwnerlessPolicy(int MembersToNotify, string? Note, int Weeks = 0) : IRequest<OwnerlessPolicyDto>;

public sealed class SaveOwnerlessPolicyHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder, ISender mediator)
    : IRequestHandler<SaveOwnerlessPolicy, OwnerlessPolicyDto>
{
    public async Task<OwnerlessPolicyDto> Handle(SaveOwnerlessPolicy r, CancellationToken ct)
    {
        if (r.MembersToNotify is < 1 or > OwnerlessRules.MaxMembers) throw AppException.Invalid("members_to_notify_invalid", "membersToNotify");
        if (r.Weeks is < 0 or > OwnerlessRules.MaxWeeks) throw AppException.Invalid("weeks_invalid", "weeks");
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        if (note is { Length: > OwnerlessRules.MaxNote }) throw AppException.Invalid("too_long", "note");
        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        if (prefs is null)
        {
            prefs = new OrgPrefs { TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.OrgPrefs.Add(prefs);
        }
        prefs.OwnerlessGroups = prefs.OwnerlessGroups with
        {
            MembersToNotify = r.MembersToNotify, Note = note, Weeks = r.Weeks, Locale = admin.Locale,
            ContactName = admin.DisplayName ?? admin.UserPrincipalName ?? admin.Sub,
        };
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("group.ownerlessPolicy.update", "org", admin.TenantId, null, true,
            details: new Dictionary<string, string> { ["membersToNotify"] = r.MembersToNotify.ToString(CultureInfo.InvariantCulture), ["note"] = note is null ? "false" : "true", ["weeks"] = r.Weeks.ToString(CultureInfo.InvariantCulture) }, ct: ct);
        return await mediator.Send(new GetOwnerlessPolicy(), ct);
    }
}

/// <summary>Finds the groups nobody owns and emails members of each, one operation item per group.</summary>
public sealed record NotifyOwnerlessGroups : IRequest<OperationDto>;

public sealed class NotifyOwnerlessGroupsHandler(IBlueAdminDb db, ICurrentAdmin admin, IOperationQueue queue, ICurrentSessionId session, ISender mediator,
    IOrgMailer mailer, IActionRecorder recorder, IClock clock) : IRequestHandler<NotifyOwnerlessGroups, OperationDto>
{
    public async Task<OperationDto> Handle(NotifyOwnerlessGroups r, CancellationToken ct)
    {
        if (!mailer.Enabled) throw new AppException(503, "email_not_configured");
        var found = await mediator.Send(new ListGroups(null, null, 200, null, Ownerless: true), ct);
        var groups = found.Groups.Value ?? throw new AppException(502, found.Groups.Code ?? "blueid_unavailable");
        if (groups.Count == 0) throw AppException.Conflict("no_ownerless_groups");

        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        if (prefs is null)
        {
            prefs = new OrgPrefs { TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.OrgPrefs.Add(prefs);
        }
        var policy = prefs.OwnerlessGroups;
        prefs.OwnerlessGroups = policy with { LastNotifiedAt = clock.UtcNow, LastGroups = groups.Count };
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("group.ownerless.notify", "groups", "ownerless", null, true,
            details: new Dictionary<string, string> { ["groups"] = groups.Count.ToString(CultureInfo.InvariantCulture) }, ct: ct);

        var items = groups.Select(g => new OperationItem { Key = g.Id, Label = g.DisplayName }).ToList();
        var parameters = new Dictionary<string, string>
        {
            ["members"] = policy.MembersToNotify.ToString(CultureInfo.InvariantCulture),
            ["note"] = policy.Note ?? "",
            ["locale"] = admin.Locale,
            ["from"] = admin.DisplayName ?? admin.UserPrincipalName ?? admin.Sub,
        };
        var op = await OperationRunner.StartAsync(db, admin, queue, session, OwnerlessRules.NotifyKind, items, parameters,
            async (sp, operation, item, token) =>
            {
                var directory = sp.GetRequiredService<IBlueIdDirectory>();
                var members = await directory.GroupMembersAsync(item.Key, null, token);
                if (!members.IsOk)
                {
                    item.State = "Failed";
                    item.Code = members.ErrorCode ?? members.State.ToString();
                    return;
                }
                var count = int.Parse(operation.Parameters["members"], CultureInfo.InvariantCulture);
                var sent = await OwnerlessRules.EmailAsync(sp.GetRequiredService<IOrgMailer>(), sp.GetRequiredService<ITextResources>(), operation.TenantId ?? "",
                    item.Label ?? item.Key, members.Value!.Items, count, operation.Parameters["note"], operation.Parameters["from"], operation.Parameters["locale"], token);
                item.State = sent switch { null => "Skipped", 0 => "Failed", _ => "Succeeded" };
                item.Code = sent switch { null => "no_members_with_email", 0 => "email_failed", _ => null };
                item.ResultId = sent is > 0 ? sent.Value.ToString(CultureInfo.InvariantCulture) : null;
            }, ct);
        return OperationDto.From(op);
    }
}
