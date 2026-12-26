using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Features.Products;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Migration;

/// <summary>
/// Data migration into BlueMail from Microsoft 365 / Google Workspace (admin center Setup › Migrations; BlueMail P-MAIL-13).
/// BlueAdmin refuses unknown fields and obvious mistakes before calling, keeps nothing, and never echoes a secret.
/// </summary>
public sealed record MigrationOverviewDto(SourceDto<JsonElement> Connections, SourceDto<JsonElement> Batches, string? NextCursor);

public sealed record GetMigration(string? Cursor) : IRequest<MigrationOverviewDto>;
public sealed record GetMigrationConnection(string Id) : IRequest<JsonElement>;
public sealed record CreateMigrationConnection(IReadOnlyDictionary<string, JsonElement>? Body) : IRequest<JsonElement>;
public sealed record UpdateMigrationConnection(string Id, string? Etag, IReadOnlyDictionary<string, JsonElement>? Body) : IRequest<JsonElement>;
public sealed record DeleteMigrationConnection(string Id) : IRequest<Unit>;
public sealed record ForgetMigrationSecret(string Id) : IRequest<JsonElement>;
public sealed record CheckMigrationConnection(string Id, string? TestAddress) : IRequest<JsonElement>;
public sealed record GetMigrationBatch(string Id) : IRequest<JsonElement>;
public sealed record CreateMigrationBatch(IReadOnlyDictionary<string, JsonElement>? Body) : IRequest<JsonElement>;
public sealed record RunMigrationBatch(string Id, bool Cancel) : IRequest<JsonElement>;
public sealed record DeleteMigrationBatch(string Id) : IRequest<Unit>;
public sealed record GetMigrationErrors(string BatchId, string JobId) : IRequest<string>;

public static class MigrationRules
{
    public const int MaxPeople = 2000;
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal) { "M365", "GOOGLE" };
    public static readonly IReadOnlySet<string> Workloads = new HashSet<string>(StringComparer.Ordinal) { "MAIL", "CALENDAR", "CONTACTS", "RULES", "SIGNATURES" };

    private static readonly IReadOnlySet<string> ConnectionFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "kind", "name", "directoryId", "clientId", "secret", "secretExpiresAt", "serviceAccountKey",
    };

    private static readonly IReadOnlySet<string> BatchFields = new HashSet<string>(StringComparer.Ordinal) { "connectionId", "name", "workloads", "users", "start", "mailSince" };

    public static string? Text(IReadOnlyDictionary<string, JsonElement> body, string key) =>
        body.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static IReadOnlyDictionary<string, JsonElement> Connection(IReadOnlyDictionary<string, JsonElement>? body, bool create)
    {
        if (body is null || body.Count == 0) throw AppException.Invalid("no_changes");
        if (body.Keys.FirstOrDefault(k => !ConnectionFields.Contains(k)) is { } unknown) throw AppException.Invalid("field_unknown", unknown);
        if (create)
        {
            if (Text(body, "kind") is not { } kind || !Kinds.Contains(kind)) throw AppException.Invalid("field_required", "kind");
            if (string.IsNullOrWhiteSpace(Text(body, "name"))) throw AppException.Invalid("field_required", "name");
            var needed = kind == "M365" ? new[] { "directoryId", "clientId", "secret" } : ["serviceAccountKey"];
            if (needed.FirstOrDefault(f => string.IsNullOrWhiteSpace(Text(body, f))) is { } missing) throw AppException.Invalid("field_required", missing);
        }
        else if (body.ContainsKey("kind"))
        {
            throw AppException.Invalid("field_invalid", "kind");
        }
        if (Text(body, "serviceAccountKey") is { } key)
        {
            try
            {
                using var doc = JsonDocument.Parse(key);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) throw AppException.Invalid("field_invalid", "serviceAccountKey");
            }
            catch (JsonException)
            {
                throw AppException.Invalid("field_invalid", "serviceAccountKey");
            }
        }
        return body;
    }

    public static (IReadOnlyDictionary<string, JsonElement> Body, string Name, int People) Batch(IReadOnlyDictionary<string, JsonElement>? body)
    {
        if (body is null) throw AppException.Invalid("field_required", "connectionId");
        if (body.Keys.FirstOrDefault(k => !BatchFields.Contains(k)) is { } unknown) throw AppException.Invalid("field_unknown", unknown);
        if (string.IsNullOrWhiteSpace(Text(body, "connectionId"))) throw AppException.Invalid("field_required", "connectionId");
        var name = Text(body, "name")?.Trim();
        if (string.IsNullOrEmpty(name)) throw AppException.Invalid("field_required", "name");
        if (!body.TryGetValue("workloads", out var w) || w.ValueKind != JsonValueKind.Array || w.GetArrayLength() == 0
            || w.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String || !Workloads.Contains(x.GetString()!)))
        {
            throw AppException.Invalid("field_invalid", "workloads");
        }
        // mailSince (BlueMail d84bdf4): only mail from that moment on; BlueMail refuses a date in the future.
        if (body.TryGetValue("mailSince", out var since) && since.ValueKind != JsonValueKind.Null
            && (since.ValueKind != JsonValueKind.String || !DateTimeOffset.TryParse(since.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)))
        {
            throw AppException.Invalid("field_invalid", "mailSince");
        }
        if (!body.TryGetValue("users", out var u) || u.ValueKind != JsonValueKind.Array || u.GetArrayLength() == 0) throw AppException.Invalid("field_required", "users");
        if (u.GetArrayLength() > MaxPeople) throw AppException.Invalid("too_many_users", "users");
        foreach (var (row, i) in u.EnumerateArray().Select((x, i) => (x, i)))
        {
            if (row.ValueKind != JsonValueKind.Object
                || !row.TryGetProperty("source", out var s) || s.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(s.GetString())
                || !row.TryGetProperty("target", out var t) || t.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(t.GetString()))
            {
                throw AppException.Invalid("field_invalid", $"users[{i}]");
            }
        }
        return (body, name, u.GetArrayLength());
    }
}

