using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Health;
using BlueAdmin.Domain.Messages;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Messages;

public sealed record PostDto(Guid Id, string Title, string Body, string Category, IReadOnlyList<string> Services, IReadOnlyList<string> Tags,
    DateTimeOffset? ActBy, DateTimeOffset PublishedAt, bool Read, bool Archived, bool Favorite, bool? Helpful = null);

public sealed record PostListDto(IReadOnlyList<PostDto> Items, int Total, int Unread);

public static class PostRules
{
    public static readonly IReadOnlySet<string> Views = new HashSet<string>(StringComparer.Ordinal) { "inbox", "unread", "archived", "favorites", "all" };
    public static readonly IReadOnlySet<string> Relevances = new HashSet<string>(StringComparer.Ordinal) { "high", "medium", "low" };
    public static readonly IReadOnlySet<string> Timings = new HashSet<string>(StringComparer.Ordinal) { "overdue", "soon", "later", "none" };

    public static string TimingOf(DateTimeOffset? actBy, DateTimeOffset now) => actBy switch
    {
        null => "none",
        { } d when d < now => "overdue",
        { } d when d <= now.AddDays(30) => "soon",
        _ => "later",
    };

    public static string RelevanceOf(IReadOnlyCollection<string> services, DateTimeOffset? actBy, IReadOnlySet<string> used)
    {
        if (services.Count > 0 && !services.Any(used.Contains)) return "low";
        return actBy is not null && services.Count > 0 ? "high" : "medium";
    }

    /// <summary>Posts the tenant may see now (published, audience), newest first. The audience list (jsonb) is checked while reading, so
    /// posts for other organizations are never held or counted — a cap on the platform's rows hid older posts of this one (BUG-006).</summary>
    public static async Task<List<Post>> VisibleAsync(IBlueAdminDb db, string tenantId, DateTimeOffset now, CancellationToken ct)
    {
        var visible = new List<Post>();
        await foreach (var p in db.Posts.AsNoTracking().Where(p => p.DeletedAt == null && p.PublishedAt <= now).OrderByDescending(p => p.PublishedAt).AsAsyncEnumerable().WithCancellation(ct))
        {
            if (p.VisibleTo(tenantId, now)) visible.Add(p);
        }
        return visible;
    }

    public static PostDto ToDto(Post p, PostRead? r, string? locale) => new(p.Id, p.Title.Resolve(locale), p.Body.Resolve(locale), p.Category.ToString(),
        p.Services, p.Tags, p.ActBy, p.PublishedAt, r?.ReadAt is not null, r?.Archived ?? false, r?.Favorite ?? false, r?.Helpful);
}

/// <summary>Message center (spec 6.8): posts by category, service and tag, with the admin's own read/archived/favorite state.</summary>
/// <param name="Relevance">A-071: high (a service the organization has, with an act-by date), medium (a service it has, or the whole platform), low (none of its services).</param>
/// <param name="Timing">A-071: when the change asks for action: overdue, soon (within 30 days), later, none.</param>
public sealed record ListPosts(string View, string? Service, string? Category, string? Tag, string? Q, int Top, int Skip, string? Relevance = null, string? Timing = null) : IRequest<PostListDto>;

