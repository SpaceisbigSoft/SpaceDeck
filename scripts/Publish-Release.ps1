#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes self-contained release builds of SpaceDeck (no .NET install needed on the target PC).

.DESCRIPTION
    Produces two folders, the input for the installer (Phase 11):

      <OutDir>\App        SpaceDeck.exe (the app) with its own .NET runtime, WPF and ASP.NET Core
      <OutDir>\Collector  SpaceDeck.Collector.exe (the service), SpaceDeck.GpuHost.exe (its GPU reader) and
                          spacedeck-cli.exe, sharing one .NET runtime

    The GPU reader and the CLI share the collector's folder: they use the same libraries (Core + LibreHardwareMonitor),
    so every file they have in common is identical, and the collector starts the GPU reader from its own folder
    (docs/GPU-READER.md). Debug symbols are embedded in the DLLs (stack traces keep line numbers) and only
    English resources ship.

    The .NET runtime in both folders is the one that comes with the SDK; Windows Update never patches it. Its version is
    printed, and one older than MinRuntime (the latest .NET security update) stops the build.

.PARAMETER Version
    Release version, e.g. 0.3.0 or 0.2.90-beta. Defaults to the <Version> in Directory.Build.props.

.PARAMETER MinRuntime
    Oldest .NET runtime that may ship. Raise it with each .NET security update.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Publish-Release.ps1 -Version 0.1.0
#>
param(
    [string]$Version = "",
    [string]$OutDir = "",
    [string]$Runtime = "win-x64",
    [version]$MinRuntime = "10.0.16"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $repoRoot "artifacts/publish" }
# .NET resolves a relative path from where the process started, not from PowerShell's current folder.
if (-not [System.IO.Path]::IsPathRooted($OutDir)) { $OutDir = Join-Path (Get-Location -PSProvider FileSystem).ProviderPath $OutDir }
$OutDir = [System.IO.Path]::GetFullPath($OutDir)

$common = @(
    "-c", "Release",
    "-r", $Runtime,
    "--self-contained", "true",
    "-p:DebugType=embedded",
    "-p:SatelliteResourceLanguages=en",
    "--nologo"
)
if ($Version) {
    # "0.2.90-beta" -> assembly/file version 0.2.90; the full text becomes the product (informational) version.
    $numeric = ($Version -split '[-+]')[0]
    $common += @("-p:Version=$Version", "-p:AssemblyVersion=$numeric", "-p:FileVersion=$numeric")
}

& (Join-Path $PSScriptRoot "Clear-OutputFolder.ps1") -Path $OutDir # refuses a folder with files of someone else

$targets = @(
    @{ Project = "src/SpaceDeck.App/SpaceDeck.App.csproj";             Dest = "App";       Exe = "SpaceDeck" },
    @{ Project = "src/SpaceDeck.Collector/SpaceDeck.Collector.csproj"; Dest = "Collector"; Exe = "SpaceDeck.Collector" },
    @{ Project = "src/SpaceDeck.GpuHost/SpaceDeck.GpuHost.csproj";     Dest = "Collector"; Exe = "SpaceDeck.GpuHost" },
    @{ Project = "src/SpaceDeck.Cli/SpaceDeck.Cli.csproj";             Dest = "Collector"; Exe = "spacedeck-cli" }
)

foreach ($t in $targets) {
    $project = Join-Path $repoRoot $t.Project
    $dest = Join-Path $OutDir $t.Dest
    Write-Host "Publishing $($t.Project) -> $dest"
    dotnet publish $project @common -o $dest
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $($t.Project)." }
}

# Each program's runtimeconfig.json names the .NET frameworks published with it.
foreach ($t in $targets) {
    $config = Join-Path (Join-Path $OutDir $t.Dest) "$($t.Exe).runtimeconfig.json"
    if (-not (Test-Path -LiteralPath $config)) { throw "Missing $config; can't check the bundled .NET version." }
    $frameworks = @((Get-Content -LiteralPath $config -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks | Where-Object { $_ })
    if ($frameworks.Count -eq 0) { throw "$config lists no bundled .NET runtime; the build isn't self-contained." }
    foreach ($f in $frameworks) {
        Write-Host ("{0,-20} {1} {2}" -f $t.Exe, $f.name, $f.version)
        if ([version](($f.version -split '-')[0]) -lt $MinRuntime) {
            throw "$($t.Exe) would ship $($f.name) $($f.version); $MinRuntime or later is needed. Install the latest .NET 10 SDK and build again."
        }
    }
}

foreach ($d in @("App", "Collector")) {
    $folder = Join-Path $OutDir $d
    $size = (Get-ChildItem -LiteralPath $folder -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB
    Write-Host ("{0,-10} {1,6:N0} MB  {2}" -f $d, $size, $folder)
}
