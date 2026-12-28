using WE2Lively.Core.Security;

namespace WE2Lively.Core.Models;

/// <summary>
/// Summary report produced after inspecting or converting a Wallpaper Engine wallpaper.
/// </summary>
public sealed class ConversionResult
{
    public bool Success { get; init; }
    public string Title { get; init; } = string.Empty;
    public WeWallpaperType SourceType { get; init; }
    public int LivelyType { get; init; }
    public string? OutputZipPath { get; init; }
    public string? InstalledDirectory { get; init; }
    public int ExtractedAssetsCount { get; init; }
    public int MappedPropertiesCount { get; init; }
    public bool HasAudioTrack { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<string> Notes { get; init; } = [];
    public SecurityReport Security { get; internal set; } = new();
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Lightweight inspection result returned before full conversion.
/// </summary>
public sealed class InspectionSummary
{
    public required WeProject Project { get; init; }
    public bool HasScenePkg { get; init; }
    public int PkgEntryCount { get; init; }
    public IReadOnlyList<string> EmbeddedAudioFiles { get; init; } = [];
    public IReadOnlyList<string> UnsupportedHints { get; init; } = [];
    public SecurityReport Security { get; init; } = new();
}
