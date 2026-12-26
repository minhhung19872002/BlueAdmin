using System.Globalization;
using System.Text;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Security;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Messages;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.OrgMessages;

/// <summary>Organizational messages (docs/11 M-273, M-274): drafts, approval, schedule and how many people they reached.</summary>
public static class OrgMessageRules
{
    public const int MaxTitle = 60;
    public const int MaxBody = 300;
    public const int MaxButton = 30;
    public const int MaxUrl = 2048;
    public const int MaxGroups = 20;
    public const int MaxNote = 500;
    public const int MaxMessages = 500;
    public static readonly TimeSpan MaxLength = TimeSpan.FromDays(365);
    public static readonly IReadOnlyList<string> Locales = ["en", "vi"];
    public static readonly IReadOnlyList<string> Objectives = ["ADOPTION", "ONBOARDING", "SECURITY", "SUSTAINABILITY", "TECH_UPDATES", "OTHER"];
    public static readonly IReadOnlyList<int> Repeats = [0, 1, 7, 30];

    /// <summary>A product that asked within this time shows the messages.</summary>
    public static readonly TimeSpan ReaderIsLive = TimeSpan.FromDays(7);

    /// <summary>What the admin sees: an approved message is scheduled, active or completed by the clock.</summary>
    public static string Status(OrgMessage m, DateTimeOffset now) => m.State switch
    {
        OrgMessageState.Approved => now < m.StartAt ? "SCHEDULED" : now < m.EndAt ? "ACTIVE" : "COMPLETED",
        // Nobody decided before it ended: sent back, so the writer can give it new dates.
        OrgMessageState.Pending when now >= m.EndAt => "REJECTED",
        _ => m.State.ToString().ToUpperInvariant(),
    };

    public static bool Editable(OrgMessage m, DateTimeOffset now) => m.State is OrgMessageState.Draft or OrgMessageState.Rejected || (m.State == OrgMessageState.Pending && now >= m.EndAt);

    public static LocalizedText Text(IReadOnlyDictionary<string, string>? values, int max, string field)
    {
        var text = new LocalizedText();
        foreach (var (locale, value) in values ?? new Dictionary<string, string>())
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (!Locales.Contains(locale, StringComparer.Ordinal)) throw AppException.Invalid("locale_invalid", field);
            var v = value.Trim();
            text[locale] = v.Length <= max ? v : throw AppException.Invalid("too_long", field);
        }
        return text;
    }

    /// <summary>What a draft may lack and a message people see may not.</summary>
    public static void RequireComplete(OrgMessage m, DateTimeOffset now)
    {
        if (m.Title.Count == 0) throw AppException.Invalid("org_message_text_required", "title");
        // Someone who reads one language gets the whole message in it.
        if (!m.Title.Keys.Order(StringComparer.Ordinal).SequenceEqual(m.Body.Keys.Order(StringComparer.Ordinal), StringComparer.Ordinal)) throw AppException.Invalid("org_message_text_required", "body");
        if (m.ButtonUrl is null != (m.ButtonText.Count == 0) || (m.ButtonUrl is not null && m.Title.Keys.Any(l => !m.ButtonText.ContainsKey(l))))
            throw AppException.Invalid("org_message_button_incomplete", "buttonText");
        if (m.Products.Count == 0) throw AppException.Invalid("org_message_products_required", "products");
        if (m.EndAt <= now) throw AppException.Invalid("org_message_ended", "endAt");
    }
}

public sealed record OrgMessageDto(Guid Id, IReadOnlyDictionary<string, string> Title, IReadOnlyDictionary<string, string> Body, IReadOnlyDictionary<string, string> ButtonText,
    string? ButtonUrl, IReadOnlyList<string> Products, IReadOnlyList<OrgMessageGroup> Groups, DateTimeOffset StartAt, DateTimeOffset EndAt, bool Urgent, string Status,
    string? AuthorName, DateTimeOffset CreatedAt, string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionNote, int Shown, int Clicked, int Dismissed,
    string Objective, int RepeatDays, DateTimeOffset UpdatedAt);

public sealed record OrgMessageProduct(string Product, bool ShowsMessages, DateTimeOffset? LastReadAt);

