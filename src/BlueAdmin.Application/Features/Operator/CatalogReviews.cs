using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using MediatR;

namespace BlueAdmin.Application.Features.Operator;

/// <summary>
/// Platform operators review the apps publishers list in the catalog before other organizations see them (B-30, BlueID 1.35): a
/// look-alike app with a convincing name is the classic way to phish consent.
/// </summary>
public static class CatalogReviewRules
{
    public static readonly string[] Statuses = ["PENDING_REVIEW", "LISTED", "REJECTED"];
}

public sealed record ListCatalogReviews(string? Status) : IRequest<SourceDto<IReadOnlyList<CatalogReview>>>;

public sealed class ListCatalogReviewsHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<ListCatalogReviews, SourceDto<IReadOnlyList<CatalogReview>>>
{
    public async Task<SourceDto<IReadOnlyList<CatalogReview>>> Handle(ListCatalogReviews r, CancellationToken ct)
    {
        var status = r.Status ?? "PENDING_REVIEW";
        if (!CatalogReviewRules.Statuses.Contains(status, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "status");
        return SourceDto.From(Systems.BlueId, await blueIdAdmin.ListCatalogReviewsAsync(status, ct));
    }
}

/// <summary>Approve, or reject with a reason (1–500 characters) the publisher reads.</summary>
public sealed record DecideCatalogReview(string ApplicationId, bool Approve, string? Reason, string? Name) : IRequest<CatalogReview>;

public sealed class DecideCatalogReviewHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<DecideCatalogReview, CatalogReview>
{
    public async Task<CatalogReview> Handle(DecideCatalogReview r, CancellationToken ct)
    {
        if (!Guid.TryParse(r.ApplicationId, out _)) throw AppException.Invalid("field_invalid", "applicationId");
        var reason = string.IsNullOrWhiteSpace(r.Reason) ? null : r.Reason.Trim();
        if (!r.Approve && reason is null) throw AppException.Invalid("field_required", "reason");
        if (reason is { Length: > 500 }) throw AppException.Invalid("field_too_long", "reason");
        var name = r.Name is { Length: > 200 } ? r.Name[..200] : r.Name;
        return (await blueIdAdmin.DecideCatalogReviewAsync(r.ApplicationId, r.Approve, r.Approve ? null : reason, name, ct)).OrThrow();
    }
}
