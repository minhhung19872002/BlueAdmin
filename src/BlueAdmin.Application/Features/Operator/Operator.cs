using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Features.Support;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Health;
using BlueAdmin.Domain.Messages;
using BlueAdmin.Domain.Support;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Operator;

// Platform operator area (spec 7). Every handler here is reached only through endpoints that require Permission.Operator.

public sealed record DeskQuery(string? Status, string? Severity, string? Assigned, bool OverdueOnly, string? Kind, string? Q, bool NudgedOnly = false, bool EscalatedOnly = false) : IRequest<Listed<SupportRequestDto>>
{
    public const int Max = 500;
}

public sealed class DeskQueryHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<DeskQuery, Listed<SupportRequestDto>>
{
    /// <summary>As <see cref="SupportRules.IsOverdue"/>, in the database.</summary>
    public static IQueryable<SupportRequest> Overdue(IQueryable<SupportRequest> q, DateTimeOffset now) =>
        q.Where(x => x.FirstResponseAt == null && x.ResponseDueAt < now && (x.Status == SupportStatus.New || x.Status == SupportStatus.InProgress));

    public async Task<Listed<SupportRequestDto>> Handle(DeskQuery r, CancellationToken ct)
    {
        var q = db.SupportRequests.AsNoTracking().Where(x => x.DeletedAt == null);
        q = r.Status switch
        {
            null or "" or "open" => q.Where(x => x.Status != SupportStatus.Closed && x.Status != SupportStatus.Resolved),
            "all" => q,
            "closed" => q.Where(x => x.Status == SupportStatus.Closed || x.Status == SupportStatus.Resolved),
            _ => q.Where(x => x.Status == ReplySupportRequestHandler.ParseStatus(r.Status)),
        };
        if (!string.IsNullOrEmpty(r.Severity))
        {
            if (!Enum.TryParse<SupportSeverity>(r.Severity, false, out var sev) || !Enum.IsDefined(sev)) throw AppException.Invalid("severity_invalid", "severity");
            q = q.Where(x => x.Severity == sev);
        }
        if (!string.IsNullOrEmpty(r.Kind))
        {
            if (!Enum.TryParse<SupportKind>(r.Kind, false, out var kind) || !Enum.IsDefined(kind)) throw AppException.Invalid("kind_invalid", "kind");
            q = q.Where(x => x.Kind == kind);
        }
        q = r.Assigned switch
        {
            null or "" => q,
            "me" => q.Where(x => x.AssignedTo == admin.Sub),
            "none" => q.Where(x => x.AssignedTo == null),
            _ => throw AppException.Invalid("assigned_invalid", "assigned"),
        };
        if (!string.IsNullOrWhiteSpace(r.Q))
        {
            var term = r.Q.Trim();
            q = q.Where(x => x.Number == term || EF.Functions.ILike(x.Title, "%" + term.Replace("%", "\\%", StringComparison.Ordinal) + "%"));
        }
        var now = clock.UtcNow;
        // Both filters look at every request, not only at the ones that fit in the list.
        if (r.OverdueOnly) q = Overdue(q, now);
        var notEscalated = new List<SupportEscalationEvent>();
        if (r.EscalatedOnly) q = q.Where(x => x.Escalation != notEscalated);
        q = q.OrderBy(x => x.ResponseDueAt).ThenBy(x => x.CreatedAt);
        if (!r.NudgedOnly) return Listed.From((await q.Take(DeskQuery.Max + 1).ToListAsync(ct)).Select(x => SupportRules.ToDto(x, now, null, true)), DeskQuery.Max);
        var never = new List<SupportNudge>();
        var nudged = await q.Where(x => x.Nudges != never).ToListAsync(ct);
        return Listed.From(nudged.Where(x => x.NudgeWaits).Select(x => SupportRules.ToDto(x, now, null, true)), DeskQuery.Max);
    }
}

/// <summary>Hands the request to engineering or says where it stands there; the organization reads the note.</summary>
public sealed record EscalationInput(string Step, string? Reference, string? Note);

