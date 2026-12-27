using System.Text.Json;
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
    DateTimeOffset? ActBy, DateTimeOffset PublishedAt, bool Read, bool Archived, bool Favorite, bool? Helpful = null,
    DateTimeOffset? UpdatedAt = null, string? Rollout = null, DateTimeOffset? RolloutStartAt = null, DateTimeOffset? RolloutEndAt = null, string? Relevance = null,
    bool NotRelevant = false, string? FeedbackComment = null);

public sealed record PostListDto(IReadOnlyList<PostDto> Items, int Total, int Unread);

public static class PostRules
{
    public static readonly IReadOnlySet<string> Views = new HashSet<string>(StringComparer.Ordinal) { "inbox", "unread", "archived", "favorites", "all" };
    public static readonly IReadOnlySet<string> Relevances = new HashSet<string>(StringComparer.Ordinal) { "high", "medium", "low" };
    public static readonly IReadOnlySet<string> Timings = new HashSet<string>(StringComparer.Ordinal) { "overdue", "soon", "later", "none" };
    public static readonly IReadOnlySet<string> Sorts = new HashSet<string>(StringComparer.Ordinal) { "title", "category", "actBy", "published", "updated", "rollout" };

    /// <summary>Sorted by a column; a post without a date comes last either way.</summary>
    public static IEnumerable<Post> Sorted(IEnumerable<Post> posts, string sort, bool descending, string? locale, DateTimeOffset now)
    {
        IOrderedEnumerable<Post> By<T>(Func<Post, T> key, IComparer<T>? order = null) => descending ? posts.OrderByDescending(key, order) : posts.OrderBy(key, order);
        IOrderedEnumerable<Post> ByOptional<T>(Func<Post, T?> key) where T : struct, IComparable<T> =>
            descending ? posts.OrderBy(p => key(p) is null).ThenByDescending(key) : posts.OrderBy(p => key(p) is null).ThenBy(key);
        return sort switch
        {
            "title" => By(p => p.Title.Resolve(locale), StringComparer.CurrentCultureIgnoreCase),
            "category" => By(p => p.Category),
            "actBy" => ByOptional(p => p.ActBy),
            "rollout" => ByOptional(p => (int?)p.RolloutAt(now)),
            "updated" => By(p => p.UpdatedAt ?? p.PublishedAt),
            _ => By(p => p.PublishedAt),
        };
    }

    public static string TimingOf(DateTimeOffset? actBy, DateTimeOffset now) => actBy switch
    {
        null => "none",
        { } d when d < now => "overdue",
        { } d when d <= now.AddDays(30) => "soon",
        _ => "later",
    };

    /// <summary>The change happens between the two moments: its act-by date, or any part of its rollout.</summary>
    public static bool HappensIn(Post p, DateTimeOffset? from, DateTimeOffset? to)
    {
        bool Overlaps(DateTimeOffset start, DateTimeOffset end) => (to is null || start < to) && (from is null || end >= from);
        return (p.ActBy is { } act && Overlaps(act, act)) || (p.RolloutStartAt is { } start && Overlaps(start, p.RolloutEndAt ?? start));
    }

    public static string RelevanceOf(IReadOnlyCollection<string> services, DateTimeOffset? actBy, IReadOnlySet<string> used)
    {
        if (services.Count > 0 && !services.Any(used.Contains)) return "low";
        return actBy is not null && services.Count > 0 ? "high" : "medium";
    }

    /// <summary>Posts the tenant may see now (<see cref="Post.VisibleTo"/>), newest first. The database checks the audience, so posts for other
    /// organizations are never read or counted — a cap on the platform's rows hid older posts of this one (BUG-006).</summary>
    public static IQueryable<Post> Visible(IBlueAdminDb db, string tenantId, DateTimeOffset now)
    {
        var tenant = JsonSerializer.Serialize(new[] { tenantId });
        return db.Posts.AsNoTracking().Where(p => p.DeletedAt == null && p.PublishedAt <= now && (p.Audience == null || EF.Functions.JsonContains(p.Audience, tenant)))
            .OrderByDescending(p => p.PublishedAt);
    }

