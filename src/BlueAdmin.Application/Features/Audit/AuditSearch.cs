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
public sealed record SearchAudit(DateTimeOffset? From, DateTimeOffset? To, string? Actor, string? Action, IReadOnlyList<string>? Services, string? Q, int Top, string? Cursor) : IRequest<AuditSearchDto>
{
    /// <summary>Gives everything one reading of the sources settled, not only <see cref="Top"/> entries: an export then asks each source once per page of the busiest one.</summary>
    public bool Everything { get; init; }
}

public static class AuditRules
{
    public const string Admin = "ADMIN";
    public const int MaxDays = 90;
    public const int MaxExportRows = 50_000;

    /// <summary>Most entries any source gives in one read (contract 11; BlueID and BlueAdmin's own log are the same).</summary>
    public const int MaxFetch = 500;

    /// <summary>Keyset cursor across sources: the time of the last entry shown and the ids shown within the millisecond from it (sources are asked up to its end).</summary>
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
        var top = Math.Clamp(r.Top, 1, AuditRules.MaxFetch);
        var cursor = r.Cursor is null ? null : AuditRules.Decode(r.Cursor);
        // Each source is asked for entries up to (and including) the cursor's time; the ones already shown are skipped.
        var upper = cursor is null ? to : cursor.Before.AddMilliseconds(1);
        var seen = new HashSet<string>(cursor?.SeenAtBefore ?? [], StringComparer.Ordinal);
        var wanted = r.Services is { Count: > 0 } ? new HashSet<string>(r.Services, StringComparer.Ordinal) : null;
        bool Wants(string s) => wanted is null || wanted.Contains(s);
        // One more than the page needs, so a source with exactly a page of entries is told from one with more.
        var fetch = Math.Min(top + seen.Count + 1, AuditRules.MaxFetch);
        // How far back every source has been read: one that has more was read only down to the oldest entry it gave.
        var horizon = DateTimeOffset.MinValue;
        var hasMore = false;
        void ReadTo(IReadOnlyList<AuditEntryDto> given, bool more)
        {
            if (given.Count == 0 || (!more && given.Count < fetch)) return;
            hasMore = true;
            var oldest = given.Min(e => e.OccurredAt);
            if (oldest > horizon) horizon = oldest;
        }

        var tasks = products.Products.Where(p => Wants(p.Key)).Select(async p =>
        {
            var res = await products.GetAuditAsync(p.Key, new AuditQuery(from, upper, r.Actor, r.Action, null, r.Q, fetch, null), ct);
            var items = res.Map<IReadOnlyList<AuditEntryDto>>(json =>
                json.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array
                    ? arr.Deserialize<List<ProductAuditItem>>(Json)!.Select(i => AuditRules.FromProduct(p.Key, i)).ToList()
                    : []);
            var more = res.IsOk && res.Value.TryGetProperty("nextCursor", out var n) && n.ValueKind == JsonValueKind.String;
            return (Service: p.Key, p.Name, Items: items, More: more, p.AdminCenterUrl);
        }).ToList();

        var sources = new List<AuditSourceDto>();
        var all = new List<AuditEntryDto>();
        if (Wants(AuditRules.Admin))
        {
            var own = await mediator.Send(new ListAdminActions(from, upper, r.Actor, r.Action, r.Q, fetch, null), ct);
            var mine = own.Items.Select(AuditRules.FromAdmin).ToList();
            all.AddRange(mine);
            ReadTo(mine, own.NextCursor is not null);
            sources.Add(new AuditSourceDto(AuditRules.Admin, "BlueAdmin", new SourceDto<int>(AuditRules.Admin, "Ok", own.Items.Count, null, null, null, null)));
        }
        foreach (var x in await Task.WhenAll(tasks))
        {
            if (x.Items.IsOk)
            {
                // A product may give the system's own entries for a person it does not know.
                all.AddRange(x.Items.Value!.Where(e => r.Actor is null || string.Equals(e.ActorId, r.Actor, StringComparison.OrdinalIgnoreCase)));
                ReadTo(x.Items.Value!, x.More);
            }
            sources.Add(new AuditSourceDto(x.Service, x.Name, SourceDto.From(x.Service, x.Items.Map(v => v.Count), x.AdminCenterUrl)));
        }
        if (Wants(Systems.BlueId))
        {
            // BlueID's own log (contract 1.23, B-13): filtered there by action and actor id; the free text is matched here.
            var actorId = Guid.TryParse(r.Actor, out _) ? r.Actor : null;
            var res = r.Actor is not null && actorId is null
                ? SourceResult<IReadOnlyList<BlueIdAuditEntry>>.Ok([])
                : await blueIdAdmin.ListAuditLogsAsync(r.Action, actorId, from, upper, fetch, ct);
            var read = res.Map<IReadOnlyList<AuditEntryDto>>(l => l.Select(AuditRules.FromBlueId).ToList());
            if (read.IsOk) ReadTo(read.Value!, false);
            var items = read.Map<IReadOnlyList<AuditEntryDto>>(l => l.Where(e => AuditRules.Matches(e, r.Q)).ToList());
            if (items.IsOk) all.AddRange(items.Value!);
            sources.Add(new AuditSourceDto(Systems.BlueId, "BlueID", SourceDto.From(Systems.BlueId, items.Map(v => v.Count))));
        }

