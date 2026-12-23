using System.Globalization;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;

namespace BlueAdmin.Application.Features.Reports;

/// <summary>
/// BlueID's sign-in activity as reports next to the products' (spec 6.9; contract 1.23, B-13): the sign-in log, failed sign-ins,
/// inactive people and multifactor coverage. Same shape as a product's report (contract 10), so privacy and CSV work alike.
/// Titles and column names are BlueAdmin's own (keys in the web i18n files).
/// </summary>
public static class IdentityReports
{
    public const string Product = Systems.BlueId;
    private const int PageSize = 200;

    private static ReportColumn Col(string key, string type, bool? chart = null) => new(key, type, "reports.identity.col." + key, null, chart);

    private static ReportDefinition Def(string name, string kind, IReadOnlyList<string> periods, params ReportColumn[] columns) => new()
    {
        Name = name, TitleKey = "reports.identity." + name, Kind = kind, Periods = periods, Columns = columns,
    };

    public static readonly IReadOnlyList<ReportDefinition> Definitions =
    [
        Def("signIns", "LIST", ["D7", "D30"], Col("occurredAt", "datetime"), Col("user", "user"), Col("application", "string"), Col("result", "string"),
            Col("failureCode", "string"), Col("mfaUsed", "bool"), Col("ip", "string"), Col("country", "string")),
        Def("failedSignIns", "LIST", ["D7", "D30", "D90"], Col("user", "user"), Col("failures", "int"), Col("distinctIps", "int"), Col("last", "datetime")),
        Def("inactiveUsers", "LIST", ["D30", "D90", "D180"], Col("user", "user"), Col("lastSignInAt", "datetime")),
        Def("mfaCoverage", "SNAPSHOT", ReportRules.Periods, Col("members", "int"), Col("withMfa", "int"), Col("percent", "percent"), Col("required", "bool")),
        Def("authMethods", "SNAPSHOT", ReportRules.Periods, Col("method", "string"), Col("people", "int"), Col("usedRecently", "int"), Col("share", "percent")),
        Def("appUsage", "LIST", ["D7", "D30", "D90"], Col("application", "string"), Col("kind", "string"), Col("people", "int"), Col("lastUsedAt", "datetime"),
            Col("lastOwnUseAt", "datetime"), Col("refused", "int")),
    ];

    public static ReportDefinition Find(string name) =>
        Definitions.FirstOrDefault(d => d.Name == name) ?? throw AppException.NotFound("report_not_found");

    public static async Task<SourceResult<ReportData>> GetAsync(IBlueIdAdmin blueId, string name, string period, string? cursor, DateTimeOffset now, CancellationToken ct)
    {
        var def = Find(name);
        if (!def.Periods.Contains(period, StringComparer.Ordinal)) throw AppException.Invalid("period_unsupported", "period");
        var days = ReportRules.Days(period);
        ReportData Data(IEnumerable<Dictionary<string, JsonElement>> rows, string? next = null) => new()
        {
            Name = name, Period = period, From = now.AddDays(-days).ToString("O", CultureInfo.InvariantCulture), To = now.ToString("O", CultureInfo.InvariantCulture),
            GeneratedAt = now, Columns = def.Columns, Rows = rows.ToList(), NextCursor = next,
        };
        switch (name)
        {
            case "signIns":
                long? before = cursor is null ? null : long.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var b) ? b : throw AppException.Invalid("cursor_invalid", "cursor");
                var log = await blueId.ListSignInsAsync(null, null, now.AddDays(-days), now, PageSize, ct, before);
                return log.Map(l => Data(l.Select(s => Row(("occurredAt", s.OccurredAt), ("user", Person(s.UserId, s.DisplayName, s.UserPrincipalName)),
                        ("application", s.Application ?? s.ClientId), ("result", s.Result), ("failureCode", s.FailureCode), ("mfaUsed", s.MfaUsed), ("ip", s.Ip), ("country", s.Country))),
                    l.Count == PageSize ? l[^1].Id.ToString(CultureInfo.InvariantCulture) : null));
            case "failedSignIns":
                return (await blueId.FailedSignInsReportAsync(days, ct)).Map(l => Data(l.OrderByDescending(x => x.Failures)
                    .Select(x => Row(("user", Person(x.UserId, null, x.UserPrincipalName)), ("failures", x.Failures), ("distinctIps", x.DistinctIps), ("last", x.Last)))));
            case "inactiveUsers":
                return (await blueId.InactiveUsersReportAsync(days, ct)).Map(l => Data(l.OrderBy(x => x.LastSignInAt)
                    .Select(x => Row(("user", Person(x.Id, x.DisplayName, x.UserPrincipalName)), ("lastSignInAt", x.LastSignInAt)))));
            case "authMethods":
                // Two rows of totals follow the methods: members with a method that resists phishing, and members with none.
                return (await blueId.AuthenticationMethodsReportAsync(ct)).Map(m =>
                {
                    double Share(int people) => m.Members == 0 ? 0 : Math.Round(100.0 * people / m.Members, 1);
                    return Data(m.Methods.Select(x => Row(("method", x.Method), ("people", x.People), ("usedRecently", x.UsedRecently), ("share", Share(x.People))))
                        .Append(Row(("method", "PHISHING_RESISTANT"), ("people", m.PhishingResistant), ("usedRecently", null), ("share", Share(m.PhishingResistant))))
                        .Append(Row(("method", "NONE"), ("people", m.None), ("usedRecently", null), ("share", Share(m.None)))));
                });
            case "appUsage":
                return (await blueId.ApplicationUsageReportAsync(days, ct)).Map(l => Data(l.Select(x => Row(("application", x.Name ?? x.ClientId), ("kind", x.Kind),
                    ("people", x.People), ("lastUsedAt", x.LastUsedAt), ("lastOwnUseAt", x.LastOwnUseAt), ("refused", x.Refused)))));
            default:
                return (await blueId.MfaCoverageReportAsync(ct)).Map(m => Data(
                    [Row(("members", m.Members), ("withMfa", m.WithMfa), ("percent", Math.Round(m.Percent, 1)), ("required", m.Required))]));
        }
    }

    private static object? Person(string? id, string? name, string? upn) =>
        id is null && upn is null ? null : new { id = id ?? upn, displayName = name ?? upn, userPrincipalName = upn };

    private static Dictionary<string, JsonElement> Row(params (string Key, object? Value)[] cells) =>
        cells.ToDictionary(c => c.Key, c => JsonSerializer.SerializeToElement(c.Value), StringComparer.Ordinal);
}
