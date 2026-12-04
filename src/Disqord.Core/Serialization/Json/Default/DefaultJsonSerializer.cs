using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Disqord.Serialization.Json.Default;

/// <summary>
///     Represents a System.Text.Json implementation of <see cref="IJsonSerializer"/>.
/// </summary>
public sealed class DefaultJsonSerializer : IJsonSerializer
{
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> _indentedOptionsCache = new();

    [ThreadStatic]
    internal static ReadOnlyMemory<byte> CurrentUtf8Buffer;

    [ThreadStatic]
    internal static bool MustCopyUtf8Buffer;

    /// <summary>
    ///     Gets the underlying <see cref="JsonSerializerOptions"/>.
    /// </summary>
    internal JsonSerializerOptions UnderlyingOptions { get; }

    private JsonSerializerOptions? _indentedOptions;

    public DefaultJsonSerializer()
    {
        UnderlyingOptions = new JsonSerializerOptions
        {
            NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
            IncludeFields = true,
            IgnoreReadOnlyFields = true,
            IgnoreReadOnlyProperties = true,
            RespectNullableAnnotations = true,
            NewLine = "\n",
            UnknownTypeHandling = JsonUnknownTypeHandling.JsonNode,
            TypeInfoResolver = new JsonTypeInfoResolver(),
            Converters =
            {
                new EnumConverter(),
                new JsonNodeConverter(),
                new NullableConverter(),
                new OptionalConverter(),
                new StringConverter(),
                new SnowflakeConverter(),
                new StreamConverter(),
                new ComponentConverter(),
                new ModalComponentConverter(),
                new UnfurledMediaItemConverter(),
                new InteractionConverter(),
                new MessageInteractionMetadataConverter()
            }
        };

        // byte[] converter to override the default base64 string behavior
        UnderlyingOptions.Converters.Add(JsonMetadataServices.CreateArrayInfo<byte>(UnderlyingOptions, new()).Converter);

        UnderlyingOptions.MakeReadOnly();

        foreach (var converter in UnderlyingOptions.Converters)
        {
            if (converter is not IPolymorphicJsonConverter polymorphicConverter)
            {
                continue;
            }

            const int ObjectConverterStrategy = 0x1;
            converter.SetConverterStrategy(ObjectConverterStrategy);
            polymorphicConverter.SetBaseOptions(UnderlyingOptions);
        }
    }

    internal static JsonSerializerOptions GetIndentedOptions(JsonSerializerOptions options)
    {
        return _indentedOptionsCache.GetValue(options, static baseOptions =>
        {
            var indented = new JsonSerializerOptions(baseOptions)
            {
                WriteIndented = true
            };
            indented.MakeReadOnly();
            return indented;
        });
    }

    internal static TValue? DeserializeSpan<TValue>(ReadOnlyMemory<byte> utf8Buffer, bool mustCopy, JsonSerializerOptions options)
    {
        var span = utf8Buffer.Span;
        if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
        {
            utf8Buffer = utf8Buffer.Slice(3);
            span = utf8Buffer.Span;
        }

        var prevBuffer = CurrentUtf8Buffer;
        var prevMustCopy = MustCopyUtf8Buffer;
        CurrentUtf8Buffer = utf8Buffer;
        MustCopyUtf8Buffer = mustCopy;
        try
        {
            return JsonSerializer.Deserialize<TValue>(span, options);
        }
        finally
        {
            CurrentUtf8Buffer = prevBuffer;
            MustCopyUtf8Buffer = prevMustCopy;
        }
    }

    /// <inheritdoc/>
    public TValue? Deserialize<TValue>(Stream stream)
    {
        try
        {
            if (stream is MemoryStream memoryStream && memoryStream.TryGetBuffer(out var segment))
            {
                var position = (int) memoryStream.Position;
                var length = (int) memoryStream.Length - position;
                var memory = segment.AsMemory(position, length);
                var result = DeserializeSpan<TValue>(memory, mustCopy: true, UnderlyingOptions);
                memoryStream.Position = memoryStream.Length;
                return result;
            }

            var prevBuffer = CurrentUtf8Buffer;
            var prevMustCopy = MustCopyUtf8Buffer;
            CurrentUtf8Buffer = default;
            MustCopyUtf8Buffer = true;
            try
            {
                return JsonSerializer.Deserialize<TValue>(stream, UnderlyingOptions);
            }
            finally
            {
                CurrentUtf8Buffer = prevBuffer;
                MustCopyUtf8Buffer = prevMustCopy;
            }
        }
        catch (JsonException ex)
        {
            ThrowSerializationException(isDeserialize: true, typeof(TValue), ex);
            return default;
        }
    }

    /// <inheritdoc/>
    public void Serialize(Stream stream, object obj, JsonSerializationOptions? options = null)
    {
        try
        {
            var serializerOptions = UnderlyingOptions;
            if (options != null && options.Formatting == JsonFormatting.Indented)
            {
                serializerOptions = _indentedOptions ??= GetIndentedOptions(UnderlyingOptions);
            }

            JsonSerializer.Serialize(stream, obj, obj.GetType(), serializerOptions);
        }
        catch (JsonException ex)
        {
            ThrowSerializationException(isDeserialize: false, obj.GetType(), ex);
        }
    }

    [ThreadStatic]
    private static ArrayBufferWriter<byte>? _serializeBuffer;

    [ThreadStatic]
    private static Utf8JsonWriter? _serializeWriter;

    [ThreadStatic]
    private static bool _serializeWriterInUse;

    internal Memory<byte> SerializeToMemory(object obj, JsonSerializationOptions? options = null)
    {
        try
        {
            var serializerOptions = UnderlyingOptions;
            var indented = options != null && options.Formatting == JsonFormatting.Indented;
            if (indented)
            {
                serializerOptions = _indentedOptions ??= GetIndentedOptions(UnderlyingOptions);
            }

            if (!indented && !_serializeWriterInUse)
            {
                var buffer = _serializeBuffer ??= new ArrayBufferWriter<byte>(512);
                var writer = _serializeWriter ??= new Utf8JsonWriter(buffer, new JsonWriterOptions { SkipValidation = true });
                _serializeWriterInUse = true;
                try
                {
                    buffer.ResetWrittenCount();
                    writer.Reset(buffer);
                    JsonSerializer.Serialize(writer, obj, obj.GetType(), serializerOptions);
                    writer.Flush();
                    var result = buffer.WrittenSpan.ToArray();
                    if (buffer.Capacity > 65536)
                    {
                        _serializeBuffer = null;
                        _serializeWriter = null;
                    }

                    return result;
                }
                finally
                {
                    _serializeWriterInUse = false;
                }
            }

            return JsonSerializer.SerializeToUtf8Bytes(obj, obj.GetType(), serializerOptions);
        }
        catch (JsonException ex)
        {
            ThrowSerializationException(isDeserialize: false, obj.GetType(), ex);
            return default;
        }
    }

    /// <inheritdoc/>
    [return: NotNullIfNotNull(nameof(obj))]
    public IJsonNode? GetJsonNode(object? obj)
    {
        return DefaultJsonNode.Create(obj, UnderlyingOptions);
    }

    internal static void ThrowSerializationException(bool isDeserialize, Type type, Exception exception)
    {
        throw new JsonSerializationException(isDeserialize, type, exception);
    }
}