public sealed record OrgMessagesDto(IReadOnlyList<OrgMessageDto> Messages, IReadOnlyList<OrgMessageProduct> Products, bool CanWrite, bool CanApprove);

public sealed record GetOrgMessages : IRequest<OrgMessagesDto>;

public sealed class GetOrgMessagesHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<GetOrgMessages, OrgMessagesDto>
{
    public async Task<OrgMessagesDto> Handle(GetOrgMessages request, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var list = await db.OrgMessages.AsNoTracking().Where(m => m.TenantId == admin.TenantId && m.DeletedAt == null).OrderByDescending(m => m.CreatedAt).ToListAsync(ct);
        // People, not views: someone who saw it in two products counts once.
        var counts = await db.OrgMessageReceipts.AsNoTracking().Where(r => r.TenantId == admin.TenantId).GroupBy(r => r.MessageId)
            .Select(g => new
            {
                g.Key,
                Shown = g.Where(r => r.ShownAt != null).Select(r => r.UserSub).Distinct().Count(),
                Clicked = g.Where(r => r.ClickedAt != null).Select(r => r.UserSub).Distinct().Count(),
                Dismissed = g.Where(r => r.DismissedAt != null).Select(r => r.UserSub).Distinct().Count(),
            }).ToDictionaryAsync(x => x.Key, ct);
        var readers = await db.OrgMessageReaders.AsNoTracking().Where(r => r.TenantId == admin.TenantId).ToDictionaryAsync(r => r.Product, r => r.LastReadAt, ct);
        return new OrgMessagesDto(
            list.Select(m =>
            {
                var c = counts.GetValueOrDefault(m.Id);
                return new OrgMessageDto(m.Id, m.Title, m.Body, m.ButtonText, m.ButtonUrl, m.Products, m.Groups, m.StartAt, m.EndAt, m.Urgent, OrgMessageRules.Status(m, now),
                    m.AuthorName, m.CreatedAt, m.DecidedByName, m.DecidedAt, m.DecisionNote, c?.Shown ?? 0, c?.Clicked ?? 0, c?.Dismissed ?? 0,
                    m.Objective, m.RepeatDays, m.UpdatedAt ?? m.CreatedAt);
            }).ToList(),
            Systems.Products.Select(p => new OrgMessageProduct(p, readers.TryGetValue(p, out var at) && now - at < OrgMessageRules.ReaderIsLive, readers.TryGetValue(p, out var last) ? last : null)).ToList(),
            admin.Has(Permission.OrgMessagesWrite), admin.Has(Permission.OrgMessagesApprove));
    }
}

/// <summary>Saves a draft: new without an id, otherwise one that was not sent for approval or was sent back.</summary>
public sealed record SaveOrgMessage(Guid? Id, IReadOnlyDictionary<string, string>? Title, IReadOnlyDictionary<string, string>? Body, IReadOnlyDictionary<string, string>? ButtonText,
    string? ButtonUrl, IReadOnlyList<string>? Products, IReadOnlyList<OrgMessageGroup>? Groups, DateTimeOffset StartAt, DateTimeOffset EndAt, bool Urgent,
    string? Objective = null, int RepeatDays = 0, [property: System.Text.Json.Serialization.JsonIgnore] string? IfMatch = null) : IRequest<Guid>, IRetryOnConflict;

