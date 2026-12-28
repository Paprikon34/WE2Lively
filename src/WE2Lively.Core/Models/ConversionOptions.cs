namespace WE2Lively.Core.Models;

/// <summary>
/// Configuration for converting a Wallpaper Engine package into a Lively Wallpaper archive.
/// </summary>
public sealed class ConversionOptions
{
    /// <summary>
    /// Path to a Wallpaper Engine <c>.zip</c> archive, <c>project.json</c> file, or extracted wallpaper directory.
    /// </summary>
    public required string InputPath { get; init; }

    /// <summary>
    /// Destination path for the generated Lively <c>.zip</c> package.
    /// If null/empty, defaults beside the input or in a <c>Converted</c> subfolder.
    /// </summary>
    public string? OutputZipPath { get; init; }

    /// <summary>
    /// Optional local audio file (<c>.mp3</c>, <c>.ogg</c>, <c>.wav</c>) or showcase video (<c>.webm</c>, <c>.mp4</c>)
    /// to attach as looping soundtrack for Web/Scene wallpapers.
    /// </summary>
    public string? ExtraAudioOrVideoPath { get; init; }

    /// <summary>
    /// Default volume (0–100) for attached or embedded audio in generated <c>LivelyProperties.json</c>.
    /// </summary>
    public int DefaultVolumePercent { get; init; } = 35;

    /// <summary>
    /// Whether attached showcase audio is enabled by default.
    /// </summary>
    public bool AutoPlaySound { get; init; } = true;

    /// <summary>
    /// Whether to install/update directly into Lively Wallpaper's local Library directory (if present).
    /// </summary>
    public bool InstallIntoLively { get; init; }

    /// <summary>
    /// Optional custom Lively Library root (defaults to <c>%LOCALAPPDATA%\Lively Wallpaper\Library</c>).
    /// </summary>
    public string? LivelyLibraryOverride { get; init; }
}
