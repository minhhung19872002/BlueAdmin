using System.Globalization;
using System.Security.Cryptography;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Domain.Health;
using BlueAdmin.Domain.Support;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Support;

public sealed record AttachmentDto(Guid Id, string FileName, string ContentType, long Size);

public sealed record SupportMessageDto(Guid Id, string AuthorSide, string? AuthorName, string Body, DateTimeOffset CreatedAt);

public sealed record NudgeEventDto(string Step, DateTimeOffset At, string? ByName, string? Reason, string? Note, IReadOnlyList<Guid>? AttachmentIds);

public sealed record EscalationEventDto(string Step, DateTimeOffset At, string? ByName, string? Note);

public sealed record EscalationDto(string Status, string? Reference, DateTimeOffset EscalatedAt, DateTimeOffset LastAt, IReadOnlyList<EscalationEventDto> Timeline);

public sealed record NudgeDto(string Status, int Count, string? LastByName, DateTimeOffset LastAt, IReadOnlyList<NudgeEventDto> Timeline);

public sealed record SupportRequestDto(Guid Id, string Number, string Title, string? Description, string Service, string Kind, string Severity, string Status,
    SupportContact Contact, string? AssignedToName, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, DateTimeOffset? ResponseDueAt, DateTimeOffset? FirstResponseAt,
    bool Overdue, string? Sku, int? Seats, IReadOnlyList<AttachmentDto> Attachments, IReadOnlyList<SupportMessageDto>? Messages, string? TenantId, string? TenantName, string? AssignedTo, NudgeDto? Nudge, EscalationDto? Escalation);

public static class SupportRules
{
    public const int MaxAttachmentBytes = 10 * 1024 * 1024;
    public const int MaxAttachments = 10;

    public static readonly IReadOnlySet<string> AllowedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/gif", "application/pdf", "text/plain", "text/csv", "application/zip",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "message/rfc822",
    };

    public static readonly IReadOnlyList<string> Services = [.. ServiceKeys.All, "OTHER"];

    public static bool IsOverdue(SupportRequest r, DateTimeOffset now) =>
        r.FirstResponseAt is null && r.ResponseDueAt is { } due && due < now && r.Status is SupportStatus.New or SupportStatus.InProgress;

    /// <summary>A row of a list (<paramref name="messages"/> null) leaves out the description, up to 10,000 characters: only the opened request shows it.</summary>
    public static SupportRequestDto ToDto(SupportRequest r, DateTimeOffset now, IReadOnlyList<SupportMessage>? messages, bool operatorView) => new(
        r.Id, r.Number, r.Title, messages is null ? null : r.Description, r.Service, r.Kind.ToString(), r.Severity.ToString(), r.Status.ToString(), r.Contact, r.AssignedToName,
        r.CreatedAt, r.UpdatedAt, r.ResponseDueAt, r.FirstResponseAt, IsOverdue(r, now), r.Sku, r.Seats,
        r.Attachments.Select(a => new AttachmentDto(a.Id, a.FileName, a.ContentType, a.Size)).ToList(),
        messages?.OrderBy(m => m.CreatedAt).Select(m => new SupportMessageDto(m.Id, m.AuthorSide.ToString(), m.AuthorName, m.Body, m.CreatedAt)).ToList(),
        operatorView ? r.TenantId : null, operatorView ? r.TenantName : null, operatorView ? r.AssignedTo : null, Nudge(r), Escalation(r));

    public static readonly IReadOnlyList<string> NudgeReasons = ["NoUpdate", "MoreUrgent", "NotSolved", OtherReason];
    public const string OtherReason = "Other";
    public const int MaxNudges = 50;

    private static NudgeDto? Nudge(SupportRequest r)
    {
        if (r.NudgeStatus() is not { } status) return null;
        var asked = r.Nudges.Where(n => n.Step == NudgeStep.Nudged).ToList();
        return new NudgeDto(status.ToString(), asked.Count, asked[^1].ByName, asked[^1].At,
            r.Nudges.Select(n => new NudgeEventDto(n.Step.ToString(), n.At, n.ByName, n.Reason, n.Note, n.AttachmentIds)).ToList());
    }

    private static EscalationDto? Escalation(SupportRequest r) => r.Escalation.Count == 0 ? null : new EscalationDto(
        r.Escalation[^1].Step.ToString(), r.EscalationReference, r.Escalation.Last(e => e.Step == EscalationStep.Escalated).At, r.Escalation[^1].At,
        r.Escalation.Select(e => new EscalationEventDto(e.Step.ToString(), e.At, e.ByName, e.Note)).ToList());

    public static void ValidateContact(SupportContact c)
    {
        if (string.IsNullOrWhiteSpace(c.Name) || c.Name.Length > 200) throw AppException.Invalid("contact_name_invalid", "contact.name");
        if (!EmailRules.IsValid(c.Email ?? "") || c.Email!.Length > 320) throw AppException.Invalid("contact_email_invalid", "contact.email");
        if (c.Phone is { Length: > 40 }) throw AppException.Invalid("too_long", "contact.phone");
        if (c.PreferredLanguage is not (null or "en" or "vi")) throw AppException.Invalid("language_unknown", "contact.preferredLanguage");
    }

    public static string SafeFileName(string name)
    {
        var n = Path.GetFileName(name.Replace('\\', '/')).Trim();
        n = new string(n.Where(ch => !char.IsControl(ch) && ch is not ('"' or '<' or '>' or '|' or ':' or '*' or '?')).ToArray());
        return n.Length is 0 or > 200 ? throw AppException.Invalid("file_name_invalid", "file") : n;
    }
}

