using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Disqord.Serialization.Json.Default;

internal sealed class JsonNodeConverter : JsonConverter<IJsonNode>
{
    public override bool CanConvert(Type typeToConvert)
    {
        return typeToConvert.IsAssignableTo(typeof(IJsonNode)) && !typeToConvert.IsAssignableTo(typeof(JsonModel));
    }

    public override IJsonNode? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var tokenType = reader.TokenType;
        if (tokenType == JsonTokenType.Null)
        {
            return null;
        }

        var currentBuffer = DefaultJsonSerializer.CurrentUtf8Buffer;
        // The reader's positions can't index the buffer directly, as nested Deserialize() calls
        // use a reader that is scoped to the nested value and counts from its start.
        // Overlaps() finds the token itself; it never matches empty strings, which use the fallback.
        if (!reader.HasValueSequence && reader.IsFinalBlock && currentBuffer.Span.Overlaps(reader.ValueSpan, out var start))
        {
            if (tokenType == JsonTokenType.String)
            {
                // ValueSpan excludes the quotes.
                start--;
            }

            var tokenStart = reader.TokenStartIndex;
            if (tokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            {
                if (!reader.TrySkip())
                {
                    goto Fallback;
                }
            }

            var length = (int) (reader.BytesConsumed - tokenStart);
            if (start >= 0 && length <= currentBuffer.Length - start)
            {
                var slice = currentBuffer.Slice(start, length);
                if (DefaultJsonSerializer.MustCopyUtf8Buffer)
                {
                    slice = slice.ToArray();
                }

                return DefaultJsonNode.CreateRaw(slice, tokenType, options);
            }
        }

    Fallback:
        var element = JsonElement.ParseValue(ref reader);
        return DefaultJsonNode.Create(element, options);
    }

    public override void Write(Utf8JsonWriter writer, IJsonNode value, JsonSerializerOptions options)
    {
        if (value is DefaultJsonNode systemJsonNode)
        {
            systemJsonNode.WriteTo(writer, options);
        }
        else
        {
            try
            {
                JsonSerializer.Serialize(writer, value, value.GetType(), options);
            }
            catch (JsonException ex)
            {
                JsonUtilities.RethrowJsonException(ex);
            }
        }
    }
}
