using System;
using System.ComponentModel;
using System.IO;
using Disqord.Serialization.Json.Default;

namespace Disqord.Serialization.Json;

[EditorBrowsable(EditorBrowsableState.Never)]
public static class JsonSerializerExtensions
{
    /// <summary>
    ///     Serializes the specified object to UTF-8 JSON.
    /// </summary>
    /// <param name="serializer"> The JSON serializer. </param>
    /// <param name="obj"> The object to serialize. </param>
    /// <param name="options"> The serializer options. </param>
    /// <returns>
    ///     The serialized object.
    /// </returns>
    public static Memory<byte> Serialize(this IJsonSerializer serializer, object obj, JsonSerializationOptions? options = null)
    {
        if (serializer is DefaultJsonSerializer defaultSerializer)
        {
            return defaultSerializer.SerializeToMemory(obj, options);
        }

        using (var memoryStream = new MemoryStream(256))
        {
            serializer.Serialize(memoryStream, obj, options);
            memoryStream.TryGetBuffer(out var buffer);
            return buffer;
        }
    }
}