    /// <summary>Without the text: a post's body is up to 20,000 characters a language, and lists and counts go over every post there is.</summary>
    public static IQueryable<Post> WithoutBody(IQueryable<Post> posts) => posts.Select(p => new Post
    {
        Id = p.Id, Title = p.Title, Category = p.Category, Services = p.Services, Tags = p.Tags, ActBy = p.ActBy, PublishedAt = p.PublishedAt,
        RolloutStartAt = p.RolloutStartAt, RolloutEndAt = p.RolloutEndAt, CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt,
    });

    public static PostDto ToDto(Post p, PostRead? r, string? locale, DateTimeOffset now, string? relevance = null) => new(p.Id, p.Title.Resolve(locale), p.Body.Resolve(locale), p.Category.ToString(),
        p.Services, p.Tags, p.ActBy, p.PublishedAt, r?.ReadAt is not null, r?.Archived ?? false, r?.Favorite ?? false, r?.Helpful,
        p.UpdatedAt ?? p.PublishedAt, p.RolloutAt(now)?.ToString(), p.RolloutStartAt, p.RolloutEndAt, relevance, r?.NotRelevant ?? false, r?.FeedbackComment);
}

/// <summary>Message center (spec 6.8): posts by category, service and tag, with the admin's own read/archived/favorite state.</summary>
/// <param name="Relevance">A-071: high (a service the organization has, with an act-by date), medium (a service it has, or the whole platform), low (none of its services).</param>
/// <param name="WithRelevance">Also says how relevant each post is (the Relevance column); left out when BlueID does not answer.</param>
/// <param name="Timing">A-071: when the change asks for action: overdue, soon (within 30 days), later, none.</param>
public sealed record ListPosts(string View, string? Service, string? Category, string? Tag, string? Q, int Top, int Skip, string? Relevance = null, string? Timing = null,
    string? Sort = null, bool Descending = false, bool WithRelevance = false, string? Rollout = null, DateTimeOffset? From = null, DateTimeOffset? To = null) : IRequest<PostListDto>;

