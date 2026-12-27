using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Reports;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Reports;

/// <summary>One people-experience category (A-082): how many enabled members did it in the period, and which products measure it.</summary>
public sealed record AdoptionCategory(string Key, bool Measured, int ActiveUsers, double? Percent, IReadOnlyList<string> Products);

/// <summary>
/// Adoption score (inventory A-082, like Microsoft 365 Adoption Score › People experiences). <paramref name="Score"/> is the mean of the
/// measured categories' percentages (0–100); <paramref name="People"/> is the enabled members BlueID counts.
/// </summary>
/// <param name="Partial">Products with more activity than is read: the score counts too few people.</param>
public sealed record AdoptionDto(
    string Period, SourceDto<int> People, double? Score, IReadOnlyList<AdoptionCategory> Categories, IReadOnlyList<SourceDto<IReadOnlyList<string>>> Sources,
    ExperienceDto Experience, IReadOnlyList<string> Partial);

/// <summary>
/// Technology experience (A-082, like Adoption Score › Network connectivity): real-time sessions the products measured and how many were
/// poor (contract 10.4). <paramref name="GoodPercent"/> is null when no product measured a session. <paramref name="Sources"/> lists the
/// products whose report failed (not those that simply do not provide it).
/// </summary>
public sealed record ExperienceDto(long Sessions, long PoorSessions, double? GoodPercent, IReadOnlyList<string> Products, IReadOnlyList<SourceDto<bool>> Sources);

public static class AdoptionRules
{
    /// <summary>The report every product provides for adoption (contract 10.3) and its category columns.</summary>
    public const string Report = "adoption";

    /// <summary>The optional connection-quality report (contract 10.4).</summary>
    public const string ExperienceReport = "experience";

    public static readonly string[] Categories = ["communication", "meetings", "contentCollaboration", "teamwork", "mobility"];

    public static readonly string[] Periods = ["D7", "D30"];

    /// <summary>Most report pages read from one product (100 000 people at a page of 1 000); beyond that the score would be partial.</summary>
    public const int MaxPages = 100;
}

/// <summary>The score of the organization, or of the members of <paramref name="GroupId"/> (docs/11 M-271: BlueAdmin counts the group's members).</summary>
public sealed record GetAdoption(string Period, string? GroupId = null) : IRequest<AdoptionDto>
{
    /// <summary>Most members of a group read (pages of BlueID's member list).</summary>
    public const int MaxGroupMembers = 5000;
}

