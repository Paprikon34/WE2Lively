# WE2Lively Step-by-Step User Guide

This guide walks you through downloading **WE2Lively**, converting a Wallpaper Engine package (`.zip` or folder), optionally attaching music from a showcase video, and importing it into **Lively Wallpaper**.

---

## Step 1: Download & Launch WE2Lively

### Option A: Windows Installer (Recommended)
1. Go to the **Releases** page of this repository and download **`WE2Lively-Setup-1.1.0.exe`**.
2. Double-click the installer and follow the setup wizard.
3. Check **Create a Desktop shortcut** (checked by default) and **Create a Start Menu shortcut** if desired, then click **Install**.
4. Launch **WE2Lively** from your Desktop shortcut or Start Menu (you can uninstall anytime from Windows **Settings → Apps → Installed apps**).

### Option B: Portable Zip
1. Download **`WE2Lively-win-x64.zip`** from the **Releases** page.
2. Right-click the `.zip` → **Extract All...** into a folder (for example, `C:\Tools\WE2Lively`).
3. Double-click **`WE2Lively.exe`**.

> **Windows SmartScreen note:** Because the `.exe` is unsigned open-source software, Windows Defender SmartScreen may show *"Windows protected your PC"*. Click **More info** → **Run anyway**, or [build from source](../README.md#building-from-source) using the .NET 9 SDK.

*(You do **not** need to install .NET separately—the release build is self-contained for 64-bit Windows.)*

---

## Step 2: Prepare Your Wallpaper Engine Package

WE2Lively accepts any of the following inputs:
- A **`.zip` archive** containing a Wallpaper Engine package (for example, downloads that contain `project.json`, video files, HTML files, or `scene.pkg`).
- An **extracted folder** containing `project.json`.
- A **`project.json`** file directly.

---

## Step 3: Inspect & Convert in the Desktop App

1. **Load the wallpaper:**
   - **Drag and drop** the `.zip` file or folder onto the WE2Lively window, **or**
   - Click **Browse ZIP...** / **Browse Folder...** to select it.
2. **Check the summary card:**
   WE2Lively automatically inspects `project.json` and displays:
   - **Type badge:** `VIDEO`, `WEB`, or `SCENE` (with PKG entry count if `scene.pkg` is present).
   - **Properties:** Number of customizable settings found in `project.json`.
   - **Audio status:** Whether an audio file is already embedded in the wallpaper.
   - **Security badge:** Automatic safety scan status (`SAFE SCAN: CLEAN`, `NOTICE`, `WARNINGS`, or `HIGH RISK`).
3. *(Optional)* **Attach music or extract audio from a showcase video:**
   Many Wallpaper Engine scenes don't ship with an audio file—they only react to system audio. If you have a matching song or downloaded a preview video:
   - Click **Pick Audio/Video...** (or drag-and-drop the media file onto the window after loading your wallpaper).
   - Supported audio files: `.mp3`, `.ogg`, `.wav`, `.m4a`, `.aac`, `.flac`.
   - Supported video showcases (audio extracted automatically): `.webm`, `.mp4`, `.mkv`, `.mov`, `.avi`.
     > **Requirement for video audio extraction:** Either **Lively Wallpaper** (uses Lively's bundled `mpv.exe`) or **`ffmpeg`** on your system `PATH` must be installed.
   - Adjust **Play attached audio by default** and **Default Volume (%)** (defaults to `35%` for comfortable background volume).
4. **Choose how to save:**
   - Click **Convert to Lively .zip** and choose where to save `<Title>_Lively.zip`.
   - *(Optional)* Check **Also install / update in Lively Library** if you want WE2Lively to write or update the wallpaper directly inside `%LOCALAPPDATA%\Lively Wallpaper\Library\wallpapers`.
5. **Review the log:**
   Check the log box at the bottom for decoded asset counts, mapped properties, and any warnings (for example, if a `Scene` package used an unsupported custom shader).

---

## Step 4: Import & Customize in Lively Wallpaper

### If you exported a `.zip` file
1. Open **Lively Wallpaper**.
2. **Drag and drop** your new `<Title>_Lively.zip` onto the Lively Wallpaper window (or click **+** → **Browse** and pick the `.zip`).
3. Click the newly added wallpaper in your Lively Library to activate it.

### If you checked "Also install / update in Lively Library"
- If this is a **brand-new** wallpaper, restart Lively (right-click Lively tray icon → Exit, then reopen Lively) so it rescans the Library folder.
- If you **updated** a wallpaper that is already in Lively, switch to another wallpaper and switch back to reload the updated files without deleting anything.

### Customizing toggles, colors, and volume
1. Right-click the wallpaper tile inside Lively → **Customize**.
2. Depending on the converted wallpaper, you can toggle:
   - **Play Showcase Sound** & **Sound Volume (%)** (when audio is attached/embedded)
   - Original Wallpaper Engine toggles, sliders, colors, and dropdowns mapped from `project.json`
   - **24-Hour Clock** / **Show Seconds** (for scenes with Clock layers)
   - **Audio Sensitivity (%)** (for audio-reactive rings, bars, and pulses)

---

## Step 5: Using the CLI (`WE2Lively.Cli.exe`)

Open PowerShell or Command Prompt in the extracted folder:

```powershell
# 1. Inspect a Wallpaper Engine package before converting
.\WE2Lively.Cli.exe inspect "C:\Downloads\wallpaper.zip"

# 2. Convert to a Lively .zip
.\WE2Lively.Cli.exe convert "C:\Downloads\wallpaper.zip" -o "C:\Downloads\wallpaper_Lively.zip"

# 3. Convert and extract audio from a showcase video at 35% volume
.\WE2Lively.Cli.exe convert "C:\Downloads\wallpaper.zip" -a "C:\Downloads\showcase.webm" --volume 35

# 4. Start attached audio muted by default
.\WE2Lively.Cli.exe convert "C:\Downloads\wallpaper.zip" -a "C:\Music\song.mp3" --mute

# 5. Install or update directly in Lively Wallpaper's Library
.\WE2Lively.Cli.exe convert "C:\Downloads\wallpaper.zip" --install-lively
```

---

## Security & Malware Protection

When downloading wallpaper archives from third-party websites, untrusted packages can contain hidden executables, obfuscated scripts, or path-traversal zip entries. WE2Lively automatically checks every package during **Inspect** and **Convert**:

- **Archive path validation:** Rejects `.zip` files with `../` traversal or rooted paths before extraction.
- **Unwanted program & script blocking:** If any executable/script (`.exe`, `.dll`, `.bat`, `.cmd`, `.ps1`, `.vbs`, `.hta`, `.msi`, `.scr`, `.lnk`, etc.), right-to-left override (`U+202E`) disguised filename, `"type": "application"` package, or Windows scripting exploit pattern (`ActiveXObject`, `WScript.Shell`, `Shell.Application`, `ms-msdt:`) is detected, **conversion is completely blocked** so no Lively package is created, and a **Security Warning popup** appears with steps to delete/quarantine and scan the download with Windows Security.
- **Static Web code warnings:** Flags unexpected external `http(s)://` URLs and `eval` / `new Function` calls inside `.html` / `.js` files so you can review findings in the log before opening the wallpaper in Lively.

---

## Compatibility Guide

| Wallpaper Engine Type | Conversion Quality | Notes |
| --- | --- | --- |
| **Video** (`"type": "video"`) | Direct / Lossless | Copies `.mp4`/`.webm`/`.mov`/`.mkv`/`.avi`/`.wmv` as Lively Type `7`. |
| **Web** (`"type": "web"`) | High | Copies HTML/CSS/JS and injects `we-lively-shim.js` to bridge properties, audio visualizer data, and pause events. |
| **Scene** (`"type": "scene"` / `scene.pkg`) | Best-effort WebGL2/Canvas2D | Unpacks `PKGV` & `.tex` (`PNG`, `JPG`, `GIF`, `RGBA8888`, `RG88`, `R8`, `LZ4`, `DXT1/3/5`, embedded `MP4`), extracts fonts & audio, supports layers, transforms, `foliagesway`, `pulse`, `iris`, `shake`, `bloom`, audio rings/bars, clock/day/date scripts, and common particle presets. Custom compiled `.dxs` shaders, SceneScript logic, and 3D puppet rigs are skipped with warnings. |
| **Application** (`"type": "application"`) | Blocked for security | Standalone `.exe` packages execute arbitrary native programs and are rejected by WE2Lively. |

---

## Troubleshooting

- **I don't hear the built-in sound, or it stops when I open a window:**
  In Lively Wallpaper, go to **Settings → Audio** and check **"Mute audio when not on desktop"** (`AudioOnlyOnDesktop`). By default Lively only plays wallpaper audio while you are looking at the desktop.
- **The audio ring/bars aren't reacting to Spotify/YouTube:**
  1. Right-click the wallpaper in Lively → **Customize** → raise **Audio Sensitivity (%)**.
  2. In Lively **Settings → Audio**, ensure **Visualizer** is set to the exact speakers/headphones currently playing your audio.
  3. Make sure your wallpaper isn't paused by **Pause on Fullscreen App** in Lively Settings.
- **Audio extraction from a `.webm` or `.mp4` failed:**
  Install **Lively Wallpaper** in its default path (`%LOCALAPPDATA%\Programs\Lively Wallpaper`) or install **`ffmpeg`** and add it to your Windows `PATH`, or supply an `.mp3`/`.ogg`/`.wav` file directly.
- **Some effects look different in a converted `Scene` wallpaper:**
  Check the WE2Lively conversion log—any custom Workshop shader that isn't natively emulated will be listed with a `[!]` warning.
