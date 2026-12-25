#Requires -Version 7
<#
.SYNOPSIS
    Stops with an error when CHANGELOG.md isn't ready for publishing a version.

.DESCRIPTION
    Used by .github/workflows/build.yml. The files of a published version are never replaced, so a slip can't be taken
    back quietly. A release needs, in CHANGELOG.md:
    - a section "## [<version>] - yyyy-MM-dd": a real date is the sign that the owner wants it out ("unreleased" isn't one);
    - no note to ourselves left in it (<!-- ... -->);
    - the sentence "The FanControl plugin in this release is 2.0.<n>." With -PluginVersion, <n> must be the version that
      was built from scripts/FanControlPlugin.commit, so a plugin nobody meant to ship can't go out by itself.

.EXAMPLE
    pwsh ./scripts/Test-ReleaseReady.ps1 -Version 0.3.0

.EXAMPLE
    pwsh ./scripts/Test-ReleaseReady.ps1 -Version 0.3.0 -PluginVersion 2.0.180
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$PluginVersion = "",
    [string]$Changelog = (Join-Path (Split-Path -Parent $PSScriptRoot) "CHANGELOG.md")
)

$ErrorActionPreference = "Stop"
$text = (Get-Content -LiteralPath $Changelog -Raw -Encoding utf8) -replace "`r", ""
$section = [regex]::Match($text, "(?ms)^## \[$([regex]::Escape($Version))\](?<rest>[^\n]*)\n(?<body>.*?)(?=^## \[|\z)")
if (-not $section.Success) { throw "CHANGELOG.md has no section for $Version." }

$heading = [regex]::Match($section.Groups['rest'].Value, '^ - (?<date>\d{4}-\d{2}-\d{2})\s*$')
$date = [datetime]::MinValue
if (-not $heading.Success -or -not [datetime]::TryParseExact($heading.Groups['date'].Value, 'yyyy-MM-dd',
        [cultureinfo]::InvariantCulture, [System.Globalization.DateTimeStyles]::None, [ref]$date)) {
    throw "The CHANGELOG.md heading of $Version has no release date ('$($section.Groups['rest'].Value.Trim(' ', '-'))'). Write '## [$Version] - yyyy-MM-dd' when it may be published."
}

$body = $section.Groups['body'].Value -replace '\s+', ' '
if ($body.Contains('<!--')) { throw "The CHANGELOG.md section for $Version still has a note to ourselves in it (<!-- ... -->)." }

$named = @([regex]::Matches($body, 'The FanControl plugin in this release is (?<v>\d+\.\d+\.\d+)\b') | ForEach-Object { $_.Groups['v'].Value })
if ($named.Count -ne 1) {
    throw "The CHANGELOG.md section for $Version must say once which plugin ships: 'The FanControl plugin in this release is 2.0.<n>.'"
}
if ($PluginVersion -and $named[0] -ne $PluginVersion) {
    throw "CHANGELOG.md says $Version ships the FanControl plugin $($named[0]), but $PluginVersion was built (scripts/FanControlPlugin.commit)."
}

Write-Host "CHANGELOG.md is ready for $Version (dated $($heading.Groups['date'].Value), FanControl plugin $($named[0]))."
