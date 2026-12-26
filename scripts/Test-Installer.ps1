#Requires -Version 7
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Installs the SpaceDeck MSI silently, checks it, and uninstalls it again. Used by .github/workflows/build.yml.

.DESCRIPTION
    1. With -PreviousMsi (an older release), installs that first, so step 2 is an upgrade. Settings of the service and of
       the app are written and history is collected: after the upgrade and after uninstalling they must still be there.
    2. Installs -Msi, then checks: every file of the MSI is there, one SpaceDeck entry in Apps at the new version, the SpaceDeckCollector service
       Running, its pipe answering, and %ProgramData%\SpaceDeck locked down (Users may only read).
    3. Uninstalls, then checks: the "start with Windows" entry, the service, the Apps entry and C:\Program Files\SpaceDeck are gone, and
       %ProgramData%\SpaceDeck (settings, history, logs) is still there.
    Sensors aren't checked: a runner or VM has no PawnIO and little hardware to read. The installer doesn't need PawnIO
    (without it, only the finish page's text changes).
    msiexec logs (and the collector's own logs, on failure) go to -LogDir.
    Run it on a test PC or VM only: it removes an installed SpaceDeck at the end.

.EXAMPLE
    pwsh ./scripts/Test-Installer.ps1 -Msi artifacts\installer\SpaceDeck-0.2.3-x64.msi -PreviousMsi SpaceDeck-0.2.2-x64.msi
#>
param(
    [Parameter(Mandatory = $true)][string]$Msi,
    [string]$PreviousMsi = '',
    [string]$LogDir = (Join-Path (Get-Location) 'artifacts\msi-logs')
)

$ErrorActionPreference = 'Stop'
$serviceName = 'SpaceDeckCollector'
$pipeName = 'SpaceDeck' # ProtocolInfo.PipeName
$installDir = Join-Path $env:ProgramFiles 'SpaceDeck'
$dataDir = Join-Path $env:ProgramData 'SpaceDeck'
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$LogDir = (Resolve-Path -LiteralPath $LogDir).Path

function Get-MsiVersion([string]$Path) {
    if ((Split-Path -Leaf $Path) -notmatch '^SpaceDeck-(\d+\.\d+\.\d+)') { throw "Not a SpaceDeck MSI name: $Path" }
    [version]$Matches[1]
}

function Invoke-Msiexec([string]$Action, [string]$Package, [string]$Log) {
    $logPath = Join-Path $LogDir $Log
    foreach ($wait in 30, 60, 0) {
        $p = Start-Process -FilePath msiexec.exe -Wait -PassThru `
            -ArgumentList @($Action, "`"$Package`"", '/qn', '/norestart', '/l*v', "`"$logPath`"")
        # 1618: another installation (e.g. Windows Update on a fresh runner) is running; try again shortly.
        if ($p.ExitCode -ne 1618 -or $wait -eq 0) { break }
        Write-Host "msiexec $Action is waiting for another installation to finish..."
        Start-Sleep -Seconds $wait
    }
    # 3010: done, but a restart is needed to finish.
    if ($p.ExitCode -notin 0, 3010) { throw "msiexec $Action $(Split-Path -Leaf $Package) failed with exit code $($p.ExitCode) (log: $Log)." }
    Write-Host "msiexec $Action $(Split-Path -Leaf $Package): exit code $($p.ExitCode)"
}

# Apps ("Programs and Features") entries named SpaceDeck: exactly one while installed, so an upgrade replaced the old one.
function Get-UninstallEntries {
    @(Get-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
        Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -eq 'SpaceDeck' })
}

function Wait-Until([string]$What, [int]$Seconds, [scriptblock]$Check) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while (-not (& $Check)) {
        if ((Get-Date) -gt $deadline) { throw "$What (waited $Seconds s)." }
        Start-Sleep -Seconds 2
    }
}

# True when the collector's pipe accepts a client and sends something (its Hello comes first).
function Test-Pipe {
    $pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', $pipeName, [System.IO.Pipes.PipeDirection]::InOut)
    try {
        $pipe.Connect(5000)
        $buffer = [byte[]]::new(1)
        $read = $pipe.ReadAsync($buffer, 0, 1)
        $answered = $read.Wait(10000)
        if ($answered -and $read.Result -eq 1) { return $true }
        Write-Host "Pipe connected, but $(if ($answered) { 'closed again' } else { 'nothing came for 10 s' })."
        return $false
    } catch {
        Write-Host "Pipe not answering yet: $($_.Exception.Message)"
        return $false
    } finally {
        $pipe.Dispose()
    }
}

