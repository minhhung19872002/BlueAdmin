using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;

namespace BlueAdmin.Infrastructure.Integrations.Downstream;

internal static class DownstreamExtensions
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Raster formats only: an SVG can carry script.</summary>
    private static readonly string[] PhotoTypes = ["image/jpeg", "image/png", "image/webp", "image/gif"];

    public static SourceResult<PhotoContent> AsPhoto(this SourceResult<DownstreamResponse> r)
    {
        if (!r.IsOk) return r.Map(_ => (PhotoContent)null!);
        return r.Value!.Image is { } bytes && PhotoTypes.Contains(r.Value.MediaType, StringComparer.OrdinalIgnoreCase)
            ? SourceResult<PhotoContent>.Ok(new PhotoContent(bytes, r.Value.MediaType!), r.ETag)
            : SourceResult<PhotoContent>.Fail(SourceState.NotFound, "photo_not_found");
    }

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

    /// <summary>The same with the cursor of the next page; a bare array has none.</summary>
    public static SourceResult<Page<T>> AsPage<T>(this SourceResult<DownstreamResponse> r)
    {
        var items = r.AsItems<T>();
        if (!items.IsOk) return items.Forward<Page<T>>();
        var data = r.Value!.Data;
        var next = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("nextCursor", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        return SourceResult<Page<T>>.Ok(new Page<T>(items.Value!, next), items.ETag, items.ContractVersion);
    }

    public static string Q(string value) => Uri.EscapeDataString(value);
}
