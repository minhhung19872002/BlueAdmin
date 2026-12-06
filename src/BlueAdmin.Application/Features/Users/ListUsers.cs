using System.Globalization;
using System.Text;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using MediatR;

namespace BlueAdmin.Application.Features.Users;

/// <summary>Active users list (spec 6.2.1): view, search, sort, cursor paging; licenses and sign-in state come with each row.</summary>
public sealed record ListUsers(string View, string? Search, string? OrderBy, int Top, string? Cursor, bool Count) : IRequest<UserListDto>
{
    public static string BuildFilter(string view, string? search)
    {
        var parts = new List<string>();
        var viewFilter = UserViews.Filter(view) ?? throw AppException.Invalid("view_unknown", "view");
        parts.Add(viewFilter);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = DirectoryFilter.Quote(search.Trim());
            parts.Add($"(displayName sw {q} or userPrincipalName sw {q} or mail sw {q} or givenName sw {q} or familyName sw {q})");
        }
        return string.Join(" and ", parts);
    }

    public static string? Order(string? orderBy) => orderBy switch
    {
        null or "" or "displayName" => "displayName",
        "userPrincipalName" => "userPrincipalName",
        _ => throw AppException.Invalid("order_by_invalid", "orderBy"),
    };
}

/// <summary>One page of a view: from the directory API, or from /admin/v1/users for the admin and licence views.</summary>
public static class UserPages
{
    public static Task<SourceResult<Page<DirectoryUser>>> FetchAsync(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, string view, UserQuery query, CancellationToken ct) =>
        UserViews.AdminApi.TryGetValue(view, out var flags)
            ? blueIdAdmin.ListUsersAsync(query, flags.IsAdmin, flags.Licensed, ct)
            : directory.ListUsersAsync(query, ct);
}

public sealed class ListUsersHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin) : IRequestHandler<ListUsers, UserListDto>
{
    public async Task<UserListDto> Handle(ListUsers r, CancellationToken ct)
    {
        if (r.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        var result = await UserPages.FetchAsync(directory, blueIdAdmin, r.View, new UserQuery
        {
            Filter = ListUsers.BuildFilter(r.View, r.Search),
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
}

/// <summary>CSV export of a whole view (spec 6.2.1), all pages, UTF-8 with BOM so spreadsheet tools read Vietnamese.</summary>
public sealed record ExportUsers(string View, string? Search, IReadOnlyList<string> Columns) : IRequest<string>
{
    public static readonly IReadOnlyList<string> AllColumns =
        ["displayName", "userPrincipalName", "mail", "accountType", "accountEnabled", "licenses", "jobTitle", "department", "office", "createdAt", "lastSignInAt", "id"];

    /// <summary>Cap of one export (100 pages of 999); larger tenants export by view or search.</summary>
    public const int MaxRows = 99_900;
}

public sealed class ExportUsersHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IActionRecorder recorder) : IRequestHandler<ExportUsers, string>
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
            var page = (await UserPages.FetchAsync(directory, blueIdAdmin, r.View, new UserQuery
            {
                Filter = ListUsers.BuildFilter(r.View, r.Search), OrderBy = "displayName", Top = 999, Cursor = cursor,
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
        "createdAt" => u.CreatedAt?.ToString("O", CultureInfo.InvariantCulture) ?? "",
        "lastSignInAt" => u.LastSignInAt?.ToString("O", CultureInfo.InvariantCulture) ?? "",
        _ => u.Id,
    };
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