public sealed class ListPostsHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IBlueIdAdmin blueIdAdmin, IProductAdmin products) : IRequestHandler<ListPosts, PostListDto>
{
    public async Task<PostListDto> Handle(ListPosts r, CancellationToken ct)
    {
        if (!PostRules.Views.Contains(r.View)) throw AppException.Invalid("view_unknown", "view");
        if (r.Q is { Length: > 200 }) throw AppException.Invalid("search_too_long", "q");
        if (r.Relevance is { Length: > 0 } && !PostRules.Relevances.Contains(r.Relevance)) throw AppException.Invalid("relevance_unknown", "relevance");
        if (r.Timing is { Length: > 0 } && !PostRules.Timings.Contains(r.Timing)) throw AppException.Invalid("timing_unknown", "timing");
        var posts = await PostRules.VisibleAsync(db, admin.TenantId, clock.UtcNow, ct);
        var ids = posts.Select(p => p.Id).ToList();
        var reads = (await db.PostReads.AsNoTracking().Where(x => x.UserSub == admin.Sub && ids.Contains(x.PostId)).ToListAsync(ct)).ToDictionary(x => x.PostId);
        var unread = posts.Count(p => !(reads.TryGetValue(p.Id, out var x) && (x.ReadAt is not null || x.Archived)));
        IEnumerable<Post> q = posts;
        if (!string.IsNullOrEmpty(r.Service)) q = q.Where(p => p.Services.Contains(r.Service, StringComparer.Ordinal));
        if (!string.IsNullOrEmpty(r.Category)) q = q.Where(p => p.Category.ToString() == r.Category);
        if (!string.IsNullOrEmpty(r.Tag)) q = q.Where(p => p.Tags.Contains(r.Tag, StringComparer.Ordinal));
        if (!string.IsNullOrEmpty(r.Timing))
        {
            var now = clock.UtcNow;
            q = q.Where(p => PostRules.TimingOf(p.ActBy, now) == r.Timing);
        }
        if (!string.IsNullOrEmpty(r.Relevance))
        {
            // The organization's services: BlueID and BlueAdmin always, plus every product with an active subscription that has seats
            // (a SUSPENDED or EXPIRED one keeps its seat count at BlueID but does not serve the organization).
            var subs = (await blueIdAdmin.ListSubscriptionsAsync(ct)).OrThrow();
            var bought = subs.Where(s => s.Seats > 0 && s.Status is null or "ACTIVE").Select(s => s.Sku).ToHashSet(StringComparer.Ordinal);
            var used = products.Products.Where(p => p.Skus.Any(bought.Contains)).Select(p => p.Key).Append(Systems.BlueId).Append(ServiceKeys.Admin).ToHashSet(StringComparer.Ordinal);
            q = q.Where(p => PostRules.RelevanceOf(p.Services, p.ActBy, used) == r.Relevance);
        }
        if (!string.IsNullOrWhiteSpace(r.Q))
        {
            var term = r.Q.Trim();
            // A message ID ("MC" + the first 8 characters of the post id, docs/11 M-282) finds that post.
            var code = term.StartsWith("MC", StringComparison.OrdinalIgnoreCase) && term.Length == 10 ? term[2..].ToLowerInvariant() : null;
            q = q.Where(p => (code is not null && p.Id.ToString("N").StartsWith(code, StringComparison.Ordinal))
                || p.Title.Values.Concat(p.Body.Values).Any(v => v.Contains(term, StringComparison.CurrentCultureIgnoreCase)));
        }
        q = r.View switch
        {
            "inbox" => q.Where(p => !(reads.TryGetValue(p.Id, out var x) && x.Archived)),
            "unread" => q.Where(p => !(reads.TryGetValue(p.Id, out var x) && (x.ReadAt is not null || x.Archived))),
            "archived" => q.Where(p => reads.TryGetValue(p.Id, out var x) && x.Archived),
            "favorites" => q.Where(p => reads.TryGetValue(p.Id, out var x) && x.Favorite),
            _ => q,
        };
        var list = q.ToList();
        return new PostListDto(list.Skip(Math.Max(r.Skip, 0)).Take(Math.Clamp(r.Top, 1, 200))
            .Select(p => PostRules.ToDto(p, reads.GetValueOrDefault(p.Id), admin.Locale)).ToList(), list.Count, unread);
    }
}

/// <summary>Opens one post and marks it read.</summary>
public sealed record GetPost(Guid Id) : IRequest<PostDto>;

