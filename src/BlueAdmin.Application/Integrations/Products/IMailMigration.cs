using System.Text.Json;
using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Integrations.Products;

/// <summary>
/// BlueMail's data migration from Microsoft 365 / Google Workspace (P-MAIL-13, <c>/blueadmin/v1/migration</c>). BlueMail owns
/// connections, secrets and batches; BlueAdmin passes the admin's input on and shows the answers. Secrets go to BlueMail only:
/// never into BlueAdmin's audit, logs or answers.
/// </summary>
public interface IMailMigration
{
    Task<SourceResult<JsonElement>> ListConnectionsAsync(CancellationToken ct);
    Task<SourceResult<JsonElement>> GetConnectionAsync(string id, CancellationToken ct);
    Task<SourceResult<JsonElement>> CreateConnectionAsync(IReadOnlyDictionary<string, JsonElement> body, string name, CancellationToken ct);
    Task<SourceResult<JsonElement>> UpdateConnectionAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> body, CancellationToken ct);
    Task<SourceResult<bool>> DeleteConnectionAsync(string id, CancellationToken ct);
    Task<SourceResult<JsonElement>> DeleteSecretAsync(string id, CancellationToken ct);
    Task<SourceResult<JsonElement>> CheckConnectionAsync(string id, string? testAddress, CancellationToken ct);
    Task<SourceResult<JsonElement>> ListBatchesAsync(string? cursor, CancellationToken ct);
    Task<SourceResult<JsonElement>> GetBatchAsync(string id, CancellationToken ct);
    Task<SourceResult<JsonElement>> CreateBatchAsync(IReadOnlyDictionary<string, JsonElement> body, string name, int people, CancellationToken ct);
    Task<SourceResult<JsonElement>> RunBatchAsync(string id, CancellationToken ct);
    Task<SourceResult<JsonElement>> CancelBatchAsync(string id, CancellationToken ct);
    Task<SourceResult<bool>> DeleteBatchAsync(string id, CancellationToken ct);
    Task<SourceResult<string>> GetErrorsCsvAsync(string batchId, string jobId, CancellationToken ct);
}
