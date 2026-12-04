using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Disqord.Serialization.Json.Default;

internal sealed class NullableConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
    {
        return typeToConvert.IsValueType && Nullable.GetUnderlyingType(typeToConvert) != null;
    }

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var underlyingType = Nullable.GetUnderlyingType(typeToConvert)!;
        if (underlyingType == typeof(Snowflake))
            return new NullableSnowflakeConverter();

        if (underlyingType == typeof(int))
            return new NullableInt32Converter();

        if (underlyingType == typeof(bool))
            return new NullableBoolConverter();

        return Activator.CreateInstance(typeof(NullableConverterImpl<>).MakeGenericType(underlyingType)) as JsonConverter;
    }

    private sealed class NullableSnowflakeConverter : JsonConverter<Snowflake?>
    {
        public override Snowflake? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return null;

            return reader.TokenType == JsonTokenType.String
                ? new Snowflake(reader.ReadUInt64FromString())
                : new Snowflake(reader.GetUInt64());
        }

        public override void Write(Utf8JsonWriter writer, Snowflake? value, JsonSerializerOptions options)
        {
            if (!value.HasValue)
            {
                writer.WriteNullValue();
                return;
            }

            var buffer = (stackalloc byte[20]);
            value.Value.RawValue.TryFormat(buffer, out var countWritten);
            writer.WriteStringValue(buffer[..countWritten]);
        }
    }

    private sealed class NullableInt32Converter : JsonConverter<int?>
    {
        public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return null;

            if (reader.TokenType == JsonTokenType.Number)
                return reader.GetInt32();

            if (reader.TokenType == JsonTokenType.String)
                return (int) reader.ReadUInt64FromString();

            return JsonSerializer.Deserialize<int>(ref reader, options);
        }

        public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
        {
            if (!value.HasValue)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteNumberValue(value.Value);
        }
    }

    private sealed class NullableBoolConverter : JsonConverter<bool?>
    {
        public override bool? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return null;

            return reader.GetBoolean();
        }

        public override void Write(Utf8JsonWriter writer, bool? value, JsonSerializerOptions options)
        {
            if (!value.HasValue)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteBooleanValue(value.Value);
        }
    }

    private sealed class NullableConverterImpl<TValue> : JsonConverter<TValue?>
        where TValue : struct
    {
        private JsonTypeInfo<TValue>? _typeInfo;

        public override TValue? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            try
            {
                var typeInfo = _typeInfo ??= (JsonTypeInfo<TValue>) options.GetTypeInfo(typeof(TValue));
                return JsonSerializer.Deserialize(ref reader, typeInfo);
            }
            catch (JsonException ex)
            {
                JsonUtilities.RethrowJsonException(ex);
                return default;
            }
        }

        public override void Write(Utf8JsonWriter writer, TValue? value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            try
            {
                var typeInfo = _typeInfo ??= (JsonTypeInfo<TValue>) options.GetTypeInfo(typeof(TValue));
                JsonSerializer.Serialize(writer, value.Value, typeInfo);
            }
            catch (JsonException ex)
            {
                JsonUtilities.RethrowJsonException(ex);
            }
        }
    }
}
