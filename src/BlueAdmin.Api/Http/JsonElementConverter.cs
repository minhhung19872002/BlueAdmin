using System.Text.Json;
using System.Text.Json.Serialization;

namespace BlueAdmin.Api.Http;

/// <summary>Writes an unset <see cref="JsonElement"/> (a source that answered nothing) as <c>null</c> instead of failing the response.</summary>
public sealed class UndefinedJsonElementAsNull : JsonConverter<JsonElement>
{
    public override JsonElement Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => JsonElement.ParseValue(ref reader);

    public override void Write(Utf8JsonWriter writer, JsonElement value, JsonSerializerOptions options)
    {
        if (value.ValueKind == JsonValueKind.Undefined) writer.WriteNullValue();
        else value.WriteTo(writer);
    }
}
