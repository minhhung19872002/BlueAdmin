using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Domain.Support;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Support;

/// <summary>"Give feedback" about BlueAdmin itself (docs/11 M-018): any signed-in admin sends it, the platform operators read it.</summary>
public static class AdminFeedbackRules
{
    public const int MaxText = 2000;
    public const int MaxPage = 300;
    public const int MaxListed = 500;
}

public sealed record SubmitAdminFeedback(int? Rating, string Text, string? Page, bool ContactAllowed) : IRequest<Unit>;

public sealed class SubmitAdminFeedbackHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder) : IRequestHandler<SubmitAdminFeedback, Unit>
{
    public async Task<Unit> Handle(SubmitAdminFeedback r, CancellationToken ct)
    {
        if (r.Rating is < 1 or > 5) throw AppException.Invalid("rating_invalid", "rating");
        var text = (r.Text ?? "").Trim();
        if (text.Length == 0 && r.Rating is null) throw AppException.Invalid("feedback_empty", "text");
        if (text.Length > AdminFeedbackRules.MaxText) throw AppException.Invalid("too_long", "text");
        // Only the path of a page inside BlueAdmin: never a full address with a query that might carry names.
        var page = r.Page?.Trim();
        if (page is not null && (!page.StartsWith('/') || page.StartsWith("//", StringComparison.Ordinal) || page.Contains('?', StringComparison.Ordinal)))
            throw AppException.Invalid("page_invalid", "page");
        if (page is { Length: > AdminFeedbackRules.MaxPage }) page = page[..AdminFeedbackRules.MaxPage];
        var item = new AdminFeedback
        {
            TenantId = admin.TenantId, CreatedBy = admin.Sub, Rating = r.Rating, Text = text, Page = page, ContactAllowed = r.ContactAllowed,
            ContactName = r.ContactAllowed ? admin.DisplayName : null, ContactEmail = r.ContactAllowed ? admin.Email : null,
        };
        db.AdminFeedback.Add(item);
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("feedback.submit", "feedback", item.Id.ToString("D"), null, true,
            details: new Dictionary<string, string>
            {
                ["rating"] = r.Rating?.ToString(CultureInfo.InvariantCulture) ?? "",
                ["contactAllowed"] = r.ContactAllowed ? "true" : "false",
            }, ct: ct);
        return Unit.Value;
    }
}

public sealed record AdminFeedbackDto(Guid Id, DateTimeOffset CreatedAt, string? TenantId, int? Rating, string Text, string? Page, bool ContactAllowed,
    string? ContactName, string? ContactEmail);

public sealed record AdminFeedbackListDto(IReadOnlyList<AdminFeedbackDto> Items, int Total, double? AverageRating);

/// <summary>The latest feedback of every organization, for the operators.</summary>
public sealed record ListAdminFeedback : IRequest<AdminFeedbackListDto>;

public sealed class ListAdminFeedbackHandler(IBlueAdminDb db) : IRequestHandler<ListAdminFeedback, AdminFeedbackListDto>
{
    public async Task<AdminFeedbackListDto> Handle(ListAdminFeedback request, CancellationToken ct)
    {
        var all = db.AdminFeedback.AsNoTracking();
        var total = await all.CountAsync(ct);
        var average = await all.Where(x => x.Rating != null).AverageAsync(x => (double?)x.Rating, ct);
        var items = await all.OrderByDescending(x => x.CreatedAt).Take(AdminFeedbackRules.MaxListed)
            .Select(x => new AdminFeedbackDto(x.Id, x.CreatedAt, x.TenantId, x.Rating, x.Text, x.Page, x.ContactAllowed, x.ContactName, x.ContactEmail))
            .ToListAsync(ct);
        return new AdminFeedbackListDto(items, total, average);
    }
}
