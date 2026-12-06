using System.Globalization;
using System.Text;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Audit;

public sealed record AuditEntryDto(string Id, string Service, DateTimeOffset OccurredAt, string ActorType, string? ActorId, string? ActorName, string Action, string? ActionLabel,
    string? TargetType, string? TargetId, string? TargetName, string Result, string? Ip, IReadOnlyDictionary<string, string> Details);

public sealed record AuditSourceDto(string Service, string Name, SourceDto<int> Source);

public sealed record AuditSearchDto(IReadOnlyList<AuditEntryDto> Items, IReadOnlyList<AuditSourceDto> Sources, string? NextCursor, DateTimeOffset From, DateTimeOffset To);

/// <summary>Search over BlueAdmin's own log, every product's log (contract 11) and BlueID's (request B-13), newest first (spec 6.9).</summary>
public sealed record SearchAudit(DateTimeOffset? From, DateTimeOffset? To, string? Actor, string? Action, IReadOnlyList<string>? Services, string? Q, int Top, string? Cursor) : IRequest<AuditSearchDto>;

public static class AuditRules
{
    public const string Admin = "ADMIN";
    public const int MaxDays = 90;
    public const int MaxExportRows = 50_000;

    /// <summary>Keyset cursor across sources: the time of the last entry shown and the ids shown at that very time.</summary>
    public sealed record Cursor(DateTimeOffset Before, IReadOnlyList<string> SeenAtBefore);

    public static string Encode(Cursor c) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(c));

    public static Cursor Decode(string s)
    {
        try
        {
            return JsonSerializer.Deserialize<Cursor>(Convert.FromBase64String(s)) ?? throw AppException.Invalid("cursor_invalid", "cursor");
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            throw AppException.Invalid("cursor_invalid", "cursor");
        }
    }

    public static (DateTimeOffset From, DateTimeOffset To) Range(DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now)
    {
        var t = to ?? now;
        var f = from ?? t.AddDays(-7);
        if (f >= t) throw AppException.Invalid("range_invalid", "from");
        if (t - f > TimeSpan.FromDays(MaxDays)) throw AppException.Invalid("range_too_large", "from");
        return (f, t);
    }

    public static AuditEntryDto FromProduct(string service, ProductAuditItem i) => new(service + ":" + i.Id, service, i.OccurredAt, i.Actor?.Type ?? "system", i.Actor?.Id, i.Actor?.DisplayName,
        i.Action, i.ActionLabel, i.Target?.Type, i.Target?.Id, i.Target?.DisplayName, i.Result, i.Ip, i.Details ?? []);

    public static AuditEntryDto FromBlueId(BlueIdAuditEntry e) => new(Systems.BlueId + ":" + e.Id.ToString(CultureInfo.InvariantCulture), Systems.BlueId, e.OccurredAt,
        e.ActorId is null ? "system" : "user", e.ActorId, e.ActorName, e.Action, null, e.Entity, e.EntityId, null, e.Result == "SUCCESS" ? "SUCCESS" : "FAILURE", e.Ip,
        new Dictionary<string, string>());

    public static bool Matches(AuditEntryDto e, string? q) => string.IsNullOrWhiteSpace(q)
        || new[] { e.Action, e.ActorName, e.TargetId, e.TargetName }.Any(v => v?.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase) == true);

    public static AuditEntryDto FromAdmin(AdminActionDto a) => new(Admin + ":" + a.Id.ToString("N"), Admin, a.At, "user", a.ActorSub, a.ActorName, a.Action, null,
        a.TargetType, a.Target, a.TargetName, a.Result == "SUCCESS" ? "SUCCESS" : "FAILURE", a.Ip, a.Details);
}