public sealed class SaveOrgMessageHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder, ICurrentSessionId session) : IRequestHandler<SaveOrgMessage, Guid>
{
    public async Task<Guid> Handle(SaveOrgMessage r, CancellationToken ct)
    {
        var title = OrgMessageRules.Text(r.Title, OrgMessageRules.MaxTitle, "title");
        if (title.Count == 0) throw AppException.Invalid("org_message_text_required", "title");
        var body = OrgMessageRules.Text(r.Body, OrgMessageRules.MaxBody, "body");
        var button = OrgMessageRules.Text(r.ButtonText, OrgMessageRules.MaxButton, "buttonText");
        var url = string.IsNullOrWhiteSpace(r.ButtonUrl) ? null : r.ButtonUrl.Trim();
        if (url is not null && (url.Length > OrgMessageRules.MaxUrl || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)) throw AppException.Invalid("url_invalid", "buttonUrl");
        var products = (r.Products ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (products.Any(p => !Systems.Products.Contains(p, StringComparer.Ordinal))) throw AppException.Invalid("product_unknown", "products");
        var groups = (r.Groups ?? []).Where(g => !string.IsNullOrWhiteSpace(g?.Id)).DistinctBy(g => g.Id, StringComparer.Ordinal).ToList();
        if (groups.Count > OrgMessageRules.MaxGroups || groups.Any(g => g.Id.Length > 128 || g.Name is null || g.Name.Length > 256)) throw AppException.Invalid("org_message_groups_invalid", "groups");
        if (r.EndAt <= r.StartAt || r.EndAt - r.StartAt > OrgMessageRules.MaxLength) throw AppException.Invalid("org_message_dates_invalid", "endAt");

        var objective = r.Objective ?? "OTHER";
        if (!OrgMessageRules.Objectives.Contains(objective, StringComparer.Ordinal)) throw AppException.Invalid("org_message_objective_invalid", "objective");
        if (!OrgMessageRules.Repeats.Contains(r.RepeatDays)) throw AppException.Invalid("org_message_repeat_invalid", "repeatDays");

        OrgMessage m;
        if (r.Id is { } id)
        {
            m = await db.OrgMessages.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == admin.TenantId && x.DeletedAt == null, ct) ?? throw AppException.NotFound("org_message_not_found");
            if (!OrgMessageRules.Editable(m, clock.UtcNow)) throw AppException.Conflict("org_message_not_editable");
            Versions.Check(r.IfMatch, m.UpdatedAt ?? m.CreatedAt);
        }
        else
        {
            var newId = session.NewRowId("orgMessage");
            if (await db.OrgMessages.AnyAsync(x => x.Id == newId, ct)) return newId;
            if (await db.OrgMessages.CountAsync(x => x.TenantId == admin.TenantId && x.DeletedAt == null, ct) >= OrgMessageRules.MaxMessages) throw AppException.Conflict("too_many_org_messages");
            m = new OrgMessage { Id = newId, TenantId = admin.TenantId, CreatedBy = admin.Sub, AuthorName = admin.DisplayName };
            db.OrgMessages.Add(m);
        }
        (m.Title, m.Body, m.ButtonText, m.ButtonUrl, m.Products, m.Groups) = (title, body, button, url, products, groups);
        // PostgreSQL keeps instants; an offset is the browser's business.
        (m.StartAt, m.EndAt, m.Urgent, m.State) = (r.StartAt.ToUniversalTime(), r.EndAt.ToUniversalTime(), r.Urgent, OrgMessageState.Draft);
        (m.Objective, m.RepeatDays) = (objective, r.RepeatDays);
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync(r.Id is null ? "orgMessage.create" : "orgMessage.update", "orgMessage", m.Id.ToString(), m.Title.Resolve("en"), true, ct: ct);
        return m.Id;
    }
}

public enum OrgMessageStep
{
    Submit,
    Approve,
    Reject,
    Cancel,
    Delete,
}

/// <summary>Moves a message on. Whoever may approve skips the queue with their own submission.</summary>
public sealed record MoveOrgMessage(Guid Id, OrgMessageStep Step, string? Note = null) : IRequest<Unit>, IRetryOnConflict;