public sealed class GetAdoptionHandler(IProductAdmin products, IBlueIdAdmin blueId, IBlueAdminDb db, ICurrentAdmin admin, IBlueIdDirectory directory, IClock clock) : IRequestHandler<GetAdoption, AdoptionDto>
{
    public async Task<AdoptionDto> Handle(GetAdoption r, CancellationToken ct)
    {
        if (!AdoptionRules.Periods.Contains(r.Period, StringComparer.Ordinal)) throw AppException.Invalid("period_unsupported", "period");
        // M-215: turned off in Settings › Org profile › Reports — nothing is read from the products.
        var privacy = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.ReportPrivacy).FirstOrDefaultAsync(ct);
        if (privacy is { AdoptionScore: false }) throw AppException.Conflict("adoption_score_off");
        var overviewTask = blueId.GetOverviewAsync(ct);
        var experienceTask = Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await ReadExperienceAsync(p.Key, r.Period, ct))));
        var perProduct = await Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await ReadAsync(products, p.Key, r.Period, ct))));
        var overview = await overviewTask;
        var people = overview.Map(o => Math.Max(0, o.Members - o.Disabled));
        HashSet<string>? members = null;
        if (!string.IsNullOrEmpty(r.GroupId))
        {
            var read = await GroupMembersAsync(r.GroupId, ct);
            people = read.Map(m => m.Count);
            members = read.IsOk ? read.Value : [];
        }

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
                if (members is not null && !members.Contains(user)) continue;
                foreach (var c in cats.Keys) active[c].Add(user);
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
        var partial = perProduct.Where(p => p.Result is { IsOk: true, Value.Partial: true }).Select(p => p.Product.Name).ToList();
        // Only a complete score of the whole organization is kept: a product that did not answer would make the line jump.
        if (score is { } value && partial.Count == 0 && string.IsNullOrEmpty(r.GroupId) && perProduct.All(p => p.Result.IsOk || p.Result.State == SourceState.NotConfigured || p.Result.ErrorCode == "report_not_found"))
            await KeepAsync(r.Period, value, categories, ct);
        return new AdoptionDto(r.Period, SourceDto.From(Systems.BlueId, people), score, categories, sources, Experience(await experienceTask), partial);
    }

    /// <summary>Remembers the score of the day, once, for the history (docs/11 M-270); rows older than a year go.</summary>
    private async Task KeepAsync(string period, double score, List<AdoptionCategory> categories, CancellationToken ct)
    {
        var tenant = admin.TenantId;
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        if (await db.AdoptionSnapshots.AnyAsync(s => s.TenantId == tenant && s.Period == period && s.Day == today, ct)) return;
        var yearAgo = today.AddDays(-365);
        await db.AdoptionSnapshots.Where(s => s.TenantId == tenant && s.Day < yearAgo).ExecuteDeleteAsync(ct);
        var row = new AdoptionSnapshot
        {
            TenantId = tenant, Period = period, Day = today, Score = score, CreatedAt = clock.UtcNow, CreatedBy = "system",
            Categories = categories.Where(c => c.Percent is not null).ToDictionary(c => c.Key, c => c.Percent!.Value, StringComparer.Ordinal),
        };
        db.AdoptionSnapshots.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two administrators at once: the other request kept the day.
            db.AdoptionSnapshots.Remove(row);
        }
    }

    /// <summary>The people (type <c>user</c>) in the group, page by page up to <see cref="GetAdoption.MaxGroupMembers"/>.</summary>
    private async Task<SourceResult<HashSet<string>>> GroupMembersAsync(string groupId, CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            var page = await directory.GroupMembersAsync(groupId, cursor, ct);
            if (!page.IsOk) return page.Map(_ => set);
            foreach (var m in page.Value!.Items.Where(m => string.Equals(m.Type, "user", StringComparison.OrdinalIgnoreCase))) set.Add(m.Id);
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && set.Count < GetAdoption.MaxGroupMembers);
        return SourceResult<HashSet<string>>.Ok(set);
    }

    private static ExperienceDto Experience((ProductInfo Product, SourceResult<(long Sessions, long Poor)> Result)[] perProduct)
    {
        long sessions = 0, poor = 0;
        var measuredBy = new List<string>();
        var failed = new List<SourceDto<bool>>();
        foreach (var (product, result) in perProduct)
        {
            if (result.IsOk)
            {
                measuredBy.Add(product.Name);
                sessions += result.Value.Sessions;
                poor += result.Value.Poor;
            }
            else if (!(result.State == SourceState.NotFound && result.ErrorCode == "report_not_found"))
            {
                failed.Add(SourceDto.From(product.Key, result.Map(_ => false), product.AdminCenterUrl));
            }
        }
        double? good = sessions > 0 ? Math.Round(100.0 - Math.Min(sessions, poor) * 100.0 / sessions, 1) : null;
        return new ExperienceDto(sessions, poor, good, measuredBy, failed);
    }

    /// <summary>Sums the product's daily <c>experience</c> rows (contract 10.4); negative or inconsistent numbers are clamped.</summary>
    private async Task<SourceResult<(long Sessions, long Poor)>> ReadExperienceAsync(string product, string period, CancellationToken ct)
    {
        long sessions = 0, poor = 0;
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await products.GetReportAsync(product, AdoptionRules.ExperienceReport, period, cursor, ct);
            if (!page.IsOk) return page.Forward<(long, long)>();
            foreach (var row in page.Value!.Rows)
            {
                var s = Count(row, "sessions");
                sessions += s;
                poor += Math.Min(s, Count(row, "poorSessions"));
            }
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && ++pages < AdoptionRules.MaxPages);
        return SourceResult<(long, long)>.Ok((sessions, poor));
    }

    private static long Count(IReadOnlyDictionary<string, JsonElement> row, string key) =>
        row.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n > 0 ? n : 0;

    /// <param name="Active">Per person, the days active in each category; only days above zero.</param>
    /// <param name="Partial">The report goes on past what was read.</param>
    internal sealed record ProductAdoption(IReadOnlyList<string> Categories, IReadOnlyList<(string User, IReadOnlyDictionary<string, long> Days)> Active, bool Partial);

    /// <summary>All pages of the product's <c>adoption</c> report: the categories it measures (its columns) and who was active in each.</summary>
    internal static async Task<SourceResult<ProductAdoption>> ReadAsync(IProductAdmin products, string product, string period, CancellationToken ct)
    {
        List<string>? categories = null;
        var activeUsers = new List<(string, IReadOnlyDictionary<string, long>)>();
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
                var did = categories.Select(c => (Key: c, Days: Count(row, c))).Where(c => c.Days > 0).ToDictionary(c => c.Key, c => c.Days, StringComparer.Ordinal);
                if (did.Count > 0) activeUsers.Add((id.GetString()!, did));
            }
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && ++pages < AdoptionRules.MaxPages);
        return SourceResult<ProductAdoption>.Ok(new ProductAdoption(categories ?? [], activeUsers, cursor is not null));
    }
}
