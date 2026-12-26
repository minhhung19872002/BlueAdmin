using System.Globalization;
using System.Text;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Health;

/// <summary>One piece of feedback with the product it came from.</summary>
public sealed record FeedbackItemDto(string Service, string ServiceName, ProductFeedbackItem Item);

/// <summary>
/// Product feedback (inventory A-103, like Health › Product feedback): what people sent from inside the products (contract 11.1), newest
/// first. Each product gives one page of up to 100; <c>Cursors</c> holds a product's next page when it has more.
/// </summary>
public sealed record ProductFeedbackDto(IReadOnlyList<FeedbackItemDto> Items, IReadOnlyList<SourceDto<int>> Sources, IReadOnlyDictionary<string, string> Cursors,
    DateTimeOffset From, DateTimeOffset To);

public static class FeedbackRules
{
    public static readonly string[] Kinds = ["PRAISE", "PROBLEM", "SUGGESTION"];
    public const int MaxDays = 90;
}

/// <summary><paramref name="Service"/> reads one product only; with <paramref name="Cursor"/>, its next page.</summary>
public sealed record GetProductFeedback(DateTimeOffset? From, DateTimeOffset? To, string? Kind, string? Service, string? Cursor) : IRequest<ProductFeedbackDto>;

public sealed class GetProductFeedbackHandler(IProductAdmin products, IClock clock) : IRequestHandler<GetProductFeedback, ProductFeedbackDto>
{
    public async Task<ProductFeedbackDto> Handle(GetProductFeedback r, CancellationToken ct)
    {
        var to = r.To ?? clock.UtcNow;
        var from = r.From ?? to.AddDays(-30);
        if (from >= to) throw AppException.Invalid("range_invalid", "from");
        if (to - from > TimeSpan.FromDays(FeedbackRules.MaxDays)) throw AppException.Invalid("range_too_large", "from");
        if (r.Kind is not null && !FeedbackRules.Kinds.Contains(r.Kind, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "kind");
        if (r.Service is null && r.Cursor is not null) throw AppException.Invalid("field_invalid", "cursor");
        if (r.Cursor is { Length: > 500 }) throw AppException.Invalid("field_invalid", "cursor");
        var targets = products.Products.Where(p => r.Service is null || p.Key == r.Service).ToList();
        if (r.Service is not null && targets.Count == 0) throw AppException.Invalid("field_invalid", "service");

        var results = await Task.WhenAll(targets.Select(async p => (Product: p, Result: await products.GetFeedbackAsync(p.Key, from, to, r.Kind, r.Cursor, ct))));
        var items = new List<FeedbackItemDto>();
        var cursors = new Dictionary<string, string>(StringComparer.Ordinal);
        var sources = new List<SourceDto<int>>();
        foreach (var (p, result) in results)
        {
            sources.Add(SourceDto.From(p.Key, result.Map(x => x.Items.Count), p.AdminCenterUrl));
            if (!result.IsOk) continue;
            items.AddRange(result.Value!.Items.Select(i => new FeedbackItemDto(p.Key, p.Name, i with
            {
                // Never show who sent it unless they allowed contact, whatever the product sends.
                User = i.ContactAllowed ? i.User : null,
                Text = i.Text.Length > 4000 ? i.Text[..4000] : i.Text,
                Rating = i.Rating is >= 1 and <= 5 ? i.Rating : null,
            })));
            if (result.Value.NextCursor is { } next) cursors[p.Key] = next;
        }
        return new ProductFeedbackDto(items.OrderByDescending(x => x.Item.SubmittedAt).ToList(), sources, cursors, from, to);
    }
}

/// <summary>Product feedback › Export: everything of the period as CSV, page by page. A product that does not answer is left out and named in the audit row.</summary>
public sealed record ExportProductFeedback(DateTimeOffset? From, DateTimeOffset? To, string? Kind, string? Service) : IRequest<string>;

public sealed class ExportProductFeedbackHandler(ISender mediator, IActionRecorder recorder) : IRequestHandler<ExportProductFeedback, string>
{
    /// <summary>Pages of one product read; with more, the export is refused instead of cut.</summary>
    private const int MaxPages = 100;

    public async Task<string> Handle(ExportProductFeedback r, CancellationToken ct)
    {
        var first = await mediator.Send(new GetProductFeedback(r.From, r.To, r.Kind, r.Service, null), ct);
        // One product asked for and it did not answer: say so instead of an empty file.
        if (r.Service is not null && first.Sources is [{ State: not "Ok" } only]) throw new AppException(503, "source_unavailable");
        var rows = first.Items.ToList();
        foreach (var (service, start) in first.Cursors)
        {
            string? cursor = start;
            for (var page = 0; cursor is not null; page++)
            {
                if (page == MaxPages) throw AppException.Invalid("export_too_large");
                var next = await mediator.Send(new GetProductFeedback(first.From, first.To, r.Kind, service, cursor), ct);
                rows.AddRange(next.Items);
                cursor = next.Cursors.GetValueOrDefault(service);
            }
        }
        var sb = new StringBuilder(Csv.Bom).Append("submittedAt,product,kind,rating,area,text,platform,appVersion,from\r\n");
        foreach (var (_, name, i) in rows.OrderByDescending(x => x.Item.SubmittedAt))
        {
            sb.AppendJoin(',', new[]
            {
                i.SubmittedAt.ToString("O", CultureInfo.InvariantCulture), name, i.Kind, i.Rating?.ToString(CultureInfo.InvariantCulture), i.AreaLabel ?? i.Area, i.Text, i.Platform, i.AppVersion,
                i.User is null ? null : i.User.UserPrincipalName ?? i.User.DisplayName ?? i.User.Id,
            }.Select(Csv.Escape)).Append("\r\n");
        }
        await recorder.RecordAsync("feedback.export", "feedback", r.Service ?? "all", null, true, details: new Dictionary<string, string>
        {
            ["rows"] = rows.Count.ToString(CultureInfo.InvariantCulture),
            ["missing"] = string.Join(' ', first.Sources.Where(s => s.State is not ("Ok" or "NotFound")).Select(s => s.System)),
        }, ct: ct);
        return sb.ToString();
    }
}