// ---------- tenant side (spec 6.10) ----------

/// <summary><paramref name="Kind"/>: Technical (default) or ServiceIssue (reported from Service health, A-072).</summary>
public sealed record CreateSupportRequest(string Title, string Description, string Service, string Severity, SupportContact Contact, string? Kind = null) : IRequest<SupportRequestDto>, IRetryOnConflict;

public sealed class CreateSupportRequestHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder, IBlueIdDirectory directory, ICurrentSessionId session)
    : IRequestHandler<CreateSupportRequest, SupportRequestDto>
{
    public async Task<SupportRequestDto> Handle(CreateSupportRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Length > 200) throw AppException.Invalid("title_invalid", "title");
        if (string.IsNullOrWhiteSpace(r.Description) || r.Description.Length > 10_000) throw AppException.Invalid("description_invalid", "description");
        if (!SupportRules.Services.Contains(r.Service)) throw AppException.Invalid("service_unknown", "service");
        if (!Enum.TryParse<SupportSeverity>(r.Severity, false, out var severity) || !Enum.IsDefined(severity)) throw AppException.Invalid("severity_invalid", "severity");
        SupportRules.ValidateContact(r.Contact);
        var kind = r.Kind switch
        {
            null or "" or nameof(SupportKind.Technical) => SupportKind.Technical,
            nameof(SupportKind.ServiceIssue) => SupportKind.ServiceIssue,
            _ => throw AppException.Invalid("kind_invalid", "kind"),
        };
        var now = clock.UtcNow;
        // Sent twice (its answer was lost): one request.
        var id = session.NewRowId("support");
        if (await db.SupportRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } same) return SupportRules.ToDto(same, now, [], false);
        var tenant = await directory.GetTenantAsync(ct);
        var request = new SupportRequest
        {
            Id = id,
            TenantId = admin.TenantId,
            CreatedBy = admin.Sub,
            Number = "BA-" + (await db.NextSupportNumberAsync(ct)).ToString("D6", CultureInfo.InvariantCulture),
            Kind = kind,
            Title = r.Title.Trim(),
            Description = r.Description.Trim(),
            Service = r.Service,
            Severity = severity,
            Contact = new SupportContact { Name = r.Contact.Name.Trim(), Email = r.Contact.Email.Trim(), Phone = r.Contact.Phone?.Trim(), PreferredLanguage = r.Contact.PreferredLanguage ?? admin.Locale },
            TenantName = tenant.Value?.Name,
            ResponseDueAt = now + SupportRequest.ResponseTarget(severity),
        };
        db.SupportRequests.Add(request);
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("support.create", "support", request.Number, request.Title, true,
            details: new Dictionary<string, string> { ["severity"] = severity.ToString(), ["service"] = r.Service, ["kind"] = kind.ToString() }, ct: ct);
        return SupportRules.ToDto(request, now, [], false);
    }
}

