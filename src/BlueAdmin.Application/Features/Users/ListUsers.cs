using System.Globalization;
using System.Text;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using MediatR;

namespace BlueAdmin.Application.Features.Users;

/// <summary>Active users list (spec 6.2.1): view, search, sort, cursor paging; licenses and sign-in state come with each row.</summary>
public sealed record ListUsers(string View, string? Search, string? OrderBy, int Top, string? Cursor, bool Count, string? Domain = null, string? Location = null, string? Role = null,
    string? Department = null, string? JobTitle = null, string? Source = null) : IRequest<UserListDto>
{
    /// <summary>Most admins one role view lists (people holding one admin role are few; BlueID has no role filter on users).</summary>
    public const int MaxRoleHolders = 1000;

    /// <summary>Where a person's account comes from (contract 8.3): created here, SCIM or LDAP sync, or first sign-in (JIT).</summary>
    public static readonly IReadOnlySet<string> Sources = new HashSet<string>(StringComparer.Ordinal) { "LOCAL", "SCIM", "LDAP_SYNC", "JIT" };

    /// <summary>
    /// View, search, and the filters of the admin center: Domain (sign-in name on a domain), Location (usage location, ISO 3166 alpha-2),
    /// Department and Job title (exact, any case), and Source (synced or not, docs/11 M-055, M-056).
    /// </summary>
    public static string BuildFilter(string view, string? search, string? domain = null, string? location = null,
        string? department = null, string? jobTitle = null, string? source = null)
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
        foreach (var (value, attr) in new[] { (department, "department"), (jobTitle, "jobTitle") })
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

/// <summary>One page of a view: from the directory API, from /admin/v1/users for the admin and licence views, or the priority accounts.</summary>
public static class UserPages
{
    public static Task<SourceResult<Page<DirectoryUser>>> FetchAsync(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IPriorityAccounts priority, string view, UserQuery query, CancellationToken ct) =>
        view == UserViews.Priority ? priority.PeopleAsync(query.Filter, ct)
            : UserViews.AdminApi.TryGetValue(view, out var flags)
            ? blueIdAdmin.ListUsersAsync(query, flags.IsAdmin, flags.Licensed, ct)
            : directory.ListUsersAsync(query, ct);
}

public sealed class ListUsersHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IPriorityAccounts priority) : IRequestHandler<ListUsers, UserListDto>
{
    public async Task<UserListDto> Handle(ListUsers r, CancellationToken ct)
    {
        if (r.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        if (!string.IsNullOrEmpty(r.Role)) return await ByRoleAsync(r, ct);
        var result = await UserPages.FetchAsync(directory, blueIdAdmin, priority, r.View, new UserQuery
        {
            Filter = ListUsers.BuildFilter(r.View, r.Search, r.Domain, r.Location, r.Department, r.JobTitle, r.Source),
            OrderBy = ListUsers.Order(r.OrderBy),
            Top = Math.Clamp(r.Top, 1, 200),
            Cursor = r.Cursor,
            Count = r.Count,
        }, ct);
        return new UserListDto(
            SourceDto.From<IReadOnlyList<UserRow>>(Systems.BlueId, result.Map<IReadOnlyList<UserRow>>(p => p.Items.Select(UserRow.From).ToList())),
            result.Value?.NextCursor,
            result.Value?.Count);
    }

    /// <summary>
    /// The admins holding one role ("Billing admins", "Global admins"… as in the Microsoft 365 admin center): BlueID's role assignments
    /// say who, the admin view of /admin/v1/users gives the rows, with the same search and filters; one page, no cursor.
    /// </summary>
    private async Task<UserListDto> ByRoleAsync(ListUsers r, CancellationToken ct)
    {
        if (r.View != UserViews.Admins) throw AppException.Invalid("role_needs_admins_view", "role");
        if (r.Role!.Length > 64 || !r.Role.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_')) throw AppException.Invalid("role_invalid", "role");
        var assignments = await blueIdAdmin.ListAdminRoleAssignmentsAsync(ct);
        if (!assignments.IsOk)
            return new UserListDto(SourceDto.From<IReadOnlyList<UserRow>>(Systems.BlueId, assignments.Map<IReadOnlyList<UserRow>>(_ => [])), null, null);
        var holders = assignments.Value!.Where(a => a.Role == r.Role && a.UserId is not null).Select(a => a.UserId!).ToHashSet(StringComparer.Ordinal);
        var rows = new List<UserRow>();
        string? cursor = null;
        do
        {
            var page = await UserPages.FetchAsync(directory, blueIdAdmin, priority, UserViews.Admins, new UserQuery
            {
                Filter = ListUsers.BuildFilter(r.View, r.Search, r.Domain, r.Location, r.Department, r.JobTitle, r.Source),
                OrderBy = ListUsers.Order(r.OrderBy),
                Top = 200,
                Cursor = cursor,
            }, ct);
            if (!page.IsOk) return new UserListDto(SourceDto.From<IReadOnlyList<UserRow>>(Systems.BlueId, page.Map<IReadOnlyList<UserRow>>(_ => [])), null, null);
            rows.AddRange(page.Value!.Items.Where(u => holders.Contains(u.Id)).Select(UserRow.From));
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && rows.Count < ListUsers.MaxRoleHolders);
        IReadOnlyList<UserRow> list = rows.Take(ListUsers.MaxRoleHolders).ToList();
        return new UserListDto(SourceDto.From(Systems.BlueId, SourceResult<IReadOnlyList<UserRow>>.Ok(list)), null, list.Count);
    }
}

/// <summary>CSV export of a whole view (spec 6.2.1), all pages, UTF-8 with BOM so spreadsheet tools read Vietnamese.</summary>
public sealed record ExportUsers(string View, string? Search, IReadOnlyList<string> Columns, string? Domain = null, string? Location = null,
    string? Department = null, string? JobTitle = null, string? Source = null) : IRequest<string>
{
    public static readonly IReadOnlyList<string> AllColumns =
        ["displayName", "userPrincipalName", "mail", "accountType", "accountEnabled", "licenses", "jobTitle", "department", "office", "usageLocation", "createdAt", "lastSignInAt", "id"];

    /// <summary>Cap of one export (100 pages of 999); larger tenants export by view or search.</summary>
    public const int MaxRows = 99_900;
}

public sealed class ExportUsersHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IPriorityAccounts priority, IActionRecorder recorder) : IRequestHandler<ExportUsers, string>
{
    public async Task<string> Handle(ExportUsers r, CancellationToken ct)
    {
        var columns = r.Columns.Count == 0 ? ExportUsers.AllColumns : r.Columns;
        if (columns.Any(c => !ExportUsers.AllColumns.Contains(c))) throw AppException.Invalid("column_unknown", "columns");
        var sb = new StringBuilder(Csv.Bom);
        sb.AppendJoin(',', columns.Select(Csv.Escape)).Append("\r\n");
        string? cursor = null;
        var rows = 0;
        do
        {
            var page = (await UserPages.FetchAsync(directory, blueIdAdmin, priority, r.View, new UserQuery
            {
                Filter = ListUsers.BuildFilter(r.View, r.Search, r.Domain, r.Location, r.Department, r.JobTitle, r.Source), OrderBy = "displayName", Top = 999, Cursor = cursor,
            }, ct)).OrThrow();
            foreach (var u in page.Items)
            {
                sb.AppendJoin(',', columns.Select(c => Csv.Escape(Value(u, c)))).Append("\r\n");
                rows++;
            }
            cursor = page.NextCursor;
        }
        while (cursor is not null && rows < ExportUsers.MaxRows);
        await recorder.RecordAsync("user.export", "users", r.View, null, true, details: new Dictionary<string, string> { ["rows"] = rows.ToString(CultureInfo.InvariantCulture) }, ct: ct);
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
