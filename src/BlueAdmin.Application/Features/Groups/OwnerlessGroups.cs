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
/// groups without an owner and emails that many members of each, asking them to take the group on. The email carries a link of their own
/// (BlueID contract 1.53); an older BlueID has none, and an admin then makes the one who answers an owner in the group panel.
/// </summary>
public static class OwnerlessRules
{
    public const int MaxMembers = 90;
    public const int MaxNote = 1000;
    public const int MaxWeeks = 12;
    public const string NotifyKind = "groups.ownerless.notify";

    /// <summary>Days a link in an email works: until the next weekly one.</summary>
    public const int LinkDays = 7;

    /// <summary>
    /// Emails up to <paramref name="count"/> members of a group nobody owns. Each gets their own link to accept or decline (BlueID contract 1.53);
    /// with a BlueID that has no links, or for a group it does not give them for, the email asks them to answer the admins.
    /// </summary>
    public static async Task<OwnerlessEmail> EmailAsync(IOrgMailer mailer, ITextResources text, string tenantId, string groupName, IEnumerable<GroupMember> members, int count,
        string? note, string contact, string? locale, Func<IReadOnlyList<string>, Task<SourceResult<OwnerClaims>>> issue, CancellationToken ct)
    {
        var people = members
            .Where(m => string.Equals(m.Type, "user", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(m.Mail))
            .DistinctBy(m => m.Mail!, StringComparer.OrdinalIgnoreCase).ToList();
        if (people.Count == 0) return new OwnerlessEmail(0, "no_members_with_email");
        var args = new Dictionary<string, string> { ["group"] = groupName, ["note"] = note ?? "", ["from"] = contact };
        var subject = text.Get(locale, "email.ownerless.subject", args);

        var asked = 0;
        var sent = 0;
        while (asked < people.Count && sent < count)
        {
            // Those BlueID skips (they said no lately, or are guests) leave their place to the next members.
            var next = people.Skip(asked).Take(count - sent).ToList();
            var claims = await issue(next.Select(m => m.Id).ToList());
            if (!claims.IsOk)
            {
                if (claims.ErrorCode == "group_has_owner") return new OwnerlessEmail(sent, sent > 0 ? null : "group_has_owner");
                if (claims.State == SourceState.Unavailable) return new OwnerlessEmail(sent, sent > 0 ? null : "blueid_unavailable");
                var to = next.Select(m => m.Mail!).ToList();
                return await mailer.SendAsync(tenantId, to, subject, text.Get(locale, "email.ownerless.body", args), ct)
                    ? new OwnerlessEmail(sent + to.Count, null) : new OwnerlessEmail(sent, sent > 0 ? null : "email_failed");
            }
            asked += next.Count;
            foreach (var link in claims.Value!.Links ?? [])
            {
                if (next.Find(m => m.Id == link.UserId) is not { } member) continue;
                var body = text.Get(locale, "email.ownerless.linkBody", new Dictionary<string, string>(args) { ["url"] = link.Url, ["days"] = LinkDays.ToString(CultureInfo.InvariantCulture) });
                if (!await mailer.SendAsync(tenantId, [member.Mail!], subject, body, ct)) return new OwnerlessEmail(sent, sent > 0 ? null : "email_failed");
                sent++;
            }
        }
        return new OwnerlessEmail(sent, sent > 0 ? null : "no_members_to_ask");
    }
}

/// <summary>How many members of a group were emailed, or why nobody was.</summary>
public sealed record OwnerlessEmail(int Sent, string? Code)
{
    /// <summary>Nothing went wrong: there was nobody to ask, or the group has an owner by now.</summary>
    public bool NothingToDo => Code is "no_members_with_email" or "no_members_to_ask" or "group_has_owner";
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

public sealed class NotifyOwnerlessGroupsHandler(IBlueAdminDb db, ICurrentAdmin admin, IOperationQueue queue, ICurrentSessionId session, IBlueIdDirectory blueId,
    IOrgMailer mailer, IActionRecorder recorder, IClock clock) : IRequestHandler<NotifyOwnerlessGroups, OperationDto>
{
    public async Task<OperationDto> Handle(NotifyOwnerlessGroups r, CancellationToken ct)
    {
        if (!mailer.Enabled) throw new AppException(503, "email_not_configured");
        var found = await OwnerlessScan.ReadAsync(blueId, null, null, null, true, ct);
        if (!found.IsOk) throw new AppException(502, found.ErrorCode ?? found.Reason ?? "blueid_unavailable");
        var groups = found.Value!.Items;
        // Some were not looked at: "every group has an owner" would be a guess.
        if (groups.Count == 0) throw AppException.Conflict(found.Value.NextCursor is null ? "no_ownerless_groups" : "ownerless_scan_limit");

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
            details: new Dictionary<string, string> { ["groups"] = groups.Count.ToString(CultureInfo.InvariantCulture), ["allLookedAt"] = found.Value.NextCursor is null ? "true" : "false" }, ct: ct);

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
                    item.Label ?? item.Key, members.Value!.Items, count, operation.Parameters["note"], operation.Parameters["from"], operation.Parameters["locale"],
                    people => sp.GetRequiredService<IBlueIdAdmin>().IssueOwnerClaimsAsync(item.Key, people, OwnerlessRules.LinkDays, token), token);
                item.State = sent.Code is null ? "Succeeded" : sent.NothingToDo ? "Skipped" : "Failed";
                item.Code = sent.Code;
                item.ResultId = sent.Sent > 0 ? sent.Sent.ToString(CultureInfo.InvariantCulture) : null;
            }, ct);
        return OperationDto.From(op);
    }
}