/// <summary><paramref name="Mine"/>: only the requests the signed-in admin opened (A-091, "Created by: me").</summary>
public sealed record ListSupportRequests(string? Status, bool Mine = false, string? Kind = null, int Max = 500) : IRequest<Listed<SupportRequestDto>>;

public sealed class ListSupportRequestsHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<ListSupportRequests, Listed<SupportRequestDto>>
{
    public async Task<Listed<SupportRequestDto>> Handle(ListSupportRequests r, CancellationToken ct)
    {
        var q = db.SupportRequests.AsNoTracking().Where(x => x.TenantId == admin.TenantId && x.DeletedAt == null);
        if (r.Mine) q = q.Where(x => x.CreatedBy == admin.Sub);
        if (!string.IsNullOrEmpty(r.Kind))
        {
            if (!Enum.TryParse<SupportKind>(r.Kind, false, out var kind) || !Enum.IsDefined(kind)) throw AppException.Invalid("kind_invalid", "kind");
            q = q.Where(x => x.Kind == kind);
        }
        var notEscalated = new List<SupportEscalationEvent>();
        q = r.Status switch
        {
            null or "" or "all" => q,
            "open" => q.Where(x => x.Status != SupportStatus.Closed && x.Status != SupportStatus.Resolved),
            "closed" => q.Where(x => x.Status == SupportStatus.Closed || x.Status == SupportStatus.Resolved),
            "escalated" => q.Where(x => x.Escalation != notEscalated),
            _ => throw AppException.Invalid("status_invalid", "status"),
        };
        var now = clock.UtcNow;
        return Listed.From((await q.OrderByDescending(x => x.CreatedAt).Take(r.Max + 1).ToListAsync(ct)).Select(x => SupportRules.ToDto(x, now, null, false)), r.Max);
    }
}

/// <summary>Service request history as CSV (A-091): same filters as the list, also the requests past the ones it shows.</summary>
public sealed record ExportSupportRequests(string? Status, bool Mine) : IRequest<string>
{
    public const int MaxRows = 50_000;
}

public sealed class ExportSupportRequestsHandler(ISender mediator, IActionRecorder recorder) : IRequestHandler<ExportSupportRequests, string>
{
    public async Task<string> Handle(ExportSupportRequests r, CancellationToken ct)
    {
        var (rows, more) = await mediator.Send(new ListSupportRequests(r.Status, r.Mine, Max: ExportSupportRequests.MaxRows), ct);
        if (more) throw AppException.Invalid(Csv.TooManyRows);
        var sb = new System.Text.StringBuilder(Csv.Bom);
        sb.Append("number,title,service,severity,status,createdAt,updatedAt,contactName,contactEmail,responseDueAt,firstResponseAt,overdue\r\n");
        foreach (var x in rows)
        {
            sb.AppendJoin(',', new[]
            {
                x.Number, x.Title, x.Service, x.Severity, x.Status, Iso(x.CreatedAt), Iso(x.UpdatedAt), x.Contact.Name ?? "", x.Contact.Email ?? "",
                Iso(x.ResponseDueAt), Iso(x.FirstResponseAt), x.Overdue ? "true" : "false",
            }.Select(Csv.Escape)).Append("\r\n");
        }
        await recorder.RecordAsync("support.export", "support", "all", null, true,
            details: new Dictionary<string, string> { ["rows"] = rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), ["mine"] = r.Mine ? "true" : "false" }, ct: ct);
        return sb.ToString();
    }

    private static string Iso(DateTimeOffset? d) => d?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? "";
}

