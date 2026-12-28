using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using WE2Lively.Core.Converters;
using WE2Lively.Core.Models;
using WE2Lively.Core.Security;

namespace WE2Lively.App;

public partial class MainWindow : Window
{
    private string? _inputPath;
    private string? _audioPath;
    private string? _lastOutputTarget;
    private bool _isSecurityBlocked;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropZone.BorderBrush = new SolidColorBrush(Color.FromRgb(0x3E, 0xF5, 0xF1));
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        DropZone.BorderBrush = new SolidColorBrush(Color.FromRgb(0x26, 0x40, 0x52));
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        string[]? files = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (files is null || files.Length == 0) return;

        string first = files[0];
        string ext = Path.GetExtension(first).ToLowerInvariant();
        if (ext is ".mp3" or ".ogg" or ".wav" or ".m4a" or ".webm" or ".mp4" && _inputPath is not null)
        {
            SetAudioPath(first);
        }
        else
        {
            LoadInput(first);
        }
    }

    private void BrowseZip_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Wallpaper Engine Package (.zip or project.json)",
            Filter = "Wallpaper Engine Archive (*.zip;project.json)|*.zip;project.json|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            LoadInput(dlg.FileName);
        }
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Select Extracted Wallpaper Engine Folder"
        };
        if (dlg.ShowDialog() == true)
        {
            LoadInput(dlg.FolderName);
        }
    }

    private void BrowseAudio_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Soundtrack Audio or Showcase Video",
            Filter = "Media Files (*.mp3;*.ogg;*.wav;*.m4a;*.webm;*.mp4)|*.mp3;*.ogg;*.wav;*.m4a;*.webm;*.mp4|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            SetAudioPath(dlg.FileName);
        }
    }

    private void ClearAudio_Click(object sender, RoutedEventArgs e)
    {
        _audioPath = null;
        AudioPathBox.Text = "(Optional) Attach soundtrack .mp3 / .ogg / .wav or showcase .webm / .mp4";
    }

    private void SetAudioPath(string path)
    {
        _audioPath = path;
        AudioPathBox.Text = path;
        AppendLog($"Attached audio/video source: {path}");
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeLabel is not null)
            VolumeLabel.Text = $"{(int)VolumeSlider.Value}%";
    }

    private async void LoadInput(string path)
    {
        _inputPath = path;
        _isSecurityBlocked = false;
        InputPathBox.Text = path;
        ConvertBtn.IsEnabled = false;
        SecurityBanner.Visibility = Visibility.Collapsed;
        BusyBar.Visibility = Visibility.Visible;
        InspectStatusText.Text = "Inspecting Wallpaper Engine package...";

        try
        {
            var summary = await Task.Run(() => WallpaperConverter.Inspect(path));
            TypeBadgeText.Text = summary.Project.Type.ToString().ToUpperInvariant();
            ProjectTitleText.Text = summary.Project.Title;
            UpdateSecurityBanner(summary.Security);

            string audioInfo = summary.EmbeddedAudioFiles.Count > 0
                ? $"Embedded audio: {string.Join(", ", summary.EmbeddedAudioFiles)}"
                : "No built-in audio track found (you can attach one below)";

            ProjectDetailsText.Text =
                $"Type: {summary.Project.RawType} | Properties: {summary.Project.Properties.Count} | " +
                $"PKG entries: {(summary.HasScenePkg ? summary.PkgEntryCount : 0)} | {audioInfo}";

            _isSecurityBlocked = summary.Security.HasHighRisk;
            InspectStatusText.Text = _isSecurityBlocked
                ? "Blocked: unsafe program or script detected — no Lively package will be created."
                : "Ready to convert.";
            ConvertBtn.IsEnabled = !_isSecurityBlocked &&
                                   summary.Project.Type != WeWallpaperType.Application &&
                                   summary.Project.Type != WeWallpaperType.Unknown;

            LogBox.Clear();
            AppendLog($"Inspected: {summary.Project.Title} [{summary.Project.Type}]");
            if (summary.Security.Findings.Count == 0)
            {
                AppendLog("[Security] Static scan clean (no dangerous executables or suspicious scripts detected).");
            }
            else
            {
                foreach (var finding in summary.Security.Findings)
                    AppendLog($"[Security:{finding.Severity}] {finding.Message}");
            }
            foreach (string hint in summary.UnsupportedHints)
            {
                AppendLog($"[Note] {hint}");
            }

            if (_isSecurityBlocked)
            {
                string advice = SecurityScanner.BuildBlockedUserAdvice(summary.Security);
                AppendLog(string.Empty);
                AppendLog(advice);
                MessageBox.Show(this, advice, "Security Warning — Package Blocked", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (InvalidDataException ex)
        {
            _isSecurityBlocked = true;
            TypeBadgeText.Text = "BLOCKED";
            ProjectTitleText.Text = "Archive rejected for security";
            ProjectDetailsText.Text = ex.Message;
            InspectStatusText.Text = "Blocked: unsafe zip path rejected before extraction.";
            SecurityBanner.Visibility = Visibility.Visible;
            SecurityBanner.Background = new SolidColorBrush(Color.FromRgb(0x36, 0x16, 0x1B));
            SecurityBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0x4A, 0x5B));
            SecurityBannerText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x8A));
            SecurityBannerText.Text = "BLOCKED (UNSAFE ZIP)";
            string advice = SecurityScanner.BuildZipArchiveBlockedAdvice(ex.Message);
            LogBox.Clear();
            AppendLog($"[Security:High] {ex.Message}");
            AppendLog(advice);
            MessageBox.Show(this, advice, "Archive Security Warning — Blocked", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            TypeBadgeText.Text = "ERR";
            ProjectTitleText.Text = "Could not parse Wallpaper Engine package";
            ProjectDetailsText.Text = ex.Message;
            InspectStatusText.Text = "Inspection failed.";
            SecurityBanner.Visibility = Visibility.Visible;
            SecurityBanner.Background = new SolidColorBrush(Color.FromRgb(0x36, 0x16, 0x1B));
            SecurityBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0x4A, 0x5B));
            SecurityBannerText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x8A));
            SecurityBannerText.Text = "BLOCKED / INVALID";
            AppendLog($"[Error] {ex.Message}");
        }
        finally
        {
            BusyBar.Visibility = Visibility.Collapsed;
        }
    }

    private async void Convert_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_inputPath)) return;
        if (_isSecurityBlocked)
        {
            MessageBox.Show(
                this,
                "This wallpaper package was blocked because hidden executables or unsafe scripts were detected. No Lively version will be created.",
                "Security Warning — Package Blocked",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        string defaultName = MakeSafeFileName(ProjectTitleText.Text) + "_Lively.zip";
        var saveDlg = new SaveFileDialog
        {
            Title = "Save Lively Wallpaper Archive",
            Filter = "Lively Wallpaper Archive (*.zip)|*.zip",
            FileName = defaultName,
            InitialDirectory = Path.GetDirectoryName(_inputPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };

        if (saveDlg.ShowDialog() != true) return;

        var options = new ConversionOptions
        {
            InputPath = _inputPath,
            OutputZipPath = saveDlg.FileName,
            ExtraAudioOrVideoPath = _audioPath,
            DefaultVolumePercent = (int)VolumeSlider.Value,
            AutoPlaySound = AutoPlayBox.IsChecked == true,
            InstallIntoLively = InstallLivelyBox.IsChecked == true
        };

        ConvertBtn.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        InspectStatusText.Text = "Converting...";

        try
        {
            var result = await Task.Run(() => WallpaperConverter.Convert(options));
            UpdateSecurityBanner(result.Security);
            if (!result.Success)
            {
                _isSecurityBlocked = result.Security.HasHighRisk;
                InspectStatusText.Text = _isSecurityBlocked
                    ? "Blocked: no Lively package was created."
                    : "Conversion failed.";
                AppendLog($"[Failed] {result.ErrorMessage}");
                foreach (string w in result.Warnings) AppendLog($"[!] {w}");
                foreach (string n in result.Notes) AppendLog(n);

                if (_isSecurityBlocked)
                {
                    string advice = result.Notes.Count > 0
                        ? string.Join(Environment.NewLine, result.Notes)
                        : result.ErrorMessage ?? "Conversion blocked for security.";
                    MessageBox.Show(this, advice, "Security Warning — Package Blocked", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    MessageBox.Show(this, result.ErrorMessage, "Conversion Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                return;
            }

            _lastOutputTarget = result.OutputZipPath ?? result.InstalledDirectory;
            OpenOutBtn.IsEnabled = !string.IsNullOrEmpty(_lastOutputTarget);
            InspectStatusText.Text = "Conversion succeeded!";

            AppendLog($"--- Conversion Complete ---");
            AppendLog($"Title: {result.Title} | Lively Type: {result.LivelyType} | Assets: {result.ExtractedAssetsCount} | Properties: {result.MappedPropertiesCount}");
            foreach (string n in result.Notes) AppendLog($"[+] {n}");
            foreach (string w in result.Warnings) AppendLog($"[!] {w}");
        }
        catch (Exception ex)
        {
            InspectStatusText.Text = "Conversion failed.";
            AppendLog($"[Error] {ex.Message}");
            MessageBox.Show(this, ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BusyBar.Visibility = Visibility.Collapsed;
            ConvertBtn.IsEnabled = !_isSecurityBlocked;
        }
    }

    private void OpenOutput_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_lastOutputTarget)) return;
        if (File.Exists(_lastOutputTarget))
        {
            Process.Start("explorer.exe", $"/select,\"{_lastOutputTarget}\"");
        }
        else if (Directory.Exists(_lastOutputTarget))
        {
            Process.Start("explorer.exe", $"\"{_lastOutputTarget}\"");
        }
    }

    private void UpdateSecurityBanner(SecurityReport security)
    {
        SecurityBanner.Visibility = Visibility.Visible;
        if (security.HasHighRisk)
        {
            SecurityBanner.Background = new SolidColorBrush(Color.FromRgb(0x36, 0x16, 0x1B));
            SecurityBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0x4A, 0x5B));
            SecurityBannerText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x8A));
            SecurityBannerText.Text = security.BlockedFiles.Count > 0
                ? $"HIGH RISK ({security.BlockedFiles.Count} BLOCKED)"
                : "HIGH RISK";
        }
        else if (security.HasWarnings)
        {
            SecurityBanner.Background = new SolidColorBrush(Color.FromRgb(0x33, 0x28, 0x12));
            SecurityBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0xA8, 0x2E));
            SecurityBannerText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xCE, 0x5C));
            SecurityBannerText.Text = $"WARNINGS ({security.Findings.Count})";
        }
        else if (security.Findings.Count > 0)
        {
            SecurityBanner.Background = new SolidColorBrush(Color.FromRgb(0x16, 0x28, 0x38));
            SecurityBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(0x3E, 0x9C, 0xF5));
            SecurityBannerText.Foreground = new SolidColorBrush(Color.FromRgb(0x7C, 0xC4, 0xFF));
            SecurityBannerText.Text = $"NOTICE ({security.Findings.Count})";
        }
        else
        {
            SecurityBanner.Background = new SolidColorBrush(Color.FromRgb(0x11, 0x2D, 0x24));
            SecurityBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(0x28, 0x8B, 0x67));
            SecurityBannerText.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xE3, 0xB5));
            SecurityBannerText.Text = "SAFE SCAN: CLEAN";
        }
    }

    private void AppendLog(string line)
    {
        LogBox.AppendText(line + Environment.NewLine);
        LogBox.ScrollToEnd();
    }

    private static string MakeSafeFileName(string text)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            text = text.Replace(c, '_');
        return string.IsNullOrWhiteSpace(text) ? "Converted_Wallpaper" : text.Trim();
    }
}
