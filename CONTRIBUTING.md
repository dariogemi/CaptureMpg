# Contributing to CaptureMpg

Thank you for helping make **CaptureMpg** better!

## Prerequisites

- Windows 10 or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [FFmpeg](https://ffmpeg.org/) on `PATH` (for `.mpg` screen recording & muxing)

## Project Structure

- `CaptureMpg/Models/AnnotationModels.cs` — Annotation primitives (`Arrow`, `Blur`, `Pixelate`, `Rectangle`, `Highlight`, `Pen`, `Text`)
- `CaptureMpg/Services/ImageRenderer.cs` — Fast `LockBits` 3-pass Gaussian blur, pixelation, anti-aliased vector rendering, PNG export & clipboard copy
- `CaptureMpg/Services/ScreenCaptureService.cs` — Multi-monitor enumeration, virtual screen capture, cropping
- `CaptureMpg/Services/WasapiAudioService.cs` — Zero-dependency Core Audio COM interop for WASAPI system loopback and input devices
- `CaptureMpg/Services/ScreenRecorderService.cs` — Multi-monitor `gdigrab` + `.mpg` (`mpeg2video` + `mp2`) recording & audio muxing
- `CaptureMpg/Views/` — Floating toolbar, physical-pixel region selector overlay, and annotation editor

## Build & Self-Verification

```powershell
dotnet build CaptureMpg.sln -c Release
.\CaptureMpg\bin\Release\net10.0-windows\CaptureMpg.exe --verify ".\verify_output"
```

Verify that `verify_output\verify_report.txt` ends with `RESULT: PASS` before opening a pull request.