public sealed record GetSupportRequest(Guid Id, bool Operator = false) : IRequest<SupportRequestDto>;

public sealed class GetSupportRequestHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<GetSupportRequest, SupportRequestDto>
{
    public async Task<SupportRequestDto> Handle(GetSupportRequest r, CancellationToken ct)
    {
        var req = await SupportAccess.FindAsync(db, admin, r.Id, r.Operator, ct);
        var messages = await db.SupportMessages.AsNoTracking().Where(m => m.RequestId == req.Id).ToListAsync(ct);
        return SupportRules.ToDto(req, clock.UtcNow, messages, r.Operator);
    }
}

public static class SupportAccess
{
    /// <summary>A request of the caller's tenant, or of any tenant for the platform operator's desk (spec 7).</summary>
    public static async Task<SupportRequest> FindAsync(IBlueAdminDb db, ICurrentAdmin admin, Guid id, bool operatorView, CancellationToken ct)
    {
        if (operatorView && !admin.Has(Security.Permission.Operator)) throw new AppException(403, "forbidden");
        var req = await db.SupportRequests.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);
        if (req is null || (!operatorView && req.TenantId != admin.TenantId)) throw AppException.NotFound("support_request_not_found");
        return req;
    }
}

/// <summary>A message in the request's thread, from the tenant (customer) or the operator; the other side is told by email.</summary>
public sealed record ReplySupportRequest(Guid Id, string Body, bool Operator = false, string? Status = null) : IRequest<SupportRequestDto>, IRetryOnConflict;

public sealed class ReplySupportRequestHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder, IEmailSender email, ITextResources text, IPublicUrl publicUrl, ISender mediator, ICurrentSessionId session)
    : IRequestHandler<ReplySupportRequest, SupportRequestDto>
{
    public async Task<SupportRequestDto> Handle(ReplySupportRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Body) || r.Body.Length > 10_000) throw AppException.Invalid("body_invalid", "body");
        var req = await SupportAccess.FindAsync(db, admin, r.Id, r.Operator, ct);
        var messageId = session.NewRowId("support.reply");
        if (await db.SupportMessages.AnyAsync(m => m.Id == messageId, ct)) return await mediator.Send(new GetSupportRequest(req.Id, r.Operator), ct);
        if (req.Status == SupportStatus.Closed) throw new AppException(409, "support_request_closed");
        var now = clock.UtcNow;
        db.SupportMessages.Add(new SupportMessage
        {
            Id = messageId, RequestId = req.Id, TenantId = req.TenantId, CreatedBy = admin.Sub, AuthorSub = admin.Sub, AuthorName = admin.DisplayName,
            AuthorSide = r.Operator ? AuthorSide.Operator : AuthorSide.Customer, Body = r.Body.Trim(),
        });
        if (r.Operator)
        {
            req.FirstResponseAt ??= now;
            // An answer is what a nudge asks for.
            req.AnswerNudge(NudgeStep.Actioned, admin.Sub, admin.DisplayName, now);
            req.Status = r.Status is null ? SupportStatus.WaitingCustomer : ParseStatus(r.Status);
            if (req.AssignedTo is null)
            {
                req.AssignedTo = admin.Sub;
                req.AssignedToName = admin.DisplayName;
            }
        }
        else if (req.Status is SupportStatus.WaitingCustomer or SupportStatus.Resolved)
        {
            req.Status = SupportStatus.InProgress;
        }
        req.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync(r.Operator ? "support.operator.reply" : "support.reply", "support", req.Number, req.Title, true, ct: ct);
        if (r.Operator && email.Enabled)
        {
            var lang = req.Contact.PreferredLanguage;
            var args = new Dictionary<string, string> { ["number"] = req.Number, ["title"] = req.Title, ["body"] = r.Body.Trim(), ["link"] = publicUrl.Value.TrimEnd('/') + "/support/" + req.Id };
            await email.SendAsync([req.Contact.Email], text.Get(lang, "email.supportReply.subject", args), text.Get(lang, "email.supportReply.body", args), ct);
        }
        return await mediator.Send(new GetSupportRequest(req.Id, r.Operator), ct);
    }

    public static SupportStatus ParseStatus(string s) =>
        Enum.TryParse<SupportStatus>(s, false, out var v) && Enum.IsDefined(v) ? v : throw AppException.Invalid("status_invalid", "status");
}

