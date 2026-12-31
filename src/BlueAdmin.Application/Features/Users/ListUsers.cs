using System.Globalization;
using System.Text;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Users;

/// <summary>Active users list (spec 6.2.1): view, search, sort, cursor paging; licenses and sign-in state come with each row.</summary>
public sealed record ListUsers(string View, string? Search, string? OrderBy, int Top, string? Cursor, bool Count, string? Domain = null, string? Location = null, string? Role = null,
    string? Department = null, string? JobTitle = null, string? Source = null, string? Office = null, string? SignIn = null, string? Sku = null) : IRequest<UserListDto>
{
    /// <summary>Most admins one role view lists (people holding one admin role are few; BlueID has no role filter on users).</summary>
    public const int MaxRoleHolders = 1000;

    public static void CheckRole(string view, string role)
    {
        if (view != UserViews.Admins) throw AppException.Invalid("role_needs_admins_view", "role");
        if (role.Length > 64 || !role.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_')) throw AppException.Invalid("role_invalid", "role");
    }

    public static HashSet<string> HoldersOf(string role, IEnumerable<AdminRoleAssignment> assignments) =>
        assignments.Where(a => a.Role == role && a.UserId is not null).Select(a => a.UserId!).ToHashSet(StringComparer.Ordinal);

    /// <summary>Where a person's account comes from (contract 8.3): created here, SCIM or LDAP sync, or first sign-in (JIT).</summary>
    public static readonly IReadOnlySet<string> Sources = new HashSet<string>(StringComparer.Ordinal) { "LOCAL", "SCIM", "LDAP_SYNC", "JIT" };

    /// <summary>
    /// View, search, and the filters of the admin center: Domain (sign-in name on a domain), Location (usage location, ISO 3166 alpha-2),
    /// Department, Job title and Office (exact, any case), Source (synced or not) and sign-in status (docs/11 M-055, M-056).
    /// </summary>
    public static string BuildFilter(string view, string? search, string? domain = null, string? location = null,
        string? department = null, string? jobTitle = null, string? source = null, string? office = null, string? signIn = null)
    {
        var parts = new List<string>();
        var viewFilter = UserViews.Filter(view) ?? throw AppException.Invalid("view_unknown", "view");
        parts.Add(viewFilter);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = DirectoryFilter.Quote(search.Trim());
            parts.Add($"(displayName sw {q} or userPrincipalName sw {q} or mail sw {q} or givenName sw {q} or familyName sw {q})");
        }
        if (!string.IsNullOrWhiteSpace(domain))
        {
            var d = domain.Trim().ToLowerInvariant();
            if (d.Length > 253 || !DomainName.IsMatch(d)) throw AppException.Invalid("domain_invalid", "domain");
            parts.Add($"userPrincipalName co {DirectoryFilter.Quote("@" + d)}");
        }
        if (!string.IsNullOrWhiteSpace(location))
        {
            var l = location.Trim().ToUpperInvariant();
            if (l.Length != 2 || !l.All(char.IsAsciiLetterUpper)) throw AppException.Invalid("location_invalid", "location");
            parts.Add($"usageLocation eq {DirectoryFilter.Quote(l)}");
        }
        foreach (var (value, attr) in new[] { (department, "department"), (jobTitle, "jobTitle"), (office, "office") })
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (value.Trim().Length > 128) throw AppException.Invalid("too_long", attr);
            parts.Add($"{attr} eq {DirectoryFilter.Quote(value.Trim())}");
        }
        if (!string.IsNullOrWhiteSpace(source))
        {
            if (!Sources.Contains(source)) throw AppException.Invalid("source_invalid", "source");
            parts.Add($"source eq {DirectoryFilter.Quote(source)}");
        }
        if (!string.IsNullOrWhiteSpace(signIn))
        {
            parts.Add(signIn switch
            {
                "allowed" => "accountEnabled eq true",
                "blocked" => "accountEnabled eq false",
                _ => throw AppException.Invalid("sign_in_filter_invalid", "signIn"),
            });
        }
        return string.Join(" and ", parts);
    }

    private static readonly System.Text.RegularExpressions.Regex DomainName = new(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static string? Order(string? orderBy) => orderBy switch
    {
        null or "" or "displayName" => "displayName",
        "userPrincipalName" => "userPrincipalName",
        _ => throw AppException.Invalid("order_by_invalid", "orderBy"),
    };
}