public sealed class GetPostHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<GetPost, PostDto>
{
    public async Task<PostDto> Handle(GetPost r, CancellationToken ct)
    {
        var post = await db.Posts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.Id, ct);
        if (post is null || !post.VisibleTo(admin.TenantId, clock.UtcNow)) throw AppException.NotFound("post_not_found");
        var read = await db.PostReads.FirstOrDefaultAsync(x => x.PostId == r.Id && x.UserSub == admin.Sub, ct);
        if (read is null)
        {
            read = new PostRead { PostId = r.Id, UserSub = admin.Sub, TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.PostReads.Add(read);
        }
        read.ReadAt ??= clock.UtcNow;
        await db.SaveChangesAsync(ct);
        return PostRules.ToDto(post, read, admin.Locale);
    }
}

/// <summary>Marks posts read/unread, archived, favorite — the admin's own state, not an admin action on the tenant.</summary>
public sealed record UpdatePostStates(IReadOnlyList<Guid> Ids, bool? Read, bool? Archived, bool? Favorite) : IRequest<Unit>;

public sealed class UpdatePostStatesHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<UpdatePostStates, Unit>
{
    public async Task<Unit> Handle(UpdatePostStates r, CancellationToken ct)
    {
        if (r.Ids.Count is 0 or > 500) throw AppException.Invalid("selection_invalid", "ids");
        if (r.Read is null && r.Archived is null && r.Favorite is null) throw AppException.Invalid("no_changes", null);
        var now = clock.UtcNow;
        var visible = (await PostRules.VisibleAsync(db, admin.TenantId, now, ct)).Select(p => p.Id).ToHashSet();
        if (r.Ids.Any(id => !visible.Contains(id))) throw AppException.NotFound("post_not_found");
        var existing = (await db.PostReads.Where(x => x.UserSub == admin.Sub && r.Ids.Contains(x.PostId)).ToListAsync(ct)).ToDictionary(x => x.PostId);
        foreach (var id in r.Ids.Distinct())
        {
            if (!existing.TryGetValue(id, out var read))
            {
                read = new PostRead { PostId = id, UserSub = admin.Sub, TenantId = admin.TenantId, CreatedBy = admin.Sub };
                db.PostReads.Add(read);
            }
            if (r.Read is { } isRead) read.ReadAt = isRead ? read.ReadAt ?? now : null;
            if (r.Archived is { } a) read.Archived = a;
            if (r.Favorite is { } f) read.Favorite = f;
        }
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

/// <summary>"Was this helpful?" on one post (docs/11 M-285): the admin's answer, kept with their read state; null takes it back.</summary>
public sealed record RatePost(Guid Id, bool? Helpful) : IRequest<Unit>;

public sealed class RatePostHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder) : IRequestHandler<RatePost, Unit>
{
    public async Task<Unit> Handle(RatePost r, CancellationToken ct)
    {
        var post = await db.Posts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.Id, ct);
        if (post is null || !post.VisibleTo(admin.TenantId, clock.UtcNow)) throw AppException.NotFound("post_not_found");
        var read = await db.PostReads.FirstOrDefaultAsync(x => x.UserSub == admin.Sub && x.PostId == r.Id, ct);
        if (read is null)
        {
            read = new PostRead { PostId = r.Id, UserSub = admin.Sub, TenantId = admin.TenantId, CreatedBy = admin.Sub, ReadAt = clock.UtcNow };
            db.PostReads.Add(read);
        }
        read.Helpful = r.Helpful;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("messages.feedback", "post", post.Id.ToString("D"), post.Title.Resolve("en"), true,
            details: new Dictionary<string, string> { ["helpful"] = r.Helpful switch { true => "yes", false => "no", null => "cleared" } }, ct: ct);
        return Unit.Value;
    }
}

/// <summary>Shares a post by email with colleagues (spec 6.8); audited.</summary>
public sealed record SharePost(Guid Id, IReadOnlyList<string> Emails, string? Note) : IRequest<Unit>;

