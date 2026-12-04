using System;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Qommon;
using Qommon.Serialization;

namespace Disqord.Serialization.Json.Default;

internal sealed class OptionalConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
    {
        return typeToConvert.IsAssignableTo(typeof(IOptional))
            && typeToConvert.IsValueType
            && typeToConvert.IsConstructedGenericType
            && typeToConvert.GetGenericTypeDefinition() == typeof(Optional<>);
    }

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var valueType = typeToConvert.GenericTypeArguments[0];
        if (valueType == typeof(string))
            return new OptionalStringConverter();

        if (valueType == typeof(bool))
            return new OptionalBoolConverter();

        if (valueType == typeof(bool?))
            return new OptionalNullableBoolConverter();

        if (valueType == typeof(int))
            return new OptionalInt32Converter();

        if (valueType == typeof(int?))
            return new OptionalNullableInt32Converter();

        if (valueType == typeof(byte))
            return new OptionalByteConverter();

        if (valueType == typeof(ulong))
            return new OptionalUInt64Converter();

        if (valueType == typeof(long))
            return new OptionalInt64Converter();

        if (valueType == typeof(Snowflake))
            return new OptionalSnowflakeConverter();

        if (valueType == typeof(Snowflake?))
            return new OptionalNullableSnowflakeConverter();

        if (valueType == typeof(DateTimeOffset))
            return new OptionalDateTimeOffsetConverter();

        if (valueType == typeof(DateTimeOffset?))
            return new OptionalNullableDateTimeOffsetConverter();

        if (valueType.IsEnum && !valueType.IsDefined(typeof(StringEnumAttribute), inherit: false))
            return Activator.CreateInstance(typeof(OptionalNumberEnumConverter<>).MakeGenericType(valueType)) as JsonConverter;

        var underlying = Nullable.GetUnderlyingType(valueType);
        if (underlying is { IsEnum: true } && !underlying.IsDefined(typeof(StringEnumAttribute), inherit: false))
            return Activator.CreateInstance(typeof(OptionalNullableNumberEnumConverter<>).MakeGenericType(underlying)) as JsonConverter;

        return Activator.CreateInstance(typeof(OptionalConverterImpl<>).MakeGenericType(valueType)) as JsonConverter;
    }

    private sealed class OptionalStringConverter : JsonConverter<Optional<string?>>
    {
        public override bool HandleNull => true;

        public override Optional<string?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType switch
            {
                JsonTokenType.String => reader.GetString(),
                JsonTokenType.Null => new Optional<string?>(null),
                JsonTokenType.Number => reader.GetUInt64().ToString(),
                JsonTokenType.True => bool.TrueString,
                JsonTokenType.False => bool.FalseString,
                _ => new Optional<string?>(null)
            };
        }

        public override void Write(Utf8JsonWriter writer, Optional<string?> value, JsonSerializerOptions options)
        {
            var optionalValue = value.Value;
            if (optionalValue == null)
            {
                writer.WriteNullValue();
            }
            else
            {
                writer.WriteStringValue(optionalValue.AsSpan());
            }
        }
    }

    private sealed class OptionalBoolConverter : JsonConverter<Optional<bool>>
    {
        public override Optional<bool> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetBoolean();

        public override void Write(Utf8JsonWriter writer, Optional<bool> value, JsonSerializerOptions options)
            => writer.WriteBooleanValue(value.Value);
    }

    private sealed class OptionalNullableBoolConverter : JsonConverter<Optional<bool?>>
    {
        public override bool HandleNull => true;

        public override Optional<bool?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.Null ? new Optional<bool?>(null) : new Optional<bool?>(reader.GetBoolean());

        public override void Write(Utf8JsonWriter writer, Optional<bool?> value, JsonSerializerOptions options)
        {
            if (value.Value.HasValue)
                writer.WriteBooleanValue(value.Value.Value);
            else
                writer.WriteNullValue();
        }
    }

    private sealed class OptionalInt32Converter : JsonConverter<Optional<int>>
    {
        public override Optional<int> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number)
                return reader.GetInt32();

            if (reader.TokenType == JsonTokenType.String)
                return (int) reader.ReadUInt64FromString();

            return JsonSerializer.Deserialize<int>(ref reader, options);
        }

        public override void Write(Utf8JsonWriter writer, Optional<int> value, JsonSerializerOptions options)
            => writer.WriteNumberValue(value.Value);
    }

    private sealed class OptionalNullableInt32Converter : JsonConverter<Optional<int?>>
    {
        public override bool HandleNull => true;

        public override Optional<int?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return new Optional<int?>(null);

            if (reader.TokenType == JsonTokenType.Number)
                return new Optional<int?>(reader.GetInt32());

            if (reader.TokenType == JsonTokenType.String)
                return new Optional<int?>((int) reader.ReadUInt64FromString());

            return new Optional<int?>(JsonSerializer.Deserialize<int>(ref reader, options));
        }

        public override void Write(Utf8JsonWriter writer, Optional<int?> value, JsonSerializerOptions options)
        {
            if (value.Value.HasValue)
                writer.WriteNumberValue(value.Value.Value);
            else
                writer.WriteNullValue();
        }
    }

    private sealed class OptionalByteConverter : JsonConverter<Optional<byte>>
    {
        public override Optional<byte> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number)
                return reader.GetByte();

            if (reader.TokenType == JsonTokenType.String)
                return (byte) reader.ReadUInt64FromString();

            return JsonSerializer.Deserialize<byte>(ref reader, options);
        }

        public override void Write(Utf8JsonWriter writer, Optional<byte> value, JsonSerializerOptions options)
            => writer.WriteNumberValue(value.Value);
    }

    private sealed class OptionalUInt64Converter : JsonConverter<Optional<ulong>>
    {
        public override Optional<ulong> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number)
                return reader.GetUInt64();

            if (reader.TokenType == JsonTokenType.String)
                return reader.ReadUInt64FromString();

            return JsonSerializer.Deserialize<ulong>(ref reader, options);
        }

        public override void Write(Utf8JsonWriter writer, Optional<ulong> value, JsonSerializerOptions options)
            => writer.WriteNumberValue(value.Value);
    }

    private sealed class OptionalInt64Converter : JsonConverter<Optional<long>>
    {
        public override Optional<long> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number)
                return reader.GetInt64();

            if (reader.TokenType == JsonTokenType.String)
                return (long) reader.ReadUInt64FromString();

            return JsonSerializer.Deserialize<long>(ref reader, options);
        }

        public override void Write(Utf8JsonWriter writer, Optional<long> value, JsonSerializerOptions options)
            => writer.WriteNumberValue(value.Value);
    }

    private sealed class OptionalSnowflakeConverter : JsonConverter<Optional<Snowflake>>
    {
        public override Optional<Snowflake> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType == JsonTokenType.String
                ? new Snowflake(reader.ReadUInt64FromString())
                : new Snowflake(reader.GetUInt64());
        }

        public override void Write(Utf8JsonWriter writer, Optional<Snowflake> value, JsonSerializerOptions options)
        {
            var buffer = (stackalloc byte[20]);
            value.Value.RawValue.TryFormat(buffer, out var countWritten);
            writer.WriteStringValue(buffer[..countWritten]);
        }
    }

    private sealed class OptionalNullableSnowflakeConverter : JsonConverter<Optional<Snowflake?>>
    {
        public override bool HandleNull => true;

        public override Optional<Snowflake?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return new Optional<Snowflake?>(null);

            return reader.TokenType == JsonTokenType.String
                ? new Optional<Snowflake?>(new Snowflake(reader.ReadUInt64FromString()))
                : new Optional<Snowflake?>(new Snowflake(reader.GetUInt64()));
        }

        public override void Write(Utf8JsonWriter writer, Optional<Snowflake?> value, JsonSerializerOptions options)
        {
            if (!value.Value.HasValue)
            {
                writer.WriteNullValue();
                return;
            }

            var buffer = (stackalloc byte[20]);
            value.Value.Value.RawValue.TryFormat(buffer, out var countWritten);
            writer.WriteStringValue(buffer[..countWritten]);
        }
    }

    private sealed class OptionalDateTimeOffsetConverter : JsonConverter<Optional<DateTimeOffset>>
    {
        public override Optional<DateTimeOffset> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetDateTimeOffset();

        public override void Write(Utf8JsonWriter writer, Optional<DateTimeOffset> value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.Value);
    }

    private sealed class OptionalNullableDateTimeOffsetConverter : JsonConverter<Optional<DateTimeOffset?>>
    {
        public override bool HandleNull => true;

        public override Optional<DateTimeOffset?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.Null ? new Optional<DateTimeOffset?>(null) : new Optional<DateTimeOffset?>(reader.GetDateTimeOffset());

        public override void Write(Utf8JsonWriter writer, Optional<DateTimeOffset?> value, JsonSerializerOptions options)
        {
            if (value.Value.HasValue)
                writer.WriteStringValue(value.Value.Value);
            else
                writer.WriteNullValue();
        }
    }

    private sealed class OptionalNumberEnumConverter<TEnum> : JsonConverter<Optional<TEnum>>
        where TEnum : struct, Enum
    {
        private static readonly TypeCode UnderlyingTypeCode = Type.GetTypeCode(Enum.GetUnderlyingType(typeof(TEnum)));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong ToUInt64(TEnum value)
        {
            return UnderlyingTypeCode switch
            {
                TypeCode.Byte => Unsafe.As<TEnum, byte>(ref value),
                TypeCode.SByte => (ulong) Unsafe.As<TEnum, sbyte>(ref value),
                TypeCode.UInt16 => Unsafe.As<TEnum, ushort>(ref value),
                TypeCode.Int16 => (ulong) Unsafe.As<TEnum, short>(ref value),
                TypeCode.UInt32 => Unsafe.As<TEnum, uint>(ref value),
                TypeCode.Int32 => (ulong) Unsafe.As<TEnum, int>(ref value),
                TypeCode.UInt64 => Unsafe.As<TEnum, ulong>(ref value),
                TypeCode.Int64 => (ulong) Unsafe.As<TEnum, long>(ref value),
                _ => Throw.InvalidOperationException<ulong>("Unsupported enum underlying type.")
            };
        }

        public override Optional<TEnum> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            ulong value = 0;
            if (reader.TokenType == JsonTokenType.Number)
                value = reader.GetUInt64();
            else if (reader.TokenType == JsonTokenType.String)
                value = reader.ReadUInt64FromString();
            else
                Throw.InvalidOperationException("Invalid enum value.");

            return Unsafe.As<ulong, TEnum>(ref value);
        }

        public override void Write(Utf8JsonWriter writer, Optional<TEnum> value, JsonSerializerOptions options)
        {
            var ulongValue = ToUInt64(value.Value);
            if (ulongValue <= JsonUtilities.MaxSafeInteger)
            {
                writer.WriteNumberValue(ulongValue);
            }
            else
            {
                var buffer = (stackalloc byte[20]);
                ulongValue.TryFormat(buffer, out var countWritten);
                writer.WriteStringValue(buffer[..countWritten]);
            }
        }
    }

    private sealed class OptionalNullableNumberEnumConverter<TEnum> : JsonConverter<Optional<TEnum?>>
        where TEnum : struct, Enum
    {
        private static readonly TypeCode UnderlyingTypeCode = Type.GetTypeCode(Enum.GetUnderlyingType(typeof(TEnum)));

        public override bool HandleNull => true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong ToUInt64(TEnum value)
        {
            return UnderlyingTypeCode switch
            {
                TypeCode.Byte => Unsafe.As<TEnum, byte>(ref value),
                TypeCode.SByte => (ulong) Unsafe.As<TEnum, sbyte>(ref value),
                TypeCode.UInt16 => Unsafe.As<TEnum, ushort>(ref value),
                TypeCode.Int16 => (ulong) Unsafe.As<TEnum, short>(ref value),
                TypeCode.UInt32 => Unsafe.As<TEnum, uint>(ref value),
                TypeCode.Int32 => (ulong) Unsafe.As<TEnum, int>(ref value),
                TypeCode.UInt64 => Unsafe.As<TEnum, ulong>(ref value),
                TypeCode.Int64 => (ulong) Unsafe.As<TEnum, long>(ref value),
                _ => Throw.InvalidOperationException<ulong>("Unsupported enum underlying type.")
            };
        }

        public override Optional<TEnum?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return new Optional<TEnum?>(null);

            ulong value = 0;
            if (reader.TokenType == JsonTokenType.Number)
                value = reader.GetUInt64();
            else if (reader.TokenType == JsonTokenType.String)
                value = reader.ReadUInt64FromString();
            else
                Throw.InvalidOperationException("Invalid enum value.");

            return new Optional<TEnum?>(Unsafe.As<ulong, TEnum>(ref value));
        }

        public override void Write(Utf8JsonWriter writer, Optional<TEnum?> value, JsonSerializerOptions options)
        {
            if (!value.Value.HasValue)
            {
                writer.WriteNullValue();
                return;
            }

            var ulongValue = ToUInt64(value.Value.Value);
            if (ulongValue <= JsonUtilities.MaxSafeInteger)
            {
                writer.WriteNumberValue(ulongValue);
            }
            else
            {
                var buffer = (stackalloc byte[20]);
                ulongValue.TryFormat(buffer, out var countWritten);
                writer.WriteStringValue(buffer[..countWritten]);
            }
        }
    }

    private sealed class OptionalConverterImpl<TValue> : JsonConverter<Optional<TValue?>>
    {
        private JsonTypeInfo<TValue>? _typeInfo;

        public override Optional<TValue?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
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

        public override void Write(Utf8JsonWriter writer, Optional<TValue?> value, JsonSerializerOptions options)
        {
            var optionalValue = value.Value;
            if (optionalValue == null)
            {
                writer.WriteNullValue();
            }
            else
            {
                try
                {
                    var typeInfo = _typeInfo ??= (JsonTypeInfo<TValue>) options.GetTypeInfo(typeof(TValue));
                    JsonSerializer.Serialize(writer, optionalValue, typeInfo);
                }
                catch (JsonException ex)
                {
                    JsonUtilities.RethrowJsonException(ex);
                }
            }
        }
    }
}