/// <summary>
/// One page of a view: from the directory API, from /admin/v1/users for the admin and licence views, the priority accounts, or the people
/// who still have a mailbox without a mail licence. The system named is the one that answered, or did not.
/// </summary>
public sealed class UserPages(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IPriorityAccounts priority, IProductAdmin products)
{
    /// <summary>Pages of people and of the mailbox report read for <see cref="UserViews.MailboxUnlicensed"/>.</summary>
    private const int MaxPages = 100;

    /// <summary>Pages of 200 people read for one page of <see cref="FetchWithLicenseAsync"/>.</summary>
    private const int MaxLicensePages = 25;

    public void CheckSku(string sku)
    {
        if (!products.Products.SelectMany(p => p.Skus).Contains(sku, StringComparer.Ordinal)) throw AppException.Invalid("license_sku_unknown", "sku");
    }

    /// <summary>
    /// A view narrowed to the holders of one licence ("Assigned product license" of a custom filter, docs/11 M-055). BlueID has no licence
    /// filter, so its pages are read on until enough holders are found; the cursor stays BlueID's, and a page may hold more or fewer rows than asked.
    /// </summary>
    public async Task<(string System, SourceResult<Page<DirectoryUser>> Result)> FetchWithLicenseAsync(string view, UserQuery query, string? sku, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(sku)) return await FetchAsync(view, query, ct);
        CheckSku(sku);
        var people = new List<DirectoryUser>();
        var cursor = query.Cursor;
        for (var pages = 0; pages < MaxLicensePages; pages++)
        {
            var (system, page) = await FetchAsync(view, query with { Top = 200, Cursor = cursor, Count = false }, ct);
            if (!page.IsOk) return (system, page);
            people.AddRange(page.Value!.Items.Where(u => (u.Licenses ?? []).Contains(sku, StringComparer.Ordinal)));
            cursor = page.Value.NextCursor;
            if (cursor is null || people.Count >= query.Top) break;
        }
        return (Systems.BlueId, SourceResult<Page<DirectoryUser>>.Ok(new Page<DirectoryUser>(people, cursor)));
    }

    public async Task<(string System, SourceResult<Page<DirectoryUser>> Result)> FetchAsync(string view, UserQuery query, CancellationToken ct) => view switch
    {
        UserViews.Priority => (Systems.BlueId, await priority.PeopleAsync(query.Filter, ct)),
        UserViews.MailboxUnlicensed => await MailboxUnlicensedAsync(query, ct),
        UserViews.LicenseErrors => (Systems.BlueId, await LicenseErrorsAsync(query, ct)),
        _ when UserViews.AdminApi.TryGetValue(view, out var flags) => (Systems.BlueId, await blueIdAdmin.ListUsersAsync(query, flags.IsAdmin, flags.Licensed, ct)),
        _ => (Systems.BlueId, await directory.ListUsersAsync(query, ct)),
    };

    /// <summary>
    /// "Unlicensed users with mailboxes" of the Microsoft 365 admin center (docs/11 M-056): BlueMail's mailboxUsage report says who has a
    /// mailbox, BlueID who holds one of its licences. One page, no cursor. Only that the mailbox exists is shown, none of the report's
    /// figures, so concealed names in reports stay concealed (D24).
    /// </summary>
    private async Task<(string, SourceResult<Page<DirectoryUser>>)> MailboxUnlicensedAsync(UserQuery query, CancellationToken ct)
    {
        var mail = products.Find(Systems.Mail);
        if (mail is null) return (Systems.Mail, SourceResult<Page<DirectoryUser>>.Fail(SourceState.NotConfigured));
        var owners = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        var pages = 0;
        do
        {
            var report = await products.GetReportAsync(mail.Key, "mailboxUsage", "D7", cursor, ct);
            if (!report.IsOk) return (Systems.Mail, report.Map(_ => new Page<DirectoryUser>([], null)));
            var column = report.Value!.Columns.FirstOrDefault(c => c.Type == "user")?.Key ?? "user";
            foreach (var row in report.Value.Rows)
            {
                if (row.TryGetValue(column, out var u) && u.ValueKind == JsonValueKind.Object && u.TryGetProperty("id", out var id)) owners.Add(id.ToString());
            }
            cursor = report.Value.NextCursor;
        }
        while (cursor is not null && ++pages < MaxPages);

        bool Keep(DirectoryUser u) => owners.Contains(u.Id) && !(u.Licenses ?? []).Any(l => mail.Skus.Contains(l, StringComparer.Ordinal));
        var people = await EveryoneAsync(query with { WithoutLicense = mail.Resource }, Keep, ct);
        // BlueID knows no licences under the configured resource: everyone is read, as before contract 1.90.
        return (Systems.BlueId, people.ErrorCode == "license_resource_unknown" ? await EveryoneAsync(query, Keep, ct) : people);
    }

    /// <summary>The people named by BlueID's license errors (contract 1.45, B-37). One page, no cursor.</summary>
    private async Task<SourceResult<Page<DirectoryUser>>> LicenseErrorsAsync(UserQuery query, CancellationToken ct)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        var pages = 0;
        do
        {
            var errors = await blueIdAdmin.ListLicenseErrorsAsync(cursor, 200, ct);
            if (!errors.IsOk) return errors.Map(_ => new Page<DirectoryUser>([], null));
            ids.UnionWith(errors.Value!.Items.Select(e => e.UserId));
            cursor = errors.Value.NextCursor;
        }
        while (cursor is not null && ++pages < MaxPages);
        return ids.Count == 0 ? SourceResult<Page<DirectoryUser>>.Ok(new Page<DirectoryUser>([], null, 0)) : await EveryoneAsync(query, u => ids.Contains(u.Id), ct);
    }

    private async Task<SourceResult<Page<DirectoryUser>>> EveryoneAsync(UserQuery query, Func<DirectoryUser, bool> keep, CancellationToken ct)
    {
        var people = new List<DirectoryUser>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await directory.ListUsersAsync(query with { Top = 999, Cursor = cursor, Count = false }, ct);
            if (!page.IsOk) return page;
            people.AddRange(page.Value!.Items.Where(keep));
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && ++pages < MaxPages);
        return SourceResult<Page<DirectoryUser>>.Ok(new Page<DirectoryUser>(people, null, people.Count) { Truncated = cursor is not null });
    }
}

