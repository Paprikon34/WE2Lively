# WE2Lively

Convert **Wallpaper Engine** packages (`.zip` archives, extracted folders, or `project.json`) into native **Lively Wallpaper** packages (`.zip` or direct Lively Library installs).

Includes both a **Windows Desktop App** (`WE2Lively.exe`) with drag-and-drop and a **CLI tool** (`WE2Lively.Cli.exe`).

> **New to WE2Lively?** Follow the **[Step-by-Step User Guide](docs/USER_GUIDE.md)** for full instructions, audio setup tips, and troubleshooting.

---

## Supported Formats

| Wallpaper Engine Type | Result in Lively | What WE2Lively Converts |
| --- | --- | --- |
| **Video** (`"type": "video"`) | Video (`Type: 7`) | Lossless video copy + preview/thumbnail metadata. |
| **Web** (`"type": "web"`) | Web (`Type: 1`) | Copies web assets, maps properties to `LivelyProperties.json`, and injects `we-lively-shim.js` (`wallpaperPropertyListener`, `wallpaperRegisterAudioListener`, pause events). |
| **Scene** (`"type": "scene"` / `scene.pkg`) | WebGL2 (`Type: 1`) | Best-effort conversion: unpacks `PKGVxxxx`, decodes `.tex` textures (`PNG`/`JPG`/`GIF`/`MP4`, `RGBA8888`, `RG88`, `R8`, `LZ4`, `DXT1`/`DXT3`/`DXT5`), extracts fonts & audio, emulates core shaders (`foliagesway`, `pulse`, `iris`, `shake`, `bloom`, circular audio rings, `Simple_Audio_Bars`), basic particles, and Clock/Day/Date layers. |

### Honest Scene Compatibility Notes
Wallpaper Engine `scene.pkg` files can use arbitrary compiled DirectX shaders (`.dxs`), custom SceneScript JavaScript, and 3D bone/puppet rigs. **Video** and **Web** wallpapers convert directly; **Scene** conversions are best-effort and log warnings whenever an unsupported shader or operator is encountered.

---

## Security & Malware Protection

Third-party wallpaper archives from the web can occasionally bundle hidden executables, malicious scripts, or crafted zip paths. Starting in **v1.1.0**, WE2Lively performs automatic pre-conversion security checks on every package:

- **Zip Slip / path-traversal protection:** `.zip` archives are validated before extraction and rejected immediately if any entry attempts directory traversal (`../`) or rooted paths.
- **Executable, script & malware blocking:** Native binaries and Windows script payloads (`.exe`, `.dll`, `.bat`, `.cmd`, `.ps1`, `.vbs`, `.hta`, `.msi`, `.scr`, `.lnk`, etc.), Unicode right-to-left override (`U+202E`) spoofed filenames, Wallpaper Engine `"application"` (`type: "application"`) packages, and dangerous Windows script patterns (`ActiveXObject`, `WScript.Shell`, `Shell.Application`, `ms-msdt:`) completely **block conversion** — no Lively package is created, and a warning popup explains what was found and what to do next.
- **Static Web script warnings:** `.html` and `.js` files in Web wallpapers are also scanned for unexpected external `http(s)://` URLs and dynamic code (`eval`, `new Function`) and surfaced as warnings in the log.
- **Safe Scene unpacking:** `scene.pkg` packages are parsed into JSON metadata and texture/audio assets and rendered locally via WebGL2 without executing native binaries.

---

## Quick Start

### Option A: Windows Installer (Recommended)
1. Download **`WE2Lively-Setup-1.1.0.exe`** from [Releases](../../releases).
2. Run the installer, choose whether to **Create a Desktop shortcut**, and click **Install**.
3. Launch **WE2Lively** from your Desktop or Start Menu.

### Option B: Portable Zip
1. Download **`WE2Lively-win-x64.zip`** from [Releases](../../releases) and extract it.
2. Run **`WE2Lively.exe`**.

### Converting a Wallpaper
1. Drag and drop a Wallpaper Engine `.zip` (or folder containing `project.json`) onto the window.
2. *(Optional)* Pick an audio file (`.mp3`/`.ogg`/`.wav`) or showcase video (`.webm`/`.mp4`) to embed looping sound with automatic audio-reactive FFT visualization.
3. Click **Convert to Lively .zip**, then drag the resulting `.zip` into **Lively Wallpaper** (or enable **Also install / update in Lively Library**).

See the full **[User Guide](docs/USER_GUIDE.md)** for Lively audio settings, SmartScreen info, and troubleshooting.

---

## CLI Usage (`WE2Lively.Cli.exe`)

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

---

## Building from Source

Requires the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) on Windows (see [Architecture & Developer Guide](docs/ARCHITECTURE.md)):

```powershell
# Run unit & integration tests
dotnet test WE2Lively.sln -c Release

# Publish standalone single-file Desktop App & CLI
dotnet publish src/WE2Lively.App/WE2Lively.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -o dist/app
dotnet publish src/WE2Lively.Cli/WE2Lively.Cli.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o dist/cli
```

## Releasing on GitHub

Push this repository to GitHub and push a tag like `v1.1.0` (or run the **Build & Release** workflow manually in GitHub Actions). [release.yml](.github/workflows/release.yml) runs `dotnet test` and publishes both `WE2Lively-Setup-1.1.0.exe` (Inno Setup installer) and `WE2Lively-win-x64.zip` (portable) to GitHub Releases.

## License

[MIT](LICENSE)