/// <summary>Assign, change status or severity of a request (operator); severity change moves the response target.</summary>
public sealed record UpdateDeskRequest(Guid Id, bool? AssignToMe, bool? Unassign, string? Status, string? Severity, string? Nudge = null, string? IfMatch = null,
    EscalationInput? Escalation = null) : IRequest<SupportRequestDto>, IRetryOnConflict;

public sealed class UpdateDeskRequestHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder, ISender mediator) : IRequestHandler<UpdateDeskRequest, SupportRequestDto>
{
    public async Task<SupportRequestDto> Handle(UpdateDeskRequest r, CancellationToken ct)
    {
        var req = await SupportAccess.FindAsync(db, admin, r.Id, true, ct);
        // Another operator took it, or the customer answered, since this page showed it.
        Versions.Check(r.IfMatch, req.UpdatedAt ?? req.CreatedAt);
        var changes = new Dictionary<string, string>();
        if (r.AssignToMe == true)
        {
            req.AssignedTo = admin.Sub;
            req.AssignedToName = admin.DisplayName;
            changes["assignedTo"] = admin.Sub;
        }
        if (r.Unassign == true)
        {
            req.AssignedTo = null;
            req.AssignedToName = null;
            changes["assignedTo"] = "";
        }
        if (r.Status is not null)
        {
            req.Status = ReplySupportRequestHandler.ParseStatus(r.Status);
            changes["status"] = req.Status.ToString();
            if (req.Status is SupportStatus.Resolved or SupportStatus.Closed) {
                req.AnswerNudge(NudgeStep.Actioned, admin.Sub, admin.DisplayName, clock.UtcNow);
                if (req.EscalationOpen) req.Escalate(EscalationStep.Completed, admin.Sub, admin.DisplayName, null, clock.UtcNow);
            }
        }
        if (r.Severity is not null)
        {
            if (!Enum.TryParse<SupportSeverity>(r.Severity, false, out var sev) || !Enum.IsDefined(sev)) throw AppException.Invalid("severity_invalid", "severity");
            req.Severity = sev;
            req.ResponseDueAt = req.CreatedAt + SupportRequest.ResponseTarget(sev);
            changes["severity"] = sev.ToString();
        }
        if (r.Nudge is not null)
        {
            if (!Enum.TryParse<NudgeStep>(r.Nudge, false, out var step) || step is not (NudgeStep.Acknowledged or NudgeStep.Actioned)) throw AppException.Invalid("nudge_step_invalid", "nudge");
            if (!req.AnswerNudge(step, admin.Sub, admin.DisplayName, clock.UtcNow)) throw new AppException(409, "nudge_not_waiting");
            changes["nudge"] = step.ToString();
        }
        if (r.Escalation is { } e)
        {
            var step = ComposeRules.Enum<EscalationStep>(e.Step, "escalation_step");
            var note = string.IsNullOrWhiteSpace(e.Note) ? null : e.Note.Trim();
            var reference = string.IsNullOrWhiteSpace(e.Reference) ? null : e.Reference.Trim();
            if (note is { Length: > 1000 }) throw AppException.Invalid("too_long", "note");
            if (reference is { Length: > 100 }) throw AppException.Invalid("too_long", "reference");
            if (!req.Escalate(step, admin.Sub, admin.DisplayName, note, clock.UtcNow)) throw new AppException(409, "escalation_step_order");
            if (step == EscalationStep.Escalated) req.EscalationReference = reference;
            else req.EscalationReference = reference ?? req.EscalationReference;
            changes["escalation"] = step.ToString();
        }
        if (changes.Count == 0) throw AppException.Invalid("no_changes", null);
        req.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("support.operator.update", "support", req.Number, req.Title, true, details: changes, ct: ct);
        return await mediator.Send(new GetSupportRequest(req.Id, true), ct);
    }
}

