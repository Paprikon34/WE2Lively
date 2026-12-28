# Architecture & Developer Guide

## Solution Structure

```text
WE2Lively/
├── .github/workflows/release.yml       # CI test + single-file release build
├── docs/
│   ├── ARCHITECTURE.md                 # This document
│   └── USER_GUIDE.md                   # End-user walkthrough
├── src/
│   ├── WE2Lively.Core/                 # Pure conversion library (net9.0, zero NuGet dependencies)
│   │   ├── Converters/
│   │   │   ├── AudioExtractor.cs       # Direct audio copy + ffmpeg/mpv showcase extraction
│   │   │   ├── LivelyPackageWriter.cs  # LivelyInfo.json, thumbnail fallback, .zip, Library install
│   │   │   ├── LivelyPropertyMapper.cs # WE project.json properties -> LivelyProperties.json
│   │   │   ├── SceneWallpaperBuilder.cs# scene.pkg / scene.json -> scene-config.json + WebGL2 host
│   │   │   ├── VideoWallpaperBuilder.cs# WE Video -> Lively Type 7
│   │   │   ├── WallpaperConverter.cs   # Inspect() and Convert() entry points
│   │   │   └── WebWallpaperBuilder.cs  # WE Web -> Lively Type 1 + we-lively-shim.js
│   │   ├── Models/                     # WeProject, ConversionOptions, ConversionResult
│   │   ├── Pkg/                        # PkgReader, TexDecoder (LZ4 + BC1/2/3), PngWriter
│   │   └── Templates/                  # Embedded JS/HTML/CSS runtime templates
│   ├── WE2Lively.Cli/                  # Command-line interface (inspect / convert)
│   └── WE2Lively.App/                  # WPF desktop application (net9.0-windows)
└── tests/
    └── WE2Lively.Tests/                # xUnit unit and integration test suite
```

## Conversion Pipelines

1. **PKG & TEX Decoding (`WE2Lively.Core.Pkg`)**
   - `PkgReader` parses `PKGVxxxx` table-of-contents entries and extracts raw bytes.
   - `TexDecoder` reads `TEXVxxxx` / `TEXIxxxx` / `TEXB0001..0004` headers, supports embedded PNG/JPEG/GIF/MP4 payloads, raw `RGBA8888`/`RG88`/`R8`, LZ4 block decompression, and pure-managed BC1 (`DXT1`), BC2 (`DXT3`), and BC3 (`DXT5`) decoders.
   - `PngWriter` encodes decoded RGBA pixel buffers using .NET's built-in `ZLibStream` with zero native dependencies.

2. **Web Wallpapers (`WebWallpaperBuilder` + `we-lively-shim.js`)**
   - Injects `we-lively-shim.js` into the target HTML entry point before `</head>`.
   - Bridges `livelyPropertyListener` → `window.wallpaperPropertyListener.applyUserProperties` (converting `#RRGGBB` colors back to WE normalized `"r g b"` strings), `livelyAudioListener` → `window.wallpaperRegisterAudioListener`, and `livelyWallpaperPlaybackChanged` → `setPaused`.

3. **Scene Wallpapers (`SceneWallpaperBuilder` + `scene-runtime.js`)**
   - Resolves parent-child transforms, models/materials/textures, masks, fonts, and effects from `scene.json` into a declarative `scene-config.json`.
   - `scene-runtime.js` renders 2D backdrop/particles/audio bars on `#bg-canvas`, renders layers/masks/shaders (`foliagesway`, `pulse`, `iris`, `shake`, `bloom`, spinning circular `video` ring) on `#gl-canvas` via WebGL2, and formats dynamic Clock/Day/Date overlays in `#text-overlay`.

## Running Tests & Building

```powershell
dotnet test WE2Lively.sln -c Release
```
