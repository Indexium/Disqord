using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;

namespace Disqord.Serialization.Json.Default;

internal interface IPolymorphicJsonConverter
{
    void SetBaseOptions(JsonSerializerOptions options);
}

internal abstract class PolymorphicJsonConverter<T> : JsonConverter<T>, IPolymorphicJsonConverter
{
    private JsonSerializerOptions _baseOptions = null!;
    private JsonSerializerOptions? _optionsWithoutSelf;
    private readonly ConcurrentDictionary<Type, JsonTypeInfo> _writeTypeInfoCache = new();
    private JsonTypeInfo? _baseWriteTypeInfo;

    protected JsonSerializerOptions OptionsWithoutSelf => _optionsWithoutSelf ?? CreateOptionsWithoutSelf();

    private JsonSerializerOptions CreateOptionsWithoutSelf()
    {
        var optionsWithoutSelf = new JsonSerializerOptions(_baseOptions);
        var converterIndex = optionsWithoutSelf.Converters.IndexOf(this);
        Debug.Assert(converterIndex != -1);

        optionsWithoutSelf.Converters.RemoveAt(converterIndex);
        optionsWithoutSelf.MakeReadOnly();

        return Interlocked.CompareExchange(ref _optionsWithoutSelf, optionsWithoutSelf, null) ?? optionsWithoutSelf;
    }

    protected void WritePolymorphic(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        var runtimeType = value!.GetType();
        if (ReferenceEquals(options, _baseOptions))
        {
            var typeInfo = runtimeType == typeof(T)
                ? (_baseWriteTypeInfo ??= OptionsWithoutSelf.GetTypeInfo(typeof(T)))
                : _writeTypeInfoCache.GetOrAdd(runtimeType, static (t, o) => o.GetTypeInfo(t), _baseOptions);

            JsonSerializer.Serialize(writer, value, typeInfo);
            return;
        }

        var serializeOptions = runtimeType == typeof(T) ? OptionsWithoutSelf : options;
        JsonSerializer.Serialize(writer, value, runtimeType, serializeOptions);
    }

    void IPolymorphicJsonConverter.SetBaseOptions(JsonSerializerOptions options)
    {
        _baseOptions = options;
    }
}