/// <summary>
/// Opens a BlueID support session in the customer's tenant from a request (BlueID contract 9: reason and duration). When the organization
/// approves sessions first (contract 1.47), the answer has no URL but the request that now waits for it.
/// </summary>
public sealed record OpenSupportSession(Guid RequestId, string UserId, string Reason, int Minutes) : IRequest<SupportSessionStart>;

public sealed class OpenSupportSessionHandler(IBlueAdminDb db, ICurrentAdmin admin, IBlueIdAdmin blueIdAdmin) : IRequestHandler<OpenSupportSession, SupportSessionStart>
{
    public async Task<SupportSessionStart> Handle(OpenSupportSession r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Reason) || r.Reason.Length > 500) throw AppException.Invalid("reason_invalid", "reason");
        if (r.Minutes is < 5 or > 120) throw AppException.Invalid("minutes_invalid", "minutes");
        if (string.IsNullOrWhiteSpace(r.UserId)) throw AppException.Invalid("user_required", "userId");
        var req = await SupportAccess.FindAsync(db, admin, r.RequestId, true, ct);
        if (!blueIdAdmin.AdminApiEnabled) throw new AppException(501, "awaiting_blueid", "B-02");
        return (await blueIdAdmin.OpenSupportSessionAsync(req.TenantId!, r.UserId, req.Number + ": " + r.Reason.Trim(), r.Minutes, ct)).OrThrow();
    }
}

/// <summary>The support sessions asked for from this request: BlueID keeps the reason, which starts with the request's number.</summary>
public sealed record ListSupportSessionRequests(Guid RequestId) : IRequest<SourceDto<IReadOnlyList<SupportAccessRequest>>>;

public sealed class ListSupportSessionRequestsHandler(IBlueAdminDb db, ICurrentAdmin admin, IBlueIdAdmin blueIdAdmin)
    : IRequestHandler<ListSupportSessionRequests, SourceDto<IReadOnlyList<SupportAccessRequest>>>
{
    public async Task<SourceDto<IReadOnlyList<SupportAccessRequest>>> Handle(ListSupportSessionRequests r, CancellationToken ct)
    {
        var req = await SupportAccess.FindAsync(db, admin, r.RequestId, true, ct);
        var all = await blueIdAdmin.ListTenantSupportRequestsAsync(req.TenantId!, ct);
        // A BlueID before contract 1.47 opens every session at once: nothing waits.
        if (all.State is SourceState.NotFound or SourceState.Unsupported) return SourceDto.From(Systems.BlueId, SourceResult<IReadOnlyList<SupportAccessRequest>>.Ok([]));
        return SourceDto.From(Systems.BlueId, all.Map<IReadOnlyList<SupportAccessRequest>>(l => l.Where(x => x.Reason?.StartsWith(req.Number + ": ", StringComparison.Ordinal) == true).ToList()));
    }
}

/// <summary>Opens the session the organization approved: once, by the operator who asked, before the request expires.</summary>
public sealed record StartSupportSession(Guid RequestId, string SessionRequestId) : IRequest<SupportSessionStart>;

public sealed class StartSupportSessionHandler(IBlueAdminDb db, ICurrentAdmin admin, IBlueIdAdmin blueIdAdmin) : IRequestHandler<StartSupportSession, SupportSessionStart>
{
    public async Task<SupportSessionStart> Handle(StartSupportSession r, CancellationToken ct)
    {
        var req = await SupportAccess.FindAsync(db, admin, r.RequestId, true, ct);
        return (await blueIdAdmin.StartSupportSessionAsync(req.TenantId!, r.SessionRequestId, ct)).OrThrow();
    }
}

// ---------- incidents (spec 7: compose, many languages, affected tenants or all, schedule) ----------

public sealed record IncidentInput(string Service, Dictionary<string, string> Title, Dictionary<string, string> Impact, string Classification, string Status,
    DateTimeOffset? StartAt, IReadOnlyList<string>? AffectedTenants, DateTimeOffset? PublishAt, string? Origin = null);

