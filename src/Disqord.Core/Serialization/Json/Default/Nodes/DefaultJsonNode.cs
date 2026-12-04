using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Qommon;

namespace Disqord.Serialization.Json.Default;

/// <summary>
///     Represents a default JSON node.
///     Lazily promotes Raw UTF-8 bytes -> <see cref="JsonElement"/> -> mutable <see cref="JsonNode"/> only when needed.
/// </summary>
internal abstract class DefaultJsonNode : IJsonNode
{
    private const byte ModeRawBytes = 0;
    private const byte ModeElement = 1;
    private const byte ModeNode = 2;

    private byte _mode;
    private ReadOnlyMemory<byte> _rawBytes;
    private JsonElement _element;
    private JsonNode? _node;

    internal bool HasRawBytes => _mode == ModeRawBytes;

    internal bool HasElement => _mode != ModeNode;

    internal ReadOnlyMemory<byte> RawBytes => _rawBytes;

    internal JsonElement Element
    {
        get
        {
            if (_mode == ModeRawBytes)
            {
                MaterializeElement();
            }

            return _element;
        }
    }

    /// <summary>
    ///     Gets the underlying <see cref="JsonNode"/>, materializing it lazily if needed.
    /// </summary>
    public JsonNode Node
    {
        get
        {
            if (_mode == ModeNode)
                return _node!;

            if (_mode == ModeRawBytes)
                MaterializeElement();

            _node = _element.ValueKind switch
            {
                JsonValueKind.Object => JsonObject.Create(_element)!,
                JsonValueKind.Array => JsonArray.Create(_element)!,
                _ => JsonValue.Create(_element)!
            };
            _mode = ModeNode;
            return _node;
        }
    }

    /// <summary>
    ///     Gets the underlying serializer options.
    /// </summary>
    public JsonSerializerOptions Options { get; }

    /// <inheritdoc/>
    public string Path => Node.GetPath();

    /// <inheritdoc/>
    public JsonValueType Type
    {
        get
        {
            if (_mode == ModeRawBytes)
            {
                return GetValueTypeFromRawBytes(_rawBytes.Span);
            }

            return (_mode == ModeNode ? _node!.GetValueKind() : _element.ValueKind) switch
            {
                JsonValueKind.Object => JsonValueType.Object,
                JsonValueKind.Array => JsonValueType.Array,
                JsonValueKind.String => JsonValueType.String,
                JsonValueKind.Number => JsonValueType.Number,
                JsonValueKind.True => JsonValueType.True,
                JsonValueKind.False => JsonValueType.False,
                _ => JsonValueType.Null
            };
        }
    }

    private protected DefaultJsonNode(JsonNode node, JsonSerializerOptions options)
    {
        _mode = ModeNode;
        _node = node;
        Options = options;
    }

    private protected DefaultJsonNode(JsonElement element, JsonSerializerOptions options)
    {
        _mode = ModeElement;
        _element = element;
        Options = options;
    }

    private protected DefaultJsonNode(ReadOnlyMemory<byte> rawBytes, JsonSerializerOptions options)
    {
        _mode = ModeRawBytes;
        _rawBytes = rawBytes;
        Options = options;
    }

    private void MaterializeElement()
    {
        using var doc = JsonDocument.Parse(_rawBytes);
        _element = doc.RootElement.Clone();
        _rawBytes = default;
        _mode = ModeElement;
    }

    private static JsonValueType GetValueTypeFromRawBytes(ReadOnlySpan<byte> span)
    {
        if (span.IsEmpty)
            return JsonValueType.Null;

        return span[0] switch
        {
            (byte) '{' => JsonValueType.Object,
            (byte) '[' => JsonValueType.Array,
            (byte) '"' => JsonValueType.String,
            (byte) 't' => JsonValueType.True,
            (byte) 'f' => JsonValueType.False,
            (byte) 'n' => JsonValueType.Null,
            _ => JsonValueType.Number
        };
    }

