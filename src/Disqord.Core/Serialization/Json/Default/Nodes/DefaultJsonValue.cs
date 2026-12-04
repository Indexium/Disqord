using System;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Disqord.Serialization.Json.Default;

/// <summary>
///     Represents a default JSON value node.
/// </summary>
[DebuggerDisplay($"{nameof(DebuggerDisplay)}")]
internal sealed class DefaultJsonValue : DefaultJsonNode, IJsonValue
{
    internal DefaultJsonValue(JsonValue value, JsonSerializerOptions options)
        : base(value, options)
    { }

    internal DefaultJsonValue(JsonElement element, JsonSerializerOptions options)
        : base(element, options)
    { }

    internal DefaultJsonValue(ReadOnlyMemory<byte> rawBytes, JsonSerializerOptions options)
        : base(rawBytes, options)
    { }

    private string DebuggerDisplay => ToJsonString(JsonFormatting.None);

    /// <inheritdoc/>
    public override string? ToString()
    {
        return ToJsonString(JsonFormatting.None);
    }
}