public static class ComposeRules
{
    public static LocalizedText Text(Dictionary<string, string>? value, string field, int max, bool required = true)
    {
        var t = new LocalizedText((value ?? []).Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value.Trim()));
        if (t.Keys.Any(k => k is not ("en" or "vi"))) throw AppException.Invalid("language_unknown", field);
        if (required && !t.ContainsKey("en")) throw AppException.Invalid("english_required", field);
        if (t.Values.Any(v => v.Length > max)) throw AppException.Invalid("too_long", field);
        return t;
    }

    public static List<string>? Tenants(IReadOnlyList<string>? tenants)
    {
        if (tenants is null) return null;
        var list = tenants.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (list.Count is 0 or > 10_000 || list.Any(t => t.Length > 128)) throw AppException.Invalid("tenants_invalid", "affectedTenants");
        return list;
    }

    public static T Enum<T>(string value, string field) where T : struct, System.Enum =>
        System.Enum.TryParse<T>(value, false, out var v) && System.Enum.IsDefined(v) ? v : throw AppException.Invalid(field + "_invalid", field);
}

public sealed record ListIncidentsForOperator : IRequest<HealthDto>;

public sealed class ListIncidentsForOperatorHandler(IBlueAdminDb db, IProductAdmin products, IClock clock, ICurrentAdmin admin, IAppSettings settings)
    : IRequestHandler<ListIncidentsForOperator, HealthDto>
{
    public async Task<HealthDto> Handle(ListIncidentsForOperator request, CancellationToken ct)
    {
        var view = await HealthRules.BuildAsync(db, products, clock, null, admin.Locale, settings.ProbeIntervalSeconds, true, ct);
        var scheduled = await db.Incidents.AsNoTracking().Where(i => i.DeletedAt == null && i.PublishAt > clock.UtcNow).ToListAsync(ct);
        return view with { Open = [.. scheduled.Select(i => HealthRules.ToDto(i, admin.Locale, true, true)), .. view.Open] };
    }
}

/// <summary>One incident with its text and every update, scheduled ones too.</summary>
public sealed record GetIncidentForOperator(Guid Id) : IRequest<IncidentDto>;

public sealed class GetIncidentForOperatorHandler(IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetIncidentForOperator, IncidentDto>
{
    public async Task<IncidentDto> Handle(GetIncidentForOperator r, CancellationToken ct) =>
        HealthRules.ToDto(await db.Incidents.AsNoTracking().FirstOrDefaultAsync(i => i.Id == r.Id && i.DeletedAt == null, ct) ?? throw AppException.NotFound("incident_not_found"), admin.Locale, true);
}

public sealed record CreateIncident(IncidentInput Input) : IRequest<IncidentDto>, IRetryOnConflict;

public sealed class CreateIncidentHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder, IEmailSender email, ITextResources text, Messages.IPublicUrl publicUrl, ICurrentSessionId session)
    : IRequestHandler<CreateIncident, IncidentDto>
{
    public async Task<IncidentDto> Handle(CreateIncident r, CancellationToken ct)
    {
        var i = r.Input;
        if (!ServiceKeys.IsKnown(i.Service)) throw AppException.Invalid("service_unknown", "service");
        var now = clock.UtcNow;
        var status = ComposeRules.Enum<IncidentStatus>(i.Status, "status");
        // Sent twice (its answer was lost): one incident, and one email to everybody.
        var id = session.NewRowId("incident");
        if (await db.Incidents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } same) return HealthRules.ToDto(same, admin.Locale, true);
        var incident = new Incident
        {
            Id = id,
            CreatedBy = admin.Sub,
            Service = i.Service,
            Title = ComposeRules.Text(i.Title, "title", 300),
            Impact = ComposeRules.Text(i.Impact, "impact", 4000),
            Classification = ComposeRules.Enum<IncidentClassification>(i.Classification, "classification"),
            Origin = i.Origin is null ? IncidentOrigin.Platform : ComposeRules.Enum<IncidentOrigin>(i.Origin, "origin"),
            Status = status,
            StartAt = i.StartAt ?? now,
            EndAt = Incident.IsClosed(status) ? now : null,
            AffectedTenants = ComposeRules.Tenants(i.AffectedTenants),
            PublishAt = i.PublishAt,
            NoticePending = i.PublishAt > now,
        };
        db.Incidents.Add(incident);
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("health.incident.create", "incident", incident.Id.ToString("D"), incident.Title.Resolve("en"), true,
            details: new Dictionary<string, string> { ["service"] = incident.Service, ["status"] = status.ToString(), ["tenants"] = incident.AffectedTenants is null ? "all" : incident.AffectedTenants.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ct: ct);
        if (incident.PublishAt is null || incident.PublishAt <= now) await IncidentNotices.NotifyAsync(db, email, text, publicUrl.Value, incident, now, ct);
        return HealthRules.ToDto(incident, admin.Locale, true);
    }
}