public sealed class SearchAuditHandler(IProductAdmin products, IBlueIdAdmin blueIdAdmin, ISender mediator, IClock clock) : IRequestHandler<SearchAudit, AuditSearchDto>
{
    public async Task<AuditSearchDto> Handle(SearchAudit r, CancellationToken ct)
    {
        var (from, to) = AuditRules.Range(r.From, r.To, clock.UtcNow);
        if (r.Q is { Length: > 200 }) throw AppException.Invalid("search_too_long", "q");
        var top = Math.Clamp(r.Top, 1, 500);
        var cursor = r.Cursor is null ? null : AuditRules.Decode(r.Cursor);
        // Each source is asked for entries up to (and including) the cursor's time; the ones already shown are skipped.
        var upper = cursor is null ? to : cursor.Before.AddMilliseconds(1);
        var seen = new HashSet<string>(cursor?.SeenAtBefore ?? [], StringComparer.Ordinal);
        var wanted = r.Services is { Count: > 0 } ? new HashSet<string>(r.Services, StringComparer.Ordinal) : null;
        bool Wants(string s) => wanted is null || wanted.Contains(s);
        var fetch = top + seen.Count;

        var tasks = products.Products.Where(p => Wants(p.Key)).Select(async p =>
        {
            var res = await products.GetAuditAsync(p.Key, new AuditQuery(from, upper, r.Actor, r.Action, null, r.Q, fetch, null), ct);
            var items = res.Map<IReadOnlyList<AuditEntryDto>>(json =>
                json.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array
                    ? arr.Deserialize<List<ProductAuditItem>>(Json)!.Select(i => AuditRules.FromProduct(p.Key, i)).ToList()
                    : []);
            return (Service: p.Key, p.Name, Items: items, p.AdminCenterUrl);
        }).ToList();

        var sources = new List<AuditSourceDto>();
        var all = new List<AuditEntryDto>();
        if (Wants(AuditRules.Admin))
        {
            var own = await mediator.Send(new ListAdminActions(from, upper, r.Actor, r.Action, r.Q, fetch, null), ct);
            all.AddRange(own.Items.Select(AuditRules.FromAdmin));
            sources.Add(new AuditSourceDto(AuditRules.Admin, "BlueAdmin", new SourceDto<int>(AuditRules.Admin, "Ok", own.Items.Count, null, null, null, null)));
        }
        foreach (var x in await Task.WhenAll(tasks))
        {
            if (x.Items.IsOk) all.AddRange(x.Items.Value!);
            sources.Add(new AuditSourceDto(x.Service, x.Name, SourceDto.From(x.Service, x.Items.Map(v => v.Count), x.AdminCenterUrl)));
        }
        if (Wants(Systems.BlueId))
        {
            // BlueID's own log (contract 1.23, B-13): filtered there by action and actor id; the free text is matched here.
            var actorId = Guid.TryParse(r.Actor, out _) ? r.Actor : null;
            var res = r.Actor is not null && actorId is null
                ? SourceResult<IReadOnlyList<BlueIdAuditEntry>>.Ok([])
                : await blueIdAdmin.ListAuditLogsAsync(r.Action, actorId, from, upper, Math.Min(fetch, 500), ct);
            var items = res.Map<IReadOnlyList<AuditEntryDto>>(l => l.Select(AuditRules.FromBlueId).Where(e => AuditRules.Matches(e, r.Q)).ToList());
            if (items.IsOk) all.AddRange(items.Value!);
            sources.Add(new AuditSourceDto(Systems.BlueId, "BlueID", SourceDto.From(Systems.BlueId, items.Map(v => v.Count))));
        }

        var merged = all.Where(e => e.OccurredAt >= from && e.OccurredAt < upper && !seen.Contains(e.Id))
            .OrderByDescending(e => e.OccurredAt).ThenBy(e => e.Id, StringComparer.Ordinal)
            .ToList();
        var page = merged.Take(top).ToList();
        string? next = null;
        if (merged.Count > top)
        {
            var last = page[^1].OccurredAt;
            var atLast = page.Where(e => e.OccurredAt == last).Select(e => e.Id);
            if (cursor is not null && cursor.Before == last) atLast = atLast.Concat(cursor.SeenAtBefore);
            next = AuditRules.Encode(new AuditRules.Cursor(last, atLast.Distinct(StringComparer.Ordinal).ToList()));
        }
        return new AuditSearchDto(page, sources, next, from, to);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

/// <summary>CSV of a search, every page (spec 6.9), UTF-8 with BOM; formula-like cells are neutralised.</summary>
public sealed record ExportAudit(SearchAudit Query) : IRequest<string>;

public sealed class ExportAuditHandler(ISender mediator) : IRequestHandler<ExportAudit, string>
{
    public async Task<string> Handle(ExportAudit r, CancellationToken ct)
    {
        var sb = new StringBuilder(Users.Csv.Bom);
        sb.Append("occurredAt,service,actorType,actorId,actorName,action,actionLabel,targetType,targetId,targetName,result,ip,details\r\n");
        string? cursor = null;
        var count = 0;
        do
        {
            var page = await mediator.Send(r.Query with { Top = 500, Cursor = cursor }, ct);
            foreach (var e in page.Items)
            {
                if (++count > AuditRules.MaxExportRows) throw AppException.Invalid("export_too_large", null);
                var details = string.Join("; ", e.Details.Select(kv => kv.Key + "=" + kv.Value));
                sb.Append(string.Join(',', new[]
                {
                    e.OccurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), e.Service, e.ActorType, e.ActorId, e.ActorName, e.Action, e.ActionLabel,
                    e.TargetType, e.TargetId, e.TargetName, e.Result, e.Ip, details,
                }.Select(Users.Csv.Escape))).Append("\r\n");
            }
            cursor = page.NextCursor;
        }
        while (cursor is not null);
        return sb.ToString();
    }
}