public sealed class GetMigrationHandler(IMailMigration migration, IProductAdmin products) : IRequestHandler<GetMigration, MigrationOverviewDto>
{
    public async Task<MigrationOverviewDto> Handle(GetMigration r, CancellationToken ct)
    {
        var admin = products.Find(Systems.Mail)?.AdminCenterUrl;
        var connections = migration.ListConnectionsAsync(ct);
        var batches = migration.ListBatchesAsync(r.Cursor, ct);
        await Task.WhenAll(connections, batches);
        var b = batches.Result;
        string? next = b.IsOk && b.Value.ValueKind == JsonValueKind.Object && b.Value.TryGetProperty("nextCursor", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        return new MigrationOverviewDto(SourceDto.From(Systems.Mail, connections.Result, admin), SourceDto.From(Systems.Mail, b, admin), next);
    }
}

public sealed class GetMigrationConnectionHandler(IMailMigration migration) : IRequestHandler<GetMigrationConnection, JsonElement>
{
    public async Task<JsonElement> Handle(GetMigrationConnection r, CancellationToken ct) => (await migration.GetConnectionAsync(r.Id, ct)).OrThrow();
}

/// <summary>A connection holds a secret that reads the whole source tenant: a recent sign-in is required to add or change one.</summary>
public sealed class CreateMigrationConnectionHandler(IMailMigration migration, ICurrentAdmin admin, IClock clock, IAppSettings settings) : IRequestHandler<CreateMigrationConnection, JsonElement>
{
    public async Task<JsonElement> Handle(CreateMigrationConnection r, CancellationToken ct)
    {
        var body = MigrationRules.Connection(r.Body, create: true);
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
        return (await migration.CreateConnectionAsync(body, MigrationRules.Text(body, "name")!.Trim(), ct)).OrThrow();
    }
}

public sealed class UpdateMigrationConnectionHandler(IMailMigration migration, ICurrentAdmin admin, IClock clock, IAppSettings settings) : IRequestHandler<UpdateMigrationConnection, JsonElement>
{
    public async Task<JsonElement> Handle(UpdateMigrationConnection r, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(r.Etag)) throw new AppException(412, "if_match_required");
        var body = MigrationRules.Connection(r.Body, create: false);
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
        return (await migration.UpdateConnectionAsync(r.Id, r.Etag, body, ct)).OrThrow();
    }
}

