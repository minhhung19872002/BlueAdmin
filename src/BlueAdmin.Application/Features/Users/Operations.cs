using System.Globalization;
using System.Text;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Operations;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BlueAdmin.Application.Features.Users;

public sealed record OperationDto(Guid Id, string Kind, string State, int Total, int Done, int Failed, IReadOnlyList<OperationItem> Items,
    DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt, string? StartedByName)
{
    public static OperationDto From(Operation o) => new(o.Id, o.Kind, o.State.ToString(), o.Total, o.Done, o.Failed, o.Items, o.CreatedAt, o.FinishedAt, o.StartedByName);
}

public static class OperationKinds
{
    public const string AssignLicense = "users.bulk.assignLicense";
    public const string RemoveLicense = "users.bulk.removeLicense";
    public const string ReplaceLicense = "users.bulk.replaceLicense";
    public const string Delete = "users.bulk.delete";
    public const string Block = "users.bulk.block";
    public const string Restore = "users.bulk.restore";
    public const string ChangeDomain = "users.bulk.changeDomain";
    public const string Import = "users.import";
    public const string Offboarding = "users.offboarding";
}

/// <summary>Shared start/finish of a background operation; items are saved as they finish so progress shows live.</summary>
public static partial class OperationRunner
{
    /// <summary>
    /// Starts it, or gives back the one there is (<c>IsNew</c> false) when the same request comes twice: a retry with the same key, or the same
    /// action of the same admin while it still runs. <paramref name="guard"/>: only one operation of this kind on it at a time, whoever asks.
    /// </summary>
    public static async Task<(Operation Op, bool IsNew)> StartAsync(IBlueAdminDb db, ICurrentAdmin admin, IOperationQueue queue, ICurrentSessionId session,
        string kind, IReadOnlyList<OperationItem> items, Dictionary<string, string> parameters, Func<IServiceProvider, Operation, OperationItem, CancellationToken, Task> perItem,
        CancellationToken ct, string? guard = null)
    {
        var fingerprint = Versions.Of(items.Select(i => i.Key + "|" + i.Label).Concat(parameters.Where(p => !p.Key.StartsWith("requestId:", StringComparison.Ordinal)).Select(p => p.Key + "=" + p.Value)));
        var op = new Operation
        {
            Id = session.NewRowId(kind), Fingerprint = fingerprint, RunningKey = kind + "|" + (guard ?? admin.Sub + "|" + fingerprint),
            TenantId = admin.TenantId, CreatedBy = admin.Sub, StartedBy = admin.Sub, StartedByName = admin.DisplayName ?? admin.UserPrincipalName,
            Kind = kind, Total = items.Count, Items = items.ToList(), Parameters = parameters,
        };
        for (var tries = 1; ; tries++)
        {
            var there = await db.Operations.AsNoTracking().FirstOrDefaultAsync(o => o.TenantId == op.TenantId
                && (o.Id == op.Id || (o.RunningKey == op.RunningKey && (o.State == OperationState.Queued || o.State == OperationState.Running))), ct);
            if (there is not null)
                return there.StartedBy == admin.Sub && there.Fingerprint == fingerprint ? (there, false) : throw AppException.Conflict("operation_running");
            db.Operations.Add(op);
            try
            {
                await db.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateException ex) when (tries < 3 && db.IsConflict(ex))
            {
                // The other request came first by a moment.
                db.Forget();
            }
        }
        queue.Enqueue(op.Id, AdminSnapshot.Of(admin, session), async (sp, id, token) =>
        {
            var scopedDb = sp.GetRequiredService<IBlueAdminDb>();
            var current = await scopedDb.Operations.FirstAsync(o => o.Id == id, token);
            current.State = OperationState.Running;
            current.StartedAt = DateTimeOffset.UtcNow;
            await scopedDb.SaveChangesAsync(token);
            foreach (var item in current.Items.Where(i => i.State == "Pending").ToList())
            {
                try
                {
                    await perItem(sp, current, item, token);
                }
                catch (AppException ex)
                {
                    item.State = "Failed";
                    item.Code = ex.Code;
                    item.Request = ex.Code == "awaiting_blueid" ? ex.Field : null;
                }
#pragma warning disable CA1031 // One item's trouble is its own result: the others still get theirs.
                catch (Exception ex) when (!token.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    LogItemFailed(sp.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(OperationRunner)), ex, id, item.Key);
                    item.State = "Failed";
                    item.Code = "internal_error";
                }
                current.Done = current.Items.Count(i => i.State != "Pending");
                current.Failed = current.Items.Count(i => i.State == "Failed");
                current.Items = current.Items.ToList();
                await scopedDb.SaveChangesAsync(token);
            }
            current.State = current.Failed == 0 ? OperationState.Succeeded : current.Failed == current.Total ? OperationState.Failed : OperationState.PartiallySucceeded;
            current.FinishedAt = DateTimeOffset.UtcNow;
            await scopedDb.SaveChangesAsync(token);
        });
        return (op, true);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Operation {OperationId}: item {Item} failed")]
    private static partial void LogItemFailed(ILogger logger, Exception ex, Guid operationId, string item);
}

