<#
.SYNOPSIS
    Saves pictures of SpaceDeck's windows, sidebar, cooler screen and dialogs, with made-up readings, and a report.

.DESCRIPTION
    Builds tools\SpaceDeck.Pictures and runs it. It needs no running SpaceDeck and doesn't touch one: its settings are in a
    temporary folder, its readings are invented, and no window, tray icon or sound appears. FanControl, the collector service
    and the PC's devices are left alone. Nothing here is part of the installer.

    Everything lands in artifacts\ (ignored by git):
      artifacts\pictures\<version>\<new or classic>\<situation>\<skin>\<name>.png
      artifacts\pictures\<version>\report.txt    binding errors, missing resources, exceptions, texts that are cut off or overlap

    Situations: calm (gaming), trouble, cooler (only the cooler is silent; just the places that say so), full
    (full load, scrolled lists and the choice of cooler displays; new look only), devices and devicestrouble (the Devices
    dashboard, new look only), stopped (no readings), gone (the graphics card), starting.

.PARAMETER Jobs
    Only these, e.g. "new-calm,classic-calm". A job is a look and a situation.

.PARAMETER Only
    Only pictures whose path contains one of these texts, e.g. "sidebar,1320-overview" or "Nord".

.PARAMETER Tag
    Draws an older version instead: its source is taken from git into artifacts\pictures-source, never into this folder.
    With pictures of this version there already, the classic look of both is compared (compare.txt in this version's classic
    folder).

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Make-Pictures.ps1

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Make-Pictures.ps1 -Tag v0.2.3
#>
param(
    [string]$Jobs = "",
    [string]$Only = "",
    [string]$Tag = "",
    [int]$Parallel = 3
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repoRoot "artifacts"
$pictures = Join-Path $artifacts "pictures"
if ($Tag -and $Tag -notmatch '^[0-9A-Za-z][0-9A-Za-z._-]*$') { throw "Not a tag: '$Tag'" }

function Get-Version([string]$Root) {
    ([xml](Get-Content -LiteralPath (Join-Path $Root "Directory.Build.props") -Raw)).Project.PropertyGroup.Version
}

$source = $repoRoot
if ($Tag) {
    $source = Join-Path $artifacts "pictures-source\$Tag"
    if (-not (Test-Path -LiteralPath (Join-Path $source "Directory.Build.props"))) {
        New-Item -ItemType Directory -Force -Path $source | Out-Null
        $zip = Join-Path $artifacts "pictures-source\$Tag.zip"
        git -C $repoRoot archive --format=zip -o $zip $Tag
        if ($LASTEXITCODE -ne 0) { throw "git doesn't have '$Tag'. Get it with: git fetch origin tag $Tag" }
        Expand-Archive -LiteralPath $zip -DestinationPath $source -Force
        Remove-Item -LiteralPath $zip
    }
    # The tool as it is now, built against that version.
    $target = Join-Path $source "tools\SpaceDeck.Pictures"
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    foreach ($file in "Program.cs", "SpaceDeck.Pictures.csproj") {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "SpaceDeck.Pictures\$file") -Destination $target -Force
    }
}

$version = Get-Version $source
# Its own build folder: a SpaceDeck running from src\...\bin would hold the files there.
$build = Join-Path $artifacts "pictures-build\$version"
Write-Host "Building SpaceDeck $version..."
dotnet build (Join-Path $source "tools\SpaceDeck.Pictures\SpaceDeck.Pictures.csproj") -c Release --artifacts-path $build --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "The build failed." }

$out = Join-Path $pictures $version
if (-not $Jobs -and -not $Only -and (Test-Path -LiteralPath $out)) {
    Remove-Item -LiteralPath $out -Recurse -Force # no pictures of an earlier run among the new ones
}

$exe = Join-Path $build "bin\SpaceDeck.Pictures\release\SpaceDeck.Pictures.exe"
$arguments = @("--out", $out, "--parallel", $Parallel)
if ($Jobs) { $arguments += @("--jobs", $Jobs) }
if ($Only) { $arguments += @("--only", $Only) }
& $exe @arguments
$code = $LASTEXITCODE

$current = Join-Path $pictures "$(Get-Version $repoRoot)\classic"
if ($Tag -and (Test-Path -LiteralPath $current) -and (Test-Path -LiteralPath (Join-Path $out "classic"))) {
    & $exe --compare $current (Join-Path $out "classic")
}

exit $code
