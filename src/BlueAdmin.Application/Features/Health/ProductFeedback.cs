using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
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

/// <summary><paramref name="Service"/> and <paramref name="Cursor"/> together read the next page of one product.</summary>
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
        if ((r.Service is null) != (r.Cursor is null)) throw AppException.Invalid("field_invalid", "cursor");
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