// ---------- bulk actions (spec 6.2.1) ----------

/// <summary>
/// A bulk action on users; <c>replaceLicense</c> moves them from <c>FromSku</c> to <c>Sku</c> (as "Replace" in the Microsoft 365 admin center);
/// <c>changeDomain</c> gives each person the same user name on <c>Domain</c> ("Change domains", docs/11 M-072).
/// </summary>
public sealed record BulkUserAction(string Action, IReadOnlyList<string> UserIds, string? Sku, string? FromSku = null, string? Domain = null,
    IReadOnlyList<string>? DisabledPlans = null) : IRequest<OperationDto>
{
    public const int Max = 500;
}

public sealed class BulkUserActionHandler(IBlueAdminDb db, ICurrentAdmin admin, IOperationQueue queue, ICurrentSessionId session, IProductAdmin products, IBlueIdAdmin blueIdAdmin,
    IBlueIdDirectory blueIdDirectory)
    : IRequestHandler<BulkUserAction, OperationDto>
{
    public async Task<OperationDto> Handle(BulkUserAction r, CancellationToken ct)
    {
        var ids = r.UserIds.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) throw AppException.Invalid("no_users", "userIds");
        if (ids.Count > BulkUserAction.Max) throw AppException.Invalid("too_many_users", "userIds");
        var (kind, permission) = r.Action switch
        {
            "assignLicense" => (OperationKinds.AssignLicense, Security.Permission.LicensesWrite),
            "removeLicense" => (OperationKinds.RemoveLicense, Security.Permission.LicensesWrite),
            "replaceLicense" => (OperationKinds.ReplaceLicense, Security.Permission.LicensesWrite),
            "delete" => (OperationKinds.Delete, Security.Permission.UsersWrite),
            "block" => (OperationKinds.Block, Security.Permission.UsersWrite),
            "restore" => (OperationKinds.Restore, Security.Permission.UsersDelete),
            "changeDomain" => (OperationKinds.ChangeDomain, Security.Permission.UsersWrite),
            _ => throw AppException.Invalid("action_unknown", "action"),
        };
        // Delete and block also work with a role over some units (docs/11 M-146): BlueID checks each person.
        if (!(kind is OperationKinds.Delete or OperationKinds.Block ? admin.HasInUnit(permission) : admin.Has(permission))) throw AppException.Forbidden();
        var knownSkus = products.Products.SelectMany(p => p.Skus).ToHashSet(StringComparer.Ordinal);
        if (kind is OperationKinds.AssignLicense or OperationKinds.RemoveLicense or OperationKinds.ReplaceLicense
            && (string.IsNullOrEmpty(r.Sku) || !knownSkus.Contains(r.Sku)))
        {
            throw AppException.Invalid("license_sku_unknown", "sku");
        }
        if (kind == OperationKinds.ReplaceLicense)
        {
            if (string.IsNullOrEmpty(r.FromSku) || !knownSkus.Contains(r.FromSku)) throw AppException.Invalid("license_sku_unknown", "fromSku");
            if (r.FromSku == r.Sku) throw AppException.Invalid("license_same_sku", "fromSku");
        }
        var parameters = r.Sku is null ? new Dictionary<string, string>() : kind == OperationKinds.ReplaceLicense
            ? new Dictionary<string, string> { ["sku"] = r.Sku, ["fromSku"] = r.FromSku! }
            : new Dictionary<string, string> { ["sku"] = r.Sku };
        if (kind == OperationKinds.AssignLicense && r.DisabledPlans is { Count: > 0 }) parameters["disabledPlans"] = string.Join(',', r.DisabledPlans);
        if (kind == OperationKinds.ChangeDomain)
        {
            // Only a verified domain of the tenant, as the single rename (A-013).
            var domain = (await blueIdDirectory.ListDomainsAsync(ct)).OrThrow().Items
                .FirstOrDefault(d => string.Equals(d.Name, r.Domain?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (domain is null || !domain.Verified) throw AppException.Invalid("domain_not_verified", "domain");
            parameters = new Dictionary<string, string> { ["domain"] = domain.Name };
        }
        if (kind is OperationKinds.Block or OperationKinds.Restore or OperationKinds.ChangeDomain && !blueIdAdmin.AdminApiEnabled) throw new AppException(501, "awaiting_blueid", "B-02");
        if (kind is OperationKinds.Delete or OperationKinds.Block && ids.Contains(admin.Sub)) throw AppException.Invalid("cannot_include_self", "userIds");

        var (op, _) = await OperationRunner.StartAsync(db, admin, queue, session, kind, ids.Select(i => new OperationItem { Key = i }).ToList(),
            parameters,
            async (sp, operation, item, token) =>
            {
                var directory = sp.GetRequiredService<IBlueIdDirectory>();
                var sku = operation.Parameters.GetValueOrDefault("sku") ?? "";
                SourceResult<bool> result = operation.Kind switch
                {
                    OperationKinds.AssignLicense => (await directory.AssignLicenseAsync(item.Key, sku, null, token, operation.Parameters.GetValueOrDefault("disabledPlans")?.Split(','))).Map(_ => true),
                    OperationKinds.RemoveLicense => (await directory.RemoveLicenseAsync(item.Key, sku, null, token)).Map(_ => true),
                    OperationKinds.ReplaceLicense => await ReplaceAsync(directory, item.Key, operation.Parameters["fromSku"], sku, token),
                    OperationKinds.Delete => await directory.DeleteUserAsync(item.Key, null, token),
                    OperationKinds.Restore => (await sp.GetRequiredService<IBlueIdAdmin>().RestoreUserAsync(item.Key, null, token)).Map(_ => true),
                    OperationKinds.ChangeDomain => await ChangeDomainAsync(directory, sp.GetRequiredService<IBlueIdAdmin>(), item.Key, operation.Parameters["domain"], token),
                    _ => await sp.GetRequiredService<IBlueIdAdmin>().DisableUserAsync(item.Key, null, token),
                };
                item.State = result.IsOk ? "Succeeded" : "Failed";
                item.Code = result.IsOk ? null : result.ErrorCode ?? result.State.ToString();
                item.Request = result.State == SourceState.AwaitingBlueId ? result.Reason : null;
            }, ct);
        return OperationDto.From(op);
    }

    /// <summary>Same user name on the new domain; someone already on it is left as they are (one audited rename each, A-013).</summary>
    private static async Task<SourceResult<bool>> ChangeDomainAsync(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, string userId, string domain, CancellationToken ct)
    {
        var user = await directory.GetUserAsync(userId, ct);
        if (!user.IsOk) return user.Map(_ => false);
        var upn = user.Value!.UserPrincipalName;
        var at = upn.LastIndexOf('@');
        var target = (at < 0 ? upn : upn[..at]) + "@" + domain;
        if (string.Equals(target, upn, StringComparison.OrdinalIgnoreCase)) return SourceResult<bool>.Ok(true);
        return (await blueIdAdmin.RenameUserAsync(userId, target, upn, user.Value.DisplayName, ct)).Map(_ => true);
    }

    /// <summary>The new license first, then the old one goes: if the new one cannot be assigned the person keeps what they had.</summary>
    private static async Task<SourceResult<bool>> ReplaceAsync(IBlueIdDirectory directory, string userId, string fromSku, string toSku, CancellationToken ct)
    {
        var assigned = await directory.AssignLicenseAsync(userId, toSku, null, ct);
        if (!assigned.IsOk && assigned.ErrorCode != "license_already_assigned") return assigned.Map(_ => false);
        return (await directory.RemoveLicenseAsync(userId, fromSku, null, ct)).Map(_ => true);
    }
}

public sealed record GetOperation(Guid Id) : IRequest<OperationDto>;

public sealed class GetOperationHandler(IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetOperation, OperationDto>
{
    public async Task<OperationDto> Handle(GetOperation r, CancellationToken ct)
    {
        var op = await db.Operations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == r.Id && o.TenantId == admin.TenantId, ct)
            ?? throw AppException.NotFound("operation_not_found");
        // Someone with only unit-scoped roles sees their own operations, not the organization's.
        if (!admin.Has(Security.Permission.AdminCenter) && op.StartedBy != admin.Sub) throw AppException.NotFound("operation_not_found");
        return OperationDto.From(op);
    }
}

/// <summary>Results of an operation as CSV (spec 6.2.3 "kết quả tải về").</summary>
public sealed record GetOperationResultsCsv(Guid Id) : IRequest<string>;

public sealed class GetOperationResultsCsvHandler(ISender mediator) : IRequestHandler<GetOperationResultsCsv, string>
{
    public async Task<string> Handle(GetOperationResultsCsv r, CancellationToken ct)
    {
        var op = await mediator.Send(new GetOperation(r.Id), ct);
        var sb = new StringBuilder(Csv.Bom + "key,label,state,code,request,resultId,field\r\n");
        foreach (var i in op.Items)
        {
            sb.AppendJoin(',', new[] { i.Key, i.Label, i.State, i.Code, i.Request, i.ResultId, i.Field }.Select(Csv.Escape)).Append("\r\n");
        }
        return sb.ToString();
    }
}

// ---------- CSV import (spec 6.2.3) ----------

public sealed record ImportRow(int Row, string UserPrincipalName, string DisplayName, string? GivenName, string? FamilyName, string? JobTitle,
    string? Department, string? Office, string? MobilePhone, string? UsageLocation, IReadOnlyList<string> Licenses, string? Password = null);

public sealed record ImportIssue(int Row, string Field, string Code);

public sealed record ImportValidation(IReadOnlyList<ImportRow> Rows, IReadOnlyList<ImportIssue> Issues);

public static class ImportTemplate
{
    public static readonly IReadOnlyList<string> Columns =
        ["userPrincipalName", "displayName", "givenName", "familyName", "jobTitle", "department", "office", "mobilePhone", "usageLocation", "licenses", "password"];

    public const int MaxRows = 1000;

    public static string Csv() => Users.Csv.Bom + string.Join(',', Columns) + "\r\n" +
        "lan.nguyen@example.test,Lan Nguyen,Lan,Nguyen,Accountant,Finance,HN-3,,VN,mail.standard;chat.standard,\r\n";
}

/// <summary>Checks every row (spec 6.2.3 "kiểm từng dòng"); the UI fixes rows in place and validates again.</summary>
public sealed record ValidateImport(string? Csv, IReadOnlyList<ImportRow>? Rows) : IRequest<ImportValidation>;

public sealed class ValidateImportHandler(IBlueIdDirectory directory, IProductAdmin products, IBlueIdAdmin blueIdAdmin) : IRequestHandler<ValidateImport, ImportValidation>
{
    public async Task<ImportValidation> Handle(ValidateImport r, CancellationToken ct)
    {
        var rows = r.Rows?.ToList() ?? ParseCsv(r.Csv ?? throw AppException.Invalid("csv_required", "csv"));
        if (rows.Count == 0) throw AppException.Invalid("csv_empty", "csv");
        if (rows.Count > ImportTemplate.MaxRows) throw AppException.Invalid("csv_too_many_rows", "csv");
        if (rows.Any(x => x is null)) throw AppException.Invalid("import_has_issues", "rows");
        // A row's number names it in the issues and the results. A script may leave the numbers out: then they are its lines of the file.
        if (rows.DistinctBy(x => x.Row).Count() < rows.Count) rows = rows.Select((x, i) => x with { Row = i + 2 }).ToList();
        var domains = (await directory.ListDomainsAsync(ct)).OrThrow().Items.Where(d => d.Verified).Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var skus = products.Products.SelectMany(p => p.Skus).ToHashSet(StringComparer.Ordinal);
        var issues = new List<ImportIssue>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var upn = row.UserPrincipalName.Trim();
            var at = upn.LastIndexOf('@');
            if (at <= 0 || at == upn.Length - 1 || upn.Contains(' ', StringComparison.Ordinal)) issues.Add(new(row.Row, "userPrincipalName", "user_name_invalid"));
            else if (!domains.Contains(upn[(at + 1)..])) issues.Add(new(row.Row, "userPrincipalName", "domain_not_verified"));
            if (!seen.Add(upn)) issues.Add(new(row.Row, "userPrincipalName", "duplicate_in_file"));
            if (string.IsNullOrWhiteSpace(row.DisplayName)) issues.Add(new(row.Row, "displayName", "display_name_invalid"));
            foreach (var sku in row.Licenses.Where(s => !skus.Contains(s))) issues.Add(new(row.Row, "licenses", "license_sku_unknown"));
            if (row.Password is { } pw && (pw.Length > 256 || string.IsNullOrWhiteSpace(pw))) issues.Add(new(row.Row, "password", "password_invalid"));
            else if (row.Password is not null && !blueIdAdmin.AdminApiEnabled) issues.Add(new(row.Row, "password", "password_awaiting"));
            foreach (var (field, value) in new[] { ("givenName", row.GivenName), ("familyName", row.FamilyName), ("jobTitle", row.JobTitle), ("department", row.Department), ("office", row.Office) })
            {
                if (value is { Length: > 128 }) issues.Add(new(row.Row, field, "too_long"));
            }
            if (!ProfileRest.ValidLocation(ProfileRest.Location(row.UsageLocation))) issues.Add(new(row.Row, "usageLocation", "location_invalid"));
        }
        return new ImportValidation(rows, issues);
    }

    public static List<ImportRow> ParseCsv(string text)
    {
        var table = Csv.Parse(text);
        if (table.Count == 0) return [];
        var header = table[0].Select(h => h.Trim()).ToList();
        if (!header.Contains("userPrincipalName") || !header.Contains("displayName")) throw AppException.Invalid("csv_header_invalid", "csv");
        string? Cell(List<string> row, string name)
        {
            var i = header.IndexOf(name);
            return i < 0 || i >= row.Count || string.IsNullOrWhiteSpace(row[i]) ? null : row[i].Trim();
        }
        return table.Skip(1).Select((row, i) => new ImportRow(i + 2, Cell(row, "userPrincipalName") ?? "", Cell(row, "displayName") ?? "",
            Cell(row, "givenName"), Cell(row, "familyName"), Cell(row, "jobTitle"), Cell(row, "department"), Cell(row, "office"), Cell(row, "mobilePhone"),
            Cell(row, "usageLocation"), (Cell(row, "licenses") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            PasswordCell(row))).ToList();

        // A password keeps its spaces; it is only held in memory for the run and never stored (spec 6.2.3, BlueID D56).
        string? PasswordCell(List<string> row)
        {
            var i = header.IndexOf("password");
            return i < 0 || i >= row.Count || row[i].Length == 0 ? null : row[i];
        }
    }
}

/// <summary>Creates the rows in the background (spec 6.2.3 "chạy nền"); refuses to start while any row has an issue.</summary>
public sealed record RunImport(IReadOnlyList<ImportRow> Rows) : IRequest<OperationDto>;

public sealed class RunImportHandler(ISender mediator, IBlueAdminDb db, ICurrentAdmin admin, IOperationQueue queue, ICurrentSessionId session)
    : IRequestHandler<RunImport, OperationDto>
{
    public async Task<OperationDto> Handle(RunImport r, CancellationToken ct)
    {
        var validation = await mediator.Send(new ValidateImport(null, r.Rows), ct);
        if (validation.Issues.Count > 0) throw AppException.Invalid("import_has_issues", "rows");
        var byRow = validation.Rows.ToDictionary(x => x.Row.ToString(CultureInfo.InvariantCulture));
        var (op, _) = await OperationRunner.StartAsync(db, admin, queue, session, OperationKinds.Import,
            validation.Rows.Select(x => new OperationItem { Key = x.Row.ToString(CultureInfo.InvariantCulture), Label = x.UserPrincipalName }).ToList(), [],
            async (sp, _, item, token) =>
            {
                var row = byRow[item.Key];
                var directory = sp.GetRequiredService<IBlueIdDirectory>();
                var created = await directory.CreateUserAsync(new CreateDirectoryUser
                {
                    UserPrincipalName = row.UserPrincipalName.Trim(), DisplayName = row.DisplayName.Trim(), GivenName = row.GivenName, FamilyName = row.FamilyName,
                    JobTitle = row.JobTitle, Department = row.Department,
                    Office = string.IsNullOrWhiteSpace(row.Office) ? null : row.Office.Trim(), MobilePhone = string.IsNullOrWhiteSpace(row.MobilePhone) ? null : row.MobilePhone.Trim(),
                    UsageLocation = ProfileRest.Location(row.UsageLocation),
                    // Typed in the file, changed at first sign-in.
                    Password = row.Password, MustChangePassword = row.Password is null ? null : true,
                }, token);
                if (!created.IsOk)
                {
                    item.State = "Failed";
                    item.Code = created.ErrorCode ?? created.State.ToString();
                    item.Request = created.State == SourceState.AwaitingBlueId ? created.Reason : null;
                    return;
                }
                item.ResultId = created.Value!.Id;
                var filled = await ProfileRest.FillAsync(directory, created.Value, row.Office, row.MobilePhone, row.UsageLocation, token);
                var failed = new List<string>();
                foreach (var sku in row.Licenses)
                {
                    var assigned = await directory.AssignLicenseAsync(created.Value.Id, sku, created.Value.DisplayName, token);
                    if (!assigned.IsOk) failed.Add(sku + ":" + (assigned.ErrorCode ?? assigned.State.ToString()));
                }
                var unfilled = filled is null or { IsOk: true } ? null : filled.ErrorCode ?? filled.State.ToString();
                item.State = failed.Count == 0 && unfilled is null ? "Succeeded" : "Failed";
                item.Code = failed.Count > 0 ? "license_failed " + string.Join(' ', failed) : unfilled is null ? null : "profile_failed " + unfilled;
            }, ct);
        return OperationDto.From(op);
    }
}