public sealed class ListPostsHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IBlueIdAdmin blueIdAdmin, IProductAdmin products) : IRequestHandler<ListPosts, PostListDto>
{
    public async Task<PostListDto> Handle(ListPosts r, CancellationToken ct)
    {
        if (!PostRules.Views.Contains(r.View)) throw AppException.Invalid("view_unknown", "view");
        if (r.Q is { Length: > 200 }) throw AppException.Invalid("search_too_long", "q");
        if (r.Relevance is { Length: > 0 } && !PostRules.Relevances.Contains(r.Relevance)) throw AppException.Invalid("relevance_unknown", "relevance");
        if (r.Sort is { Length: > 0 } && !PostRules.Sorts.Contains(r.Sort)) throw AppException.Invalid("sort_unknown", "sort");
        if (r.Timing is { Length: > 0 } && !PostRules.Timings.Contains(r.Timing)) throw AppException.Invalid("timing_unknown", "timing");
        if (r.Rollout is { Length: > 0 } && !Enum.IsDefined(typeof(RolloutStatus), r.Rollout)) throw AppException.Invalid("field_invalid", "rollout");
        var now = clock.UtcNow;
        // Only a search looks into the text of every post; otherwise it is read for the page that is shown.
        var searches = !string.IsNullOrWhiteSpace(r.Q);
        var visible = PostRules.Visible(db, admin.TenantId, now);
        var posts = await (searches ? visible : PostRules.WithoutBody(visible)).ToListAsync(ct);
        var ids = posts.Select(p => p.Id).ToList();
        var reads = (await db.PostReads.AsNoTracking().Where(x => x.UserSub == admin.Sub && ids.Contains(x.PostId)).ToListAsync(ct)).ToDictionary(x => x.PostId);
        var unread = posts.Count(p => !(reads.TryGetValue(p.Id, out var x) && (x.ReadAt is not null || x.Archived)));
        IEnumerable<Post> q = posts;
        if (!string.IsNullOrEmpty(r.Service)) q = q.Where(p => p.Services.Contains(r.Service, StringComparer.Ordinal));
        if (!string.IsNullOrEmpty(r.Category)) q = q.Where(p => p.Category.ToString() == r.Category);
        if (!string.IsNullOrEmpty(r.Tag)) q = q.Where(p => p.Tags.Contains(r.Tag, StringComparer.Ordinal));
        if (!string.IsNullOrEmpty(r.Timing))
            q = q.Where(p => PostRules.TimingOf(p.ActBy, now) == r.Timing);
        if (r.From is not null || r.To is not null) q = q.Where(p => PostRules.HappensIn(p, r.From, r.To));
        if (!string.IsNullOrEmpty(r.Rollout)) q = q.Where(p => p.RolloutAt(now)?.ToString() == r.Rollout);
        var filterRelevance = !string.IsNullOrEmpty(r.Relevance);
        HashSet<string>? used = null;
        if (filterRelevance || r.WithRelevance)
        {
            // The organization's services: BlueID and BlueAdmin always, plus every product with an active subscription that has seats
            // (a SUSPENDED or EXPIRED one keeps its seat count at BlueID but does not serve the organization).
            var answer = await blueIdAdmin.ListSubscriptionsAsync(ct);
            var subs = filterRelevance ? answer.OrThrow() : answer.Value;
            var bought = subs?.Where(s => s.Seats > 0 && s.Status is null or "ACTIVE").Select(s => s.Sku).ToHashSet(StringComparer.Ordinal);
            if (bought is not null)
                used = products.Products.Where(p => p.Skus.Any(bought.Contains)).Select(p => p.Key).Append(Systems.BlueId).Append(ServiceKeys.Admin).ToHashSet(StringComparer.Ordinal);
            if (filterRelevance) q = q.Where(p => PostRules.RelevanceOf(p.Services, p.ActBy, used!) == r.Relevance);
        }
        if (searches)
        {
            var term = r.Q!.Trim();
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
        if (!string.IsNullOrEmpty(r.Sort)) q = PostRules.Sorted(q, r.Sort, r.Descending, admin.Locale, now);
        var list = q.ToList();
        var page = list.Skip(Math.Max(r.Skip, 0)).Take(Math.Clamp(r.Top, 1, 200)).ToList();
        if (!searches)
        {
            var shown = page.Select(p => p.Id).ToList();
            var bodies = await db.Posts.AsNoTracking().Where(p => shown.Contains(p.Id)).Select(p => new { p.Id, p.Body }).ToDictionaryAsync(p => p.Id, p => p.Body, ct);
            foreach (var p in page) p.Body = bodies.GetValueOrDefault(p.Id) ?? [];
        }
        return new PostListDto(page
            .Select(p => PostRules.ToDto(p, reads.GetValueOrDefault(p.Id), admin.Locale, now, used is null ? null : PostRules.RelevanceOf(p.Services, p.ActBy, used))).ToList(), list.Count, unread);
    }
}

/// <summary>Opens one post and marks it read.</summary>
public sealed record GetPost(Guid Id) : IRequest<PostDto>, IRetryOnConflict;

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
        return PostRules.ToDto(post, read, admin.Locale, clock.UtcNow);
    }
}

/// <summary>Marks posts read/unread, archived, favorite — the admin's own state, not an admin action on the tenant.</summary>
public sealed record UpdatePostStates(IReadOnlyList<Guid> Ids, bool? Read, bool? Archived, bool? Favorite) : IRequest<Unit>, IRetryOnConflict;