/// <summary>
/// Nudge support on an open request (docs/11 M-188): a reason, a note when the reason is "Other", and files that were attached to the request first.
/// </summary>
public sealed record NudgeSupportRequest(Guid Id, string Reason, string? Note, IReadOnlyList<Guid>? AttachmentIds = null) : IRequest<SupportRequestDto>, IRetryOnConflict;

public sealed class NudgeSupportRequestHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder, ISender mediator) : IRequestHandler<NudgeSupportRequest, SupportRequestDto>
{
    public async Task<SupportRequestDto> Handle(NudgeSupportRequest r, CancellationToken ct)
    {
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        if (!SupportRules.NudgeReasons.Contains(r.Reason)) throw AppException.Invalid("nudge_reason_invalid", "reason");
        if (note is { Length: > 1000 }) throw AppException.Invalid("too_long", "note");
        if (note is null && r.Reason == SupportRules.OtherReason) throw AppException.Invalid("nudge_note_required", "note");
        var req = await SupportAccess.FindAsync(db, admin, r.Id, false, ct);
        if (req.Status is SupportStatus.Closed or SupportStatus.Resolved) throw new AppException(409, "support_request_closed");
        if (req.Nudges.Count(n => n.Step == NudgeStep.Nudged) >= SupportRules.MaxNudges) throw AppException.Invalid("too_many_nudges", null);
        var files = (r.AttachmentIds ?? []).Distinct().ToList();
        if (files.Any(f => req.Attachments.All(a => a.Id != f))) throw AppException.Invalid("attachment_not_found", "attachmentIds");
        var now = clock.UtcNow;
        req.Nudges = [.. req.Nudges, new SupportNudge { Step = NudgeStep.Nudged, At = now, By = admin.Sub, ByName = admin.DisplayName, Reason = r.Reason, Note = note, AttachmentIds = files.Count == 0 ? null : files }];
        req.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("support.nudge", "support", req.Number, req.Title, true, details: new Dictionary<string, string> { ["reason"] = r.Reason }, ct: ct);
        return await mediator.Send(new GetSupportRequest(req.Id), ct);
    }
}

public sealed record CloseSupportRequest(Guid Id) : IRequest<SupportRequestDto>, IRetryOnConflict;

public sealed class CloseSupportRequestHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder, ISender mediator) : IRequestHandler<CloseSupportRequest, SupportRequestDto>
{
    public async Task<SupportRequestDto> Handle(CloseSupportRequest r, CancellationToken ct)
    {
        var req = await SupportAccess.FindAsync(db, admin, r.Id, false, ct);
        if (req.Status != SupportStatus.Closed)
        {
            req.Status = SupportStatus.Closed;
            req.UpdatedAt = clock.UtcNow;
            await db.SaveChangesAsync(ct);
            await recorder.RecordAsync("support.close", "support", req.Number, req.Title, true, ct: ct);
        }
        return await mediator.Send(new GetSupportRequest(req.Id), ct);
    }
}

public sealed record AddSupportAttachment(Guid Id, string FileName, string ContentType, byte[] Content, bool Operator = false) : IRequest<AttachmentDto>, IRetryOnConflict;