public sealed class MoveOrgMessageHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder) : IRequestHandler<MoveOrgMessage, Unit>
{
    public async Task<Unit> Handle(MoveOrgMessage r, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        if (note?.Length > OrgMessageRules.MaxNote) throw AppException.Invalid("too_long", "note");
        var m = await db.OrgMessages.FirstOrDefaultAsync(x => x.Id == r.Id && x.TenantId == admin.TenantId && x.DeletedAt == null, ct) ?? throw AppException.NotFound("org_message_not_found");
        var from = m.State;
        var allowed = r.Step switch
        {
            OrgMessageStep.Submit => OrgMessageRules.Editable(m, now),
            OrgMessageStep.Approve or OrgMessageStep.Reject => from == OrgMessageState.Pending && now < m.EndAt,
            // Stops one that waits, is scheduled or is showing.
            OrgMessageStep.Cancel => from is OrgMessageState.Pending or OrgMessageState.Approved && now < m.EndAt,
            // What people can see is cancelled first.
            _ => !(from is OrgMessageState.Pending or OrgMessageState.Approved && now < m.EndAt),
        };
        if (!allowed) throw AppException.Conflict("org_message_state");
        var decided = r.Step is OrgMessageStep.Approve or OrgMessageStep.Reject || (r.Step == OrgMessageStep.Submit && admin.Has(Permission.OrgMessagesApprove));
        if (r.Step is OrgMessageStep.Submit or OrgMessageStep.Approve) OrgMessageRules.RequireComplete(m, now);
        switch (r.Step)
        {
            case OrgMessageStep.Submit: m.State = decided ? OrgMessageState.Approved : OrgMessageState.Pending; break;
            case OrgMessageStep.Approve: m.State = OrgMessageState.Approved; break;
            case OrgMessageStep.Reject: m.State = OrgMessageState.Rejected; break;
            case OrgMessageStep.Cancel: m.State = OrgMessageState.Cancelled; break;
            default: m.DeletedAt = now; break;
        }
        if (decided) (m.DecidedBy, m.DecidedByName, m.DecidedAt, m.DecisionNote) = (admin.Sub, admin.DisplayName, now, note);
        else if (r.Step == OrgMessageStep.Submit) (m.DecidedBy, m.DecidedByName, m.DecidedAt, m.DecisionNote) = (null, null, null, null);
        await db.SaveChangesAsync(ct);
        // Who saw a message is not kept longer than the message.
        if (r.Step == OrgMessageStep.Delete) await db.OrgMessageReceipts.Where(x => x.MessageId == m.Id).ExecuteDeleteAsync(ct);
        await recorder.RecordAsync("orgMessage." + r.Step.ToString().ToLowerInvariant(), "orgMessage", m.Id.ToString(), m.Title.Resolve("en"), true,
            details: new Dictionary<string, string> { ["from"] = from.ToString(), ["to"] = m.State.ToString() }, ct: ct);
        return Unit.Value;
    }
}

/// <summary>People per day of a message (UTC days of the first time each saw or clicked it), per product.</summary>
public sealed record OrgMessageDay(DateOnly Date, string Product, int Shown, int Clicked, int Dismissed);

public sealed record GetOrgMessageActivity(Guid Id) : IRequest<IReadOnlyList<OrgMessageDay>>;