public sealed record AddIncidentUpdate(Guid Id, string Status, Dictionary<string, string> Text) : IRequest<IncidentDto>, IRetryOnConflict;

public sealed class AddIncidentUpdateHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder, IEmailSender email, ITextResources text, Messages.IPublicUrl publicUrl, ICurrentSessionId session)
    : IRequestHandler<AddIncidentUpdate, IncidentDto>
{
    public async Task<IncidentDto> Handle(AddIncidentUpdate r, CancellationToken ct)
    {
        var incident = await db.Incidents.FirstOrDefaultAsync(i => i.Id == r.Id && i.DeletedAt == null, ct) ?? throw AppException.NotFound("incident_not_found");
        var now = clock.UtcNow;
        var status = ComposeRules.Enum<IncidentStatus>(r.Status, "status");
        var updateId = session.NewRowId("incident.update");
        if (incident.Updates.Any(u => u.Id == updateId)) return HealthRules.ToDto(incident, admin.Locale, true);
        incident.Updates = [.. incident.Updates, new IncidentUpdate { Id = updateId, At = now, Status = status, Text = ComposeRules.Text(r.Text, "text", 4000), Author = admin.DisplayName }];
        incident.Status = status;
        incident.EndAt = Incident.IsClosed(status) ? incident.EndAt ?? now : null;
        incident.UpdatedAt = now;
        // This update's email, sent below, is also the first one of an incident that has just become visible.
        if (incident.PublishAt <= now) incident.NoticePending = false;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("health.incident.update", "incident", incident.Id.ToString("D"), incident.Title.Resolve("en"), true,
            details: new Dictionary<string, string> { ["status"] = status.ToString() }, ct: ct);
        if (incident.PublishAt is null || incident.PublishAt <= now) await IncidentNotices.NotifyAsync(db, email, text, publicUrl.Value, incident, now, ct);
        return HealthRules.ToDto(incident, admin.Locale, true);
    }
}

// ---------- message center posts ----------

public sealed record PostInput(Dictionary<string, string> Title, Dictionary<string, string> Body, string Category, IReadOnlyList<string>? Services,
    IReadOnlyList<string>? Tags, DateTimeOffset? ActBy, DateTimeOffset? PublishedAt, IReadOnlyList<string>? Audience, DateTimeOffset? RolloutStartAt = null, DateTimeOffset? RolloutEndAt = null);

public sealed record OperatorPostDto(Guid Id, Dictionary<string, string> Title, Dictionary<string, string> Body, string Category, IReadOnlyList<string> Services,
    IReadOnlyList<string> Tags, DateTimeOffset? ActBy, DateTimeOffset PublishedAt, IReadOnlyList<string>? Audience, bool Scheduled, int Helpful = 0, int NotHelpful = 0, DateTimeOffset? RolloutStartAt = null, DateTimeOffset? RolloutEndAt = null, DateTimeOffset? UpdatedAt = null,
    int NotRelevant = 0, IReadOnlyList<string>? Comments = null);

