using System;
using System.Text.Json;
using Disqord.Models;
using Qommon;

namespace Disqord.Serialization.Json.Default;

internal sealed class ComponentConverter : PolymorphicJsonConverter<BaseComponentJsonModel>
{
    public override BaseComponentJsonModel? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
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
            ComponentType.Row or ComponentType.Button or ComponentType.StringSelection or ComponentType.TextInput
                or ComponentType.UserSelection or ComponentType.RoleSelection
                or ComponentType.MentionableSelection or ComponentType.ChannelSelection
                => JsonSerializer.Deserialize<ComponentJsonModel>(ref reader, options),
            ComponentType.Section => JsonSerializer.Deserialize<SectionComponentJsonModel>(ref reader, options),
            ComponentType.TextDisplay => JsonSerializer.Deserialize<TextDisplayComponentJsonModel>(ref reader, options),
            ComponentType.Thumbnail => JsonSerializer.Deserialize<ThumbnailComponentJsonModel>(ref reader, options),
            ComponentType.MediaGallery => JsonSerializer.Deserialize<MediaGalleryComponentJsonModel>(ref reader, options),
            ComponentType.File => JsonSerializer.Deserialize<FileComponentJsonModel>(ref reader, options),
            ComponentType.Separator => JsonSerializer.Deserialize<SeparatorComponentJsonModel>(ref reader, options),
            ComponentType.Container => JsonSerializer.Deserialize<ContainerComponentJsonModel>(ref reader, options),
            ComponentType.Label => JsonSerializer.Deserialize<LabelComponentJsonModel>(ref reader, options),
            ComponentType.FileUpload => JsonSerializer.Deserialize<FileUploadComponentJsonModel>(ref reader, options),
            ComponentType.RadioGroup => JsonSerializer.Deserialize<RadioGroupComponentJsonModel>(ref reader, options),
            ComponentType.CheckboxGroup => JsonSerializer.Deserialize<CheckboxGroupComponentJsonModel>(ref reader, options),
            ComponentType.Checkbox => JsonSerializer.Deserialize<CheckboxComponentJsonModel>(ref reader, options),
            ComponentType.Collapsible => JsonSerializer.Deserialize<CollapsibleComponentJsonModel>(ref reader, options),
            ComponentType.OverflowMenu => JsonSerializer.Deserialize<OverflowMenuComponentJsonModel>(ref reader, options),
            ComponentType.MenuActionItem => JsonSerializer.Deserialize<MenuActionItemComponentJsonModel>(ref reader, options),
            ComponentType.ColorPicker => JsonSerializer.Deserialize<ColorPickerComponentJsonModel>(ref reader, options),
            _ => JsonSerializer.Deserialize<BaseComponentJsonModel>(ref reader, OptionsWithoutSelf)
        };
    }

    public override void Write(Utf8JsonWriter writer, BaseComponentJsonModel value, JsonSerializerOptions options)
    {
        WritePolymorphic(writer, value, options);
    }
}
