using WE2Lively.Core.Models;

namespace WE2Lively.Core.Converters;

/// <summary>
/// Converts Wallpaper Engine <c>type: "video"</c> wallpapers into Lively Video packages (<c>Type: 7</c>).
/// </summary>
public static class VideoWallpaperBuilder
{
    private static readonly string[] VideoExtensions = [".mp4", ".webm", ".mkv", ".mov", ".avi", ".wmv"];

    public static ConversionResult Build(
        string sourceDir,
        WeProject project,
        ConversionOptions options,
        string stagingDir,
        IList<string> notes,
        IList<string> warnings)
    {
        string? videoRel = !string.IsNullOrWhiteSpace(project.File)
            ? project.File.Replace('/', Path.DirectorySeparatorChar)
            : null;

        string? srcVideo = videoRel is not null ? Path.Combine(sourceDir, videoRel) : null;
        if (srcVideo is null || !File.Exists(srcVideo))
        {
            srcVideo = Directory.GetFiles(sourceDir, "*.*", SearchOption.AllDirectories)
                .FirstOrDefault(f => VideoExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase));
        }

        if (srcVideo is null || !File.Exists(srcVideo))
        {
            return new ConversionResult
            {
                Success = false,
                Title = project.Title,
                SourceType = WeWallpaperType.Video,
                ErrorMessage = $"No video file found inside Wallpaper Engine project (expected '{project.File}')."
            };
        }

        string fileName = Path.GetFileName(srcVideo);
        File.Copy(srcVideo, Path.Combine(stagingDir, fileName), overwrite: true);
        notes.Add($"Copied video file '{fileName}' directly (lossless).");

        LivelyPackageWriter.CopyPreviewAssets(sourceDir, project, stagingDir, notes);

        var livelyInfo = LivelyPackageWriter.CreateLivelyInfo(
            project,
            livelyType: 7,
            entryFile: fileName,
            arguments: null);
        LivelyPackageWriter.WriteJson(Path.Combine(stagingDir, "LivelyInfo.json"), livelyInfo);

        var (zipPath, installDir) = LivelyPackageWriter.FinalizeOutput(stagingDir, project.Title, options, notes);

        return new ConversionResult
        {
            Success = true,
            Title = project.Title,
            SourceType = WeWallpaperType.Video,
            LivelyType = 7,
            OutputZipPath = zipPath,
            InstalledDirectory = installDir,
            ExtractedAssetsCount = 1,
            MappedPropertiesCount = 0,
            HasAudioTrack = true,
            Warnings = warnings.ToArray(),
            Notes = notes.ToArray()
        };
    }
}
