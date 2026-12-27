using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Audit;
using BlueAdmin.Infrastructure.Audit;
using BlueAdmin.Infrastructure.Options;
using BlueAdmin.Infrastructure.Sessions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlueAdmin.Infrastructure.Integrations.Downstream;

/// <summary>Where a system lives and which token it takes.</summary>
public sealed record SystemTarget(string Key, string? BaseUrl, string Resource, string Scope, bool IsProduct);

public sealed class Downstream(
    IHttpClientFactory http,
    IOptions<BlueAdminOptions> options,
    ICurrentAdmin admin,
    IDelegatedTokens delegated,
    IAppTokens appTokens,
    IDownstreamCache cache,
    IAdminActionLog audit,
    ILogger<Downstream> log) : IDownstream
{
    public const string HttpClientName = "downstream";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public SystemTarget? Resolve(string system)
    {
        var o = options.Value;
        if (system == Systems.BlueId)
        {
            return string.IsNullOrEmpty(o.BlueId.Issuer) ? null
                : new SystemTarget(system, o.BlueId.Issuer.TrimEnd('/'), o.BlueId.DirectoryResource, o.BlueId.DirectoryScopes, false);
        }
        if (system == Systems.Billing)
        {
            return new SystemTarget(system, string.IsNullOrWhiteSpace(o.Billing.BaseUrl) ? null : o.Billing.BaseUrl.TrimEnd('/'), o.Billing.Resource, o.Billing.Scope, true);
        }
        var p = o.Products.FirstOrDefault(x => string.Equals(x.Key, system, StringComparison.OrdinalIgnoreCase));
        return p is null ? null : new SystemTarget(p.Key, string.IsNullOrWhiteSpace(p.BaseUrl) ? null : p.BaseUrl.TrimEnd('/'), p.Resource, p.Scope, true);
    }

    public bool IsConfigured(string system) => Resolve(system)?.BaseUrl is not null;

    public Task InvalidateAsync(string system, string pathPrefix, CancellationToken ct) =>
        admin.IsAuthenticated ? cache.BumpAsync(admin.TenantId, system, ct) : Task.CompletedTask;

    public async Task<SourceResult<DownstreamResponse>> SendAsync(DownstreamRequest request, CancellationToken ct)
    {
        var isWrite = request.Method != HttpMethod.Get && request.Method != HttpMethod.Head;
        if (isWrite && request.Audit is null)
        {
            throw new InvalidOperationException("Every write to another system carries an audit description (spec 8).");
        }

        var started = Stopwatch.StartNew();
        var requestId = Guid.NewGuid().ToString("D");
        // A write the browser abandons may already be made at the other end: it runs to the end on its own time limit (the write
        // timeout), so its audit row is written (spec 8). Only reads follow the request's cancellation.
        var result = await SendCoreAsync(request, requestId, isWrite ? CancellationToken.None : ct);

        if (isWrite)
        {
            await WriteAuditAsync(request, requestId, result, (int)started.ElapsedMilliseconds);
            if (result.IsOk) await InvalidateAsync(request.System, request.Path, CancellationToken.None);
        }
        return result;
    }

    private async Task<SourceResult<DownstreamResponse>> SendCoreAsync(DownstreamRequest request, string requestId, CancellationToken ct)
    {
        var target = Resolve(request.System);
        if (target?.BaseUrl is null) return SourceResult<DownstreamResponse>.Fail(SourceState.NotConfigured, "not_configured");
        // An id "." or ".." survives escaping, and the URL then names another resource (/groups/x/members/.. is the group): nothing has such an id.
        if (request.Path.Split('?')[0].Split('/').Any(s => s is "." or "..")) return SourceResult<DownstreamResponse>.Fail(SourceState.NotFound, "not_found");

        // BlueID gives a partner's people no token for the products (contract 1.87, 8.7).
        if (target.IsProduct && request.Identity == CallIdentity.Admin && admin.IsAuthenticated && admin.Partner is not null)
            return SourceResult<DownstreamResponse>.Fail(SourceState.Forbidden, "partner_session");

        var isGet = request.Method == HttpMethod.Get;
        var cacheable = isGet && request.CacheFor is not null && request.Identity == CallIdentity.Admin && admin.IsAuthenticated;
        // The answer carries text in the admin's language: another language is another answer.
        var cacheKey = request.Path + "|" + request.Accept + "|" + admin.Locale;
        if (cacheable)
        {
            var hit = await cache.GetAsync(admin.TenantId, admin.Sub, request.System, cacheKey, ct);
            if (hit is not null) return SourceResult<DownstreamResponse>.Ok(JsonSerializer.Deserialize<DownstreamResponse>(hit, Json)!);
        }

        string? token = null;
        if (request.Identity != CallIdentity.Anonymous)
        {
            // An app token for a product's resource carries no scope at all, only the role AdminCenter.Read (BlueID contract 1.23, 3.5).
            var scope = request.Scope ?? (request.Identity == CallIdentity.App && request.System != Systems.BlueId ? "" : target.Scope);
            var outcome = request.Identity == CallIdentity.Admin
                ? await delegated.GetAsync(target.Resource, scope, ct)
                : await appTokens.GetAsync(target.Resource, scope, request.AppTenant, ct);
            if (outcome.AccessToken is null) return SourceResult<DownstreamResponse>.Fail(outcome.State, outcome.Reason);
            token = outcome.AccessToken;
        }

        HttpRequestMessage NewMessage()
        {
            var message = new HttpRequestMessage(request.Method, target.BaseUrl + request.Path);
            if (token is not null) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            message.Headers.Accept.ParseAdd(request.Accept ?? "application/json");
            message.Headers.TryAddWithoutValidation("X-Request-Id", requestId);
            if (admin.IsAuthenticated) message.Headers.AcceptLanguage.ParseAdd(admin.Locale);
            if (request.IfMatch is not null) message.Headers.TryAddWithoutValidation("If-Match", request.IfMatch);
            if (request.Body is not null) message.Content = JsonContent.Create(request.Body, options: Json);
            return message;
        }

        var timeout = request.Timeout ?? TimeSpan.FromMilliseconds(isGet ? options.Value.Downstream.ReadTimeoutMs : options.Value.Downstream.WriteTimeoutMs);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var client = http.CreateClient(HttpClientName);
            client.Timeout = Timeout.InfiniteTimeSpan;
            using var first = NewMessage();
            var response = await client.SendAsync(first, HttpCompletionOption.ResponseContentRead, cts.Token);
            if (isGet && RetryAfter(response) is { } wait)
            {
                // 429 with a short Retry-After (contract 2): a read waits once and asks again; writes are never repeated.
                response.Dispose();
                await Task.Delay(wait, cts.Token);
                using var again = NewMessage();
                response = await client.SendAsync(again, HttpCompletionOption.ResponseContentRead, cts.Token);
            }
            using var _ = response;
            var result = await MapAsync(response, target, cts.Token);
            if (cacheable && result.IsOk)
            {
                await cache.SetAsync(admin.TenantId, admin.Sub, request.System, cacheKey,
                    JsonSerializer.Serialize(result.Value, Json), request.CacheFor!.Value, CancellationToken.None);
            }
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("{System} {Method} {Path} timed out after {Timeout}", request.System, request.Method, request.Path, timeout);
            return SourceResult<DownstreamResponse>.Fail(SourceState.Unavailable, "timeout");
        }
        catch (HttpRequestException ex)
        {
            log.LogWarning(ex, "{System} {Method} {Path} failed", request.System, request.Method, request.Path);
            return SourceResult<DownstreamResponse>.Fail(SourceState.Unavailable, "network");
        }
    }

    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(2);

    /// <summary>The wait a 429 asks for, when it is short enough to wait inside one request.</summary>
    internal static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.TooManyRequests || response.Headers.RetryAfter is not { } ra) return null;
        var wait = ra.Delta ?? (ra.Date is { } at ? at - DateTimeOffset.UtcNow : null);
        if (wait is not { } w) return null;
        if (w < TimeSpan.Zero) w = TimeSpan.Zero;
        return w <= MaxRetryAfter ? w : null;
    }

    internal static async Task<SourceResult<DownstreamResponse>> MapAsync(HttpResponseMessage response, SystemTarget target, CancellationToken ct)
    {
        var status = (int)response.StatusCode;
        var contract = response.Headers.TryGetValues(AdminContract.Header, out var values) ? values.FirstOrDefault() : null;
        var etag = response.Headers.ETag?.ToString();
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (response.IsSuccessStatusCode && !target.IsProduct && mediaType is not null && mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            return SourceResult<DownstreamResponse>.Ok(new DownstreamResponse(default, etag, contract, null) { Image = bytes, MediaType = mediaType }, etag, contract);
        }
        var text = await response.Content.ReadAsStringAsync(ct);
        JsonElement root = default;
        var isJson = mediaType is not null && mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) && text.Length > 0;
        if (isJson)
        {
            try { root = JsonSerializer.Deserialize<JsonElement>(text); }
            catch (JsonException) { isJson = false; }
        }
        var errors = ReadErrors(root, isJson);
        var message = isJson && root.ValueKind == JsonValueKind.Object && root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;

        if (target.IsProduct && contract is not null && !CompatibleMajor(contract))
        {
            return SourceResult<DownstreamResponse>.Fail(SourceState.Incompatible, contract, status);
        }

        if (response.IsSuccessStatusCode)
        {
            var data = isJson && root.ValueKind == JsonValueKind.Object && root.TryGetProperty("success", out _) && root.TryGetProperty("data", out var d) ? d : root;
            etag ??= isJson && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("etag", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            return SourceResult<DownstreamResponse>.Ok(new DownstreamResponse(data.ValueKind == JsonValueKind.Undefined ? default : data.Clone(), etag, contract, isJson ? null : text), etag, contract);
        }

        var state = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => SourceState.TokenUnavailable,
            HttpStatusCode.Forbidden => SourceState.Forbidden,
            HttpStatusCode.NotFound => errors.Count > 0 ? SourceState.NotFound : SourceState.Unsupported,
            HttpStatusCode.NotImplemented or HttpStatusCode.MethodNotAllowed => SourceState.Unsupported,
            HttpStatusCode.TooManyRequests => SourceState.Unavailable,
            >= HttpStatusCode.InternalServerError => SourceState.Unavailable,
            _ => SourceState.Rejected,
        };
        var reason = state switch
        {
            SourceState.Unavailable => "http_" + status,
            SourceState.TokenUnavailable => "unauthorized",
            _ => errors.Count > 0 ? errors[0].Code : "http_" + status,
        };
        return SourceResult<DownstreamResponse>.Fail(state, reason, status, errors, message);
    }

    private static bool CompatibleMajor(string version)
    {
        var major = version.Split('.')[0];
        return int.TryParse(major, out var m) && m == AdminContract.Major;
    }

    private static List<ApiError> ReadErrors(JsonElement root, bool isJson)
    {
        var list = new List<ApiError>();
        if (!isJson || root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("errors", out var errs) || errs.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in errs.EnumerateArray())
        {
            if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String)
            {
                list.Add(new ApiError(c.GetString()!, e.TryGetProperty("field", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null));
            }
        }
        // A list may open with the general code and no field, the fields after it (docs/05, 3.1): the first that names a field says what is wrong.
        if (list.Count > 1 && list[0] is { Code: "validation_failed", Field: null } && list.Find(e => e.Field is not null) is { } named)
        {
            list.Remove(named);
            list.Insert(0, named);
        }
        return list;
    }

    private async Task WriteAuditAsync(DownstreamRequest request, string requestId, SourceResult<DownstreamResponse> result, int durationMs)
    {
        var info = request.Audit!;
        var row = new AdminAction
        {
            TenantId = admin.IsAuthenticated ? admin.TenantId : request.AppTenant,
            ActorSub = admin.IsAuthenticated ? admin.Sub : "system",
            ActorName = admin.IsAuthenticated ? admin.DisplayName : null,
            Action = info.Action,
            TargetType = info.TargetType,
            Target = info.Target,
            TargetName = info.TargetName,
            Ip = admin.IsAuthenticated ? admin.Ip : null,
            Result = result.IsOk ? ActionResult.Success : result.State == SourceState.Forbidden ? ActionResult.Denied : ActionResult.Failure,
            ErrorCode = result.IsOk ? null : result.ErrorCode ?? result.Reason,
            Downstream = new DownstreamCall
            {
                System = request.System,
                Method = request.Method.Method,
                Path = request.Path,
                RequestId = requestId,
                Status = result.HttpStatus ?? (result.IsOk ? 200 : null),
                ErrorCode = result.IsOk ? null : result.ErrorCode ?? result.Reason,
                DurationMs = durationMs,
            },
            Details = info.Details?.ToDictionary(kv => kv.Key, kv => kv.Value) ?? [],
        };
        try
        {
            await audit.AppendAsync(row, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The action already happened at the target: losing its row is an incident, never silent.
            log.LogCritical(ex, "Audit row lost for {Action} on {Target} ({RequestId})", info.Action, info.Target, requestId);
            throw;
        }
    }

    /// <summary>Body as UTF-8 JSON (helper for tests and typed clients).</summary>
    public static StringContent JsonBody(object body) => new(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
}
