using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Reports;

/// <summary>One people-experience category (A-082): how many enabled members did it in the period, and which products measure it.</summary>
public sealed record AdoptionCategory(string Key, bool Measured, int ActiveUsers, double? Percent, IReadOnlyList<string> Products);

/// <summary>
/// Adoption score (inventory A-082, like Microsoft 365 Adoption Score › People experiences). <paramref name="Score"/> is the mean of the
/// measured categories' percentages (0–100); <paramref name="People"/> is the enabled members BlueID counts.
/// </summary>
public sealed record AdoptionDto(string Period, SourceDto<int> People, double? Score, IReadOnlyList<AdoptionCategory> Categories, IReadOnlyList<SourceDto<IReadOnlyList<string>>> Sources);

public static class AdoptionRules
{
    /// <summary>The report every product provides for adoption (contract 10.3) and its category columns.</summary>
    public const string Report = "adoption";

    public static readonly string[] Categories = ["communication", "meetings", "contentCollaboration", "teamwork", "mobility"];

    public static readonly string[] Periods = ["D7", "D30"];

    /// <summary>Most report pages read from one product (100 000 people at a page of 1 000); beyond that the score would be partial.</summary>
    public const int MaxPages = 100;
}

public sealed record GetAdoption(string Period) : IRequest<AdoptionDto>;

public sealed class GetAdoptionHandler(IProductAdmin products, IBlueIdAdmin blueId) : IRequestHandler<GetAdoption, AdoptionDto>
{
    public async Task<AdoptionDto> Handle(GetAdoption r, CancellationToken ct)
    {
        if (!AdoptionRules.Periods.Contains(r.Period, StringComparer.Ordinal)) throw AppException.Invalid("period_unsupported", "period");
        var overviewTask = blueId.GetOverviewAsync(ct);
        var perProduct = await Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await ReadAsync(p.Key, r.Period, ct))));
        var overview = await overviewTask;
        var people = overview.Map(o => Math.Max(0, o.Members - o.Disabled));

        // Categories → the people active in them, across products (a person counts once however many products saw them).
        var active = AdoptionRules.Categories.ToDictionary(c => c, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        var measuredBy = AdoptionRules.Categories.ToDictionary(c => c, _ => new List<string>(), StringComparer.Ordinal);
        var sources = new List<SourceDto<IReadOnlyList<string>>>();
        foreach (var (product, result) in perProduct)
        {
            var mapped = result.Map<IReadOnlyList<string>>(x => x.Categories);
            sources.Add(SourceDto.From(product.Key, mapped, product.AdminCenterUrl));
            if (!result.IsOk) continue;
            foreach (var c in result.Value!.Categories) measuredBy[c].Add(product.Name);
            foreach (var (user, cats) in result.Value.Active)
            {
                foreach (var c in cats) active[c].Add(user);
            }
        }

        var denominator = people.IsOk ? people.Value : 0;
        var categories = AdoptionRules.Categories.Select(c =>
        {
            var measured = measuredBy[c].Count > 0;
            var count = active[c].Count;
            double? percent = measured && denominator > 0 ? Math.Round(Math.Min(100.0, count * 100.0 / denominator), 1) : null;
            return new AdoptionCategory(c, measured, count, percent, measuredBy[c]);
        }).ToList();
        var scored = categories.Where(c => c.Percent is not null).Select(c => c.Percent!.Value).ToList();
        double? score = scored.Count > 0 ? Math.Round(scored.Average(), 0) : null;
        return new AdoptionDto(r.Period, SourceDto.From(Systems.BlueId, people), score, categories, sources);
    }

    private sealed record ProductAdoption(IReadOnlyList<string> Categories, IReadOnlyList<(string User, IReadOnlyList<string> Categories)> Active);

    /// <summary>All pages of the product's <c>adoption</c> report: the categories it measures (its columns) and who was active in each.</summary>
    private async Task<SourceResult<ProductAdoption>> ReadAsync(string product, string period, CancellationToken ct)
    {
        List<string>? categories = null;
        var activeUsers = new List<(string, IReadOnlyList<string>)>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await products.GetReportAsync(product, AdoptionRules.Report, period, cursor, ct);
            if (!page.IsOk) return page.Map<ProductAdoption>(_ => null!);
            categories ??= page.Value!.Columns.Where(c => AdoptionRules.Categories.Contains(c.Key, StringComparer.Ordinal)).Select(c => c.Key).ToList();
            foreach (var row in page.Value!.Rows)
            {
                if (!row.TryGetValue("user", out var u) || u.ValueKind != JsonValueKind.Object || !u.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) continue;
                var did = categories.Where(c => row.TryGetValue(c, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n > 0).ToList();
                if (did.Count > 0) activeUsers.Add((id.GetString()!, did));
            }
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && ++pages < AdoptionRules.MaxPages);
        return SourceResult<ProductAdoption>.Ok(new ProductAdoption(categories ?? [], activeUsers));
    }
}
