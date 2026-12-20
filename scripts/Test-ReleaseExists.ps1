#Requires -Version 7
<#
.SYNOPSIS
    True when the GitHub release v<Version> exists, false when GitHub says it doesn't. Stops with an error otherwise.

.DESCRIPTION
    Used by .github/workflows/build.yml. A failed call (network, rate limit, GitHub outage) is not "no release": taking it
    for one would publish a version again. Tried three times, then the run fails and nothing is published.

.EXAMPLE
    pwsh ./scripts/Test-ReleaseExists.ps1 -Version 0.2.1
#>
param([Parameter(Mandatory = $true)][string]$Version)

$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $false # exit codes are checked here

foreach ($wait in 5, 15, 0) {
    $answer = (@(gh release view "v$Version" --json tagName 2>&1) | ForEach-Object { "$_" }) -join " "
    $code = $LASTEXITCODE
    $global:LASTEXITCODE = 0 # a "no" must not fail the workflow step that asked
    if ($code -eq 0) { return $true }
    if ($answer.Trim() -eq "release not found") { return $false } # gh's own words for GitHub's 404
    Write-Host "Couldn't look up release v${Version}: $answer"
    if ($wait -gt 0) { Start-Sleep -Seconds $wait }
}
throw "Couldn't find out whether release v$Version exists; nothing was published. Run the workflow again."
