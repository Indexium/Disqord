using System;
using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Qommon;

namespace Disqord.Serialization.Json.Default;

internal static class JsonUtilities
{
    public const double MaxSafeInteger = 9007199254740991;

    private static readonly Action<JsonPropertyInfo, JsonIgnoreCondition?> _setIgnoreCondition;
    private static readonly PropertyInfo _converterStrategyProperty;

    public static readonly JsonElement NullElement = JsonDocument.Parse("null").RootElement.Clone();

    public static ulong ReadUInt64FromString(this ref Utf8JsonReader reader)
    {
        if (!reader.HasValueSequence)
        {
            return ulong.Parse(reader.ValueSpan);
        }

        if (reader.ValueSequence.IsSingleSegment)
        {
            return ulong.Parse(reader.ValueSequence.FirstSpan);
        }

        var buffer = (stackalloc byte[20]);
        reader.ValueSequence.CopyTo(buffer);
        return ulong.Parse(buffer[..(int) reader.ValueSequence.Length]);
    }

    public static bool TryReadTopLevelInt32Property(ref Utf8JsonReader reader, ReadOnlySpan<byte> propertyName, out int value)
    {
        var copy = reader;
        if (copy.TokenType != JsonTokenType.StartObject)
        {
            value = default;
            return false;
        }

        while (copy.Read())
        {
            if (copy.TokenType == JsonTokenType.EndObject)
                break;

            if (copy.TokenType != JsonTokenType.PropertyName)
                continue;

            var isMatch = copy.ValueTextEquals(propertyName);
            if (!copy.Read())
                break;

            if (isMatch)
            {
                if (copy.TokenType == JsonTokenType.Number && copy.TryGetInt32(out value))
                    return true;

                if (copy.TokenType == JsonTokenType.String)
                {
                    value = (int) copy.ReadUInt64FromString();
                    return true;
                }

                value = default;
                return false;
            }

            copy.TrySkip();
        }

        value = default;
        return false;
    }

    public static bool HasTopLevelProperty(ref Utf8JsonReader reader, ReadOnlySpan<byte> propertyName)
    {
        var copy = reader;
        if (copy.TokenType != JsonTokenType.StartObject)
            return false;

        while (copy.Read())
        {
            if (copy.TokenType == JsonTokenType.EndObject)
                break;

            if (copy.TokenType != JsonTokenType.PropertyName)
                continue;

            var isMatch = copy.ValueTextEquals(propertyName);
            if (!copy.Read())
                break;

            if (isMatch)
                return copy.TokenType != JsonTokenType.Null;

            copy.TrySkip();
        }

        return false;
    }

    public static bool TryReadInteractionHeader(ref Utf8JsonReader reader, out InteractionType type, out bool hasData, out Utf8JsonReader dataReader)
    {
        var copy = reader;
        type = default;
        hasData = false;
        dataReader = default;
        var hasType = false;

        if (copy.TokenType != JsonTokenType.StartObject)
            return false;

        while (copy.Read())
        {
            if (copy.TokenType == JsonTokenType.EndObject)
                break;

            if (copy.TokenType != JsonTokenType.PropertyName)
                continue;

            if (!hasType && copy.ValueTextEquals("type"u8))
            {
                if (!copy.Read())
                    break;

                if (copy.TokenType == JsonTokenType.Number && copy.TryGetInt32(out var intType))
                {
                    type = (InteractionType) intType;
                    hasType = true;
                }
                else if (copy.TokenType == JsonTokenType.String)
                {
                    type = (InteractionType) (int) copy.ReadUInt64FromString();
                    hasType = true;
                }
                else
                {
                    copy.TrySkip();
                }

                if (hasType && hasData)
                    return true;

                continue;
            }

            if (!hasData && copy.ValueTextEquals("data"u8))
            {
                if (!copy.Read())
                    break;

                if (copy.TokenType != JsonTokenType.Null)
                {
                    dataReader = copy;
                    hasData = true;
                }

                copy.TrySkip();

                if (hasType && hasData)
                    return true;

                continue;
            }

            if (!copy.Read())
                break;

            copy.TrySkip();
        }

        return hasType;
    }

    public static void SetIgnoreCondition(this JsonPropertyInfo propertyInfo, JsonIgnoreCondition condition)
    {
        _setIgnoreCondition(propertyInfo, condition);
    }

    public static void SetConverterStrategy(this JsonConverter converter, byte converterStrategy)
    {
        if (!Enum.IsDefined(_converterStrategyProperty.PropertyType, converterStrategy))
        {
            Throw.ArgumentException("Invalid converter strategy.", nameof(converterStrategy));
        }

        _converterStrategyProperty.SetValue(converter, Enum.ToObject(_converterStrategyProperty.PropertyType, converterStrategy));
    }

    [StackTraceHidden]
    [DoesNotReturn]
    public static void RethrowJsonException(JsonException ex)
    {
        throw new JsonException(ex.Message, new JsonException(null, ex.InnerException));
    }

    static JsonUtilities()
    {
        var ignoreConditionProperty = typeof(JsonPropertyInfo).GetProperty("IgnoreCondition", BindingFlags.Instance | BindingFlags.NonPublic);
        var converterStrategyProperty = typeof(JsonConverter).GetProperty("ConverterStrategy", BindingFlags.Instance | BindingFlags.NonPublic);
        if (ignoreConditionProperty?.SetMethod == null || converterStrategyProperty == null)
        {
            Throw.InvalidOperationException("The System.Text.Json version is not compatible with this resolver.");
        }

        _setIgnoreCondition = ignoreConditionProperty.SetMethod.CreateDelegate<Action<JsonPropertyInfo, JsonIgnoreCondition?>>();
        _converterStrategyProperty = converterStrategyProperty;
    }

    internal sealed class SkipPropertyConverter : JsonConverter<object?>
    {
        public static readonly SkipPropertyConverter Instance = new();

        public override bool HandleNull => true;

        public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            {
                reader.TrySkip();
            }

            return null;
        }

        public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
        { }
    }
}
