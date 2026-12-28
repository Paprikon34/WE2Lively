using System.IO.Compression;
using WE2Lively.Core.Models;
using WE2Lively.Core.Pkg;

namespace WE2Lively.Core.Converters;

/// <summary>
/// High-level entry point for inspecting and converting Wallpaper Engine archives/folders to Lively Wallpaper packages.
/// </summary>
public static class WallpaperConverter
{
    public static InspectionSummary Inspect(string inputPath)
    {
        using var sourceScope = OpenSourceDirectory(inputPath);
        string projectJsonPath = FindProjectJson(sourceScope.DirectoryPath);
        var project = WeProject.Parse(File.ReadAllText(projectJsonPath));

        string? pkgPath = Directory.GetFiles(sourceScope.DirectoryPath, "*.pkg", SearchOption.TopDirectoryOnly).FirstOrDefault();
        int pkgCount = 0;
        var audioFiles = new List<string>();
        var hints = new List<string>();

        if (pkgPath is not null)
        {
            var entries = PkgReader.ReadFile(pkgPath);
            pkgCount = entries.Count;
            foreach (var e in entries)
            {
                string ext = Path.GetExtension(e.Path).ToLowerInvariant();
                if (ext is ".mp3" or ".wav" or ".ogg" or ".m4a" or ".flac")
                    audioFiles.Add(e.Path);
            }
        }

        foreach (string f in Directory.GetFiles(sourceScope.DirectoryPath, "*", SearchOption.AllDirectories))
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is ".mp3" or ".wav" or ".ogg" or ".m4a" or ".flac")
                audioFiles.Add(Path.GetRelativePath(sourceScope.DirectoryPath, f).Replace('\\', '/'));
        }

        if (project.Type == WeWallpaperType.Scene)
            hints.Add("Scene (.pkg) conversion extracts textures, masks, fonts, core effects, particles, and clock/date layers; proprietary custom shaders or 3D skeletal rigs are best-effort.");
        else if (project.Type == WeWallpaperType.Application)
            hints.Add("Wallpaper Engine 'application' (.exe) wallpapers cannot be sandboxed into a Lively web/video archive; use Lively's App wallpaper import directly on Windows.");

        return new InspectionSummary
        {
            Project = project,
            HasScenePkg = pkgPath is not null,
            PkgEntryCount = pkgCount,
            EmbeddedAudioFiles = audioFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            UnsupportedHints = hints
        };
    }

    public static ConversionResult Convert(ConversionOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.InputPath))
            throw new ArgumentException("InputPath is required.", nameof(options));

        using var sourceScope = OpenSourceDirectory(options.InputPath);
        string projectJsonPath = FindProjectJson(sourceScope.DirectoryPath);
        var project = WeProject.Parse(File.ReadAllText(projectJsonPath));

        string stagingDir = Path.Combine(Path.GetTempPath(), "we2lively_out_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDir);

        var notes = new List<string>();
        var warnings = new List<string>();

        try
        {
            string? resolvedZip = options.OutputZipPath;
            if (string.IsNullOrWhiteSpace(resolvedZip) && !options.InstallIntoLively)
            {
                string safeTitle = SanitizeFileName(project.Title) + "_Lively.zip";
                string parent = Directory.Exists(options.InputPath)
                    ? options.InputPath
                    : Path.GetDirectoryName(Path.GetFullPath(options.InputPath))!;
                resolvedZip = Path.Combine(parent, safeTitle);
            }

            var effectiveOpts = new ConversionOptions
            {
                InputPath = options.InputPath,
                OutputZipPath = resolvedZip,
                ExtraAudioOrVideoPath = options.ExtraAudioOrVideoPath,
                DefaultVolumePercent = options.DefaultVolumePercent,
                AutoPlaySound = options.AutoPlaySound,
                InstallIntoLively = options.InstallIntoLively,
                LivelyLibraryOverride = options.LivelyLibraryOverride
            };

            return project.Type switch
            {
                WeWallpaperType.Video => VideoWallpaperBuilder.Build(sourceScope.DirectoryPath, project, effectiveOpts, stagingDir, notes, warnings),
                WeWallpaperType.Web => WebWallpaperBuilder.Build(sourceScope.DirectoryPath, project, effectiveOpts, stagingDir, notes, warnings),
                WeWallpaperType.Scene => SceneWallpaperBuilder.Build(sourceScope.DirectoryPath, project, effectiveOpts, stagingDir, notes, warnings),
                _ => new ConversionResult
                {
                    Success = false,
                    Title = project.Title,
                    SourceType = project.Type,
                    ErrorMessage = $"Unsupported Wallpaper Engine wallpaper type '{project.RawType}'."
                }
            };
        }
        finally
        {
            try { Directory.Delete(stagingDir, recursive: true); } catch { }
        }
    }

    private static string FindProjectJson(string dir)
    {
        string top = Path.Combine(dir, "project.json");
        if (File.Exists(top)) return top;

        string? nested = Directory.GetFiles(dir, "project.json", SearchOption.AllDirectories).FirstOrDefault();
        if (nested is not null) return nested;

        throw new FileNotFoundException("Could not find 'project.json' in the Wallpaper Engine input.");
    }

    private static TempDirScope OpenSourceDirectory(string inputPath)
    {
        if (Directory.Exists(inputPath))
            return new TempDirScope(inputPath, deleteOnDispose: false);

        if (File.Exists(inputPath) && Path.GetFileName(inputPath).Equals("project.json", StringComparison.OrdinalIgnoreCase))
            return new TempDirScope(Path.GetDirectoryName(Path.GetFullPath(inputPath))!, deleteOnDispose: false);

        if (File.Exists(inputPath) && Path.GetExtension(inputPath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "we2lively_in_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            ZipFile.ExtractToDirectory(inputPath, tempDir, overwriteFiles: true);
            string projectDir = Path.GetDirectoryName(FindProjectJson(tempDir))!;
            return new TempDirScope(projectDir, deleteOnDispose: true, rootToDelete: tempDir);
        }

        throw new FileNotFoundException($"Input '{inputPath}' is not an existing Wallpaper Engine .zip or folder.");
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "Converted_Wallpaper" : name.Trim();
    }

    private sealed class TempDirScope(string dir, bool deleteOnDispose, string? rootToDelete = null) : IDisposable
    {
        public string DirectoryPath { get; } = dir;
        public void Dispose()
        {
            if (!deleteOnDispose) return;
            try { Directory.Delete(rootToDelete ?? DirectoryPath, recursive: true); } catch { }
        }
    }
}
