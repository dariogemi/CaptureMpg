<div align="center">

🇺🇸 **English** | 🇪🇸 [Español](README.es.md)

# 📸 CaptureMpg

**CleanShot-inspired local screenshot annotator & multi-monitor `.mpg` screen recorder for Windows 10/11.**

*Select any region, point with crisp arrows, blur private data directly into the PNG, copy or save locally, and record full-screen `.mpg` videos with system loopback + microphone audio — with zero cloud, zero telemetry, and zero NuGet dependencies.*

[![Build Status](https://github.com/dariogemi/CaptureMpg/actions/workflows/ci.yml/badge.svg)](https://github.com/dariogemi/CaptureMpg/actions/workflows/ci.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?logo=windows&logoColor=white)](#installation)
[![License: MIT](https://img.shields.io/badge/License-MIT-10B981.svg)](LICENSE)
[![100% Local](https://img.shields.io/badge/Privacy-100%25%20Local-0EA5E9)](#-key-features)
[![Zero NuGet](https://img.shields.io/badge/Dependencies-Zero%20NuGet-F59E0B)](#-architecture)

</div>

---

## ✨ Real Blur & Annotations Baked Into PNG

Every blur, pixelation, and vector annotation is rendered through the exact same `ImageRenderer` pipeline for both the live editor preview and the exported/copied PNG — guaranteeing that sensitive data is irreversibly blurred in the final file.

| Before (Raw Capture) | After (`CaptureMpg` Blur + Arrow Exported PNG) |
| :---: | :---: |
| ![Raw Capture](docs/assets/before-capture.png) | ![Annotated and Blurred PNG](docs/assets/after-blur-arrow.png) |

---

## 🚀 Key Features

- **Minimalist Floating Toolbar**: Always-on-top draggable pill bar with quick access to Area Capture, Full Screen, `.mpg` Recording, Output Folder, and System Tray minimization.
- **Multi-Monitor Frozen Region Selector**: Freezes the entire virtual desktop immediately (even across mixed-resolution monitors) so menus and tooltips stay still while you drag.
- **Annotation Editor**:
  - **Arrows** with anti-aliased shafts, crisp arrowheads, and subtle drop shadows.
  - **Real 3-Pass Gaussian Blur** (`LockBits` unsafe pixel pipeline) + **Pixelate** for redacting API keys, emails, passwords, and faces.
  - **Rectangles, Highlighter, Freehand Pen, Text**, Undo (`Ctrl+Z`), Redo (`Ctrl+Y`), and Move/Delete (`Del`).
  - **One-Click Clipboard Copy (`Ctrl+C`)** (writes both `Bitmap` and raw `PNG` stream so apps like Slack, Discord, Teams, Chrome, and Word paste crisp pixels) and **Quick Save PNG (`Ctrl+S`)**.
- **Full-Screen `.mpg` Video Recorder**:
  - **Select 1 or multiple monitors** to record (automatically composed side-by-side when multiple monitors are selected).
  - **System Audio Capture (WASAPI Loopback)** using native Windows Core Audio COM interop — **no "Stereo Mix" or virtual cables required**, with wall-clock silence padding to stay synced across silent intervals.
  - **Multi-Input Audio Devices**: Select one or more active microphones / line-in devices and mix them cleanly into MPEG-2 + MP2 (`.mpg`).
- **100% Local & Privacy-First**: Runs offline on your PC. Zero accounts, zero uploads, zero external NuGet packages.

---

## 📊 Why CaptureMpg?

| Feature | **CaptureMpg** | CleanShot X | Windows Snipping Tool | ShareX |
| :--- | :---: | :---: | :---: | :---: |
| **Platform** | Windows 10/11 | macOS only | Windows 10/11 | Windows |
| **Floating CleanShot-style Pill Bar** | ✅ | ✅ | ❌ | ❌ |
| **Real Gaussian Blur Baked in PNG** | ✅ | ✅ | ❌ | ✅ |
| **Native WASAPI System Audio (No Stereo Mix)** | ✅ | ✅ | Partial | Needs plugin |
| **Multi-Monitor + Multi-Mic `.mpg` Recording** | ✅ | ❌ (`.mp4`/`.mov`) | ❌ (`.mp4`) | Complex setup |
| **Zero Cloud / Zero NuGet Dependencies** | ✅ | Paid / Cloud opt. | Built-in | Heavy plugins |
| **Open Source (MIT)** | ✅ | ❌ | ❌ | ✅ |

---

## 📦 Installation

### Prerequisites
1. **Windows 10 or Windows 11** (64-bit)
2. **[.NET 10 SDK / Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)**:
   ```powershell
   winget install Microsoft.DotNet.SDK.10
   ```
3. **FFmpeg** *(required only for `.mpg` screen recording; screenshot & PNG editing work without it)*:
   ```powershell
   winget install Gyan.FFmpeg
   # or with Scoop:
   scoop install ffmpeg
   ```

### Option 1: One-Command PowerShell Installer (Recommended)

Clone the repository and run the included installer script to publish Release binaries and create **Desktop** and **Start Menu** shortcuts:

```powershell
git clone https://github.com/dariogemi/CaptureMpg.git
cd CaptureMpg
powershell -ExecutionPolicy Bypass -File .\scripts\install.ps1
```

*(Pass `-CreateShortcut:$false` if you only want to build to `.\publish\` without shortcuts.)*

### Option 2: Run Directly from Source

```powershell
git clone https://github.com/dariogemi/CaptureMpg.git
cd CaptureMpg
dotnet run --project CaptureMpg\CaptureMpg.csproj -c Release
```

### Option 3: Prebuilt Portable ZIP (GitHub Releases)

Download the latest `CaptureMpg-win-x64.zip` from the [Releases](https://github.com/dariogemi/CaptureMpg/releases) page, extract it anywhere, and launch `CaptureMpg.exe`.

---

## ⌨️ Keyboard Shortcuts & Output Folders

| Shortcut | Context | Action |
| :--- | :--- | :--- |
| `Ctrl + Shift + A` | Global | Start frozen multi-monitor area capture |
| `Ctrl + Shift + R` | Global | Start / Stop `.mpg` screen recording |
| `Esc` / Right-Click | Area Selector | Cancel capture |
| `Ctrl + C` | Editor | Copy annotated PNG to clipboard |
| `Ctrl + S` | Editor | Quick-save PNG to Pictures |
| `Ctrl + Z` / `Ctrl + Y` | Editor | Undo / Redo |
| `Delete` | Editor | Remove selected annotation |

- **Saved PNGs**: `%USERPROFILE%\Pictures\CaptureMpg\CaptureMpg_yyyyMMdd_HHmmss.png`
- **Saved MPGs**: `%USERPROFILE%\Videos\CaptureMpg\CaptureMpg_yyyyMMdd_HHmmss.mpg`

---

## 🏗️ Architecture & Self-Verification

CaptureMpg is written in clean C# with **zero third-party NuGet dependencies**:

```text
CaptureMpg/
├── CaptureMpg.sln
├── CaptureMpg/
│   ├── Models/AnnotationModels.cs       # Vector & blur/pixelate annotation primitives
│   ├── Services/ImageRenderer.cs        # 3-pass LockBits Gaussian blur, pixelation, PNG & clipboard
│   ├── Services/ScreenCaptureService.cs # Multi-monitor bounds, virtual screen & crop
│   ├── Services/WasapiAudioService.cs   # Native Core Audio COM interop (loopback + capture)
│   ├── Services/ScreenRecorderService.cs# Multi-monitor gdigrab + MPEG-2/MP2 muxing
│   ├── Services/SelfTestRunner.cs       # Automated blur/arrow/clipboard/MPG verification
│   └── Views/                           # FloatingBarWindow, RegionSelectorForm, AnnotationEditorWindow
├── scripts/install.ps1                  # Windows Release publisher & shortcut installer
└── docs/assets/                         # Before/After showcase images
```

Run the built-in self-verification suite at any time:

```powershell
.\CaptureMpg\bin\Release\net10.0-windows\CaptureMpg.exe --verify .\verify_output
```

It generates a sample capture, applies Gaussian blur + arrow annotations, exports to PNG, verifies pixel-level sharpness reduction (>90%) and clipboard contents, enumerates monitors & WASAPI audio devices, and muxes a dual-audio `.mpg` sample.

---

## 🗺️ Roadmap

- [ ] Configurable global hotkeys UI
- [ ] Optional MP4 / GIF export presets alongside `.mpg`
- [ ] Numbered step callouts (`1`, `2`, `3`) in the annotation editor
- [ ] Recording region selection in addition to full-monitor selection

## 🤝 Contributing & License

Contributions, bug reports, and feature ideas are welcome! See [CONTRIBUTING.md](CONTRIBUTING.md).
Released under the [MIT License](LICENSE).

<div align="center">

**If CaptureMpg makes your Windows screenshots and recordings faster, consider giving it a ⭐ on GitHub!**

</div>
