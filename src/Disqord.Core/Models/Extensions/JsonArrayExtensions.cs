using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Disqord.Serialization.Json;
using Disqord.Serialization.Json.Default;
using Microsoft.Extensions.Logging;

namespace Disqord.Models;

internal static class JsonArrayExtensions
{
    public static IEnumerable<TJsonModel> SafelyDeserializeItems<TJsonModel>(this IJsonArray jsonArray, ILogger logger, [CallerArgumentExpression(nameof(jsonArray))] string? caller = null)
        where TJsonModel : JsonModel
    {
        if (jsonArray is DefaultJsonArray defaultJsonArray)
        {
            if (defaultJsonArray.HasRawBytes)
            {
                return DeserializeRawArray<TJsonModel>(defaultJsonArray.RawBytes, defaultJsonArray.Options, logger, caller);
            }

            if (defaultJsonArray.HasElement)
            {
                return DeserializeElementArray<TJsonModel>(defaultJsonArray.Element, defaultJsonArray.Options, logger, caller);
            }
        }

        return DeserializeGeneralArray<TJsonModel>(jsonArray, logger, caller);
    }

    private static IReadOnlyList<TJsonModel> DeserializeRawArray<TJsonModel>(ReadOnlyMemory<byte> rawBytes, JsonSerializerOptions options, ILogger logger, string? caller)
        where TJsonModel : JsonModel
    {
        var span = rawBytes.Span;
        if (span.Length <= 2)
        {
            return Array.Empty<TJsonModel>();
        }

        var prevBuffer = DefaultJsonSerializer.CurrentUtf8Buffer;
        var prevMustCopy = DefaultJsonSerializer.MustCopyUtf8Buffer;
        DefaultJsonSerializer.CurrentUtf8Buffer = rawBytes;
        DefaultJsonSerializer.MustCopyUtf8Buffer = false;
        try
        {
            // Fast path: deserialize the entire array in a single STJ call.
            // Falls back to per-item deserialization only if an element is malformed.
            try
            {
                var arrayTypeInfo = (JsonTypeInfo<TJsonModel[]>) options.GetTypeInfo(typeof(TJsonModel[]));
                var array = JsonSerializer.Deserialize(span, arrayTypeInfo);
                if (array == null || array.Length == 0)
                {
                    return Array.Empty<TJsonModel>();
                }

                // Filter out any null elements without allocating in the common non-null case.
                for (var i = 0; i < array.Length; i++)
                {
                    if (array[i] == null)
                    {
                        var filtered = new List<TJsonModel>(array.Length - 1);
                        for (var j = 0; j < array.Length; j++)
                        {
                            if (array[j] != null)
                                filtered.Add(array[j]);
                        }

                        return filtered;
                    }
                }

                return array;
            }
            catch
            {
                // Fall through to safe per-item deserialization below.
            }

            var typeInfo = (JsonTypeInfo<TJsonModel>) options.GetTypeInfo(typeof(TJsonModel));
            var reader = new Utf8JsonReader(span);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
            {
                return Array.Empty<TJsonModel>();
            }

            List<TJsonModel>? results = null;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                var itemStart = reader;
                try
                {
                    var model = JsonSerializer.Deserialize(ref reader, typeInfo);
                    if (model != null)
                    {
                        (results ??= new List<TJsonModel>()).Add(model);
                    }
                }
                catch (Exception ex)
                {
                    if (Library.Debug.LogSafeDeserializationExceptions)
                    {
                        logger.LogWarning(ex, "Failed to deserialize {Caller}.", caller);
                    }

                    reader = itemStart;
                    if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                    {
                        if (!reader.TrySkip())
                        {
                            break;
                        }
                    }
                }
            }

            return results ?? (IReadOnlyList<TJsonModel>) Array.Empty<TJsonModel>();
        }
        finally
        {
            DefaultJsonSerializer.CurrentUtf8Buffer = prevBuffer;
            DefaultJsonSerializer.MustCopyUtf8Buffer = prevMustCopy;
        }
    }

    private static IEnumerable<TJsonModel> DeserializeElementArray<TJsonModel>(JsonElement arrayElement, JsonSerializerOptions options, ILogger logger, string? caller)
        where TJsonModel : JsonModel
    {
        var typeInfo = (JsonTypeInfo<TJsonModel>) options.GetTypeInfo(typeof(TJsonModel));
        foreach (var element in arrayElement.EnumerateArray())
        {
            TJsonModel? model = null;
            try
            {
                model = element.Deserialize(typeInfo);
            }
            catch (Exception ex)
            {
                if (Library.Debug.LogSafeDeserializationExceptions)
                {
                    logger.LogWarning(ex, "Failed to deserialize {Caller}.", caller);
                }
            }

            if (model == null)
            {
                continue;
            }

            yield return model;
        }
    }

    private static IEnumerable<TJsonModel> DeserializeGeneralArray<TJsonModel>(IJsonArray jsonArray, ILogger logger, string? caller)
        where TJsonModel : JsonModel
    {
        foreach (var item in jsonArray)
        {
            TJsonModel? model = null;
            try
            {
                model = item?.ToType<TJsonModel>();
            }
            catch (Exception ex)
            {
                if (Library.Debug.LogSafeDeserializationExceptions)
                {
                    logger.LogWarning(ex, "Failed to deserialize {Caller}.", caller);
                }
            }

            if (model == null)
            {
                continue;
            }

            yield return model;
        }
    }
}
