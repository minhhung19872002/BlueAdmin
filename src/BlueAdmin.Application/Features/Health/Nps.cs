using System.Globalization;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Health;

/// <summary>
/// Answers to "How likely are you to recommend …?" (0–10): 9–10 promote, 7–8 are passive, 0–6 detract. <paramref name="Score"/> is the share of
/// promoters minus that of detractors, −100 to 100. With fewer than <see cref="GetNps.MinResponses"/> answers only their number is told.
/// </summary>
public sealed record NpsResult(int Responses, int? Promoters, int? Passives, int? Detractors, int? Score);

public sealed record NpsProduct(string Product, string Name, SourceDto<bool> Data, NpsResult? Result);

/// <param name="From">First UTC day of the week, <c>yyyy-MM-dd</c>.</param>
public sealed record NpsWeek(string From, string To, NpsResult Result);

public sealed record NpsTopic(string Topic, string Name, NpsResult Result);

/// <summary>Product feedback › Insights: the surveys the products run among the organization's people (docs/11 M-290, contract 10.5).</summary>
public sealed record NpsDto(string Period, NpsResult Total, IReadOnlyList<NpsProduct> Products, IReadOnlyList<NpsWeek> Weeks, IReadOnlyList<NpsTopic> Topics, int MinResponses);

public sealed record GetNps(string Period, string? Service) : IRequest<NpsDto>
{
    /// <summary>The optional report of contract 10.5.</summary>
    public const string Report = "nps";

    /// <summary>Fewest answers a score is made of: fewer say little, and would point at persons.</summary>
    public const int MinResponses = 10;

    public static readonly string[] Periods = ["D7", "D30", "D90"];
}

public sealed class GetNpsHandler(IProductAdmin products, IClock clock) : IRequestHandler<GetNps, NpsDto>
{
    private const int MaxPages = 100;

    private sealed record Row(DateOnly Day, string? Topic, int Promoters, int Passives, int Detractors);

    public async Task<NpsDto> Handle(GetNps r, CancellationToken ct)
    {
        if (!GetNps.Periods.Contains(r.Period, StringComparer.Ordinal)) throw AppException.Invalid("period_unsupported", "period");
        var targets = products.Products.Where(p => r.Service is null || p.Key == r.Service).ToList();
        if (r.Service is not null && targets.Count == 0) throw AppException.Invalid("field_invalid", "service");
        var read = await Task.WhenAll(targets.Select(async p => (Product: p, Result: await ReadAsync(p.Key, r.Period, ct))));
        var all = read.Where(x => x.Result.IsOk).SelectMany(x => x.Result.Value!.Select(row => (x.Product, Row: row))).ToList();

        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        var days = int.Parse(r.Period.AsSpan(1), CultureInfo.InvariantCulture);
        // Whole weeks back from today; the rest of the period is in the total only.
        var weeks = Enumerable.Range(0, days / 7).Select(i => (From: today.AddDays(-7 * i - 6), To: today.AddDays(-7 * i))).Reverse()
            .Select(w => new NpsWeek(Text(w.From), Text(w.To), Sum(all.Where(x => x.Row.Day >= w.From && x.Row.Day <= w.To).Select(x => x.Row)))).ToList();
        var topics = all.Where(x => x.Row.Topic is not null).GroupBy(x => (x.Product.Name, Topic: x.Row.Topic!))
            .Select(g => new NpsTopic(g.Key.Topic, g.Key.Name, Sum(g.Select(x => x.Row))))
            // The topics that need care come first; those with too few answers last.
            .OrderBy(t => t.Result.Score ?? 101).ThenByDescending(t => t.Result.Responses).ThenBy(t => t.Topic, StringComparer.Ordinal).ToList();
        return new NpsDto(r.Period, Sum(all.Select(x => x.Row)),
            read.Select(x => new NpsProduct(x.Product.Key, x.Product.Name, SourceDto.From(x.Product.Key, x.Result.Map(_ => true), x.Product.AdminCenterUrl), x.Result.IsOk ? Sum(x.Result.Value!) : null)).ToList(),
            all.Count == 0 ? [] : weeks, topics, GetNps.MinResponses);
    }

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static NpsResult Sum(IEnumerable<Row> rows)
    {
        int promoters = 0, passives = 0, detractors = 0;
        foreach (var x in rows)
        {
            promoters += x.Promoters;
            passives += x.Passives;
            detractors += x.Detractors;
        }
        var n = promoters + passives + detractors;
        return n < GetNps.MinResponses
            ? new NpsResult(n, null, null, null, null)
            : new NpsResult(n, promoters, passives, detractors, (int)Math.Round((promoters - detractors) * 100.0 / n, MidpointRounding.AwayFromZero));
    }

    private async Task<SourceResult<List<Row>>> ReadAsync(string product, string period, CancellationToken ct)
    {
        var rows = new List<Row>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await products.GetReportAsync(product, GetNps.Report, period, cursor, ct);
            if (!page.IsOk) return page.Forward<List<Row>>();
            foreach (var row in page.Value!.Rows)
            {
                if (!row.TryGetValue("date", out var d) || d.ValueKind != JsonValueKind.String || !DateOnly.TryParseExact(d.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
                var topic = row.TryGetValue("topic", out var t) && t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()) ? t.GetString()!.Trim() : null;
                rows.Add(new Row(day, topic, Count(row, "promoters"), Count(row, "passives"), Count(row, "detractors")));
            }
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && ++pages < MaxPages);
        return SourceResult<List<Row>>.Ok(rows);
    }

    private static int Count(IReadOnlyDictionary<string, JsonElement> row, string key) =>
        row.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n > 0 ? n : 0;
}