public sealed class SharePostHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IOrgMailer email, ITextResources text, IActionRecorder recorder, IPublicUrl publicUrl)
    : IRequestHandler<SharePost, Unit>
{
    public async Task<Unit> Handle(SharePost r, CancellationToken ct)
    {
        var to = r.Emails.Select(e => e.Trim()).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (to.Count is 0 or > 10 || to.Any(e => e.Length > 320 || !EmailRules.IsValid(e))) throw AppException.Invalid("emails_invalid", "emails");
        if (r.Note is { Length: > 2000 }) throw AppException.Invalid("too_long", "note");
        if (!email.Enabled) throw new AppException(503, "email_not_configured");
        var post = await db.Posts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.Id, ct);
        if (post is null || !post.VisibleTo(admin.TenantId, clock.UtcNow)) throw AppException.NotFound("post_not_found");
        var args = new Dictionary<string, string>
        {
            ["from"] = admin.DisplayName ?? admin.UserPrincipalName ?? admin.Sub,
            ["title"] = post.Title.Resolve(admin.Locale),
            ["body"] = post.Body.Resolve(admin.Locale),
            ["note"] = r.Note?.Trim() ?? "",
            ["link"] = publicUrl.Value.TrimEnd('/') + "/messages/" + post.Id,
        };
        var sent = await email.SendAsync(admin.TenantId, to, text.Get(admin.Locale, "email.share.subject", args), text.Get(admin.Locale, "email.share.body", args), ct);
        await recorder.RecordAsync("messages.share", "post", post.Id.ToString("D"), post.Title.Resolve("en"), sent, sent ? null : "email_failed",
            new Dictionary<string, string> { ["recipients"] = to.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ct);
        if (!sent) throw new AppException(502, "email_failed");
        return Unit.Value;
    }
}

public static class EmailRules
{
    public static bool IsValid(string e)
    {
        var at = e.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at == e.LastIndexOf('@') && at < e.Length - 3 && e[(at + 1)..].Contains('.', StringComparison.Ordinal) && !e.Any(char.IsWhiteSpace);
    }
}

/// <summary>BlueAdmin's public address (links in emails).</summary>
public interface IPublicUrl
{
    string Value { get; }
}

public sealed record DigestPrefsDto(string Frequency, IReadOnlyList<string> Services, IReadOnlyList<string> ExtraEmails, bool IncidentEmails, string? Email, bool EmailEnabled,
    IReadOnlyList<string>? HealthServices = null, IReadOnlyList<Guid>? WatchedIncidents = null);

public sealed record GetDigestPrefs : IRequest<DigestPrefsDto>;

public sealed class GetDigestPrefsHandler(IBlueAdminDb db, ICurrentAdmin admin, IEmailSender email) : IRequestHandler<GetDigestPrefs, DigestPrefsDto>
{
    public async Task<DigestPrefsDto> Handle(GetDigestPrefs request, CancellationToken ct)
    {
        var p = await db.DigestPrefs.AsNoTracking().FirstOrDefaultAsync(x => x.UserSub == admin.Sub && x.TenantId == admin.TenantId, ct);
        return new DigestPrefsDto((p?.Frequency ?? DigestFrequency.None).ToString(), p?.Services ?? [], p?.ExtraEmails ?? [], p?.IncidentEmails ?? false, admin.Email, email.Enabled,
            p?.HealthServices ?? [], p?.WatchedIncidents ?? []);
    }
}

/// <summary>Daily/weekly digest and incident notices (spec 6.8), sent to the admin's own email from the session.</summary>
/// <summary><paramref name="HealthServices"/> null keeps what was saved (the message center does not send it).</summary>
public sealed record SaveDigestPrefs(string Frequency, IReadOnlyList<string>? Services, IReadOnlyList<string>? ExtraEmails, bool IncidentEmails,
    IReadOnlyList<string>? HealthServices = null) : IRequest<DigestPrefsDto>;