public sealed class UpdatePostStatesHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<UpdatePostStates, Unit>
{
    public async Task<Unit> Handle(UpdatePostStates r, CancellationToken ct)
    {
        if (r.Ids.Count is 0 or > 500) throw AppException.Invalid("selection_invalid", "ids");
        if (r.Read is null && r.Archived is null && r.Favorite is null) throw AppException.Invalid("no_changes", null);
        var now = clock.UtcNow;
        var asked = r.Ids.Distinct().ToList();
        if (await PostRules.Visible(db, admin.TenantId, now).CountAsync(p => asked.Contains(p.Id), ct) != asked.Count) throw AppException.NotFound("post_not_found");
        var existing = (await db.PostReads.Where(x => x.UserSub == admin.Sub && r.Ids.Contains(x.PostId)).ToListAsync(ct)).ToDictionary(x => x.PostId);
        foreach (var id in asked)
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
public sealed record RatePost(Guid Id, bool? Helpful, bool NotRelevant = false, string? Comment = null) : IRequest<Unit>, IRetryOnConflict
{
    public const int MaxComment = 1000;
}

public sealed class RatePostHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder) : IRequestHandler<RatePost, Unit>
{
    public async Task<Unit> Handle(RatePost r, CancellationToken ct)
    {
        if (r.Comment is { Length: > RatePost.MaxComment }) throw AppException.Invalid("too_long", "comment");
        var post = await db.Posts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.Id, ct);
        if (post is null || !post.VisibleTo(admin.TenantId, clock.UtcNow)) throw AppException.NotFound("post_not_found");
        var read = await db.PostReads.FirstOrDefaultAsync(x => x.UserSub == admin.Sub && x.PostId == r.Id, ct);
        if (read is null)
        {
            read = new PostRead { PostId = r.Id, UserSub = admin.Sub, TenantId = admin.TenantId, CreatedBy = admin.Sub, ReadAt = clock.UtcNow };
            db.PostReads.Add(read);
        }
        read.Helpful = r.Helpful;
        read.NotRelevant = r.Helpful == false && r.NotRelevant;
        read.FeedbackComment = r.Helpful is null || string.IsNullOrWhiteSpace(r.Comment) ? null : r.Comment.Trim();
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("messages.feedback", "post", post.Id.ToString("D"), post.Title.Resolve("en"), true,
            details: new Dictionary<string, string> { ["helpful"] = r.Helpful switch { true => "yes", false => "no", null => "cleared" }, ["notRelevant"] = read.NotRelevant ? "true" : "false" }, ct: ct);
        return Unit.Value;
    }
}

/// <summary>Shares a post by email with colleagues (spec 6.8); audited.</summary>
public sealed record SharePost(Guid Id, IReadOnlyList<string> Emails, string? Note, bool CopyToMe = false) : IRequest<Unit>;

