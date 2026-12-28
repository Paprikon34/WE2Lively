using System.Text.RegularExpressions;
using WE2Lively.Core.Models;

namespace WE2Lively.Core.Converters;

/// <summary>
/// Converts Wallpaper Engine <c>type: "web"</c> wallpapers by copying web assets, mapping user properties,
/// and injecting <c>we-lively-shim.js</c> to bridge Wallpaper Engine APIs to Lively Wallpaper.
/// </summary>
public static class WebWallpaperBuilder
{
    public static ConversionResult Build(
        string sourceDir,
        WeProject project,
        ConversionOptions options,
        string stagingDir,
        IList<string> notes,
        IList<string> warnings)
    {
        int copied = CopyDirectoryExcludingMetadata(sourceDir, stagingDir);

        string entryRel = string.IsNullOrWhiteSpace(project.File) ? "index.html" : project.File;
        string entryFull = Path.Combine(stagingDir, entryRel.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(entryFull))
        {
            string? fallbackHtml = Directory.GetFiles(stagingDir, "*.html", SearchOption.TopDirectoryOnly).FirstOrDefault();
            if (fallbackHtml is null)
            {
                return new ConversionResult
                {
                    Success = false,
                    Title = project.Title,
                    SourceType = WeWallpaperType.Web,
                    ErrorMessage = $"Entry HTML file '{entryRel}' not found."
                };
            }
            entryFull = fallbackHtml;
            entryRel = Path.GetRelativePath(stagingDir, fallbackHtml).Replace('\\', '/');
        }

        string? attachedAudioRel = null;
        if (!string.IsNullOrWhiteSpace(options.ExtraAudioOrVideoPath))
        {
            attachedAudioRel = AudioExtractor.AttachAudio(
                options.ExtraAudioOrVideoPath,
                Path.Combine(stagingDir, "assets"),
                notes,
                warnings);
        }

        // Write compatibility shim
        string shimPath = Path.Combine(stagingDir, "we-lively-shim.js");
        TemplateLoader.CopyTo("we-lively-shim.js", shimPath);

        string html = File.ReadAllText(entryFull);
        string bgmGlobalScript = attachedAudioRel is not null
            ? $"<script>window.__WE2LIVELY_BGM__ = \"{attachedAudioRel}\";</script>\n"
            : string.Empty;
        string injection = $"{bgmGlobalScript}<script src=\"we-lively-shim.js\"></script>\n";

        if (html.Contains("</head>", StringComparison.OrdinalIgnoreCase))
        {
            html = Regex.Replace(html, "</head>", $"{injection}</head>", RegexOptions.IgnoreCase);
        }
        else
        {
            html = injection + html;
        }
        File.WriteAllText(entryFull, html);
        notes.Add($"Injected Wallpaper Engine -> Lively compatibility shim into '{entryRel}'.");

        var propsObj = LivelyPropertyMapper.Map(
            project,
            includeAudioControls: attachedAudioRel is not null,
            autoPlaySound: options.AutoPlaySound,
            defaultVolumePercent: options.DefaultVolumePercent,
            includeAudioSensitivity: false,
            useShimAudioKeys: true,
            warnings: warnings);

        if (propsObj.Count > 0)
        {
            LivelyPackageWriter.WriteJson(Path.Combine(stagingDir, "LivelyProperties.json"), propsObj);
        }

        LivelyPackageWriter.CopyPreviewAssets(sourceDir, project, stagingDir, notes);

        string args = project.SupportsAudioProcessing || attachedAudioRel is not null
            ? "--audio --pause-event true"
            : "--pause-event true";

        var livelyInfo = LivelyPackageWriter.CreateLivelyInfo(project, livelyType: 1, entryFile: entryRel, arguments: args);
        LivelyPackageWriter.WriteJson(Path.Combine(stagingDir, "LivelyInfo.json"), livelyInfo);

        var (zipPath, installDir) = LivelyPackageWriter.FinalizeOutput(stagingDir, project.Title, options, notes);

        return new ConversionResult
        {
            Success = true,
            Title = project.Title,
            SourceType = WeWallpaperType.Web,
            LivelyType = 1,
            OutputZipPath = zipPath,
            InstalledDirectory = installDir,
            ExtractedAssetsCount = copied,
            MappedPropertiesCount = propsObj.Count,
            HasAudioTrack = attachedAudioRel is not null,
            Warnings = warnings.ToArray(),
            Notes = notes.ToArray()
        };
    }

    private static int CopyDirectoryExcludingMetadata(string srcDir, string dstDir)
    {
        int count = 0;
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "project.json", "source.url", "EN.pdf", "RU.pdf" };
        foreach (string file in Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(srcDir, file);
            if (skip.Contains(rel) || WE2Lively.Core.Security.SecurityScanner.IsDangerousFile(file)) continue;
            string dst = Path.Combine(dstDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(file, dst, overwrite: true);
            count++;
        }
        return count;
    }
}