public sealed class DeleteMigrationConnectionHandler(IMailMigration migration) : IRequestHandler<DeleteMigrationConnection, Unit>
{
    public async Task<Unit> Handle(DeleteMigrationConnection r, CancellationToken ct)
    {
        (await migration.DeleteConnectionAsync(r.Id, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed class ForgetMigrationSecretHandler(IMailMigration migration) : IRequestHandler<ForgetMigrationSecret, JsonElement>
{
    public async Task<JsonElement> Handle(ForgetMigrationSecret r, CancellationToken ct) => (await migration.DeleteSecretAsync(r.Id, ct)).OrThrow();
}

public sealed class CheckMigrationConnectionHandler(IMailMigration migration) : IRequestHandler<CheckMigrationConnection, JsonElement>
{
    public async Task<JsonElement> Handle(CheckMigrationConnection r, CancellationToken ct)
    {
        if (r.TestAddress is { Length: > 320 }) throw AppException.Invalid("email_invalid", "testAddress");
        return (await migration.CheckConnectionAsync(r.Id, string.IsNullOrWhiteSpace(r.TestAddress) ? null : r.TestAddress.Trim(), ct)).OrThrow();
    }
}

public sealed class GetMigrationBatchHandler(IMailMigration migration) : IRequestHandler<GetMigrationBatch, JsonElement>
{
    public async Task<JsonElement> Handle(GetMigrationBatch r, CancellationToken ct) => (await migration.GetBatchAsync(r.Id, ct)).OrThrow();
}

public sealed class CreateMigrationBatchHandler(IMailMigration migration) : IRequestHandler<CreateMigrationBatch, JsonElement>
{
    public async Task<JsonElement> Handle(CreateMigrationBatch r, CancellationToken ct)
    {
        var (body, name, people) = MigrationRules.Batch(r.Body);
        return (await migration.CreateBatchAsync(body, name, people, ct)).OrThrow();
    }
}

public sealed class RunMigrationBatchHandler(IMailMigration migration) : IRequestHandler<RunMigrationBatch, JsonElement>
{
    public async Task<JsonElement> Handle(RunMigrationBatch r, CancellationToken ct) =>
        (await (r.Cancel ? migration.CancelBatchAsync(r.Id, ct) : migration.RunBatchAsync(r.Id, ct))).OrThrow();
}

/// <summary>BlueMail P-MAIL-14: refused while a job is queued or running; copied mail stays.</summary>
public sealed class DeleteMigrationBatchHandler(IMailMigration migration) : IRequestHandler<DeleteMigrationBatch, Unit>
{
    public async Task<Unit> Handle(DeleteMigrationBatch r, CancellationToken ct)
    {
        (await migration.DeleteBatchAsync(r.Id, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed class GetMigrationErrorsHandler(IMailMigration migration) : IRequestHandler<GetMigrationErrors, string>
{
    /// <summary>Written again cell by cell: subjects come from whoever sent the mail, and a spreadsheet runs one that starts like a formula.</summary>
    public async Task<string> Handle(GetMigrationErrors r, CancellationToken ct)
    {
        var rows = Csv.Parse((await migration.GetErrorsCsvAsync(r.BatchId, r.JobId, ct)).OrThrow());
        return Csv.Bom + string.Concat(rows.Select(row => string.Join(',', row.Select(Csv.Escape)) + "\r\n"));
    }
}
