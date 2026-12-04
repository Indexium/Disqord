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
        if (!currentBuffer.IsEmpty && !reader.HasValueSequence && reader.IsFinalBlock)
        {
            var start = (int) reader.TokenStartIndex;
            if (tokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            {
                if (!reader.TrySkip())
                {
                    goto Fallback;
                }
            }

            var end = (int) reader.BytesConsumed;
            if ((uint) start <= (uint) end && end <= currentBuffer.Length)
            {
                var slice = currentBuffer.Slice(start, end - start);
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
