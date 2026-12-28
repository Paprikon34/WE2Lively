using System.Text.Json;

namespace WE2Lively.Core.Models;

/// <summary>
/// Supported Wallpaper Engine project types.
/// </summary>
public enum WeWallpaperType
{
    Unknown,
    Video,
    Web,
    Scene,
    Application
}

/// <summary>
/// Represents a parsed Wallpaper Engine <c>project.json</c> descriptor.
/// </summary>
public sealed class WeProject
{
    public string Title { get; init; } = "Converted Wallpaper";
    public string Description { get; init; } = string.Empty;
    public string File { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
    public string RawType { get; init; } = string.Empty;
    public WeWallpaperType Type { get; init; }
    public string WorkshopId { get; init; } = string.Empty;
    public string WorkshopUrl { get; init; } = string.Empty;
    public bool SupportsAudioProcessing { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    public IReadOnlyDictionary<string, WePropertyDefinition> Properties { get; init; } =
        new Dictionary<string, WePropertyDefinition>(StringComparer.OrdinalIgnoreCase);

    public static WeProject Parse(string jsonText)
    {
        using var doc = JsonDocument.Parse(jsonText, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        var root = doc.RootElement;

        string rawType = GetString(root, "type");
        var type = rawType.ToLowerInvariant() switch
        {
            "video" => WeWallpaperType.Video,
            "web" => WeWallpaperType.Web,
            "scene" => WeWallpaperType.Scene,
            "application" => WeWallpaperType.Application,
            _ => WeWallpaperType.Unknown
        };

        var tags = new List<string>();
        if (root.TryGetProperty("tags", out var tagsEl) && tagsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in tagsEl.EnumerateArray())
            {
                if (t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
                    tags.Add(t.GetString()!);
            }
        }

        bool supportsAudio = false;
        var props = new Dictionary<string, WePropertyDefinition>(StringComparer.OrdinalIgnoreCase);

        if (root.TryGetProperty("general", out var genEl) && genEl.ValueKind == JsonValueKind.Object)
        {
            if (genEl.TryGetProperty("supportsaudioprocessing", out var audioEl) &&
                (audioEl.ValueKind == JsonValueKind.True || audioEl.ValueKind == JsonValueKind.False))
            {
                supportsAudio = audioEl.GetBoolean();
            }

            if (genEl.TryGetProperty("properties", out var propsEl) && propsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in propsEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        props[prop.Name] = WePropertyDefinition.Parse(prop.Name, prop.Value);
                    }
                }
            }
        }

        return new WeProject
        {
            Title = string.IsNullOrWhiteSpace(GetString(root, "title")) ? "Converted Wallpaper" : GetString(root, "title"),
            Description = GetString(root, "description"),
            File = GetString(root, "file"),
            Preview = GetString(root, "preview"),
            RawType = rawType,
            Type = type,
            WorkshopId = GetString(root, "workshopid"),
            WorkshopUrl = GetString(root, "workshopurl"),
            SupportsAudioProcessing = supportsAudio,
            Tags = tags,
            Properties = props
        };
    }

    private static string GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? string.Empty
            : string.Empty;
}

public sealed class WePropertyDefinition
{
    public string Key { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public JsonElement? RawValue { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public double? Step { get; init; }
    public int Order { get; init; }
    public IReadOnlyList<(string Label, string Value)> Options { get; init; } = [];

    public static WePropertyDefinition Parse(string key, JsonElement el)
    {
        var opts = new List<(string, string)>();
        if (el.TryGetProperty("options", out var optEl) && optEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in optEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    string lbl = item.TryGetProperty("label", out var l) ? l.ToString() : string.Empty;
                    string val = item.TryGetProperty("value", out var v) ? v.ToString() : lbl;
                    opts.Add((lbl, val));
                }
            }
        }

        return new WePropertyDefinition
        {
            Key = key,
            Type = el.TryGetProperty("type", out var t) ? t.GetString() ?? string.Empty : string.Empty,
            Text = el.TryGetProperty("text", out var txt) ? txt.GetString() ?? key : key,
            RawValue = el.TryGetProperty("value", out var valEl) ? valEl.Clone() : null,
            Min = el.TryGetProperty("min", out var minEl) && minEl.TryGetDouble(out var mn) ? mn : null,
            Max = el.TryGetProperty("max", out var maxEl) && maxEl.TryGetDouble(out var mx) ? mx : null,
            Step = el.TryGetProperty("step", out var stEl) && stEl.TryGetDouble(out var st) ? st : null,
            Order = el.TryGetProperty("order", out var oEl) && oEl.TryGetInt32(out var ord) ? ord : 0,
            Options = opts
        };
    }
}