public static class PostCompose
{
    public static void Apply(Post p, PostInput i, DateTimeOffset now)
    {
        p.Title = ComposeRules.Text(i.Title, "title", 300);
        p.Body = ComposeRules.Text(i.Body, "body", 20_000);
        p.Category = ComposeRules.Enum<PostCategory>(i.Category, "category");
        var services = (i.Services ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (services.Any(s => !ServiceKeys.IsKnown(s))) throw AppException.Invalid("service_unknown", "services");
        var tags = (i.Tags ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (tags.Any(t => !PostTags.All.Contains(t))) throw AppException.Invalid("tag_unknown", "tags");
        if (i.RolloutEndAt is { } end && (i.RolloutStartAt is not { } start || end < start)) throw AppException.Invalid("rollout_invalid", "rolloutEndAt");
        p.RolloutStartAt = i.RolloutStartAt;
        p.RolloutEndAt = i.RolloutEndAt;
        p.Services = services;
        p.Tags = tags;
        p.ActBy = i.ActBy;
        p.PublishedAt = i.PublishedAt ?? now;
        p.Audience = ComposeRules.Tenants(i.Audience);
    }

    public static OperatorPostDto ToDto(Post p, DateTimeOffset now) =>
        new(p.Id, p.Title, p.Body, p.Category.ToString(), p.Services, p.Tags, p.ActBy, p.PublishedAt, p.Audience, p.PublishedAt > now, RolloutStartAt: p.RolloutStartAt, RolloutEndAt: p.RolloutEndAt, UpdatedAt: p.UpdatedAt ?? p.CreatedAt);
}

public sealed record ListOperatorPosts : IRequest<Listed<OperatorPostDto>>
{
    public const int Max = 500;
}

public sealed class ListOperatorPostsHandler(IBlueAdminDb db, IClock clock) : IRequestHandler<ListOperatorPosts, Listed<OperatorPostDto>>
{
    public async Task<Listed<OperatorPostDto>> Handle(ListOperatorPosts request, CancellationToken ct)
    {
        var posts = await db.Posts.AsNoTracking().Where(p => p.DeletedAt == null).OrderByDescending(p => p.PublishedAt).Take(ListOperatorPosts.Max + 1).ToListAsync(ct);
        var ids = posts.Select(p => p.Id).ToList();
        // "Was this helpful?" answers of every organization (docs/11 M-285): totals only, never who answered.
        var votes = (await db.PostReads.AsNoTracking().Where(x => ids.Contains(x.PostId) && x.Helpful != null)
                .GroupBy(x => new { x.PostId, x.Helpful, x.NotRelevant }).Select(g => new { g.Key.PostId, g.Key.Helpful, g.Key.NotRelevant, Count = g.Count() }).ToListAsync(ct))
            .ToLookup(x => x.PostId);
        var comments = (await db.PostReads.AsNoTracking().Where(x => ids.Contains(x.PostId) && x.FeedbackComment != null)
                .Select(x => new { x.PostId, x.FeedbackComment }).Take(2000).ToListAsync(ct))
            .ToLookup(x => x.PostId, x => x.FeedbackComment!);
        return Listed.From(posts.Select(p => PostCompose.ToDto(p, clock.UtcNow) with
        {
            Helpful = votes[p.Id].Where(v => v.Helpful == true).Sum(v => v.Count),
            NotHelpful = votes[p.Id].Where(v => v.Helpful == false).Sum(v => v.Count),
            NotRelevant = votes[p.Id].Where(v => v.NotRelevant).Sum(v => v.Count),
            Comments = comments[p.Id].ToList(),
        }), ListOperatorPosts.Max);
    }
}

public sealed record SavePost(Guid? Id, PostInput Input, string? IfMatch = null) : IRequest<OperatorPostDto>, IRetryOnConflict;

public sealed class SavePostHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder, ICurrentSessionId session) : IRequestHandler<SavePost, OperatorPostDto>
{
    public async Task<OperatorPostDto> Handle(SavePost r, CancellationToken ct)
    {
        var now = clock.UtcNow;
        Post post;
        if (r.Id is { } id)
        {
            post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.DeletedAt == null, ct) ?? throw AppException.NotFound("post_not_found");
            Versions.Check(r.IfMatch, post.UpdatedAt ?? post.CreatedAt);
            post.UpdatedAt = now;
        }
        else
        {
            var newId = session.NewRowId("post");
            if (await db.Posts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == newId, ct) is { } same) return PostCompose.ToDto(same, now);
            post = new Post { Id = newId, CreatedBy = admin.Sub };
            db.Posts.Add(post);
        }
        PostCompose.Apply(post, r.Input, now);
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync(r.Id is null ? "messages.post.create" : "messages.post.update", "post", post.Id.ToString("D"), post.Title.Resolve("en"), true,
            details: new Dictionary<string, string> { ["category"] = post.Category.ToString(), ["audience"] = post.Audience is null ? "all" : post.Audience.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ct: ct);
        return PostCompose.ToDto(post, now);
    }
}

