param(
    [string]$Version = "0.1.0",
    [string]$OutputDir = "dist",
    [switch]$SkipRestore
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
Push-Location $RepoRoot

try {
    $DistFull = Join-Path $RepoRoot $OutputDir
    if (Test-Path $DistFull) {
        Remove-Item -Recurse -Force $DistFull
    }
    New-Item -ItemType Directory -Force -Path $DistFull | Out-Null

    if (-not $SkipRestore) {
        Write-Host "Restoring packages for win-x64..." -ForegroundColor Cyan
        dotnet restore ConfigDeck.sln --configfile nuget.config --packages .nuget_packages -r win-x64
        if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed." }
    }

    $StandaloneDir = Join-Path $DistFull "_standalone"
    $PortableRoot = Join-Path $DistFull "portable\ConfigDeck"
    $PortableZip = Join-Path $DistFull "ConfigDeck-$Version-win-x64-portable.zip"
    $InstallerOut = Join-Path $DistFull "_installer"

    Write-Host "Publishing self-contained single-file ConfigDeck.exe..." -ForegroundColor Cyan
    dotnet publish src/ConfigDeck.App/ConfigDeck.App.csproj `
        --no-restore `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -m:1 `
        -p:UseSharedCompilation=false `
        -o $StandaloneDir
    if ($LASTEXITCODE -ne 0) { throw "ConfigDeck.App publish failed." }

    # 1. Standalone single-file executable
    Copy-Item (Join-Path $StandaloneDir "ConfigDeck.exe") (Join-Path $DistFull "ConfigDeck.exe")

    # 2. Portable folder + ZIP
    New-Item -ItemType Directory -Force -Path $PortableRoot | Out-Null
    Copy-Item (Join-Path $StandaloneDir "ConfigDeck.exe") (Join-Path $PortableRoot "ConfigDeck.exe")
    @"
ConfigDeck $Version — Portable Windows Build (win-x64)
======================================================

How to run:
  Double-click ConfigDeck.exe. No installation, IDE, internet connection,
  or separate .NET runtime is required.

Where your data is stored:
  Profiles, backups, and settings are kept locally in:
  %LOCALAPPDATA%\ConfigDeck

Safety note:
  Deleting this folder removes only the ConfigDeck executable. Your game
  configuration files and local backups remain untouched.
"@ | Set-Content -Path (Join-Path $PortableRoot "README-PORTABLE.txt") -Encoding UTF8

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path $PortableZip) { Remove-Item -Force $PortableZip }
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $PortableRoot,
        $PortableZip,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false)

    # 3. Per-user Windows Installer (embeds portable ZIP payload; requires no admin rights)
    Write-Host "Publishing ConfigDeck-Setup-$Version-win-x64.exe..." -ForegroundColor Cyan
    dotnet publish src/ConfigDeck.Installer/ConfigDeck.Installer.csproj `
        --no-restore `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        "-p:EmbeddedPayloadZip=$PortableZip" `
        -m:1 `
        -p:UseSharedCompilation=false `
        -o $InstallerOut
    if ($LASTEXITCODE -ne 0) { throw "ConfigDeck.Installer publish failed." }

    Copy-Item (Join-Path $InstallerOut "ConfigDeck-Setup-$Version-win-x64.exe") `
              (Join-Path $DistFull "ConfigDeck-Setup-$Version-win-x64.exe")

    Remove-Item -Recurse -Force $StandaloneDir
    Remove-Item -Recurse -Force $InstallerOut

    Write-Host "`nRelease artifacts created in '$OutputDir':" -ForegroundColor Green
    Get-ChildItem $DistFull | Select-Object Name, Length
}
finally {
    Pop-Location
}
