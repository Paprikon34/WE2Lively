using System.IO.Compression;
using System.Text;
using System.Text.Json;
using WE2Lively.Core.Converters;
using WE2Lively.Core.Models;
using Xunit;

namespace WE2Lively.Tests;

public class ConverterTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "we2lively_test_" + Guid.NewGuid().ToString("N"));

    public ConverterTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    [Fact]
    public void PropertyMapper_MapsBoolSliderColorComboAndAudioControls()
    {
        string json = """
        {
          "title": "Test WP",
          "type": "web",
          "file": "index.html",
          "general": {
            "supportsaudioprocessing": true,
            "properties": {
              "glow": { "order": 1, "type": "bool", "text": "Glow", "value": true },
              "speed": { "order": 2, "type": "slider", "text": "Speed", "min": 0, "max": 10, "value": 4 },
              "tint": { "order": 3, "type": "color", "text": "Tint", "value": "0.24314 0.96078 0.94510" },
              "mode": {
                "order": 4, "type": "combo", "text": "Mode", "value": "b",
                "options": [ { "label": "Alpha", "value": "a" }, { "label": "Beta", "value": "b" } ]
              }
            }
          }
        }
        """;

        var proj = WeProject.Parse(json);
        var mapped = LivelyPropertyMapper.Map(proj, includeAudioControls: true, autoPlaySound: true, defaultVolumePercent: 35);

        Assert.True(mapped["playSound"]!["value"]!.GetValue<bool>());
        Assert.Equal(35, mapped["soundVolume"]!["value"]!.GetValue<int>());
        Assert.Equal("checkbox", mapped["glow"]!["type"]!.GetValue<string>());
        Assert.Equal("#3EF5F1", mapped["tint"]!["value"]!.GetValue<string>());
        Assert.Equal(1, mapped["mode"]!["value"]!.GetValue<int>());
    }

    [Fact]
    public void VideoConverter_ProducesValidLivelyVideoArchive()
    {
        string inDir = Path.Combine(_tempRoot, "video_in");
        Directory.CreateDirectory(inDir);
        File.WriteAllText(Path.Combine(inDir, "project.json"), """
        {
          "title": "Sample Video Wallpaper",
          "type": "video",
          "file": "loop.mp4"
        }
        """);
        File.WriteAllBytes(Path.Combine(inDir, "loop.mp4"), [0, 0, 0, 16, (byte)'f', (byte)'t', (byte)'y', (byte)'p']);
        string outZip = Path.Combine(_tempRoot, "video_out.zip");

        var res = WallpaperConverter.Convert(new ConversionOptions
        {
            InputPath = inDir,
            OutputZipPath = outZip
        });

        Assert.True(res.Success);
        Assert.Equal(7, res.LivelyType);
        Assert.True(File.Exists(outZip));

        using var arch = ZipFile.OpenRead(outZip);
        Assert.NotNull(arch.GetEntry("LivelyInfo.json"));
        Assert.NotNull(arch.GetEntry("loop.mp4"));
    }

    [Fact]
    public void WebConverter_InjectsShimAndMapsProperties()
    {
        string inDir = Path.Combine(_tempRoot, "web_in");
        Directory.CreateDirectory(inDir);
        File.WriteAllText(Path.Combine(inDir, "project.json"), """
        {
          "title": "Sample Web Wallpaper",
          "type": "web",
          "file": "index.html",
          "general": {
            "supportsaudioprocessing": true,
            "properties": {
              "neon": { "type": "bool", "text": "Neon", "value": true }
            }
          }
        }
        """);
        File.WriteAllText(Path.Combine(inDir, "index.html"), "<html><head><title>Web</title></head><body></body></html>");
        string outZip = Path.Combine(_tempRoot, "web_out.zip");

        var res = WallpaperConverter.Convert(new ConversionOptions
        {
            InputPath = inDir,
            OutputZipPath = outZip
        });

        Assert.True(res.Success);
        Assert.Equal(1, res.LivelyType);

        using var arch = ZipFile.OpenRead(outZip);
        Assert.NotNull(arch.GetEntry("we-lively-shim.js"));
        Assert.NotNull(arch.GetEntry("LivelyProperties.json"));
        using var sr = new StreamReader(arch.GetEntry("index.html")!.Open());
        string html = sr.ReadToEnd();
        Assert.Contains("we-lively-shim.js", html);
    }

    [Fact]
    public void SceneConverter_UnpacksSyntheticScenePkgToValidLivelyZip()
    {
        string inDir = Path.Combine(_tempRoot, "scene_in");
        Directory.CreateDirectory(inDir);
        File.WriteAllText(Path.Combine(inDir, "project.json"), """
        {
          "title": "Synthetic Scene",
          "type": "scene",
          "file": "scene.json",
          "general": {
            "supportsaudioprocessing": false,
            "properties": {
              "showclock": { "type": "bool", "text": "Clock", "value": true }
            }
          }
        }
        """);

        byte[] tex = PkgAndTexTests.BuildTex(0, 2, 2, -1, 0, 0, 16, [
            255, 0, 255, 255, 0, 255, 255, 255,
            255, 255, 0, 255, 255, 255, 255, 255
        ]);
        string modelJson = """{ "material": "materials/bg.json" }""";
        string matJson = """{ "passes": [ { "blending": "translucent", "textures": [ "bg" ] } ] }""";
        string sceneJson = """
        {
          "general": { "orthogonalprojection": { "width": 1920, "height": 1080 }, "clearcolor": "0 0 0" },
          "objects": [
            { "id": 1, "name": "bg", "image": "models/bg.json", "origin": "960 540 0", "size": "1920 1080" },
            { "id": 2, "name": "Clock", "origin": "400 800 0", "pointsize": 32, "scale": "1 1 1", "color": "0.24 0.96 0.95", "text": { "value": "12:00", "script": "let time = new Date(); time.getHours();" }, "visible": { "user": "showclock", "value": true } }
          ]
        }
        """;

        byte[] pkg = PkgAndTexTests.BuildPkg(
            ("scene.json", Encoding.UTF8.GetBytes(sceneJson)),
            ("models/bg.json", Encoding.UTF8.GetBytes(modelJson)),
            ("materials/bg.json", Encoding.UTF8.GetBytes(matJson)),
            ("materials/bg.tex", tex));
        File.WriteAllBytes(Path.Combine(inDir, "scene.pkg"), pkg);

        string outZip = Path.Combine(_tempRoot, "scene_out.zip");
        var res = WallpaperConverter.Convert(new ConversionOptions
        {
            InputPath = inDir,
            OutputZipPath = outZip
        });

        Assert.True(res.Success);
        Assert.Equal(WeWallpaperType.Scene, res.SourceType);

        using var arch = ZipFile.OpenRead(outZip);
        Assert.NotNull(arch.GetEntry("LivelyInfo.json"));
        Assert.NotNull(arch.GetEntry("LivelyProperties.json"));
        Assert.NotNull(arch.GetEntry("scene-config.json"));
        Assert.NotNull(arch.GetEntry("scene-runtime.js"));
        Assert.NotNull(arch.GetEntry("assets/tex/bg.png"));

        using var sr = new StreamReader(arch.GetEntry("scene-config.json")!.Open());
        using var cfg = JsonDocument.Parse(sr.ReadToEnd());
        Assert.Single(cfg.RootElement.GetProperty("imageLayers").EnumerateArray());
        Assert.Single(cfg.RootElement.GetProperty("texts").EnumerateArray());
    }

    [Fact]
    public void RealMikuZip_IfPresentInDownloads_ConvertsCleanly()
    {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        string mikuZip = Environment.GetEnvironmentVariable("WE2LIVELY_TEST_ZIP") ?? Path.Combine(downloads, "3675962102_VSTHEMES-ORG.zip");
        if (!File.Exists(mikuZip)) return;

        string showcase = Path.Combine(downloads, "74589.webm");
        string outZip = Path.Combine(_tempRoot, "miku_converted.zip");

        var res = WallpaperConverter.Convert(new ConversionOptions
        {
            InputPath = mikuZip,
            OutputZipPath = outZip,
            ExtraAudioOrVideoPath = File.Exists(showcase) ? showcase : null,
            DefaultVolumePercent = 35
        });

        Assert.True(res.Success);
        Assert.Equal(WeWallpaperType.Scene, res.SourceType);
        Assert.True(res.ExtractedAssetsCount >= 10);
        using var arch = ZipFile.OpenRead(outZip);
        Assert.NotNull(arch.GetEntry("LivelyInfo.json"));
        Assert.NotNull(arch.GetEntry("scene-config.json"));
        Assert.NotNull(arch.GetEntry("assets/tex/Pokecut_1772335011503.png"));
        if (File.Exists(showcase))
        {
            Assert.True(res.HasAudioTrack);
            Assert.NotNull(arch.GetEntry("assets/bgm.ogg"));
        }
    }
}
