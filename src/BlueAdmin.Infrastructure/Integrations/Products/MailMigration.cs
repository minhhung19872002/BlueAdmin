using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;

namespace BlueAdmin.Infrastructure.Integrations.Products;

/// <summary>BlueMail migration client (P-MAIL-13) through <see cref="IDownstream"/>. Audit rows name the fields changed, never their values.</summary>
public sealed class MailMigration(IDownstream downstream) : IMailMigration
{
    private const string System = "MAIL";
    private const string Base = "/blueadmin/v1/migration";

    private async Task<SourceResult<JsonElement>> Get(string path, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest { System = System, Method = HttpMethod.Get, Path = Base + path }, ct)).AsJson();

    private async Task<SourceResult<JsonElement>> Write(HttpMethod method, string path, object? body, AuditInfo audit, CancellationToken ct, string? ifMatch = null) =>
        (await downstream.SendAsync(new DownstreamRequest { System = System, Method = method, Path = Base + path, Body = body, Audit = audit, IfMatch = ifMatch }, ct)).AsJson();

    private static Dictionary<string, string> Fields(IReadOnlyDictionary<string, JsonElement> body) => new() { ["fields"] = string.Join(',', body.Keys.Order(StringComparer.Ordinal)) };

    public Task<SourceResult<JsonElement>> ListConnectionsAsync(CancellationToken ct) => Get("/connections", ct);

    public Task<SourceResult<JsonElement>> GetConnectionAsync(string id, CancellationToken ct) => Get("/connections/" + Q(id), ct);

    public Task<SourceResult<JsonElement>> CreateConnectionAsync(IReadOnlyDictionary<string, JsonElement> body, string name, CancellationToken ct) =>
        Write(HttpMethod.Post, "/connections", body, new AuditInfo("migration.connection.create", "migrationConnection", name, name, Fields(body)), ct);

    public Task<SourceResult<JsonElement>> UpdateConnectionAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> body, CancellationToken ct) =>
        Write(HttpMethod.Patch, "/connections/" + Q(id), body, new AuditInfo("migration.connection.update", "migrationConnection", id, null, Fields(body)), ct, etag);

    public async Task<SourceResult<bool>> DeleteConnectionAsync(string id, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Delete, Path = Base + "/connections/" + Q(id), Audit = new AuditInfo("migration.connection.delete", "migrationConnection", id),
        }, ct)).AsDone();

    public Task<SourceResult<JsonElement>> DeleteSecretAsync(string id, CancellationToken ct) =>
        Write(HttpMethod.Delete, "/connections/" + Q(id) + "/secret", null, new AuditInfo("migration.connection.secret_delete", "migrationConnection", id), ct);

    public Task<SourceResult<JsonElement>> CheckConnectionAsync(string id, string? testAddress, CancellationToken ct) =>
        Write(HttpMethod.Post, "/connections/" + Q(id) + "/check", new { testAddress }, new AuditInfo("migration.connection.check", "migrationConnection", id), ct);

    public Task<SourceResult<JsonElement>> ListBatchesAsync(string? cursor, CancellationToken ct) =>
        Get("/batches" + (string.IsNullOrEmpty(cursor) ? "" : "?cursor=" + Q(cursor)), ct);

    public Task<SourceResult<JsonElement>> GetBatchAsync(string id, CancellationToken ct) => Get("/batches/" + Q(id), ct);

    public Task<SourceResult<JsonElement>> CreateBatchAsync(IReadOnlyDictionary<string, JsonElement> body, string name, int people, CancellationToken ct) =>
        Write(HttpMethod.Post, "/batches", body, new AuditInfo("migration.batch.create", "migrationBatch", name, name,
            new Dictionary<string, string> { ["people"] = people.ToString(global::System.Globalization.CultureInfo.InvariantCulture) }), ct);

    public Task<SourceResult<JsonElement>> RunBatchAsync(string id, CancellationToken ct) =>
        Write(HttpMethod.Post, "/batches/" + Q(id) + "/run", new { }, new AuditInfo("migration.batch.run", "migrationBatch", id), ct);

    public Task<SourceResult<JsonElement>> CancelBatchAsync(string id, CancellationToken ct) =>
        Write(HttpMethod.Post, "/batches/" + Q(id) + "/cancel", new { }, new AuditInfo("migration.batch.cancel", "migrationBatch", id), ct);

    public async Task<SourceResult<bool>> DeleteBatchAsync(string id, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Delete, Path = Base + "/batches/" + Q(id), Audit = new AuditInfo("migration.batch.delete", "migrationBatch", id),
        }, ct)).AsDone();

    public async Task<SourceResult<string>> GetErrorsCsvAsync(string batchId, string jobId, CancellationToken ct)
    {
        var r = await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Get, Path = Base + "/batches/" + Q(batchId) + "/jobs/" + Q(jobId) + "/errors.csv", Accept = "text/csv",
        }, ct);
        return r.IsOk ? SourceResult<string>.Ok(r.Value!.RawText ?? "") : r.Forward<string>();
    }
}
