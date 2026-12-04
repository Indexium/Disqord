using System;
using System.Text.Json;
using Disqord.Models;
using Qommon;

namespace Disqord.Serialization.Json.Default;

internal sealed class MessageInteractionMetadataConverter : PolymorphicJsonConverter<MessageInteractionMetadataJsonModel>
{
    public override MessageInteractionMetadataJsonModel? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            Throw.InvalidOperationException("Invalid interaction metadata node.");
        }

        if (!JsonUtilities.TryReadTopLevelInt32Property(ref reader, "type"u8, out var rawType))
        {
            Throw.InvalidOperationException("Missing interaction type.");
        }

        return (InteractionType) rawType switch
        {
            InteractionType.ApplicationCommand => JsonSerializer.Deserialize<MessageApplicationCommandInteractionMetadataJsonModel>(ref reader, options),
            InteractionType.MessageComponent => JsonSerializer.Deserialize<MessageComponentInteractionMetadataJsonModel>(ref reader, options),
            InteractionType.ModalSubmit => JsonSerializer.Deserialize<MessageModalSubmitInteractionMetadataJsonModel>(ref reader, options),
            _ => JsonSerializer.Deserialize<MessageInteractionMetadataJsonModel>(ref reader, OptionsWithoutSelf)
        };
    }

    public override void Write(Utf8JsonWriter writer, MessageInteractionMetadataJsonModel value, JsonSerializerOptions options)
    {
        WritePolymorphic(writer, value, options);
    }
}
