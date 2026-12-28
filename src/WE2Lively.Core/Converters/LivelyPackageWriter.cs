using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using WE2Lively.Core.Models;

namespace WE2Lively.Core.Converters;

public static class TemplateLoader
{
    public static void CopyTo(string templateFileName, string destinationPath)
    {
        var asm = typeof(TemplateLoader).Assembly;
        string? resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("." + templateFileName, StringComparison.OrdinalIgnoreCase));

        if (resName is null)
            throw new FileNotFoundException($"Embedded template '{templateFileName}' was not found.");

        using Stream? src = asm.GetManifestResourceStream(resName);
        if (src is null)
            throw new FileNotFoundException($"Could not open resource stream '{resName}'.");

        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        using FileStream dst = File.Create(destinationPath);
        src.CopyTo(dst);
    }
}

/// <summary>
/// Writes <c>LivelyInfo.json</c>, preview/thumbnail assets, packages <c>.zip</c>, and optionally installs into Lively's Library.
/// </summary>
public static class LivelyPackageWriter
{
    private static readonly JsonSerializerOptions JsonPretty = new() { WriteIndented = true };

    public static JsonObject CreateLivelyInfo(WeProject project, int livelyType, string entryFile, string? arguments)
    {
        var tags = new JsonArray();
        foreach (string t in project.Tags)
        {
            tags.Add(t.ToLowerInvariant());
        }

        string? thumb = null;
        string? preview = null;
        if (!string.IsNullOrWhiteSpace(project.Preview))
        {
            string ext = Path.GetExtension(project.Preview).ToLowerInvariant();
            if (ext is ".gif") preview = "preview.gif";
            if (ext is ".jpg" or ".jpeg" or ".png") thumb = "thumbnail" + ext;
        }

        return new JsonObject
        {
            ["AppVersion"] = "2.2.1.0",
            ["Title"] = project.Title,
            ["Thumbnail"] = thumb ?? "thumbnail.png",
            ["Preview"] = preview,
            ["Desc"] = string.IsNullOrWhiteSpace(project.Description)
                ? "Converted from Wallpaper Engine by WE2Lively."
                : project.Description,
            ["Author"] = "Converted with WE2Lively",
            ["License"] = "",
            ["Contact"] = project.WorkshopUrl,
            ["Type"] = livelyType,
            ["FileName"] = entryFile,
            ["Arguments"] = arguments,
            ["IsAbsolutePath"] = false,
            ["Tags"] = tags
        };
    }

    public static void CopyPreviewAssets(string sourceDir, WeProject project, string stagingDir, IList<string> notes)
    {
        string? previewSrc = !string.IsNullOrWhiteSpace(project.Preview)
            ? Path.Combine(sourceDir, project.Preview.Replace('/', Path.DirectorySeparatorChar))
            : null;

        if (previewSrc is null || !File.Exists(previewSrc))
        {
            previewSrc = Directory.GetFiles(sourceDir, "preview.*", SearchOption.TopDirectoryOnly).FirstOrDefault();
        }

        if (previewSrc is not null && File.Exists(previewSrc))
        {
            string ext = Path.GetExtension(previewSrc).ToLowerInvariant();
            if (ext == ".gif")
            {
                File.Copy(previewSrc, Path.Combine(stagingDir, "preview.gif"), overwrite: true);
            }
            else if (ext is ".jpg" or ".jpeg" or ".png")
            {
                File.Copy(previewSrc, Path.Combine(stagingDir, "thumbnail" + ext), overwrite: true);
            }
            notes.Add($"Copied preview asset '{Path.GetFileName(previewSrc)}'.");
        }
    }

    public static void EnsureFallbackThumbnail(string stagingDir, string livelyInfoPath, IReadOnlyList<string> candidatePngs)
    {
        string infoText = File.ReadAllText(livelyInfoPath);
        var info = JsonNode.Parse(infoText)!.AsObject();
        string? thumbName = info["Thumbnail"]?.GetValue<string>();

        if (!string.IsNullOrWhiteSpace(thumbName) && File.Exists(Path.Combine(stagingDir, thumbName)))
            return;

        string? firstPng = candidatePngs.FirstOrDefault(File.Exists);
        if (firstPng is not null)
        {
            File.Copy(firstPng, Path.Combine(stagingDir, "thumbnail.png"), overwrite: true);
            info["Thumbnail"] = "thumbnail.png";
            WriteJson(livelyInfoPath, info);
        }
    }

    public static void WriteJson(string path, JsonNode node)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, node.ToJsonString(JsonPretty));
    }

    public static (string? ZipPath, string? InstalledDir) FinalizeOutput(
        string stagingDir,
        string title,
        ConversionOptions options,
        IList<string> notes)
    {
        string? zipPath = options.OutputZipPath;
        if (!string.IsNullOrWhiteSpace(zipPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath))!);
            if (File.Exists(zipPath)) File.Delete(zipPath);
            CreateCleanZip(stagingDir, zipPath);
            notes.Add($"Packaged Lively archive: {zipPath}");
        }

        string? installedDir = null;
        if (options.InstallIntoLively)
        {
            installedDir = InstallOrUpdateInLively(stagingDir, title, options.LivelyLibraryOverride, notes);
        }

        return (zipPath, installedDir);
    }

    public static void CreateCleanZip(string sourceDir, string zipPath)
    {
        using var fs = File.Create(zipPath);
        using var arch = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (string file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
            arch.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
        }
    }

    private static string InstallOrUpdateInLively(
        string stagingDir,
        string title,
        string? libraryOverride,
        IList<string> notes)
    {
        string libRoot = !string.IsNullOrWhiteSpace(libraryOverride)
            ? libraryOverride
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Lively Wallpaper",
                "Library");

        string wallpapersRoot = Path.Combine(libRoot, "wallpapers");
        Directory.CreateDirectory(wallpapersRoot);

        // Look for an existing wallpaper folder with the same Title so we update in-place
        string? targetDir = null;
        foreach (string dir in Directory.GetDirectories(wallpapersRoot))
        {
            string infoFile = Path.Combine(dir, "LivelyInfo.json");
            if (!File.Exists(infoFile)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(infoFile));
                if (doc.RootElement.TryGetProperty("Title", out var tEl) &&
                    string.Equals(tEl.GetString(), title, StringComparison.OrdinalIgnoreCase))
                {
                    targetDir = dir;
                    break;
                }
            }
            catch { }
        }

        if (targetDir is null)
        {
            string folderId = $"{Guid.NewGuid().ToString("N")[..8]}.w2l";
            targetDir = Path.Combine(wallpapersRoot, folderId);
        }

        Directory.CreateDirectory(targetDir);
        foreach (string file in Directory.GetFiles(stagingDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(stagingDir, file);
            string dst = Path.Combine(targetDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(file, dst, overwrite: true);
        }

        // Sync SaveData LivelyProperties.json if present for display 1
        string propSrc = Path.Combine(stagingDir, "LivelyProperties.json");
        if (File.Exists(propSrc))
        {
            string wpId = Path.GetFileName(targetDir);
            string saveDataWpDir = Path.Combine(libRoot, "SaveData", "wpdata", wpId);
            if (Directory.Exists(saveDataWpDir))
            {
                foreach (string dispDir in Directory.GetDirectories(saveDataWpDir))
                {
                    File.Copy(propSrc, Path.Combine(dispDir, "LivelyProperties.json"), overwrite: true);
                }
            }
        }

        notes.Add($"Installed/updated inside Lively Library: {targetDir}");
        return targetDir;
    }
}