public sealed class ListUsersHandler(UserPages pages, IBlueIdAdmin blueIdAdmin) : IRequestHandler<ListUsers, UserListDto>
{
    public async Task<UserListDto> Handle(ListUsers r, CancellationToken ct)
    {
        if (r.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        if (!string.IsNullOrEmpty(r.Role)) return await ByRoleAsync(r, ct);
        var (system, result) = await pages.FetchWithLicenseAsync(r.View, new UserQuery
        {
            Filter = ListUsers.BuildFilter(r.View, r.Search, r.Domain, r.Location, r.Department, r.JobTitle, r.Source, r.Office, r.SignIn),
            OrderBy = ListUsers.Order(r.OrderBy),
            Top = Math.Clamp(r.Top, 1, 200),
            Cursor = r.Cursor,
            Count = r.Count,
        }, r.Sku, ct);
        return new UserListDto(
            SourceDto.From<IReadOnlyList<UserRow>>(system, result.Map<IReadOnlyList<UserRow>>(p => p.Items.Select(UserRow.From).ToList())),
            result.Value?.NextCursor,
            result.Value is { Truncated: true } ? null : result.Value?.Count,
            result.Value?.Truncated ?? false);
    }

    /// <summary>
    /// The admins holding one role ("Billing admins", "Global admins"… as in the Microsoft 365 admin center): BlueID's role assignments
    /// say who, the admin view of /admin/v1/users gives the rows, with the same search and filters; one page, no cursor.
    /// </summary>
    private async Task<UserListDto> ByRoleAsync(ListUsers r, CancellationToken ct)
    {
        ListUsers.CheckRole(r.View, r.Role!);
        if (!string.IsNullOrEmpty(r.Sku)) pages.CheckSku(r.Sku);
        var assignments = await blueIdAdmin.ListAdminRoleAssignmentsAsync(ct);
        if (!assignments.IsOk)
            return new UserListDto(SourceDto.From<IReadOnlyList<UserRow>>(Systems.BlueId, assignments.Map<IReadOnlyList<UserRow>>(_ => [])), null, null);
        var holders = ListUsers.HoldersOf(r.Role!, assignments.Value!);
        var rows = new List<UserRow>();
        string? cursor = null;
        do
        {
            var (_, page) = await pages.FetchAsync(UserViews.Admins, new UserQuery
            {
                Filter = ListUsers.BuildFilter(r.View, r.Search, r.Domain, r.Location, r.Department, r.JobTitle, r.Source, r.Office, r.SignIn),
                OrderBy = ListUsers.Order(r.OrderBy),
                Top = 200,
                Cursor = cursor,
            }, ct);
            if (!page.IsOk) return new UserListDto(SourceDto.From<IReadOnlyList<UserRow>>(Systems.BlueId, page.Map<IReadOnlyList<UserRow>>(_ => [])), null, null);
            rows.AddRange(page.Value!.Items.Where(u => holders.Contains(u.Id) && (string.IsNullOrEmpty(r.Sku) || (u.Licenses ?? []).Contains(r.Sku, StringComparer.Ordinal))).Select(UserRow.From));
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && rows.Count <= ListUsers.MaxRoleHolders);
        var (list, more) = Listed.From(rows, ListUsers.MaxRoleHolders);
        return new UserListDto(SourceDto.From(Systems.BlueId, SourceResult<IReadOnlyList<UserRow>>.Ok(list)), null, more ? null : list.Count, more);
    }
}

/// <summary>CSV export of a whole view (spec 6.2.1), all pages, UTF-8 with BOM so spreadsheet tools read Vietnamese.</summary>
public sealed record ExportUsers(string View, string? Search, IReadOnlyList<string> Columns, string? Domain = null, string? Location = null,
    string? Department = null, string? JobTitle = null, string? Source = null, string? Sku = null, string? Office = null, string? SignIn = null,
    string? Role = null) : IRequest<string>
{
    public static readonly IReadOnlyList<string> AllColumns =
        ["displayName", "userPrincipalName", "mail", "accountType", "accountEnabled", "licenses", "jobTitle", "department", "office", "usageLocation", "createdAt", "lastSignInAt", "id"];

    /// <summary>Cap of one export (100 pages of 999); past it the export is refused, never cut: larger tenants export by view, filter or search.</summary>
    public const int MaxRows = 99_900;
}

public sealed class ExportUsersHandler(UserPages pages, IBlueIdAdmin blueIdAdmin, IActionRecorder recorder) : IRequestHandler<ExportUsers, string>
{
    public async Task<string> Handle(ExportUsers r, CancellationToken ct)
    {
        var columns = r.Columns.Count == 0 ? ExportUsers.AllColumns : r.Columns;
        if (columns.Any(c => !ExportUsers.AllColumns.Contains(c))) throw AppException.Invalid("column_unknown", "columns");
        // The people of one product ("Export users" of Your products, docs/11 M-154): BlueID has no licence filter, so its rows are matched here.
        if (r.Sku is not null) pages.CheckSku(r.Sku);
        // The same people as the list filtered by one role; an unanswered role list fails the export instead of exporting every admin.
        HashSet<string>? holders = null;
        if (!string.IsNullOrEmpty(r.Role))
        {
            ListUsers.CheckRole(r.View, r.Role);
            holders = ListUsers.HoldersOf(r.Role, (await blueIdAdmin.ListAdminRoleAssignmentsAsync(ct)).OrThrow());
        }
        var sb = new StringBuilder(Csv.Bom);
        sb.AppendJoin(',', columns.Select(Csv.Escape)).Append("\r\n");
        string? cursor = null;
        var rows = 0;
        do
        {
            var page = (await pages.FetchAsync(r.View, new UserQuery
            {
                Filter = ListUsers.BuildFilter(r.View, r.Search, r.Domain, r.Location, r.Department, r.JobTitle, r.Source, r.Office, r.SignIn), OrderBy = "displayName", Top = 999, Cursor = cursor,
            }, ct)).Result.OrThrow();
            if (page.Truncated) throw AppException.Invalid(Csv.TooManyRows);
            foreach (var u in page.Items.Where(u => (holders is null || holders.Contains(u.Id)) && (r.Sku is null || (u.Licenses ?? []).Contains(r.Sku, StringComparer.Ordinal))))
            {
                if (++rows > ExportUsers.MaxRows) throw AppException.Invalid(Csv.TooManyRows);
                sb.AppendJoin(',', columns.Select(c => Csv.Escape(Value(u, c)))).Append("\r\n");
            }
            cursor = page.NextCursor;
        }
        while (cursor is not null);
        var details = new Dictionary<string, string> { ["rows"] = rows.ToString(CultureInfo.InvariantCulture) };
        if (r.Sku is not null) details["sku"] = r.Sku;
        if (holders is not null) details["role"] = r.Role!;
        await recorder.RecordAsync("user.export", "users", r.View, null, true, details: details, ct: ct);
        return sb.ToString();
    }