public sealed class SharePostHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IOrgMailer email, ITextResources text, IActionRecorder recorder, IPublicUrl publicUrl)
    : IRequestHandler<SharePost, Unit>
{
    public async Task<Unit> Handle(SharePost r, CancellationToken ct)
    {
        var to = EmailRules.Recipients(r.Emails);
        if (r.CopyToMe)
        {
            if (string.IsNullOrEmpty(admin.Email)) throw AppException.Invalid("no_email_address", null);
            if (!to.Contains(admin.Email, StringComparer.OrdinalIgnoreCase)) to.Add(admin.Email);
        }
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
    /// <summary>1 to 10 addresses to share something with, each once.</summary>
    public static List<string> Recipients(IReadOnlyList<string>? emails)
    {
        var to = (emails ?? []).Select(e => e.Trim()).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (to.Count is 0 or > 10 || to.Any(e => e.Length > 320 || !IsValid(e))) throw AppException.Invalid("emails_invalid", "emails");
        return to;
    }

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
    IReadOnlyList<string>? HealthServices = null, IReadOnlyList<Guid>? WatchedIncidents = null, bool MajorUpdateEmails = false, bool DataPrivacyEmails = false,
    IReadOnlyList<string>? HealthKinds = null);

public sealed record GetDigestPrefs : IRequest<DigestPrefsDto>;

public sealed class GetDigestPrefsHandler(IBlueAdminDb db, ICurrentAdmin admin, IEmailSender email) : IRequestHandler<GetDigestPrefs, DigestPrefsDto>
{
    public async Task<DigestPrefsDto> Handle(GetDigestPrefs request, CancellationToken ct)
    {
        var p = await db.DigestPrefs.AsNoTracking().FirstOrDefaultAsync(x => x.UserSub == admin.Sub && x.TenantId == admin.TenantId, ct);
        return new DigestPrefsDto((p?.Frequency ?? DigestFrequency.None).ToString(), p?.Services ?? [], p?.ExtraEmails ?? [], p?.IncidentEmails ?? false, admin.Email, email.Enabled,
            p?.HealthServices ?? [], p?.WatchedIncidents ?? [], p?.MajorUpdateEmails ?? false, p?.DataPrivacyEmails ?? false, p?.HealthKinds ?? []);
    }
}

/// <summary>Daily/weekly digest and incident notices (spec 6.8), sent to the admin's own email from the session.</summary>
/// <summary>A null <paramref name="HealthServices"/>, <paramref name="HealthKinds"/>, <paramref name="MajorUpdateEmails"/> or <paramref name="DataPrivacyEmails"/> keeps what was saved: the two pages send only their own.</summary>
public sealed record SaveDigestPrefs(string Frequency, IReadOnlyList<string>? Services, IReadOnlyList<string>? ExtraEmails, bool IncidentEmails,
    IReadOnlyList<string>? HealthServices = null, bool? MajorUpdateEmails = null, bool? DataPrivacyEmails = null, IReadOnlyList<string>? HealthKinds = null) : IRequest<DigestPrefsDto>, IRetryOnConflict;

public sealed class SaveDigestPrefsHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder, ISender mediator) : IRequestHandler<SaveDigestPrefs, DigestPrefsDto>
{
    public async Task<DigestPrefsDto> Handle(SaveDigestPrefs r, CancellationToken ct)
    {
        if (!Enum.TryParse<DigestFrequency>(r.Frequency, false, out var freq) || !Enum.IsDefined(freq)) throw AppException.Invalid("frequency_invalid", "frequency");
        var services = (r.Services ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (services.Any(s => !ServiceKeys.IsKnown(s))) throw AppException.Invalid("service_unknown", "services");
        var health = r.HealthServices?.Distinct(StringComparer.Ordinal).ToList();
        if (health is not null && health.Any(s => !ServiceKeys.IsKnown(s))) throw AppException.Invalid("service_unknown", "healthServices");
        var kinds = r.HealthKinds?.Distinct(StringComparer.Ordinal).ToList();
        if (kinds is not null && kinds.Any(k => !Enum.IsDefined(typeof(IncidentClassification), k))) throw AppException.Invalid("field_invalid", "healthKinds");
        var extra = (r.ExtraEmails ?? []).Select(e => e.Trim()).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (extra.Count > 10 || extra.Any(e => !EmailRules.IsValid(e))) throw AppException.Invalid("emails_invalid", "extraEmails");
        if ((freq != DigestFrequency.None || r.IncidentEmails || r.MajorUpdateEmails == true || r.DataPrivacyEmails == true) && string.IsNullOrEmpty(admin.Email)) throw AppException.Invalid("no_email_address", null);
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
        if (kinds is not null) p.HealthKinds = kinds;
        var wanted = p.MajorUpdateEmails || p.DataPrivacyEmails;
        p.MajorUpdateEmails = r.MajorUpdateEmails ?? p.MajorUpdateEmails;
        p.DataPrivacyEmails = r.DataPrivacyEmails ?? p.DataPrivacyEmails;
        if (!wanted && (p.MajorUpdateEmails || p.DataPrivacyEmails)) p.NoticesSince = clock.UtcNow;
        p.Email = admin.Email;
        p.Locale = admin.Locale;
        p.TimeZone = admin.TimeZone;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("messages.digest.update", "user", admin.Sub, admin.DisplayName, true,
            details: new Dictionary<string, string> { ["frequency"] = freq.ToString(), ["incidentEmails"] = r.IncidentEmails ? "true" : "false", ["extraEmails"] = extra.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["healthServices"] = health is null ? "unchanged" : health.Count == 0 ? "all" : string.Join(' ', health),
                ["healthKinds"] = kinds is null ? "unchanged" : kinds.Count == 0 ? "all" : string.Join(' ', kinds),
                ["majorUpdateEmails"] = p.MajorUpdateEmails ? "true" : "false", ["dataPrivacyEmails"] = p.DataPrivacyEmails ? "true" : "false" }, ct: ct);
        return await mediator.Send(new GetDigestPrefs(), ct);
    }
}

/// <summary>Builds and sends due digests (Hangfire job, every 15 minutes).</summary>
public static class Digests
{
    /// <summary>How long a digest that cannot be sent is tried again before its posts are given up.</summary>
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(2);

