using System.Text.Json;
using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Infrastructure.Integrations.Downstream;

internal static class DownstreamExtensions
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static SourceResult<T> As<T>(this SourceResult<DownstreamResponse> r)
    {
        if (!r.IsOk) return r.Forward<T>();
        try
        {
            var value = r.Value!.Data.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? default : r.Value.Data.Deserialize<T>(Json);
            return value is null
                ? SourceResult<T>.Fail(SourceState.Unavailable, "empty_answer", r.HttpStatus)
                : SourceResult<T>.Ok(value, r.ETag, r.ContractVersion);
        }
        catch (JsonException)
        {
            return SourceResult<T>.Fail(SourceState.Unavailable, "malformed_answer", r.HttpStatus);
        }
    }

    public static SourceResult<JsonElement> AsJson(this SourceResult<DownstreamResponse> r) =>
        r.IsOk ? SourceResult<JsonElement>.Ok(r.Value!.Data, r.ETag, r.ContractVersion) : r.Forward<JsonElement>();

    public static SourceResult<bool> AsDone(this SourceResult<DownstreamResponse> r) =>
        r.IsOk ? SourceResult<bool>.Ok(true) : r.Forward<bool>();

    /// <summary>A list either wrapped as {items} or a bare array.</summary>
    public static SourceResult<IReadOnlyList<T>> AsItems<T>(this SourceResult<DownstreamResponse> r)
    {
        if (!r.IsOk) return r.Forward<IReadOnlyList<T>>();
        var data = r.Value!.Data;
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("items", out var items)) data = items;
        if (data.ValueKind != JsonValueKind.Array) return SourceResult<IReadOnlyList<T>>.Fail(SourceState.Unavailable, "malformed_answer", r.HttpStatus);
        try
        {
            return SourceResult<IReadOnlyList<T>>.Ok(data.Deserialize<List<T>>(Json) ?? [], r.ETag, r.ContractVersion);
        }
        catch (JsonException)
        {
            return SourceResult<IReadOnlyList<T>>.Fail(SourceState.Unavailable, "malformed_answer", r.HttpStatus);
        }
    }

    public static string Q(string value) => Uri.EscapeDataString(value);
}