    internal void WriteTo(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        if (_mode == ModeRawBytes)
        {
            writer.WriteRawValue(_rawBytes.Span, skipInputValidation: true);
        }
        else if (_mode == ModeElement)
        {
            _element.WriteTo(writer);
        }
        else
        {
            _node!.WriteTo(writer, options);
        }
    }

    /// <inheritdoc/>
    public T? ToType<T>()
    {
        try
        {
            if (_mode == ModeRawBytes)
            {
                return DeserializeFromRawBytes<T>();
            }

            if (_mode == ModeElement)
            {
                return DeserializeFromElement<T>();
            }

            var prevBuffer = DefaultJsonSerializer.CurrentUtf8Buffer;
            var prevMustCopy = DefaultJsonSerializer.MustCopyUtf8Buffer;
            DefaultJsonSerializer.CurrentUtf8Buffer = default;
            DefaultJsonSerializer.MustCopyUtf8Buffer = true;
            try
            {
                var value = _node!.Deserialize<T>(Options);
                if (value is JsonElement element && typeof(T) != typeof(JsonElement))
                {
                    return (T) GetClrValue(element);
                }

                if (value is JsonValue jsonValue && typeof(T) != typeof(JsonNode) && typeof(T) != typeof(JsonValue))
                {
                    if (typeof(T) == typeof(object))
                    {
                        return (T) GetClrValue(jsonValue.GetValue<JsonElement>());
                    }

                    return jsonValue.GetValue<T>();
                }

                return value;
            }
            finally
            {
                DefaultJsonSerializer.CurrentUtf8Buffer = prevBuffer;
                DefaultJsonSerializer.MustCopyUtf8Buffer = prevMustCopy;
            }
        }
        catch (JsonException ex)
        {
            DefaultJsonSerializer.ThrowSerializationException(isDeserialize: true, typeof(T), ex);
            return default;
        }
    }

    private T? DeserializeFromRawBytes<T>()
    {
        if (typeof(T) == typeof(object))
        {
            MaterializeElement();
            return (T) GetClrValue(_element);
        }

        var value = DefaultJsonSerializer.DeserializeSpan<T>(_rawBytes, mustCopy: false, Options);
        if (value is JsonElement element && typeof(T) != typeof(JsonElement))
        {
            return (T) GetClrValue(element);
        }

        if (value is JsonValue jsonValue && typeof(T) != typeof(JsonNode) && typeof(T) != typeof(JsonValue))
        {
            return jsonValue.GetValue<T>();
        }

        return value;
    }

    private T? DeserializeFromElement<T>()
    {
        if (typeof(T) == typeof(JsonElement))
        {
            var e = _element;
            return Unsafe.As<JsonElement, T>(ref e);
        }

        if (typeof(T) == typeof(object))
        {
            return (T) GetClrValue(_element);
        }

        if (typeof(T) == typeof(string) && _element.ValueKind == JsonValueKind.String)
        {
            var s = _element.GetString();
            return Unsafe.As<string?, T?>(ref s);
        }

        if (typeof(T) == typeof(bool) && _element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            var b = _element.GetBoolean();
            return Unsafe.As<bool, T>(ref b);
        }

        if (typeof(T) == typeof(int) && _element.ValueKind == JsonValueKind.Number && _element.TryGetInt32(out var i))
        {
            return Unsafe.As<int, T>(ref i);
        }

        var prevBuffer = DefaultJsonSerializer.CurrentUtf8Buffer;
        var prevMustCopy = DefaultJsonSerializer.MustCopyUtf8Buffer;
        DefaultJsonSerializer.CurrentUtf8Buffer = default;
        DefaultJsonSerializer.MustCopyUtf8Buffer = true;
        try
        {
            var value = _element.Deserialize<T>(Options);
            if (value is JsonElement element && typeof(T) != typeof(JsonElement))
            {
                return (T) GetClrValue(element);
            }

            if (value is JsonValue jsonValue && typeof(T) != typeof(JsonNode) && typeof(T) != typeof(JsonValue))
            {
                return jsonValue.GetValue<T>();
            }

            return value;
        }
        finally
        {
            DefaultJsonSerializer.CurrentUtf8Buffer = prevBuffer;
            DefaultJsonSerializer.MustCopyUtf8Buffer = prevMustCopy;
        }
    }