    /// <summary>Major updates and data privacy posts, one email each (docs/11 M-283). A post is remembered once sent, so a failed one is tried again for two days.</summary>
    public static async Task<int> SendNoticesAsync(IBlueAdminDb db, IOrgMailer email, ITextResources text, string publicUrl, DateTimeOffset now, CancellationToken ct)
    {
        if (!email.Enabled) return 0;
        var sent = 0;
        var oldest = now.AddDays(-2);
        var prefs = await db.DigestPrefs.Where(p => !p.MessagesPaused && (p.MajorUpdateEmails || p.DataPrivacyEmails) && p.Email != null && p.DeletedAt == null).ToListAsync(ct);
        foreach (var tenant in prefs.Where(p => p.TenantId is not null).GroupBy(p => p.TenantId!))
        {
            var recent = await PostRules.Visible(db, tenant.Key, now).Where(x => x.PublishedAt > oldest).ToListAsync(ct);
            foreach (var p in tenant)
            {
                var due = recent.Where(x => x.PublishedAt > (p.NoticesSince ?? oldest) && !p.NotifiedPosts.Contains(x.Id)
                    && ((p.MajorUpdateEmails && x.Tags.Contains(PostTags.MajorUpdate, StringComparer.Ordinal)) || (p.DataPrivacyEmails && x.Tags.Contains(PostTags.DataPrivacy, StringComparer.Ordinal)))
                    && (p.Services.Count == 0 || x.Services.Count == 0 || x.Services.Any(s => p.Services.Contains(s, StringComparer.Ordinal)))).ToList();
                if (due.Count == 0) continue;
                var notified = p.NotifiedPosts.Where(id => recent.Any(x => x.Id == id)).ToList();
                foreach (var x in due)
                {
                    var args = new Dictionary<string, string>
                    {
                        ["title"] = x.Title.Resolve(p.Locale), ["body"] = x.Body.Resolve(p.Locale), ["link"] = publicUrl.TrimEnd('/') + "/messages/" + x.Id,
                        ["tags"] = string.Join(", ", x.Tags.Select(t => text.Get(p.Locale, "messages.tags." + t))),
                    };
                    if (!await email.SendAsync(tenant.Key, [p.Email!, .. p.ExtraEmails], text.Get(p.Locale, "email.notice.subject", args), text.Get(p.Locale, "email.notice.body", args), ct)) continue;
                    notified.Add(x.Id);
                    sent++;
                }
                p.NotifiedPosts = notified;
                await db.SaveChangesAsync(ct);
            }
        }
        return sent;
    }

    public static async Task<int> SendDueAsync(IBlueAdminDb db, IOrgMailer email, ITextResources text, string publicUrl, DateTimeOffset now, CancellationToken ct)
    {
        if (!email.Enabled) return 0;
        var sent = 0;
        var prefs = await db.DigestPrefs.Where(p => !p.MessagesPaused && p.Frequency != DigestFrequency.None && p.Email != null && p.DeletedAt == null).ToListAsync(ct);
        foreach (var p in prefs)
        {
            var period = p.Frequency == DigestFrequency.Daily ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7);
            if (p.LastSentAt is { } last && now - last < period) continue;
            var since = p.LastSentAt ?? now - period;
            // A post about no service in particular is about the whole platform: everyone gets it, whatever services they chose.
            var posts = (await PostRules.WithoutBody(PostRules.Visible(db, p.TenantId!, now).Where(x => x.PublishedAt > since)).ToListAsync(ct))
                .Where(x => (p.Services.Count == 0 || x.Services.Count == 0 || x.Services.Any(s => p.Services.Contains(s, StringComparer.Ordinal)))).ToList();
            if (posts.Count == 0)
            {
                p.LastSentAt = now;
                await db.SaveChangesAsync(ct);
                continue;
            }
            var lines = string.Join("\n", posts.Select(x => "• " + x.Title.Resolve(p.Locale) + (x.ActBy is { } a ? " (" + text.Get(p.Locale, "email.digest.actBy", new Dictionary<string, string> { ["date"] = a.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }) + ")" : "")
                + "\n  " + publicUrl.TrimEnd('/') + "/messages/" + x.Id));
            var args = new Dictionary<string, string> { ["count"] = posts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), ["posts"] = lines, ["link"] = publicUrl.TrimEnd('/') + "/messages" };
            if (await email.SendAsync(p.TenantId!, [p.Email!, .. p.ExtraEmails], text.Get(p.Locale, "email.digest.subject", args), text.Get(p.Locale, "email.digest.body", args), ct))
            {
                p.LastSentAt = now;
                sent++;
            }
            else
            {
                // Not sent: the same posts go with the next run, so the start of the period stays where it was.
                p.LastSentAt = now - since < period + GiveUpAfter ? since : now;
            }
            // Person by person: a run that stops halfway does not send the same digest again.
            await db.SaveChangesAsync(ct);
        }
        return sent;
    }
}