public sealed class AddSupportAttachmentHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder) : IRequestHandler<AddSupportAttachment, AttachmentDto>
{
    public async Task<AttachmentDto> Handle(AddSupportAttachment r, CancellationToken ct)
    {
        var name = SupportRules.SafeFileName(r.FileName);
        if (r.Content.Length is 0 or > SupportRules.MaxAttachmentBytes) throw AppException.Invalid("file_size_invalid", "file");
        var type = r.ContentType.Split(';')[0].Trim();
        if (!SupportRules.AllowedTypes.Contains(type)) throw AppException.Invalid("file_type_not_allowed", "file");
        var req = await SupportAccess.FindAsync(db, admin, r.Id, r.Operator, ct);
        if (req.Status == SupportStatus.Closed) throw new AppException(409, "support_request_closed");
        var hash = Convert.ToHexString(SHA256.HashData(r.Content));
        // Sent again after the answer was lost: the file is there already.
        if (req.Attachments.FirstOrDefault(a => a.Sha256 == hash && a.FileName == name) is { } same) return new AttachmentDto(same.Id, same.FileName, same.ContentType, same.Size);
        if (req.Attachments.Count >= SupportRules.MaxAttachments) throw AppException.Invalid("too_many_attachments", "file");
        var meta = new SupportAttachment { FileName = name, ContentType = type, Size = r.Content.Length, Sha256 = hash };
        db.SupportAttachmentBlobs.Add(new SupportAttachmentBlob { Id = meta.Id, RequestId = req.Id, TenantId = req.TenantId, CreatedBy = admin.Sub, Content = r.Content });
        req.Attachments = [.. req.Attachments, meta];
        req.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("support.attachment.add", "support", req.Number, name, true,
            details: new Dictionary<string, string> { ["size"] = meta.Size.ToString(CultureInfo.InvariantCulture), ["sha256"] = meta.Sha256 }, ct: ct);
        return new AttachmentDto(meta.Id, meta.FileName, meta.ContentType, meta.Size);
    }
}

public sealed record AttachmentFile(string FileName, string ContentType, byte[] Content);

public sealed record GetSupportAttachment(Guid Id, Guid AttachmentId, bool Operator = false) : IRequest<AttachmentFile>;

public sealed class GetSupportAttachmentHandler(IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetSupportAttachment, AttachmentFile>
{
    public async Task<AttachmentFile> Handle(GetSupportAttachment r, CancellationToken ct)
    {
        var req = await SupportAccess.FindAsync(db, admin, r.Id, r.Operator, ct);
        var meta = req.Attachments.FirstOrDefault(a => a.Id == r.AttachmentId) ?? throw AppException.NotFound("attachment_not_found");
        var blob = await db.SupportAttachmentBlobs.AsNoTracking().FirstOrDefaultAsync(b => b.Id == meta.Id && b.RequestId == req.Id, ct) ?? throw AppException.NotFound("attachment_not_found");
        return new AttachmentFile(meta.FileName, meta.ContentType, blob.Content);
    }
}

/// <summary>Help articles before sending (spec 6.10): message-center posts that match the words of the title.</summary>
public sealed record SuggestArticles(string Q) : IRequest<IReadOnlyList<PostDto>>;

public sealed class SuggestArticlesHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<SuggestArticles, IReadOnlyList<PostDto>>
{
    public async Task<IReadOnlyList<PostDto>> Handle(SuggestArticles r, CancellationToken ct)
    {
        var words = (r.Q ?? "").Split([' ', ',', '.', ';', ':', '-', '/'], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 3).Take(10).ToList();
        if (words.Count == 0) return [];
        var posts = await PostRules.Visible(db, admin.TenantId, clock.UtcNow).ToListAsync(ct);
        return posts
            .Select(p => (p, score: words.Count(w => p.Title.Values.Any(t => t.Contains(w, StringComparison.CurrentCultureIgnoreCase))) * 3
                + words.Count(w => p.Body.Values.Any(t => t.Contains(w, StringComparison.CurrentCultureIgnoreCase)))))
            .Where(x => x.score > 0).OrderByDescending(x => x.score).ThenByDescending(x => x.p.PublishedAt).Take(5)
            .Select(x => PostRules.ToDto(x.p, null, admin.Locale, clock.UtcNow)).ToList();
    }
}