function Assert-Installed([version]$Expected) {
    $entries = Get-UninstallEntries
    if ($entries.Count -ne 1) { throw "Expected one SpaceDeck entry in Apps, found $($entries.Count): $($entries.DisplayVersion -join ', ')." }
    if ([version]$entries[0].DisplayVersion -ne $Expected) { throw "Apps shows SpaceDeck $($entries[0].DisplayVersion), expected $Expected." }
    foreach ($exe in 'SpaceDeck.exe', 'Collector\SpaceDeck.Collector.exe', 'Collector\SpaceDeck.GpuHost.exe', 'Collector\spacedeck-cli.exe') {
        if (-not (Test-Path -LiteralPath (Join-Path $installDir $exe))) { throw "$exe is missing in $installDir." }
    }

    Wait-Until "The $serviceName service isn't installed" 10 { $null -ne (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) }
    Wait-Until "The $serviceName service didn't reach Running" 60 {
        (Get-Service -Name $serviceName).Status -eq 'Running'
    }
    Wait-Until "The collector's pipe \\.\pipe\$pipeName doesn't answer" 90 { Test-Pipe }
    Write-Host "SpaceDeck $Expected installed; $serviceName is Running and its pipe answers."

    # DataDirectorySecurity: a protected ACL where Users, Authenticated Users and Everyone may only read.
    Wait-Until "$dataDir wasn't created" 30 { Test-Path -LiteralPath $dataDir }
    $acl = Get-Acl -LiteralPath $dataDir
    if (-not $acl.AreAccessRulesProtected) { throw "$dataDir still inherits its permissions from $env:ProgramData." }
    # Write, Delete, ChangePermissions, TakeOwnership, GenericWrite, GenericAll
    $writeMask = 0x116 -bor 0x10000 -bor 0x40000 -bor 0x80000 -bor 0x40000000 -bor 0x10000000
    $broad = 'S-1-5-32-545', 'S-1-5-11', 'S-1-1-0'
    $open = @($acl.Access | Where-Object {
            $_.AccessControlType -eq 'Allow' -and ([int]$_.FileSystemRights -band $writeMask) -ne 0 -and
            $_.IdentityReference.Translate([System.Security.Principal.SecurityIdentifier]).Value -in $broad
        })
    if ($open.Count -gt 0) { throw "$dataDir lets $($open.IdentityReference -join ', ') write." }
    Write-Host "$dataDir is locked down."
}

