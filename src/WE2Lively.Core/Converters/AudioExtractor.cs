using System.Diagnostics;

namespace WE2Lively.Core.Converters;

/// <summary>
/// Copies standalone audio files or extracts audio tracks from video showcases (<c>.webm</c>/<c>.mp4</c>)
/// using <c>ffmpeg</c> on PATH or Lively Wallpaper's bundled <c>mpv.exe</c>.
/// </summary>
public static class AudioExtractor
{
    private static readonly HashSet<string> DirectAudioExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ogg", ".mp3", ".wav", ".m4a", ".aac", ".flac"
    };

    private static readonly HashSet<string> VideoContainerExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".webm", ".mp4", ".mkv", ".mov", ".avi"
    };

    public static string? AttachAudio(
        string sourceMediaPath,
        string targetAssetsDir,
        IList<string> notes,
        IList<string> warnings)
    {
        if (!File.Exists(sourceMediaPath))
        {
            warnings.Add($"Audio/video source file not found: {sourceMediaPath}");
            return null;
        }

        Directory.CreateDirectory(targetAssetsDir);
        string ext = Path.GetExtension(sourceMediaPath);

        if (DirectAudioExts.Contains(ext))
        {
            string dstName = "bgm" + ext.ToLowerInvariant();
            string dstPath = Path.Combine(targetAssetsDir, dstName);
            File.Copy(sourceMediaPath, dstPath, overwrite: true);
            notes.Add($"Attached audio file '{Path.GetFileName(sourceMediaPath)}' as 'assets/{dstName}'.");
            return $"assets/{dstName}";
        }

        if (VideoContainerExts.Contains(ext))
        {
            string outOgg = Path.Combine(targetAssetsDir, "bgm.ogg");
            if (TryExtractWithFfmpeg(sourceMediaPath, outOgg) || TryExtractWithLivelyMpv(sourceMediaPath, outOgg))
            {
                notes.Add($"Extracted audio track from '{Path.GetFileName(sourceMediaPath)}' to 'assets/bgm.ogg'.");
                return "assets/bgm.ogg";
            }

            warnings.Add(
                $"Could not extract audio from '{Path.GetFileName(sourceMediaPath)}' (neither ffmpeg on PATH nor Lively mpv.exe succeeded).");
            return null;
        }

        warnings.Add($"Unsupported audio/video file extension '{ext}'. Supported: .mp3, .ogg, .wav, .m4a, .webm, .mp4.");
        return null;
    }

    private static bool TryExtractWithFfmpeg(string inputPath, string outputOgg)
    {
        string? ffmpeg = FindOnPath("ffmpeg.exe") ?? FindOnPath("ffmpeg");
        if (ffmpeg is null) return false;

        return RunProcess(ffmpeg, $"-y -i \"{inputPath}\" -vn -c:a libopus -b:a 128k \"{outputOgg}\"")
            && File.Exists(outputOgg) && new FileInfo(outputOgg).Length > 0;
    }

    private static bool TryExtractWithLivelyMpv(string inputPath, string outputOgg)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string mpv = Path.Combine(localAppData, "Programs", "Lively Wallpaper", "Plugins", "Mpv", "mpv.exe");
        if (!File.Exists(mpv))
            mpv = FindOnPath("mpv.exe") ?? string.Empty;

        if (string.IsNullOrEmpty(mpv) || !File.Exists(mpv)) return false;

        return RunProcess(mpv, $"--no-config \"{inputPath}\" --no-video --o=\"{outputOgg}\" --oac=libopus --msg-level=all=error")
            && File.Exists(outputOgg) && new FileInfo(outputOgg).Length > 0;
    }

    private static bool RunProcess(string fileName, string arguments)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc is null) return false;
            proc.WaitForExit(30_000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindOnPath(string exe)
    {
        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(dir.Trim(), exe);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
