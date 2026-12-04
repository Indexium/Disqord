using System;
using System.Text.Json;
using Disqord.Models;
using Qommon;

namespace Disqord.Serialization.Json.Default;

internal sealed class InteractionConverter : PolymorphicJsonConverter<InteractionJsonModel>
{
    public override InteractionJsonModel Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            Throw.InvalidOperationException("Invalid interaction node.");
        }

        if (!JsonUtilities.TryReadInteractionHeader(ref reader, out var type, out var hasData, out var dataReader))
        {
            Throw.InvalidOperationException("Missing interaction type.");
        }

        var interaction = JsonSerializer.Deserialize<InteractionJsonModel>(ref reader, OptionsWithoutSelf);
        if (interaction == null)
        {
            Throw.InvalidOperationException("Failed to deserialize interaction.");
        }

        InteractionDataJsonModel? data = null;
        if (type != InteractionType.Ping)
        {
            if (!hasData)
            {
                Throw.InvalidOperationException("Missing interaction data.");
            }

            data = type switch
            {
                InteractionType.ApplicationCommand or InteractionType.ApplicationCommandAutoComplete
                    => JsonSerializer.Deserialize<ApplicationCommandInteractionDataJsonModel>(ref dataReader, options),
                InteractionType.MessageComponent
                    => JsonSerializer.Deserialize<MessageComponentInteractionDataJsonModel>(ref dataReader, options),
                InteractionType.ModalSubmit
                    => JsonSerializer.Deserialize<ModalSubmitInteractionDataJsonModel>(ref dataReader, options),
                _ => JsonSerializer.Deserialize<InteractionDataJsonModel>(ref dataReader, options)
            };
        }

        interaction.Data = Optional.FromNullable(data);
        return interaction;
    }

    public override void Write(Utf8JsonWriter writer, InteractionJsonModel value, JsonSerializerOptions options)
    {
        WritePolymorphic(writer, value, options);
    }
}
