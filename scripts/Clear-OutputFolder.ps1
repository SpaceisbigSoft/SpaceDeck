#Requires -Version 5.1
<#
.SYNOPSIS
    Empties a build script's output folder: deletes it and makes it again. Refuses a folder that isn't one.

.DESCRIPTION
    Publish-Release.ps1 and Invoke-Tests.ps1 take a folder as a parameter and start with an empty one. A mistyped path
    must not cost someone their files, so a folder that has anything in it is only deleted when it is inside this
    repository's artifacts folder, or when an earlier run made it (it then has the marker file this script leaves).

.EXAMPLE
    .\scripts\Clear-OutputFolder.ps1 -Path artifacts\publish
#>
param([Parameter(Mandatory = $true)][string]$Path)

$ErrorActionPreference = "Stop"
$markerName = ".spacedeck-output"
$separator = [System.IO.Path]::DirectorySeparatorChar
$artifacts = [System.IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $PSScriptRoot) "artifacts")) + $separator
$full = [System.IO.Path]::GetFullPath($Path)
if ($full -eq [System.IO.Path]::GetPathRoot($full)) { throw "$full is a whole drive, not an output folder." }
$full = $full.TrimEnd('\', '/')
$marker = Join-Path $full $markerName

if (Test-Path -LiteralPath $full) {
    $item = Get-Item -LiteralPath $full -Force
    if (-not $item.PSIsContainer) { throw "$full is a file, not a folder." }
    if ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) { throw "$full is a link; give the folder itself." }
    $isEmpty = -not (Get-ChildItem -LiteralPath $full -Force | Select-Object -First 1)
    $isOurs = $full.StartsWith($artifacts, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $marker -PathType Leaf)
    if (-not $isEmpty -and -not $isOurs) {
        throw "$full has files in it that this script didn't make, so nothing was deleted. Choose a new or empty folder."
    }
    Remove-Item -LiteralPath $full -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $full | Out-Null
Set-Content -LiteralPath $marker -Value "Made by SpaceDeck's build scripts. They delete this folder and everything in it on their next run." -Encoding ascii
