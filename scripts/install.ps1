param(
    [switch]$CreateShortcut = $true,
    [string]$OutputDir = ""
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjPath = Join-Path $RepoRoot "CaptureMpg\CaptureMpg.csproj"
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot "publish"
}

Write-Host "=== CaptureMpg Windows Installer ===" -ForegroundColor Cyan

# 1. Check .NET SDK
$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnetCmd) {
    Write-Error ".NET SDK 10.0+ is required. Install it via: winget install Microsoft.DotNet.SDK.10"
    exit 1
}

$sdks = & dotnet --list-sdks
Write-Host "Detected .NET SDKs:" -ForegroundColor Gray
$sdks | ForEach-Object { Write-Host "  $_" -ForegroundColor Gray }

# 2. Check FFmpeg (required for .mpg screen recording)
$ffmpegCmd = Get-Command ffmpeg -ErrorAction SilentlyContinue
if (-not $ffmpegCmd) {
    Write-Warning "FFmpeg was not found in PATH. Screenshot & PNG annotation tools will work, while .mpg video recording requires FFmpeg."
    Write-Host "Install FFmpeg in one command:" -ForegroundColor Yellow
    Write-Host "  winget install Gyan.FFmpeg" -ForegroundColor White
    Write-Host "  # or: scoop install ffmpeg" -ForegroundColor Gray
} else {
    Write-Host "FFmpeg detected: $($ffmpegCmd.Source)" -ForegroundColor Green
}

# 3. Publish Release build
Write-Host "Building CaptureMpg (Release) -> $OutputDir ..." -ForegroundColor Cyan
& dotnet publish $ProjPath -c Release -o $OutputDir
if ($LASTEXITCODE -ne 0) {
    Write-Error "Build failed with exit code $LASTEXITCODE"
    exit $LASTEXITCODE
}

$ExePath = Join-Path $OutputDir "CaptureMpg.exe"
if (-not (Test-Path $ExePath)) {
    Write-Error "Expected binary not found at $ExePath"
    exit 1
}

Write-Host "Build succeeded: $ExePath" -ForegroundColor Green

# 4. Create Start Menu and Desktop shortcuts
if ($CreateShortcut) {
    $WshShell = New-Object -ComObject WScript.Shell

    $StartMenuDir = [Environment]::GetFolderPath("Programs")
    $StartShortcutPath = Join-Path $StartMenuDir "CaptureMpg.lnk"
    $StartShortcut = $WshShell.CreateShortcut($StartShortcutPath)
    $StartShortcut.TargetPath = $ExePath
    $StartShortcut.WorkingDirectory = $OutputDir
    $StartShortcut.Description = "CaptureMpg - Local Screenshot Annotator & MPG Screen Recorder"
    $StartShortcut.Save()
    Write-Host "Created Start Menu shortcut: $StartShortcutPath" -ForegroundColor Green

    $DesktopDir = [Environment]::GetFolderPath("Desktop")
    $DesktopShortcutPath = Join-Path $DesktopDir "CaptureMpg.lnk"
    $DesktopShortcut = $WshShell.CreateShortcut($DesktopShortcutPath)
    $DesktopShortcut.TargetPath = $ExePath
    $DesktopShortcut.WorkingDirectory = $OutputDir
    $DesktopShortcut.Description = "CaptureMpg - Local Screenshot Annotator & MPG Screen Recorder"
    $DesktopShortcut.Save()
    Write-Host "Created Desktop shortcut: $DesktopShortcutPath" -ForegroundColor Green
}

Write-Host ""
Write-Host "Installation complete! Launch CaptureMpg from your Desktop/Start Menu or run:" -ForegroundColor Cyan
Write-Host "  `"$ExePath`"" -ForegroundColor White
