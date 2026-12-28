using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using WE2Lively.Core.Converters;
using WE2Lively.Core.Models;

namespace WE2Lively.App;

public partial class MainWindow : Window
{
    private string? _inputPath;
    private string? _audioPath;
    private string? _lastOutputTarget;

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
        InputPathBox.Text = path;
        ConvertBtn.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        InspectStatusText.Text = "Inspecting Wallpaper Engine package...";

        try
        {
            var summary = await Task.Run(() => WallpaperConverter.Inspect(path));
            TypeBadgeText.Text = summary.Project.Type.ToString().ToUpperInvariant();
            ProjectTitleText.Text = summary.Project.Title;

            string audioInfo = summary.EmbeddedAudioFiles.Count > 0
                ? $"Embedded audio: {string.Join(", ", summary.EmbeddedAudioFiles)}"
                : "No built-in audio track found (you can attach one below)";

            ProjectDetailsText.Text =
                $"Type: {summary.Project.RawType} | Properties: {summary.Project.Properties.Count} | " +
                $"PKG entries: {(summary.HasScenePkg ? summary.PkgEntryCount : 0)} | {audioInfo}";

            InspectStatusText.Text = "Ready to convert.";
            ConvertBtn.IsEnabled = summary.Project.Type != WeWallpaperType.Application && summary.Project.Type != WeWallpaperType.Unknown;

            LogBox.Clear();
            AppendLog($"Inspected: {summary.Project.Title} [{summary.Project.Type}]");
            foreach (string hint in summary.UnsupportedHints)
            {
                AppendLog($"[Note] {hint}");
            }
        }
        catch (Exception ex)
        {
            TypeBadgeText.Text = "ERR";
            ProjectTitleText.Text = "Could not parse Wallpaper Engine package";
            ProjectDetailsText.Text = ex.Message;
            InspectStatusText.Text = "Inspection failed.";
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
            if (!result.Success)
            {
                InspectStatusText.Text = "Conversion failed.";
                AppendLog($"[Failed] {result.ErrorMessage}");
                MessageBox.Show(result.ErrorMessage, "Conversion Failed", MessageBoxButton.OK, MessageBoxImage.Error);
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
            MessageBox.Show(ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BusyBar.Visibility = Visibility.Collapsed;
            ConvertBtn.IsEnabled = true;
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
