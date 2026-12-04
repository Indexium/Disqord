using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Qommon;

namespace Disqord.Serialization.Json.Default;

internal sealed class EnumConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
    {
        return typeToConvert.IsEnum;
    }

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var converterType = typeToConvert.IsDefined(typeof(StringEnumAttribute), inherit: false)
            ? typeof(StringEnumConverterImpl<>)
            : typeof(NumberEnumConverterImpl<>);

        return Activator.CreateInstance(converterType.MakeGenericType(typeToConvert)) as JsonConverter;
    }

    private class NumberEnumConverterImpl<TEnum> : JsonConverter<TEnum>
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

        public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var value = 0ul;
            if (reader.TokenType == JsonTokenType.String)
            {
                value = reader.ReadUInt64FromString();
            }
            else if (reader.TokenType == JsonTokenType.Number)
            {
                value = reader.GetUInt64();
            }
            else
            {
                Throw.InvalidOperationException("Invalid enum value.");
            }

            return Unsafe.As<ulong, TEnum>(ref value);
        }

        public override TEnum ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var value = reader.ReadUInt64FromString();
            return Unsafe.As<ulong, TEnum>(ref value);
        }

        public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
        {
            var ulongValue = ToUInt64(value);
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

        public override void WriteAsPropertyName(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
        {
            var buffer = (stackalloc byte[20]);
            var ulongValue = ToUInt64(value);
            ulongValue.TryFormat(buffer, out var countWritten);
            writer.WritePropertyName(buffer[..countWritten]);
        }
    }

    private class StringEnumConverterImpl<TEnum> : JsonConverter<TEnum>
        where TEnum : struct, Enum
    {
        private readonly JsonEncodedText[] _names;
        private readonly TEnum[] _values;
        private readonly Dictionary<TEnum, JsonEncodedText> _valueToName;

        public StringEnumConverterImpl()
        {
            var names = Enum.GetNames<TEnum>();
            var fields = typeof(TEnum).GetFields(BindingFlags.Public | BindingFlags.Static);
            foreach (var field in fields)
            {
                if (field.GetCustomAttribute<EnumMemberAttribute>() is not EnumMemberAttribute enumMemberAttribute
                    || enumMemberAttribute.Value == null)
                {
                    continue;
                }

                for (var i = 0; i < names.Length; i++)
                {
                    if (field.Name != names[i])
                    {
                        continue;
                    }

                    names[i] = enumMemberAttribute.Value;
                    break;
                }
            }

            _names = Array.ConvertAll(names, static name => JsonEncodedText.Encode(name));
            _values = Enum.GetValues<TEnum>();
            _valueToName = new Dictionary<TEnum, JsonEncodedText>(_values.Length);
            for (var i = 0; i < _values.Length; i++)
            {
                _valueToName.TryAdd(_values[i], _names[i]);
            }
        }

        public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                var firstSpan = !reader.HasValueSequence ? reader.ValueSpan : reader.ValueSequence.FirstSpan;
                if (firstSpan.Length > 0 && firstSpan[0] is >= 0x30 and <= 0x39)
                {
                    // The string value is a number
                    var numberValue = reader.ReadUInt64FromString();
                    return Unsafe.As<ulong, TEnum>(ref numberValue);
                }

                for (var i = 0; i < _names.Length; i++)
                {
                    var name = _names[i];
                    if (reader.ValueTextEquals(name.EncodedUtf8Bytes))
                    {
                        return _values[i];
                    }
                }
            }
            else if (reader.TokenType == JsonTokenType.Number)
            {
                var numberValue = reader.GetUInt64();
                return Unsafe.As<ulong, TEnum>(ref numberValue);
            }

            Throw.InvalidOperationException($"Invalid enum value {reader.TokenType}: '{Encoding.UTF8.GetString(reader.ValueSpan)}'.");
            return default;
        }

        public override TEnum ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            for (var i = 0; i < _names.Length; i++)
            {
                var name = _names[i];
                if (reader.ValueTextEquals(name.EncodedUtf8Bytes))
                {
                    return _values[i];
                }
            }

            return default;
        }

        public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
        {
            if (_valueToName.TryGetValue(value, out var name))
            {
                writer.WriteStringValue(name);
            }
            else
            {
                Throw.InvalidOperationException("Invalid enum value.");
            }
        }

        public override void WriteAsPropertyName(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
        {
            if (_valueToName.TryGetValue(value, out var name))
            {
                writer.WritePropertyName(name);
            }
            else
            {
                Throw.InvalidOperationException("Invalid enum value.");
            }
        }
    }
}
