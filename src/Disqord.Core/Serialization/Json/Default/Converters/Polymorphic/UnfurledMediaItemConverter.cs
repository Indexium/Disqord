using System;
using System.Text.Json;
using Disqord.Models;
using Qommon;

namespace Disqord.Serialization.Json.Default;

internal sealed class UnfurledMediaItemConverter : PolymorphicJsonConverter<UnfurledMediaItemJsonModel>
{
    public override UnfurledMediaItemJsonModel? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            Throw.InvalidOperationException("Invalid unfurled media item node.");
        }

        return JsonUtilities.HasTopLevelProperty(ref reader, "loading_state"u8)
            ? JsonSerializer.Deserialize<ResolvedUnfurledMediaItemJsonModel>(ref reader, options)
            : JsonSerializer.Deserialize<UnfurledMediaItemJsonModel>(ref reader, OptionsWithoutSelf);
    }

    public override void Write(Utf8JsonWriter writer, UnfurledMediaItemJsonModel value, JsonSerializerOptions options)
    {
        WritePolymorphic(writer, value, options);
    }
}
