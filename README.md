# WE2Lively

Convert **Wallpaper Engine** packages (`.zip` archives or extracted folders containing `project.json`) into native **Lively Wallpaper** packages (`.zip` or direct Lively Library install).

Includes both a **Windows WPF Desktop App** (`WE2Lively.exe`) with drag-and-drop and a **CLI tool** (`WE2Lively.Cli.exe`).

## Features

- **Video Wallpapers (`type: "video"`):** Lossless conversion to Lively Video (`Type: 7`) with preserved preview/thumbnail metadata.
- **Web Wallpapers (`type: "web"`):** Automatic injection of a lightweight compatibility shim (`we-lively-shim.js`) bridging Wallpaper Engine's `wallpaperPropertyListener`, `wallpaperRegisterAudioListener`, and pause events to Lively's `livelyPropertyListener`, `livelyAudioListener`, and `livelyWallpaperPlaybackChanged`, plus `LivelyProperties.json` generation.
- **Scene Wallpapers (`type: "scene"` / `scene.pkg`):** Best-effort data-driven WebGL2 + Canvas2D converter:
  - Unpacks `PKGVxxxx` (`scene.pkg`) archives directly with zero external tools.
  - Decodes `.tex` textures (`TEXV0001..0005` / `TEXB0001..0004`): embedded PNG/JPEG/GIF, raw `RGBA8888`, `RG88`, `R8`, LZ4-compressed blocks, `DXT1` (`BC1`), `DXT3` (`BC2`), `DXT5` (`BC3`), and embedded MP4 video textures.
  - Extracts embedded `.otf`/`.ttf` fonts, audio tracks, image layers, parent-child transforms, and standard effects (`foliagesway`, `pulse`/`pulse_`, `iris`, `shake`, `bloom`, circular audio `video` + `spin` + `opacity` rings, `Simple_Audio_Bars`), basic particles (`flare`, `notes`, `strings`/`rope`, `stars`), and Clock/Day/Date scripts.
  - Maps `project.json` user properties (`bool`, `slider`, `color`, `combo`, `textinput`) to `LivelyProperties.json`.
- **Optional Soundtrack / Showcase Audio Attachment:** Attach an `.mp3`/`.ogg`/`.wav` file—or extract audio directly from a showcase `.webm`/`.mp4` video using `ffmpeg` (on `PATH`) or Lively Wallpaper's bundled `mpv.exe`—wired into a Web Audio `AnalyserNode` + `GainNode` with default `35%` volume and Lively mute/volume controls.
- **Direct Lively Install/Update:** Optionally install or update an existing wallpaper directly in `%LOCALAPPDATA%\Lively Wallpaper\Library`.

## Honest Scene Compatibility Notes

Wallpaper Engine `scene.pkg` files can contain arbitrary compiled HLSL/GLSL shaders (`.dxs`), custom SceneScript JavaScript, and 3D bone/puppet rigs. **Video** and **Web** wallpapers convert directly, while **Scene** conversions are best-effort and log warnings whenever a layer references an unsupported custom shader or particle operator.

## Usage

### Desktop App (`WE2Lively.exe`)
1. Launch `WE2Lively.exe`.
2. Drag and drop a Wallpaper Engine `.zip` (or folder containing `project.json`) onto the window.
3. *(Optional)* Pick an audio file (`.mp3`/`.ogg`/`.wav`) or showcase video (`.webm`/`.mp4`) to embed looping audio.
4. Click **Convert to Lively .zip**, or check **Also install / update in Lively Library** to install in place.
5. Drag the generated `.zip` onto Lively Wallpaper (or switch wallpapers in Lively to reload an in-place update).

### CLI (`WE2Lively.Cli.exe`)
```powershell
# Inspect a Wallpaper Engine package
WE2Lively.Cli inspect "C:\path\to\wallpaper.zip"

# Convert to a Lively .zip
WE2Lively.Cli convert "C:\path\to\wallpaper.zip" -o "C:\path\to\output_Lively.zip"

# Convert with showcase video audio extracted at 35% default volume
WE2Lively.Cli convert "C:\path\to\wallpaper.zip" -a "C:\path\to\showcase.webm" --volume 35

# Install or update directly inside Lively Wallpaper's local Library
WE2Lively.Cli convert "C:\path\to\wallpaper.zip" --install-lively
```

## Building from Source

Requires the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) on Windows:

```powershell
# Run unit & integration tests
dotnet test WE2Lively.sln -c Release

# Publish standalone single-file Desktop App & CLI
dotnet publish src/WE2Lively.App/WE2Lively.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -o dist/app
dotnet publish src/WE2Lively.Cli/WE2Lively.Cli.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o dist/cli
```

## Releasing on GitHub

Push this repository to GitHub and push a tag like `v1.0.0` (or trigger the **Release** workflow manually in GitHub Actions). `.github/workflows/release.yml` automatically runs `dotnet test` and publishes `WE2Lively-win-x64.zip` to GitHub Releases.

## License

[MIT](LICENSE)
