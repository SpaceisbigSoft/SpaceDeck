#Requires -Version 7
<#
.SYNOPSIS
    Runs every test project (built before, Release), keeps the results as .trx files and checks that tests really ran.

.DESCRIPTION
    "dotnet test" passes when it finds no tests, e.g. after a test runner update that no longer recognises them. Each
    project therefore has a minimum number of tests that ran, a little under the real one: raise it as tests are added.

.EXAMPLE
    pwsh ./scripts/Invoke-Tests.ps1 -ResultsDir artifacts/test-results
#>
param([string]$ResultsDir = "artifacts/test-results")

$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $false # exit codes are checked here
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not [System.IO.Path]::IsPathRooted($ResultsDir)) { $ResultsDir = Join-Path $repoRoot $ResultsDir }

$minimum = @{
    "SpaceDeck.Core.Tests"      = 2290
    "SpaceDeck.Collector.Tests" = 295
    "SpaceDeck.App.Tests"       = 340
}

if (Test-Path -LiteralPath $ResultsDir) { Remove-Item -LiteralPath $ResultsDir -Recurse -Force } # never count old results
$problems = @()
foreach ($project in Get-ChildItem -Path (Join-Path $repoRoot "tests") -Filter *.csproj -Recurse -File) {
    $name = $project.BaseName
    dotnet test $project.FullName -c Release --no-build --logger "trx;LogFileName=$name.trx" --results-directory $ResultsDir
    if ($LASTEXITCODE -ne 0) { $problems += "${name}: tests failed." }

    $trx = Join-Path $ResultsDir "$name.trx"
    $ran = 0
    if (Test-Path -LiteralPath $trx) {
        $ran = [int]([xml](Get-Content -LiteralPath $trx -Raw)).TestRun.ResultSummary.Counters.executed
    }
    $least = $minimum[$name]
    if ($null -eq $least) { $problems += "${name}: no minimum number of tests set in scripts/Invoke-Tests.ps1." }
    elseif ($ran -lt $least) { $problems += "${name}: only $ran tests ran, expected at least $least." }
    Write-Host "${name}: $ran tests ran (at least $least expected)."
}
foreach ($name in $minimum.Keys) {
    if (-not (Test-Path -LiteralPath (Join-Path $ResultsDir "$name.trx"))) { $problems += "${name}: no results." }
}

$global:LASTEXITCODE = 0
if ($problems.Count -gt 0) { throw ($problems -join " ") }
