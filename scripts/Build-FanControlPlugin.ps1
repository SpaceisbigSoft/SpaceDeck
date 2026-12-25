#Requires -Version 5.1
<#
.SYNOPSIS
    Builds SpaceDeck's FanControl plugin and zips it for a release: FanControl.LianLi-SpaceDeck-<version>.zip.

.DESCRIPTION
    The cooler screen, the Lian Li cooler readings and the screen ring need SpaceDeck's FanControl plugin, which the
    MSI doesn't install (FanControl loads its own plugins). This clones the plugin fork into a temporary folder
    (outside this repo, so its Directory.*.props and global.json don't apply), checks out the pinned commit, builds it
    as the fork's own CI does - the Lighting variant named FanControl.LianLi-SpaceDeck - and writes the zip (the
    DLL, a read-me, and the fork's LICENSE, THIRD-PARTY-NOTICES.txt and SPACEDECK.md) to OutDir. When OutDir has a SHA256SUMS.txt (Build-Installer.ps1 writes one), the zip's checksum is
    added to it. Needs git and the .NET 9 SDK (the fork's global.json pins SDK 9).

    The commit that ships is pinned in scripts\FanControlPlugin.commit (a full 40-character SHA, reviewed like any
    other change): releases never build whatever a branch happens to point at. To ship a newer plugin, put the new
    commit's SHA in that file (see README, Releasing).

    The plugin's version is 2.0.<commits up to that commit>, so one commit always gets one version.

.PARAMETER OutDir
    Where the zip goes. Default: artifacts\installer (beside the MSI).

.PARAMETER Commit
    The fork's commit to build, as a full 40-character SHA. Default: the one in scripts\FanControlPlugin.commit
    (what ships).

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-FanControlPlugin.ps1 -OutDir artifacts\plugin-test
#>
param(
    [string]$OutDir = "",
    [string]$Commit = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $repoRoot "artifacts\installer" }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir = (Resolve-Path -LiteralPath $OutDir).Path
if (-not $Commit) {
    # The first line that isn't blank or a # comment.
    $pinFile = Join-Path $PSScriptRoot "FanControlPlugin.commit"
    $Commit = Get-Content -LiteralPath $pinFile | Where-Object { $_ -notmatch '^\s*(#|$)' } | Select-Object -First 1
    if ($Commit) { $Commit = $Commit.Trim() }
}
if ($Commit -notmatch '^[0-9a-fA-F]{40}$') { throw "The FanControl plugin commit must be a full 40-character SHA (got '$Commit')." }
$Commit = $Commit.ToLowerInvariant()

$temp = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$work = Join-Path $temp ("spacedeck-fancontrol-plugin-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$clone = Join-Path $work "source"
$built = Join-Path $work "built"
$staging = Join-Path $work "zip"

git clone --quiet --no-checkout https://github.com/SpaceisbigSoft/SpaceDeck.FanControl.LianLi.git $clone
if ($LASTEXITCODE -ne 0) { throw "Cloning the FanControl plugin failed." }
git -C $clone checkout --quiet --detach $Commit
if ($LASTEXITCODE -ne 0) { throw "Checking out the FanControl plugin's commit $Commit failed." }
$head = (git -C $clone rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $head -ne $Commit) { throw "The FanControl plugin checkout is at '$head', not the pinned $Commit." }
$count = (git -C $clone rev-list --count HEAD).Trim()
$sha = (git -C $clone rev-parse --short HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or -not $count -or -not $sha) { throw "Reading the FanControl plugin's commit failed." }
$pluginVersion = "2.0.$count"

Push-Location -LiteralPath $clone
try {
    dotnet build src/FanControl.LianLi/FanControl.LianLi.csproj -c Release -o $built `
        -p:EnableLighting=true -p:AssemblyName=FanControl.LianLi-SpaceDeck `
        "-p:Version=$pluginVersion" "-p:InformationalVersion=$pluginVersion+$sha"
    if ($LASTEXITCODE -ne 0) { throw "Building the FanControl plugin failed." }
} finally {
    Pop-Location
}

New-Item -ItemType Directory -Force -Path $staging | Out-Null
Copy-Item -LiteralPath (Join-Path $built "FanControl.LianLi-SpaceDeck.dll") -Destination $staging
# The MIT license asks for its text and the author's name in every copy. A missing file stops the build.
Copy-Item -LiteralPath (Join-Path $clone "LICENSE") -Destination (Join-Path $staging "LICENSE.txt")
foreach ($file in "THIRD-PARTY-NOTICES.txt", "SPACEDECK.md") { Copy-Item -LiteralPath (Join-Path $clone $file) -Destination $staging }
@(
    "SpaceDeck's FanControl plugin $pluginVersion (SpaceisbigSoft/SpaceDeck.FanControl.LianLi, commit $sha)"
    "Based on FanControl.LianLi by Lewis Gibson (github.com/lewisgibson/FanControl.LianLi), MIT license: see LICENSE.txt."
    ""
    "Needed for SpaceDeck's cooler screen, Lian Li cooler readings and screen ring lighting (Lian Li GA II LCD)."
    ""
    "BEFORE YOU INSTALL"
    "1. Update FanControl. The plugin needs V245 or newer; an older FanControl then shows no sensors at all."
    "2. FanControl must be in a folder that only administrators can change, such as Program Files."
    "3. Close L-Connect and keep it from starting with Windows. It and this plugin can't run at the same time."
    ""
    "INSTALL"
    "In FanControl, use the Install plugin button and choose FanControl.LianLi-SpaceDeck.dll. FanControl loads it at once."
    "If you had the original Lian Li plugin, this one takes over its devices."
    ""
    "CHECK YOUR COOLING AFTERWARDS, EVERY TIME YOU INSTALL OR UPDATE"
    "1. The Lian Li controls can be switched off and without their curves. Switch them on, choose their curves again,"
    "   and save the profile."
    "2. Galahad II Vision LCD (the GA II LCD among them): the pump follows the motherboard header its pump cable is"
    "   plugged into, usually Pump Fan. In FanControl, give that header a curve with a minimum of 60 %. In the BIOS, set"
    "   it to a fixed high speed, or to a curve that reaches full speed well before the CPU's limit: the pump follows"
    "   the BIOS while FanControl isn't running."
    "   Galahad II Trinity: the pump keeps the last speed it was given, so never let its curve go below 60 %."
    "3. Radiator fans: use the higher of coolant and CPU temperature (a Mix curve with Max). If the cooler's USB"
    "   connection hangs, the coolant reading is gone, and a curve that uses only that no longer controls the fans."
    "4. Look at the fan and pump speeds: they must all turn."
    ""
    "KNOWN PROBLEM"
    "Moving pictures on the cooler's screen can hang its USB connection. The screen freezes and the coolant reading is"
    "gone. The pump went on in every hang seen so far, but check it: IF THE PUMP DOESN'T TURN, SHUT THE PC DOWN AT ONCE."
    "SpaceDeck 0.3.0 and later offers 'Restart cooler USB' (Screens, Cooler screen; in the classic look 'Fix...' in the"
    "notice bar). It worked in three real hangs. It refuses while the motherboard's pump header reads less than 1,500 RPM"
    "or the CPU is hot. If it refuses or doesn't help, shut the PC down."
    ""
    "Screen ring in OpenRGB: Settings -> SDK Client, add 127.0.0.1 port 6743, check Save Connection."
) | Set-Content -LiteralPath (Join-Path $staging "READ ME.txt") -Encoding utf8

$zipName = "FanControl.LianLi-SpaceDeck-$pluginVersion.zip"
$zip = Join-Path $OutDir $zipName
if (Test-Path -LiteralPath $zip) { throw "$zip exists already; a release file is never overwritten." }
Compress-Archive -Path (Join-Path $staging "*") -DestinationPath $zip
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()

$sums = Join-Path $OutDir "SHA256SUMS.txt"
if (Test-Path -LiteralPath $sums) {
    # Same format as sha256sum: "<hash>  <file name>"
    Add-Content -LiteralPath $sums -Value "$hash  $zipName" -Encoding ascii
}

Write-Host "Plugin commit $Commit"
Write-Host "$zip"
Write-Host "SHA-256 $hash"