    private static object GetClrValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString()!,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null!,
            JsonValueKind.Number when element.TryGetInt32(out var i) => i,
            JsonValueKind.Number when element.TryGetInt64(out var l) => l,
            JsonValueKind.Number when element.TryGetDouble(out var d) => d,
            JsonValueKind.Number when element.TryGetDecimal(out var m) => m,
            _ => element
        };
    }

    /// <inheritdoc/>
    public string ToJsonString(JsonFormatting formatting)
    {
        if (_mode == ModeRawBytes)
        {
            if (formatting == JsonFormatting.None)
            {
                return Encoding.UTF8.GetString(_rawBytes.Span);
            }

            MaterializeElement();
        }

        if (_mode == ModeElement)
        {
            return formatting == JsonFormatting.None
                ? _element.GetRawText()
                : JsonSerializer.Serialize(_element, DefaultJsonSerializer.GetIndentedOptions(Options));
        }

        return _node!.ToJsonString(formatting == JsonFormatting.Indented
            ? DefaultJsonSerializer.GetIndentedOptions(Options)
            : Options);
    }

    /// <inheritdoc/>
    public bool DeepEquals(IJsonNode? other)
    {
        if (other is not DefaultJsonNode otherNode)
        {
            return false;
        }

        if (_mode != ModeNode && otherNode._mode != ModeNode)
        {
            return JsonElement.DeepEquals(Element, otherNode.Element);
        }

        return JsonNode.DeepEquals(Node, otherNode.Node);
    }

    [return: NotNullIfNotNull("obj")]
    internal static IJsonNode? Create(object? obj, JsonSerializerOptions options)
    {
        if (obj == null)
        {
            return null;
        }

        try
        {
            var element = JsonSerializer.SerializeToElement(obj, obj.GetType(), options);
            return Create(element, options)!;
        }
        catch (JsonException ex)
        {
            DefaultJsonSerializer.ThrowSerializationException(isDeserialize: false, obj.GetType(), ex);
            return null!;
        }
    }

    internal static IJsonNode? CreateRaw(ReadOnlyMemory<byte> rawBytes, JsonTokenType rootToken, JsonSerializerOptions options)
    {
        return rootToken switch
        {
            JsonTokenType.Null or JsonTokenType.None => null,
            JsonTokenType.StartObject => new DefaultJsonObject(rawBytes, options),
            JsonTokenType.StartArray => new DefaultJsonArray(rawBytes, options),
            _ => new DefaultJsonValue(rawBytes, options)
        };
    }

    internal static IJsonNode? Create(JsonElement element, JsonSerializerOptions options)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.Object => new DefaultJsonObject(element, options),
            JsonValueKind.Array => new DefaultJsonArray(element, options),
            _ => new DefaultJsonValue(element, options)
        };
    }

    [return: NotNullIfNotNull("node")]
    internal static IJsonNode? Create(JsonNode? node, JsonSerializerOptions options)
    {
        return node switch
        {
            null => null,
            JsonObject @object => new DefaultJsonObject(@object, options),
            JsonArray array => new DefaultJsonArray(array, options),
            JsonValue value => new DefaultJsonValue(value, options),
            _ => throw new InvalidOperationException("Unknown JSON node type.")
        };
    }

    [return: NotNullIfNotNull("node")]
    internal static JsonNode? GetSystemNode(IJsonNode? node)
    {
        return node != null
            ? Guard.IsAssignableToType<DefaultJsonNode>(node).Node
            : null;
    }
}