public sealed class GetOrgMessageActivityHandler(IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetOrgMessageActivity, IReadOnlyList<OrgMessageDay>>
{
    public async Task<IReadOnlyList<OrgMessageDay>> Handle(GetOrgMessageActivity r, CancellationToken ct)
    {
        if (!await db.OrgMessages.AnyAsync(m => m.Id == r.Id && m.TenantId == admin.TenantId && m.DeletedAt == null, ct)) throw AppException.NotFound("org_message_not_found");
        var of = db.OrgMessageReceipts.AsNoTracking().Where(x => x.MessageId == r.Id);
        var shown = await of.Where(x => x.ShownAt != null).GroupBy(x => new { Day = x.ShownAt!.Value.Date, x.Product }).Select(g => new { g.Key.Day, g.Key.Product, Count = g.Count() }).ToListAsync(ct);
        var clicked = await of.Where(x => x.ClickedAt != null).GroupBy(x => new { Day = x.ClickedAt!.Value.Date, x.Product }).Select(g => new { g.Key.Day, g.Key.Product, Count = g.Count() }).ToListAsync(ct);
        var dismissed = await of.Where(x => x.DismissedAt != null).GroupBy(x => new { Day = x.DismissedAt!.Value.Date, x.Product }).Select(g => new { g.Key.Day, g.Key.Product, Count = g.Count() }).ToListAsync(ct);
        return shown.Concat(clicked).Concat(dismissed).Select(x => (x.Day, x.Product)).Distinct().OrderByDescending(x => x.Day).ThenBy(x => x.Product, StringComparer.Ordinal)
            .Select(k => new OrgMessageDay(DateOnly.FromDateTime(k.Day), k.Product,
                shown.FirstOrDefault(x => x.Day == k.Day && x.Product == k.Product)?.Count ?? 0,
                clicked.FirstOrDefault(x => x.Day == k.Day && x.Product == k.Product)?.Count ?? 0,
                dismissed.FirstOrDefault(x => x.Day == k.Day && x.Product == k.Product)?.Count ?? 0)).ToList();
    }
}

/// <summary>How many times messages were seen, clicked and closed per day, over all messages: one person counts once per message and product.</summary>
public sealed record OrgMessageTotals(DateOnly Date, int Shown, int Clicked, int Dismissed);

/// <summary>The last <paramref name="Days"/> UTC days with today, oldest first and without gaps.</summary>
public sealed record GetOrgMessagesActivity(int Days) : IRequest<IReadOnlyList<OrgMessageTotals>>
{
    public static readonly IReadOnlyList<int> Periods = [7, 30, 90, 180];
}

public sealed class GetOrgMessagesActivityHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<GetOrgMessagesActivity, IReadOnlyList<OrgMessageTotals>>
{
    public async Task<IReadOnlyList<OrgMessageTotals>> Handle(GetOrgMessagesActivity r, CancellationToken ct)
    {
        if (!GetOrgMessagesActivity.Periods.Contains(r.Days)) throw AppException.Invalid("period_unsupported", "days");
        var first = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime).AddDays(1 - r.Days);
        var from = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var of = db.OrgMessageReceipts.AsNoTracking().Where(x => x.TenantId == admin.TenantId);
        var shown = await of.Where(x => x.ShownAt >= from).GroupBy(x => x.ShownAt!.Value.Date).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => DateOnly.FromDateTime(x.Key), x => x.Count, ct);
        var clicked = await of.Where(x => x.ClickedAt >= from).GroupBy(x => x.ClickedAt!.Value.Date).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => DateOnly.FromDateTime(x.Key), x => x.Count, ct);
        var dismissed = await of.Where(x => x.DismissedAt >= from).GroupBy(x => x.DismissedAt!.Value.Date).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => DateOnly.FromDateTime(x.Key), x => x.Count, ct);
        return Enumerable.Range(0, r.Days).Select(i => first.AddDays(i))
            .Select(d => new OrgMessageTotals(d, shown.GetValueOrDefault(d), clicked.GetValueOrDefault(d), dismissed.GetValueOrDefault(d))).ToList();
    }
}

public sealed record ExportOrgMessages : IRequest<string>;

public sealed class ExportOrgMessagesHandler(ISender mediator, IActionRecorder recorder) : IRequestHandler<ExportOrgMessages, string>
{
    public async Task<string> Handle(ExportOrgMessages request, CancellationToken ct)
    {
        var list = (await mediator.Send(new GetOrgMessages(), ct)).Messages;
        var sb = new StringBuilder(Csv.Bom).Append("title,status,products,groups,startAt,endAt,author,peopleShown,peopleClicked,peopleDismissed,clickthroughPercent,objective\r\n");
        foreach (var m in list)
        {
            var title = m.Title.TryGetValue("en", out var en) ? en : m.Title.Values.FirstOrDefault();
            sb.AppendJoin(',', Csv.Escape(title), m.Status, Csv.Escape(string.Join(' ', m.Products)), Csv.Escape(string.Join("; ", m.Groups.Select(g => g.Name))),
                m.StartAt.ToString("O", CultureInfo.InvariantCulture), m.EndAt.ToString("O", CultureInfo.InvariantCulture), Csv.Escape(m.AuthorName),
                m.Shown.ToString(CultureInfo.InvariantCulture), m.Clicked.ToString(CultureInfo.InvariantCulture), m.Dismissed.ToString(CultureInfo.InvariantCulture),
                m.Shown == 0 ? "" : Math.Round(m.Clicked * 100.0 / m.Shown, 1).ToString(CultureInfo.InvariantCulture), m.Objective).Append("\r\n");
        }
        await recorder.RecordAsync("orgMessage.export", "orgMessage", null, null, true, details: new Dictionary<string, string> { ["rows"] = list.Count.ToString(CultureInfo.InvariantCulture) }, ct: ct);
        return sb.ToString();
    }
}
