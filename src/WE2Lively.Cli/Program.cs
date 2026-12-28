using WE2Lively.Core.Converters;
using WE2Lively.Core.Models;
using WE2Lively.Core.Security;

namespace WE2Lively.Cli;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            PrintUsage();
            return 0;
        }

        if (args[0] is "-v" or "--version")
        {
            Console.WriteLine("WE2Lively.Cli 1.1.0");
            return 0;
        }

        string cmd = args[0].ToLowerInvariant();
        if (cmd == "inspect" && args.Length >= 2)
        {
            return RunInspect(args[1]);
        }

        if (cmd == "convert" && args.Length >= 2)
        {
            return RunConvert(args[1..]);
        }

        // Allow shorthand: we2lively <inputPath> [options...]
        if (!cmd.StartsWith('-'))
        {
            return RunConvert(args);
        }

        PrintUsage();
        return 1;
    }

    private static int RunInspect(string inputPath)
    {
        try
        {
            var info = WallpaperConverter.Inspect(inputPath);
            Console.WriteLine($"Title:         {info.Project.Title}");
            Console.WriteLine($"Type:          {info.Project.Type} ({info.Project.RawType})");
            Console.WriteLine($"Entry File:    {info.Project.File}");
            Console.WriteLine($"Audio React:   {info.Project.SupportsAudioProcessing}");
            Console.WriteLine($"Properties:    {info.Project.Properties.Count}");
            Console.WriteLine($"Has PKG:       {info.HasScenePkg} ({info.PkgEntryCount} entries)");
            Console.WriteLine($"Audio Files:   {(info.EmbeddedAudioFiles.Count == 0 ? "none" : string.Join(", ", info.EmbeddedAudioFiles))}");
            string secStatus = info.Security.HasHighRisk
                ? "HIGH RISK (dangerous files detected)"
                : info.Security.HasWarnings
                    ? $"Warnings ({info.Security.Findings.Count})"
                    : info.Security.Findings.Count > 0
                        ? $"Notice ({info.Security.Findings.Count})"
                        : "Clean";
            Console.WriteLine($"Security:      {secStatus}");
            foreach (var f in info.Security.Findings)
            {
                Console.WriteLine($"  [SEC][{f.Severity}] {f.Message}");
            }
            if (info.Security.HasHighRisk)
            {
                Console.WriteLine();
                Console.WriteLine(SecurityScanner.BuildBlockedUserAdvice(info.Security));
            }
            foreach (string hint in info.UnsupportedHints)
            {
                Console.WriteLine($"Note:          {hint}");
            }
            return 0;
        }
        catch (InvalidDataException ex)
        {
            Console.Error.WriteLine($"Inspect failed: {ex.Message}");
            Console.Error.WriteLine();
            Console.Error.WriteLine(SecurityScanner.BuildZipArchiveBlockedAdvice(ex.Message));
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Inspect failed: {ex.Message}");
            return 2;
        }
    }

    private static int RunConvert(string[] args)
    {
        string inputPath = args[0];
        string? outputZip = null;
        string? audioPath = null;
        int volume = 35;
        bool autoPlay = true;
        bool installLively = false;

        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o" or "--output" when i + 1 < args.Length:
                    outputZip = args[++i];
                    break;
                case "-a" or "--audio" when i + 1 < args.Length:
                    audioPath = args[++i];
                    break;
                case "--volume" when i + 1 < args.Length && int.TryParse(args[++i], out int v):
                    volume = Math.Clamp(v, 0, 100);
                    break;
                case "--mute":
                    autoPlay = false;
                    break;
                case "--install-lively":
                    installLively = true;
                    break;
                default:
                    Console.Error.WriteLine($"Unknown option: {args[i]}");
                    return 1;
            }
        }

        try
        {
            var result = WallpaperConverter.Convert(new ConversionOptions
            {
                InputPath = inputPath,
                OutputZipPath = outputZip,
                ExtraAudioOrVideoPath = audioPath,
                DefaultVolumePercent = volume,
                AutoPlaySound = autoPlay,
                InstallIntoLively = installLively
            });

            if (!result.Success)
            {
                Console.Error.WriteLine($"Conversion failed: {result.ErrorMessage}");
                foreach (string w in result.Warnings) Console.Error.WriteLine($"  [!] {w}");
                foreach (string n in result.Notes) Console.Error.WriteLine($"\n{n}");
                return 3;
            }

            Console.WriteLine($"Converted '{result.Title}' ({result.SourceType} -> Lively Type {result.LivelyType})");
            if (result.OutputZipPath is not null)
                Console.WriteLine($"Output Zip:  {result.OutputZipPath}");
            if (result.InstalledDirectory is not null)
                Console.WriteLine($"Lively Dir:  {result.InstalledDirectory}");
            Console.WriteLine($"Assets:      {result.ExtractedAssetsCount}, Properties: {result.MappedPropertiesCount}, Audio: {result.HasAudioTrack}");
            if (result.Security.BlockedFiles.Count > 0)
                Console.WriteLine($"Security:    Blocked {result.Security.BlockedFiles.Count} unsafe file(s): {string.Join(", ", result.Security.BlockedFiles)}");

            foreach (string n in result.Notes) Console.WriteLine($"  [+] {n}");
            foreach (string w in result.Warnings) Console.WriteLine($"  [!] {w}");
            return 0;
        }
        catch (InvalidDataException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            Console.Error.WriteLine();
            Console.Error.WriteLine(SecurityScanner.BuildZipArchiveBlockedAdvice(ex.Message));
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 2;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
        WE2Lively - Convert Wallpaper Engine packages to Lively Wallpaper archives

        Usage:
          WE2Lively.Cli inspect <input.zip|folder>
          WE2Lively.Cli convert <input.zip|folder> [options]

        Options:
          -o, --output <path.zip>       Output Lively .zip path
          -a, --audio <file>            Attach audio (.mp3/.ogg/.wav) or extract from showcase (.webm/.mp4)
              --volume <0-100>          Default audio volume percent (default: 35)
              --mute                    Start embedded audio muted by default
              --install-lively          Install/update directly in Lively Wallpaper Library
          -h, --help                    Show help
          -v, --version                 Show version
        """);
    }
}