public sealed record DeletePost(Guid Id) : IRequest<Unit>, IRetryOnConflict;

public sealed class DeletePostHandler(IBlueAdminDb db, IClock clock, IActionRecorder recorder) : IRequestHandler<DeletePost, Unit>
{
    public async Task<Unit> Handle(DeletePost r, CancellationToken ct)
    {
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == r.Id && p.DeletedAt == null, ct) ?? throw AppException.NotFound("post_not_found");
        post.DeletedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("messages.post.delete", "post", post.Id.ToString("D"), post.Title.Resolve("en"), true, ct: ct);
        return Unit.Value;
    }
}

// ---------- organizations ----------

/// <summary>
/// Gives an organization another short name at BlueID (B-51). Its own addresses, such as its BlueSite address, follow the name; its domains,
/// sign-in names and mail addresses do not.
/// </summary>
public sealed record RenameTenant(string TenantId, string Slug) : IRequest<PlatformTenantName>;

public sealed class RenameTenantHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<RenameTenant, PlatformTenantName>
{
    public async Task<PlatformTenantName> Handle(RenameTenant r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Slug)) throw AppException.Invalid("slug_not_an_address", "slug");
        if (!blueIdAdmin.AdminApiEnabled) throw new AppException(501, "awaiting_blueid", "B-02");
        return (await blueIdAdmin.RenamePlatformTenantAsync(r.TenantId, r.Slug.Trim().ToLowerInvariant(), ct)).OrThrow();
    }
}

// ---------- overview ----------

public sealed record PlatformOverviewDto(IReadOnlyList<ServiceHealthDto> Services, int OpenIncidents, int OpenSupport, int OverdueSupport, int OpenPurchaseRequests,
    SourceDto<JsonElement> Tenants, string? PlatformAdminUrl);

public sealed record GetPlatformOverview : IRequest<PlatformOverviewDto>;

public sealed class GetPlatformOverviewHandler(IBlueAdminDb db, IProductAdmin products, IClock clock, ICurrentAdmin admin, IAppSettings settings, IBlueIdAdmin blueIdAdmin)
    : IRequestHandler<GetPlatformOverview, PlatformOverviewDto>
{
    public async Task<PlatformOverviewDto> Handle(GetPlatformOverview request, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var health = await HealthRules.BuildAsync(db, products, clock, null, admin.Locale, settings.ProbeIntervalSeconds, true, ct);
        var open = db.SupportRequests.AsNoTracking().Where(x => x.DeletedAt == null && x.Status != SupportStatus.Closed && x.Status != SupportStatus.Resolved);
        var commercial = await open.CountAsync(x => x.Kind == SupportKind.Commercial, ct);
        var other = await open.CountAsync(x => x.Kind != SupportKind.Commercial, ct);
        var overdue = await DeskQueryHandler.Overdue(open, now).CountAsync(ct);
        var tenants = blueIdAdmin.AdminApiEnabled
            ? SourceDto.From(Systems.BlueId, await blueIdAdmin.ListPlatformTenantsAsync(ct))
            : SourceDto.Awaiting<JsonElement>(Systems.BlueId, "B-02");
        return new PlatformOverviewDto(health.Services, health.Open.Count, other, overdue, commercial, tenants, settings.PlatformAdminUrl);
    }
}