    private static string Value(DirectoryUser u, string column) => column switch
    {
        "displayName" => u.DisplayName,
        "userPrincipalName" => u.UserPrincipalName,
        "mail" => u.Mail ?? "",
        "accountType" => u.AccountType,
        "accountEnabled" => u.AccountEnabled ? "true" : "false",
        "licenses" => string.Join(';', u.Licenses ?? []),
        "jobTitle" => u.JobTitle ?? "",
        "department" => u.Department ?? "",
        "office" => u.Office ?? "",
        "usageLocation" => u.UsageLocation ?? "",
        "createdAt" => u.CreatedAt?.ToString("O", CultureInfo.InvariantCulture) ?? "",
        "lastSignInAt" => u.LastSignInAt?.ToString("O", CultureInfo.InvariantCulture) ?? "",
        _ => u.Id,
    };
}

/// <summary>CSV of the deleted users (admin center "Export deleted users"): who, when deleted, restorable until.</summary>
public sealed record ExportDeletedUsers : IRequest<string>;

public sealed class ExportDeletedUsersHandler(IBlueIdAdmin blueIdAdmin, IActionRecorder recorder) : IRequestHandler<ExportDeletedUsers, string>
{
    public async Task<string> Handle(ExportDeletedUsers r, CancellationToken ct)
    {
        var users = (await blueIdAdmin.ListDeletedUsersAsync(ct)).OrThrow().OrderByDescending(u => u.DeletedAt).ToList();
        var sb = new StringBuilder(Csv.Bom);
        sb.Append("displayName,userPrincipalName,accountType,licenses,deletedAt,restoreUntil,id\r\n");
        foreach (var u in users)
        {
            sb.AppendJoin(',', new[]
            {
                u.DisplayName, u.UserPrincipalName, u.AccountType, string.Join(';', u.Licenses ?? []),
                u.DeletedAt?.ToString("O", CultureInfo.InvariantCulture), u.RestoreUntil?.ToString("O", CultureInfo.InvariantCulture), u.Id,
            }.Select(Csv.Escape)).Append("\r\n");
        }
        await recorder.RecordAsync("user.export", "users", "deleted", null, true, details: new Dictionary<string, string> { ["rows"] = users.Count.ToString(CultureInfo.InvariantCulture) }, ct: ct);
        return sb.ToString();
    }
}

public static class Csv
{
    /// <summary>UTF-8 byte order mark, so spreadsheet tools read Vietnamese text correctly.</summary>
    public const string Bom = "﻿";

    /// <summary>Error of an export with more rows than one file takes: a file that stops halfway would look complete.</summary>
    public const string TooManyRows = "export_too_many_rows";

    /// <summary>RFC 4180 quoting, and a leading quote on formula-like cells (CSV injection).</summary>
    public static string Escape(string? value)
    {
        var v = value ?? "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0], StringComparison.Ordinal)) v = "'" + v;
        return v.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : v;
    }

    /// <summary>Parses RFC 4180 CSV (quotes, doubled quotes, CRLF/LF, BOM).</summary>
    public static List<List<string>> Parse(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var i = text.Length > 0 && text[0] == Bom[0] ? 1 : 0;
        for (; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': quoted = true; break;
                case ',': row.Add(cell.ToString()); cell.Clear(); break;
                case '\r': break;
                case '\n': row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = []; break;
                default: cell.Append(c); break;
            }
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows.Where(r => r.Any(c => c.Length > 0)).ToList();
    }
}
