using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Qommon;
using Qommon.Serialization;

namespace Disqord.Serialization.Json.Default;

internal class JsonTypeInfoResolver : DefaultJsonTypeInfoResolver
{
    public override JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
    {
        var jsonTypeInfo = base.GetTypeInfo(type, options);

        var jsonProperties = jsonTypeInfo.Properties;
        for (var i = jsonProperties.Count - 1; i >= 0; i--)
        {
            var jsonProperty = jsonProperties[i];
            if (jsonProperty.AttributeProvider is not FieldInfo fieldInfo)
            {
                jsonProperties.RemoveAt(i);
                continue;
            }

            if (fieldInfo.IsDefined(typeof(JsonIgnoreAttribute), inherit: true))
            {
                jsonProperties.RemoveAt(i);
                continue;
            }

            var jsonPropertyAttribute = fieldInfo.GetCustomAttribute<JsonPropertyAttribute>(inherit: true);
            if (jsonPropertyAttribute == null)
            {
                jsonProperties.RemoveAt(i);
                continue;
            }

            jsonProperty.Name = jsonPropertyAttribute.Name;

            if (typeof(IOptional).IsAssignableFrom(jsonProperty.PropertyType))
            {
                if (jsonProperty.PropertyType.GenericTypeArguments.Length == 0)
                {
                    Throw.InvalidOperationException($"JSON property type {jsonProperty.PropertyType} is not supported.");
                }

                jsonProperty.SetIgnoreCondition(JsonIgnoreCondition.WhenWritingDefault);
            }
            else if (jsonPropertyAttribute.NullValueHandling == NullValueHandling.Ignore)
            {
                jsonProperty.SetIgnoreCondition(JsonIgnoreCondition.WhenWritingNull);
            }
        }

        if (type.IsAssignableTo(typeof(JsonModel)))
        {
            var skippedProperties = GetSkippedProperties(type);
            if (skippedProperties != null)
            {
                for (var i = 0; i < skippedProperties.Length; i++)
                {
                    var skippedProperty = jsonTypeInfo.CreateJsonPropertyInfo(typeof(object), skippedProperties[i]);
                    skippedProperty.CustomConverter = JsonUtilities.SkipPropertyConverter.Instance;
                    skippedProperty.Get = static _ => null;
                    skippedProperty.Set = static (_, _) => { };
                    skippedProperty.ShouldSerialize = static (_, _) => false;
                    jsonProperties.Add(skippedProperty);
                }
            }

            var extensionData = jsonTypeInfo.CreateJsonPropertyInfo(typeof(Dictionary<string, JsonElement>), "InternalExtensionData");
            extensionData.IsExtensionData = true;

            extensionData.Set = (obj, value) =>
            {
                var model = Unsafe.As<JsonModel>(obj);
                model._extensionData = value;
                model._extensionDataOptions = options;
            };

            extensionData.Get = obj =>
            {
                var model = Unsafe.As<JsonModel>(obj);
                var data = model._extensionData;
                if (data == null)
                {
                    return null;
                }

                if (data is Dictionary<string, JsonElement> rawDict)
                {
                    return rawDict;
                }

                var modelExtensionData = (IDictionary<string, IJsonNode?>) data;
                if (modelExtensionData.Count == 0)
                {
                    return null;
                }

                var dict = new Dictionary<string, JsonElement>(modelExtensionData.Count);
                foreach (var property in modelExtensionData)
                {
                    dict[property.Key] = property.Value switch
                    {
                        null => JsonUtilities.NullElement,
                        DefaultJsonNode defaultNode when defaultNode.HasElement => defaultNode.Element,
                        DefaultJsonNode defaultNode => JsonSerializer.SerializeToElement(defaultNode.Node, options),
                        JsonModel modelValue => JsonSerializer.SerializeToElement(modelValue, modelValue.GetType(), options),
                        _ => property.Value.ToType<JsonElement>()
                    };
                }

                return dict;
            };

            jsonProperties.Add(extensionData);
        }

        return jsonTypeInfo;
    }

    private static string[]? GetSkippedProperties(Type type)
    {
        var attributes = type.GetCustomAttributes<JsonSkippedPropertiesAttribute>();
        List<string>? skipped = null;
        foreach (var attribute in attributes)
        {
            foreach (var property in attribute.Properties)
            {
                (skipped ??= new()).Add(property);
            }
        }

        return skipped?.ToArray();
    }
}
