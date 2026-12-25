using BlueAdmin.Application.Abstractions;
using BlueAdmin.Domain.Messages;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.OrgMessages;

/// <summary>Groups of a member who is not signed in to BlueAdmin (nested ones too), read as the application.</summary>
public interface IMemberGroups
{
    /// <summary>Null when BlueID does not answer.</summary>
    Task<IReadOnlySet<string>?> OfAsync(string tenantId, string userSub, CancellationToken ct);
}

public sealed record FeedMessage(Guid Id, string Title, string Body, string? ButtonText, string? ButtonUrl, bool Urgent, DateTimeOffset StartAt, DateTimeOffset EndAt);

public sealed record OrgMessageFeedDto(IReadOnlyList<FeedMessage> Items);

/// <summary>What one member sees in one product now (docs/05, 2.6): approved, in time, for them, and not dismissed in any product.</summary>
public sealed record GetOrgMessageFeed(string TenantId, string UserSub, string? Product, string? Locale) : IRequest<OrgMessageFeedDto>;

public sealed class GetOrgMessageFeedHandler(IBlueAdminDb db, IMemberGroups members, IClock clock) : IRequestHandler<GetOrgMessageFeed, OrgMessageFeedDto>
{
    /// <summary>Most messages a product gets at a time.</summary>
    private const int Max = 5;

    public async Task<OrgMessageFeedDto> Handle(GetOrgMessageFeed r, CancellationToken ct)
    {
        if (r.Product is null || !Systems.Products.Contains(r.Product, StringComparer.Ordinal)) throw AppException.Invalid("product_unknown", "product");
        var now = clock.UtcNow;
        await SeenAsync(r.TenantId, r.Product, now, ct);
        var current = (await db.OrgMessages.AsNoTracking()
                .Where(m => m.TenantId == r.TenantId && m.DeletedAt == null && m.State == OrgMessageState.Approved && m.StartAt <= now && m.EndAt > now).ToListAsync(ct))
            .Where(m => m.Products.Contains(r.Product, StringComparer.Ordinal)).ToList();
        if (current.Count == 0) return new([]);
        var ids = current.Select(m => m.Id).ToList();
        var closed = (await db.OrgMessageReceipts.AsNoTracking().Where(x => ids.Contains(x.MessageId) && x.UserSub == r.UserSub && (x.DismissedAt != null || x.ClickedAt != null))
            .Select(x => new { x.MessageId, x.ClickedAt, x.DismissedAt, x.LastDismissedAt }).ToListAsync(ct)).ToLookup(x => x.MessageId);
        current.RemoveAll(m =>
        {
            var last = closed[m.Id].Max(x => x.LastDismissedAt ?? x.DismissedAt);
            if (last is null) return false;
            // A message that repeats comes back, unless the person already did what it asks.
            return m.RepeatDays == 0 || closed[m.Id].Any(x => x.ClickedAt is not null) || now < last.Value.AddDays(m.RepeatDays);
        });
        if (current.Any(m => m.Groups.Count > 0))
        {
            // Without an answer nobody can tell whether it is for them: it waits for the next read.
            var groups = await members.OfAsync(r.TenantId, r.UserSub, ct) ?? new HashSet<string>();
            current.RemoveAll(m => m.Groups.Count > 0 && !m.Groups.Any(g => groups.Contains(g.Id)));
        }
        return new(current.OrderByDescending(m => m.Urgent).ThenByDescending(m => m.StartAt).Take(Max)
            .Select(m => new FeedMessage(m.Id, m.Title.Resolve(r.Locale), m.Body.Resolve(r.Locale), m.ButtonUrl is null ? null : m.ButtonText.Resolve(r.Locale), m.ButtonUrl, m.Urgent, m.StartAt, m.EndAt))
            .ToList());
    }

    /// <summary>Remembers, at most once an hour, that this product shows the organization's messages.</summary>
    private async Task SeenAsync(string tenant, string product, DateTimeOffset now, CancellationToken ct)
    {
        var last = await db.OrgMessageReaders.AsNoTracking().Where(x => x.TenantId == tenant && x.Product == product).Select(x => (DateTimeOffset?)x.LastReadAt).FirstOrDefaultAsync(ct);
        if (last is not null)
        {
            if (now - last > TimeSpan.FromHours(1))
                await db.OrgMessageReaders.Where(x => x.TenantId == tenant && x.Product == product).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastReadAt, now), ct);
            return;
        }
        var row = new OrgMessageReader { TenantId = tenant, Product = product, LastReadAt = now, CreatedBy = "system" };
        db.OrgMessageReaders.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two first reads at once: the other one wrote the row.
            db.OrgMessageReaders.Remove(row);
        }
    }
}

/// <summary>
/// What a member did with a message in a product: SHOWN, CLICKED or DISMISSED. Kept as the first time of each, so telling it twice changes
/// nothing. Not an admin's action: it is not in the audit log.
/// </summary>
public sealed record RecordOrgMessageEvent(string TenantId, string UserSub, Guid MessageId, string? Product, string? Event) : IRequest<Unit>;

public sealed class RecordOrgMessageEventHandler(IBlueAdminDb db, IClock clock) : IRequestHandler<RecordOrgMessageEvent, Unit>
{
    public async Task<Unit> Handle(RecordOrgMessageEvent r, CancellationToken ct)
    {
        if (r.Event is not ("SHOWN" or "CLICKED" or "DISMISSED")) throw AppException.Invalid("event_unknown", "event");
        var now = clock.UtcNow;
        var m = await db.OrgMessages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.MessageId && x.TenantId == r.TenantId && x.DeletedAt == null, ct);
        if (m is null || m.State is OrgMessageState.Draft or OrgMessageState.Pending or OrgMessageState.Rejected || m.StartAt > now) throw AppException.NotFound("org_message_not_found");
        if (r.Product is null || !m.Products.Contains(r.Product, StringComparer.Ordinal)) throw AppException.Invalid("product_unknown", "product");
        if (await UpdateAsync(r, now, ct)) return Unit.Value;
        var row = new OrgMessageReceipt
        {
            TenantId = r.TenantId, MessageId = r.MessageId, UserSub = r.UserSub, Product = r.Product, CreatedBy = "system",
            // Nobody clicks or closes what they did not see.
            ShownAt = now, ClickedAt = r.Event == "CLICKED" ? now : null, DismissedAt = r.Event == "DISMISSED" ? now : null, LastDismissedAt = r.Event == "DISMISSED" ? now : null,
        };
        db.OrgMessageReceipts.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Shown and closed told at the same moment: the row is there now.
            db.OrgMessageReceipts.Remove(row);
            await UpdateAsync(r, now, ct);
        }
        return Unit.Value;
    }

    private async Task<bool> UpdateAsync(RecordOrgMessageEvent r, DateTimeOffset now, CancellationToken ct)
    {
        var mine = db.OrgMessageReceipts.Where(x => x.MessageId == r.MessageId && x.UserSub == r.UserSub && x.Product == r.Product);
        return await (r.Event switch
        {
            "CLICKED" => mine.ExecuteUpdateAsync(s => s.SetProperty(x => x.ClickedAt, x => x.ClickedAt ?? now), ct),
            "DISMISSED" => mine.ExecuteUpdateAsync(s => s.SetProperty(x => x.DismissedAt, x => x.DismissedAt ?? now).SetProperty(x => x.LastDismissedAt, now), ct),
            _ => mine.ExecuteUpdateAsync(s => s.SetProperty(x => x.ShownAt, x => x.ShownAt ?? now), ct),
        }) > 0;
    }
}