        // Entries between the cursor's time and the end of its millisecond were on an earlier page; those before the horizon wait for a later
        // one, because a source with more may have newer entries than them.
        var merged = all.Where(e => e.OccurredAt >= from && e.OccurredAt >= horizon && (cursor is null ? e.OccurredAt < upper : e.OccurredAt <= cursor.Before) && !seen.Contains(e.Id))
            .OrderByDescending(e => e.OccurredAt).ThenBy(e => e.Id, StringComparer.Ordinal)
            .ToList();
        var size = r.Everything ? int.MaxValue : top;
        var page = merged.Take(size).ToList();
        string? next = null;
        if (merged.Count > size || hasMore)
        {
            // A page can come out short, even empty, when BlueID's entries do not match the text: the next one goes on from where reading stopped.
            var last = merged.Count > size ? page[^1].OccurredAt : horizon;
            var end = last.AddMilliseconds(1);
            var atLast = page.Where(e => e.OccurredAt < end).Select(e => e.Id);
            if (cursor is not null && cursor.Before < end) atLast = atLast.Concat(cursor.SeenAtBefore);
            var ids = atLast.Distinct(StringComparer.Ordinal).ToList();
            // A source gave all it can and nothing was new: more entries at one moment than one read gives. Go on before that moment, or paging never ends.
            next = AuditRules.Encode(cursor is not null && last >= cursor.Before && page.Count == 0
                ? new AuditRules.Cursor(cursor.Before.AddMilliseconds(-1), [])
                : new AuditRules.Cursor(last, ids));
        }
        return new AuditSearchDto(page, sources, next, from, to);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

/// <summary>CSV of a search, every page (spec 6.9), UTF-8 with BOM; formula-like cells are neutralised. One audit row, with the period and the filters.</summary>
public sealed record ExportAudit(SearchAudit Query) : IRequest<string>;

public sealed class ExportAuditHandler(ISender mediator, IActionRecorder recorder) : IRequestHandler<ExportAudit, string>
{
    /// <summary>Below <see cref="AuditRules.MaxFetch"/>, so entries already seen at the cursor's time do not crowd out new ones.</summary>
    private const int PageSize = 400;

    public async Task<string> Handle(ExportAudit r, CancellationToken ct)
    {
        var sb = new StringBuilder(Users.Csv.Bom);
        sb.Append("occurredAt,service,actorType,actorId,actorName,action,actionLabel,targetType,targetId,targetName,result,ip,details\r\n");
        string? cursor = null;
        var count = 0;
        var answering = new HashSet<string>(StringComparer.Ordinal);
        AuditSearchDto? first = null;
        do
        {
            var page = await mediator.Send(r.Query with { Top = PageSize, Cursor = cursor, Everything = true }, ct);
            first ??= page;
            // A source that stops answering halfway would leave a file that looks complete.
            if (page.Sources.Any(s => !s.Source.Ok && answering.Contains(s.Service))) throw new AppException(503, "source_unavailable");
            answering.UnionWith(page.Sources.Where(s => s.Source.Ok).Select(s => s.Service));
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
        var filters = new Dictionary<string, string>
        {
            ["rows"] = count.ToString(CultureInfo.InvariantCulture),
            ["from"] = first.From.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), ["to"] = first.To.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            ["services"] = r.Query.Services is { Count: > 0 } s ? string.Join(' ', s) : "all",
            ["missing"] = string.Join(' ', first.Sources.Where(x => !x.Source.Ok).Select(x => x.Service)),
        };
        if (r.Query.Actor is not null) filters["actor"] = r.Query.Actor;
        if (r.Query.Action is not null) filters["action"] = r.Query.Action;
        if (r.Query.Q is not null) filters["q"] = r.Query.Q;
        await recorder.RecordAsync("audit.export", "audit", "search", null, true, details: filters, ct: ct);
        return sb.ToString();
    }
}