# Every file in the MSI is on the PC with the MSI's content: an upgrade can leave one out (see REINSTALLMODE in Package.wxs).
function Assert-AllFiles([string]$Package) {
    $unpacked = Join-Path ([System.IO.Path]::GetTempPath()) "SpaceDeck-msi-$([guid]::NewGuid().ToString('N'))"
    $p = Start-Process -FilePath msiexec.exe -Wait -PassThru -ArgumentList @('/a', "`"$Package`"", '/qn', "TARGETDIR=`"$unpacked`"")
    if ($p.ExitCode -ne 0) { throw "msiexec /a failed with exit code $($p.ExitCode)." }
    $exe = @(Get-ChildItem -LiteralPath $unpacked -Recurse -File -Filter SpaceDeck.exe)
    if ($exe.Count -ne 1) { throw "Expected one SpaceDeck.exe in the unpacked MSI, found $($exe.Count)." }
    $root = $exe[0].DirectoryName
    $files = @(Get-ChildItem -LiteralPath $root -Recurse -File)
    $wrong = @(foreach ($file in $files) {
            $name = [System.IO.Path]::GetRelativePath($root, $file.FullName)
            $installed = Join-Path $installDir $name
            if (-not (Test-Path -LiteralPath $installed)) { "$name (missing)" }
            elseif ((Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) { "$name (another version)" }
        })
    if ($wrong.Count -gt 0) { throw "$($wrong.Count) of $($files.Count) files aren't as in the MSI: $(($wrong | Select-Object -First 20) -join ', ')." }
    Write-Host "All $($files.Count) files of the MSI are installed."
}

# Something to lose: settings of the service and of the app, and the history the old version has saved so far.
function New-UserData {
    # A service setting that isn't the default. Owned by Administrators, or the service would set the file aside.
    $config = Join-Path $dataDir 'collector.json'
    Stop-Service -Name $serviceName -Force
    Set-Content -LiteralPath $config -Value '{ "Collector": { "PollIntervalMs": 1500 } }' -Encoding utf8NoBOM
    icacls.exe $config /setowner '*S-1-5-32-544' /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls failed for $config." }

    # The app isn't started here, so its folder is only checked for being left alone.
    $appDir = Join-Path $env:APPDATA 'SpaceDeck'
    $settings = Join-Path $appDir 'settings.json'
    if (-not (Test-Path -LiteralPath $settings)) {
        New-Item -ItemType Directory -Force -Path $appDir | Out-Null
        Set-Content -LiteralPath $settings -Value "{ `"InstallerTest`": `"$([guid]::NewGuid())`" }" -Encoding utf8NoBOM
    }

    Start-Service -Name $serviceName
    Start-Sleep -Seconds 20 # some history with the new interval
    Stop-Service -Name $serviceName -Force # everything written; the MSI starts the new service itself
    $history = @{}
    Get-ChildItem -LiteralPath (Join-Path $dataDir 'history') -Filter *.sdh -File -ErrorAction SilentlyContinue |
        ForEach-Object { $history[$_.Name] = $_.Length }
    Write-Host "Before the upgrade: settings written, $($history.Count) history files."
    if ($history.Count -eq 0) { Write-Host '::warning::This PC gave no readings, so there was no history to compare.' }
    @{ Config = $config; Settings = $settings; SettingsHash = (Get-FileHash -LiteralPath $settings).Hash; History = $history }
}

function Assert-UserData([hashtable]$Data, [string]$When) {
    $interval = (Get-Content -LiteralPath $Data.Config -Raw | ConvertFrom-Json).Collector.PollIntervalMs
    if ($interval -ne 1500) { throw "$When, the service's settings are gone (poll interval '$interval')." }
    if ((Get-FileHash -LiteralPath $Data.Settings).Hash -ne $Data.SettingsHash) { throw "$When, the app's settings.json has changed." }
    foreach ($name in $Data.History.Keys) {
        $file = Get-Item -LiteralPath (Join-Path $dataDir "history\$name") -ErrorAction SilentlyContinue
        if ($null -eq $file) { throw "$When, the history file $name is gone." }
        if ($file.Length -lt $Data.History[$name]) { throw "$When, the history file $name has become shorter." }
    }
    Write-Host "$When, the settings are still there ($($Data.History.Count) history files checked too)."
}

$Msi = (Resolve-Path -LiteralPath $Msi).Path
$userData = $null
# The app's "start with Windows" entry (AppLifetime.cs): an upgrade keeps it, an uninstall takes it away.
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Test-StartupEntry { $null -ne (Get-ItemProperty -LiteralPath $runKey -Name SpaceDeck -ErrorAction SilentlyContinue) }
if (-not (Test-Path -LiteralPath $runKey)) { New-Item -Path $runKey -Force | Out-Null }
if (-not (Test-StartupEntry)) {
    New-ItemProperty -LiteralPath $runKey -Name SpaceDeck -Value "`"$installDir\SpaceDeck.exe`" --tray" | Out-Null
}
$version = Get-MsiVersion $Msi
try {
    if ($PreviousMsi) {
        $PreviousMsi = (Resolve-Path -LiteralPath $PreviousMsi).Path
        $previous = Get-MsiVersion $PreviousMsi
        Invoke-Msiexec '/i' $PreviousMsi 'install-previous.log'
        Assert-Installed $previous
        $userData = New-UserData
        Invoke-Msiexec '/i' $Msi 'upgrade.log'
    } else {
        Invoke-Msiexec '/i' $Msi 'install.log'
    }
    Assert-AllFiles $Msi
    Assert-Installed $version
    if (-not (Test-StartupEntry)) { throw 'Installing took away the "start with Windows" entry.' }
    if ($userData) { Assert-UserData $userData 'After the upgrade' }

    Invoke-Msiexec '/x' $Msi 'uninstall.log'
    Wait-Until "The $serviceName service is still there after uninstalling" 30 {
        $null -eq (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)
    }
    if (Test-StartupEntry) { throw 'The "start with Windows" entry is still there after uninstalling.' }
    if ((Get-UninstallEntries).Count -ne 0) { throw 'SpaceDeck is still listed in Apps after uninstalling.' }
    if (Test-Path -LiteralPath $installDir) {
        $left = @(Get-ChildItem -LiteralPath $installDir -Recurse -Force -File | ForEach-Object { $_.FullName })
        throw "$installDir is still there after uninstalling ($($left.Count) files: $($left -join ', '))."
    }
    if (-not (Test-Path -LiteralPath $dataDir)) { throw "Uninstalling removed $dataDir; settings, history and logs must stay." }
    if ($userData) { Assert-UserData $userData 'After uninstalling' }
    Write-Host "Uninstalled: service and program files gone, $dataDir kept."
} catch {
    # The collector's own log says why it didn't start or answer.
    $logs = Join-Path $dataDir 'logs'
    if (Test-Path -LiteralPath $logs) {
        Copy-Item -Path (Join-Path $logs 'collector-*.log') -Destination $LogDir -ErrorAction SilentlyContinue
        # Its end in this output too, so nobody has to download it first.
        Get-ChildItem -LiteralPath $logs -Filter 'collector-*.log' | Sort-Object LastWriteTime | Select-Object -Last 1 |
            Get-Content -Tail 80 | ForEach-Object { Write-Host "  $_" }
    }
    throw
}