public sealed class SaveDigestPrefsHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder, ISender mediator) : IRequestHandler<SaveDigestPrefs, DigestPrefsDto>
{
    public async Task<DigestPrefsDto> Handle(SaveDigestPrefs r, CancellationToken ct)
    {
        if (!Enum.TryParse<DigestFrequency>(r.Frequency, false, out var freq) || !Enum.IsDefined(freq)) throw AppException.Invalid("frequency_invalid", "frequency");
        var services = (r.Services ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (services.Any(s => !ServiceKeys.IsKnown(s))) throw AppException.Invalid("service_unknown", "services");
        var health = r.HealthServices?.Distinct(StringComparer.Ordinal).ToList();
        if (health is not null && health.Any(s => !ServiceKeys.IsKnown(s))) throw AppException.Invalid("service_unknown", "healthServices");
        var extra = (r.ExtraEmails ?? []).Select(e => e.Trim()).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (extra.Count > 10 || extra.Any(e => !EmailRules.IsValid(e))) throw AppException.Invalid("emails_invalid", "extraEmails");
        if ((freq != DigestFrequency.None || r.IncidentEmails) && string.IsNullOrEmpty(admin.Email)) throw AppException.Invalid("no_email_address", null);
        var p = await db.DigestPrefs.FirstOrDefaultAsync(x => x.UserSub == admin.Sub && x.TenantId == admin.TenantId, ct);
        if (p is null)
        {
            p = new DigestPrefs { UserSub = admin.Sub, TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.DigestPrefs.Add(p);
        }
        p.Frequency = freq;
        p.Services = services;
        p.ExtraEmails = extra;
        p.IncidentEmails = r.IncidentEmails;
        if (health is not null) p.HealthServices = health;
        p.Email = admin.Email;
        p.Locale = admin.Locale;
        p.TimeZone = admin.TimeZone;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("messages.digest.update", "user", admin.Sub, admin.DisplayName, true,
            details: new Dictionary<string, string> { ["frequency"] = freq.ToString(), ["incidentEmails"] = r.IncidentEmails ? "true" : "false", ["extraEmails"] = extra.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["healthServices"] = health is null ? "unchanged" : health.Count == 0 ? "all" : string.Join(' ', health) }, ct: ct);
        return await mediator.Send(new GetDigestPrefs(), ct);
    }
}

/// <summary>Builds and sends due digests (Hangfire job, every 15 minutes).</summary>
public static class Digests
{
    public static async Task<int> SendDueAsync(IBlueAdminDb db, IOrgMailer email, ITextResources text, string publicUrl, DateTimeOffset now, CancellationToken ct)
    {
        if (!email.Enabled) return 0;
        var sent = 0;
        var prefs = await db.DigestPrefs.Where(p => p.Frequency != DigestFrequency.None && p.Email != null && p.DeletedAt == null).ToListAsync(ct);
        foreach (var p in prefs)
        {
            var period = p.Frequency == DigestFrequency.Daily ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7);
            if (p.LastSentAt is { } last && now - last < period) continue;
            var since = p.LastSentAt ?? now - period;
            var posts = (await PostRules.VisibleAsync(db, p.TenantId!, now, ct))
                .Where(x => x.PublishedAt > since && (p.Services.Count == 0 || x.Services.Any(s => p.Services.Contains(s, StringComparer.Ordinal)))).ToList();
            p.LastSentAt = now;
            if (posts.Count == 0) continue;
            var lines = string.Join("\n", posts.Select(x => "• " + x.Title.Resolve(p.Locale) + (x.ActBy is { } a ? " (" + text.Get(p.Locale, "email.digest.actBy", new Dictionary<string, string> { ["date"] = a.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }) + ")" : "")
                + "\n  " + publicUrl.TrimEnd('/') + "/messages/" + x.Id));
            var args = new Dictionary<string, string> { ["count"] = posts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), ["posts"] = lines, ["link"] = publicUrl.TrimEnd('/') + "/messages" };
            if (await email.SendAsync(p.TenantId!, [p.Email!, .. p.ExtraEmails], text.Get(p.Locale, "email.digest.subject", args), text.Get(p.Locale, "email.digest.body", args), ct)) sent++;
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }
}
