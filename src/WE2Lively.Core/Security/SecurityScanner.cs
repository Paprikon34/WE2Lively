using System.IO.Compression;
using System.Text.RegularExpressions;
using WE2Lively.Core.Models;

namespace WE2Lively.Core.Security;

public enum SecuritySeverity
{
    Info,
    Warning,
    High
}

public sealed record SecurityFinding(
    SecuritySeverity Severity,
    string Category,
    string Message,
    string? FilePath = null);

public sealed class SecurityReport
{
    public IReadOnlyList<SecurityFinding> Findings { get; init; } = [];
    public IReadOnlyList<string> BlockedFiles { get; init; } = [];
    public bool HasHighRisk => Findings.Any(f => f.Severity == SecuritySeverity.High);
    public bool HasWarnings => Findings.Any(f => f.Severity >= SecuritySeverity.Warning);
}

/// <summary>
/// Scans Wallpaper Engine inputs for dangerous executables, path traversal, Unicode spoofing,
/// and suspicious web scripts before converting to a Lively Wallpaper package.
/// </summary>
public static partial class SecurityScanner
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".bat", ".cmd", ".ps1", ".psm1", ".psd1",
        ".vbs", ".vbe", ".jse", ".wsf", ".wsh", ".hta",
        ".msi", ".msp", ".scr", ".pif", ".com", ".cpl",
        ".lnk", ".reg", ".sys", ".drv", ".ocx", ".jar", ".pyw"
    };

    private static readonly HashSet<string> WebScriptExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".html", ".htm", ".js", ".mjs"
    };

    private static readonly string[] BenignsXmlNamespaces =
    [
        "http://www.w3.org/2000/svg",
        "http://www.w3.org/1999/xhtml",
        "http://www.w3.org/1999/xlink"
    ];

    public static bool IsDangerousFile(string path)
    {
        string name = Path.GetFileName(path);
        if (name.IndexOf('\u202E') >= 0) return true; // RTLO filename spoofing
        string ext = Path.GetExtension(name);
        return !string.IsNullOrEmpty(ext) && DangerousExtensions.Contains(ext);
    }

    public static void ValidateZipArchive(string zipPath)
    {
        using var arch = ZipFile.OpenRead(zipPath);
        string dummyRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "we2lively_zipcheck"));
        foreach (var entry in arch.Entries)
        {
            string normalized = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(normalized))
                throw new InvalidDataException($"Rejected unsafe rooted zip entry: '{entry.FullName}'.");

            string resolved = Path.GetFullPath(Path.Combine(dummyRoot, normalized));
            if (!resolved.StartsWith(dummyRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                !resolved.Equals(dummyRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Rejected path-traversal zip entry (Zip Slip): '{entry.FullName}'.");
            }
        }
    }

    public static SecurityReport ScanDirectory(string sourceDir, WeProject project)
    {
        var findings = new List<SecurityFinding>();
        var blocked = new List<string>();

        if (project.Type == WeWallpaperType.Application)
        {
            findings.Add(new SecurityFinding(
                SecuritySeverity.High,
                "ExecutableWallpaper",
                "Wallpaper Engine 'application' (.exe) wallpapers are blocked because they run arbitrary native executables."));
        }

        foreach (string file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
            if (IsDangerousFile(file))
            {
                blocked.Add(rel);
                findings.Add(new SecurityFinding(
                    SecuritySeverity.High,
                    "BlockedExecutable",
                    $"Detected dangerous executable/script file '{rel}'. Conversion is blocked so no Lively package will be created.",
                    rel));
                continue;
            }

            if (project.Type == WeWallpaperType.Web &&
                WebScriptExtensions.Contains(Path.GetExtension(file)))
            {
                ScanWebFile(file, rel, findings);
            }
        }

        return new SecurityReport
        {
            Findings = findings,
            BlockedFiles = blocked
        };
    }

    public static string BuildBlockedSummary(SecurityReport report)
    {
        if (report.BlockedFiles.Count > 0)
        {
            string sample = string.Join(", ", report.BlockedFiles.Take(4));
            string extra = report.BlockedFiles.Count > 4 ? $" (+{report.BlockedFiles.Count - 4} more)" : string.Empty;
            return $"{report.BlockedFiles.Count} unsafe file(s): {sample}{extra}";
        }

        var highFindings = report.Findings.Where(f => f.Severity == SecuritySeverity.High).ToList();
        return highFindings.Count > 0 ? highFindings[0].Category : "High-risk content";
    }

    public static string BuildBlockedUserAdvice(SecurityReport report)
    {
        var highItems = report.Findings
            .Where(f => f.Severity == SecuritySeverity.High)
            .Select(f => $"• {f.Message}")
            .Take(5)
            .ToList();

        string detectedBlock = highItems.Count > 0
            ? $"Detected threats:{Environment.NewLine}{string.Join(Environment.NewLine, highItems)}{Environment.NewLine}{Environment.NewLine}"
            : string.Empty;

        return
            $"WE2Lively blocked conversion — NO Lively wallpaper package was created.{Environment.NewLine}{Environment.NewLine}" +
            detectedBlock +
            $"What you should do:{Environment.NewLine}" +
            $"1. Do NOT run, double-click, or manually extract any executable or script from this package.{Environment.NewLine}" +
            $"2. Delete this .zip / folder immediately and run a scan in Windows Security (Microsoft Defender).{Environment.NewLine}" +
            $"3. Download the wallpaper again only from a trusted creator or official source.";
    }

    public static string BuildZipArchiveBlockedAdvice(string errorMessage) =>
        $"WE2Lively rejected this archive before extracting it — NO files were unpacked and NO Lively package was created.{Environment.NewLine}{Environment.NewLine}" +
        $"Reason: {errorMessage}{Environment.NewLine}{Environment.NewLine}" +
        $"What you should do:{Environment.NewLine}" +
        $"1. Do NOT extract this .zip with Windows Explorer, 7-Zip, or WinRAR (path-traversal entries can write outside the target folder).{Environment.NewLine}" +
        $"2. Delete the .zip file immediately and run a scan with Windows Security (Microsoft Defender).{Environment.NewLine}" +
        $"3. Only obtain wallpaper packages from trusted sources.";

    private static void ScanWebFile(string fullPath, string relPath, List<SecurityFinding> findings)
    {
        var info = new FileInfo(fullPath);
        if (info.Length > 2 * 1024 * 1024) return; // Skip giant bundled libs

        string content = File.ReadAllText(fullPath);

        if (ShellOrActiveXRegex().IsMatch(content))
        {
            findings.Add(new SecurityFinding(
                SecuritySeverity.High,
                "SuspiciousScript",
                $"Suspicious Windows/ActiveX execution pattern detected in '{relPath}'.",
                relPath));
        }

        if (ObfuscatedEvalRegex().IsMatch(content))
        {
            findings.Add(new SecurityFinding(
                SecuritySeverity.Warning,
                "DynamicCode",
                $"Dynamic code execution (eval / new Function) detected in '{relPath}'. Inspect before using if from an untrusted source.",
                relPath));
        }

        var urlMatches = ExternalUrlRegex().Matches(content);
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in urlMatches)
        {
            string url = m.Value;
            if (BenignsXmlNamespaces.Any(ns => url.StartsWith(ns, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
                hosts.Add(uri.Host);
        }

        if (hosts.Count > 0)
        {
            string sample = string.Join(", ", hosts.Take(4));
            string suffix = hosts.Count > 4 ? $" (+{hosts.Count - 4} more)" : string.Empty;
            findings.Add(new SecurityFinding(
                SecuritySeverity.Warning,
                "ExternalNetwork",
                $"Web wallpaper '{relPath}' references external host(s): {sample}{suffix}.",
                relPath));
        }
    }

    [GeneratedRegex(@"\b(ActiveXObject|WScript\.Shell|Shell\.Application|ms-msdt:)\b", RegexOptions.IgnoreCase, 250)]
    private static partial Regex ShellOrActiveXRegex();

    [GeneratedRegex(@"\b(eval\s*\(|new\s+Function\s*\()", RegexOptions.None, 250)]
    private static partial Regex ObfuscatedEvalRegex();

    [GeneratedRegex(@"https?://[^\s""'<>`)]+", RegexOptions.IgnoreCase, 250)]
    private static partial Regex ExternalUrlRegex();
}
