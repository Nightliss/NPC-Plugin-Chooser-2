using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Mutagen.Bethesda.Plugins;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using NPC2.Core.Models;

namespace NPC2.Core.Services;

public class FormKeyTypeConverter : TypeConverter
{
    /// <summary>Newtonsoft reads FormKey dictionary keys of Settings.json through this converter; call once at startup.</summary>
    public static void Register() =>
        TypeDescriptor.AddAttributes(typeof(FormKey), new TypeConverterAttribute(typeof(FormKeyTypeConverter)));

    // The regex expects a string without the surrounding brackets, so you add them if needed.
    private static readonly Regex FormatRegex = new Regex(
        @"^(?<key>[0-9A-Fa-f]{6}):(?<filename>.+)\.(?<ext>esp|esm|esl)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Indicate we can convert from string.
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType)
    {
        return sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);
    }

    // Convert a string value to a FormKey.
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
    {
        if (value is string s)
        {
            // If the string is not surrounded by brackets, optionally normalize it.
            if (!s.StartsWith('[') && !s.EndsWith(']'))
            {
                s = $"[{s}]";
            }

            // Use a regex that expects the surrounding brackets.
            Match match = Regex.Match(s, @"^\[(?<key>[0-9A-Fa-f]{6}):(?<filename>.+)\.(?<ext>esp|esm|esl)\]$",
                                    RegexOptions.IgnoreCase | RegexOptions.Compiled);
            if (!match.Success)
            {
                throw new FormatException($"Input string '{s}' is not in the expected format '[xxxxxx:substring.ext]'.");
            }

            // Enforce the case conventions.
            string hexPart = match.Groups["key"].Value.ToUpperInvariant();
            string filename = match.Groups["filename"].Value;
            string ext = match.Groups["ext"].Value.ToLowerInvariant();

            // Rebuild the standardized key.
            string formattedKey = $"{hexPart}:{filename}.{ext}";

            // Create and return the FormKey instance using the factory method.
            return FormKey.Factory(formattedKey);
        }
        return base.ConvertFrom(context, culture, value);
    }
}

public class ModSettingConverter : JsonConverter
{
    public override bool CanConvert(Type objectType)
    {
        return objectType == typeof(ModSetting);
    }

    public override object ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
    {
        // Load the JSON for the ModSetting into a temporary object
        var jo = JObject.Load(reader);

        // Create the final ModSetting object that we will populate
        var modSetting = new ModSetting();

        // Use the default serializer to populate all matching properties automatically
        serializer.Populate(jo.CreateReader(), modSetting);

        // **Here's the migration logic**
        // Check if the old "MugShotFolderPath" property exists and is a string
        if (jo.TryGetValue("MugShotFolderPath", StringComparison.OrdinalIgnoreCase, out JToken? oldPathToken) && oldPathToken != null && oldPathToken.Type == JTokenType.String)
        {
            string? oldPath = oldPathToken.Value<string>();

            // If the new list is empty and the old path has a value,
            // create the list and add the old path to it.
            if ((modSetting.MugShotFolderPaths == null || modSetting.MugShotFolderPaths.Count == 0) && !string.IsNullOrEmpty(oldPath))
            {
                modSetting.MugShotFolderPaths = new List<string> { oldPath };
            }
        }

        foreach (string retired in new[] { "MugShotFolderPath", "MergeInLabelColor", "HandleInjectedRecordsLabelColor" })
        {
            modSetting.ExtensionData?.Remove(retired);
        }

        // Migrate MergeInLabelColor to HasAlteredMergeLogic
        // If the old color property exists and is not null, it implies the logic was altered.
        if (jo.TryGetValue("MergeInLabelColor", StringComparison.OrdinalIgnoreCase, out JToken? mergeColorToken) && mergeColorToken != null && mergeColorToken.Type != JTokenType.Null)
        {
            modSetting.HasAlteredMergeLogic = true;
        }

        // Migrate HandleInjectedRecordsLabelColor to HasAlteredHandleInjectedRecordsLogic
        if (jo.TryGetValue("HandleInjectedRecordsLabelColor", StringComparison.OrdinalIgnoreCase, out JToken? injectedColorToken) && injectedColorToken != null && injectedColorToken.Type != JTokenType.Null)
        {
            modSetting.HasAlteredHandleInjectedRecordsLogic = true;
        }

        return modSetting;
    }

    // We make this converter read-only.
    // When writing the JSON back to the file, we want the default serializer to handle it,
    // ensuring only the new "MugShotFolderPaths" property is saved.
    public override bool CanWrite => false;

    public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
    {
        throw new NotImplementedException("This converter is read-only and should not be used for writing JSON.");
    }
}

public class ColorJsonConverter : JsonConverter<RgbaColor>
{
    public override void WriteJson(JsonWriter writer, RgbaColor value, JsonSerializer serializer)
    {
        writer.WriteValue(value.ToString());
    }

    public override RgbaColor ReadJson(JsonReader reader, Type objectType, RgbaColor existingValue, bool hasExistingValue, JsonSerializer serializer)
    {
        string colorString = (string?)reader.Value ?? throw new JsonSerializationException("Color value is null.");
        return RgbaColor.Parse(colorString);
    }
}

/// <summary>
/// Custom converter to handle migration from old "Relative" enum value to new "Portrait" value.
/// </summary>
public class PortraitCameraModeConverter : StringEnumConverter
{
    public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.String)
        {
            string? enumText = reader.Value?.ToString();

            // Handle the migration from old enum name to new
            if (enumText == "Relative")
            {
                return PortraitCameraMode.Portrait;
            }
        }

        // For all other cases, use the default StringEnumConverter behavior
        return base.ReadJson(reader, objectType, existingValue, serializer);
    }
}

