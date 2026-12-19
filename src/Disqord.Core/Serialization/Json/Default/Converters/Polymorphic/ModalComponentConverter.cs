using System;
using System.Text.Json;
using Disqord.Models;
using Qommon;

namespace Disqord.Serialization.Json.Default;

internal sealed class ModalComponentConverter : PolymorphicJsonConverter<ModalBaseComponentJsonModel>
{
    public override ModalBaseComponentJsonModel? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            Throw.InvalidOperationException("Invalid component node.");
        }

        if (!JsonUtilities.TryReadTopLevelInt32Property(ref reader, "type"u8, out var rawType))
        {
            Throw.InvalidOperationException("Missing component type.");
        }

        return (ComponentType) rawType switch
        {
            ComponentType.Row => JsonSerializer.Deserialize<ModalRowComponentJsonModel>(ref reader, options),
            ComponentType.StringSelection or (>= ComponentType.UserSelection and <= ComponentType.ChannelSelection)
                => JsonSerializer.Deserialize<ModalSelectionComponentJsonModel>(ref reader, options),
            ComponentType.TextInput => JsonSerializer.Deserialize<ModalTextInputComponentJsonModel>(ref reader, options),
            ComponentType.TextDisplay => JsonSerializer.Deserialize<ModalTextDisplayComponentJsonModel>(ref reader, options),
            ComponentType.Label => JsonSerializer.Deserialize<ModalLabelComponentJsonModel>(ref reader, options),
            ComponentType.FileUpload => JsonSerializer.Deserialize<ModalFileUploadComponentJsonModel>(ref reader, options),
            ComponentType.RadioGroup => JsonSerializer.Deserialize<ModalRadioGroupComponentJsonModel>(ref reader, options),
            ComponentType.CheckboxGroup => JsonSerializer.Deserialize<ModalCheckboxGroupComponentJsonModel>(ref reader, options),
            ComponentType.Checkbox => JsonSerializer.Deserialize<ModalCheckboxComponentJsonModel>(ref reader, options),
            ComponentType.ColorPicker => JsonSerializer.Deserialize<ModalColorPickerComponentJsonModel>(ref reader, options),
            _ => JsonSerializer.Deserialize<ModalBaseComponentJsonModel>(ref reader, OptionsWithoutSelf)
        };
    }

    public override void Write(Utf8JsonWriter writer, ModalBaseComponentJsonModel value, JsonSerializerOptions options)
    {
        WritePolymorphic(writer, value, options);
    }
}
