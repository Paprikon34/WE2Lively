using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using WE2Lively.Core.Models;

namespace WE2Lively.Core.Converters;

/// <summary>
/// Translates Wallpaper Engine <c>project.json</c> user properties into Lively's <c>LivelyProperties.json</c> format.
/// </summary>
public static class LivelyPropertyMapper
{
    public static JsonObject Map(
        WeProject project,
        bool includeAudioControls = false,
        bool autoPlaySound = true,
        int defaultVolumePercent = 35,
        bool includeAudioSensitivity = false,
        bool useShimAudioKeys = false,
        IList<string>? warnings = null)
    {
        var root = new JsonObject();

        if (includeAudioControls)
        {
            string playKey = useShimAudioKeys ? "__we2livelyPlaySound" : "playSound";
            string volKey = useShimAudioKeys ? "__we2livelySoundVolume" : "soundVolume";
            root[playKey] = new JsonObject
            {
                ["type"] = "checkbox",
                ["value"] = autoPlaySound,
                ["text"] = "Play Showcase Sound"
            };
            root[volKey] = new JsonObject
            {
                ["type"] = "slider",
                ["min"] = 0,
                ["max"] = 100,
                ["step"] = 1,
                ["value"] = Math.Clamp(defaultVolumePercent, 0, 100),
                ["text"] = "Sound Volume (%)"
            };
        }

        foreach (var prop in project.Properties.Values.OrderBy(p => p.Order))
        {
            // schemecolor in WE is usually UI scheme metadata, skip unless meaningful or map cleanly
            if (prop.Key.Equals("schemecolor", StringComparison.OrdinalIgnoreCase))
                continue;

            JsonObject? mapped = MapSingle(prop, warnings);
            if (mapped is not null)
            {
                root[prop.Key] = mapped;
            }
        }

        if (includeAudioSensitivity && !root.ContainsKey("audioSensitivity"))
        {
            root["audioSensitivity"] = new JsonObject
            {
                ["type"] = "slider",
                ["min"] = 20,
                ["max"] = 300,
                ["step"] = 5,
                ["value"] = 100,
                ["text"] = "Audio Sensitivity (%)"
            };
        }

        return root;
    }

    private static JsonObject? MapSingle(WePropertyDefinition prop, IList<string>? warnings)
    {
        string label = string.IsNullOrWhiteSpace(prop.Text) ? prop.Key : prop.Text;
        switch (prop.Type.ToLowerInvariant())
        {
            case "bool":
            {
                bool val = prop.RawValue is { ValueKind: JsonValueKind.True }
                    || (prop.RawValue is { ValueKind: JsonValueKind.String } s && bool.TryParse(s.GetString(), out bool b) && b);
                return new JsonObject
                {
                    ["type"] = "checkbox",
                    ["value"] = val,
                    ["text"] = label
                };
            }
            case "slider":
            {
                double val = prop.RawValue?.TryGetDouble(out var d) == true ? d : 0;
                double min = prop.Min ?? 0;
                double max = prop.Max ?? Math.Max(100, val);
                double step = prop.Step ?? (max - min <= 2 ? 0.05 : 1);
                return new JsonObject
                {
                    ["type"] = "slider",
                    ["min"] = min,
                    ["max"] = max,
                    ["step"] = step,
                    ["value"] = val,
                    ["text"] = label
                };
            }
            case "color":
            {
                string hex = ConvertWeColorToHex(prop.RawValue?.ToString());
                return new JsonObject
                {
                    ["type"] = "color",
                    ["value"] = hex,
                    ["text"] = label
                };
            }
            case "combo":
            {
                var items = new JsonArray();
                int selectedIdx = 0;
                string targetVal = prop.RawValue?.ToString() ?? string.Empty;
                for (int i = 0; i < prop.Options.Count; i++)
                {
                    items.Add(prop.Options[i].Label);
                    if (prop.Options[i].Value.Equals(targetVal, StringComparison.OrdinalIgnoreCase))
                        selectedIdx = i;
                }
                if (items.Count == 0) items.Add("Default");
                return new JsonObject
                {
                    ["type"] = "dropdown",
                    ["value"] = selectedIdx,
                    ["text"] = label,
                    ["items"] = items
                };
            }
            case "textinput":
            {
                return new JsonObject
                {
                    ["type"] = "textbox",
                    ["value"] = prop.RawValue?.ToString() ?? string.Empty,
                    ["text"] = label
                };
            }
            default:
                warnings?.Add($"Skipped unsupported Wallpaper Engine property '{prop.Key}' (type '{prop.Type}').");
                return null;
        }
    }

    public static string ConvertWeColorToHex(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "#3EF5F1";
        string trimmed = raw.Trim();
        if (trimmed.StartsWith('#') && (trimmed.Length == 7 || trimmed.Length == 4))
            return trimmed.ToUpperInvariant();

        string[] parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double r) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double g) &&
            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double b))
        {
            // WE stores normalized 0..1 floats (occasionally 0..255)
            double mul = (r <= 1.0 && g <= 1.0 && b <= 1.0) ? 255.0 : 1.0;
            int r8 = Math.Clamp((int)Math.Round(r * mul), 0, 255);
            int g8 = Math.Clamp((int)Math.Round(g * mul), 0, 255);
            int b8 = Math.Clamp((int)Math.Round(b * mul), 0, 255);
            return $"#{r8:X2}{g8:X2}{b8:X2}";
        }

        return "#3EF5F1";
    }
}
