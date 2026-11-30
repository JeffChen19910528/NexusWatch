#Requires -Version 5.1
<#
.SYNOPSIS
Installs the NexusWatch agent as a Windows Service under a least-privilege virtual account.

.DESCRIPTION
Run from an elevated PowerShell. Elevation is needed to install the service only; the service itself runs as
"NT SERVICE\NexusWatchAgent", not as an administrator.

.EXAMPLE
.\Install-NexusWatchAgent.ps1 -ServerUrl https://monitor.corp.example -SourcePath .\agent-windows -IisConfigurationAccess -IisLogPath C:\inetpub\logs\LogFiles
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ServerUrl,
    # Folder produced by scripts\publish.ps1 (contains NexusWatch.Agent.Windows.exe).
    [Parameter(Mandatory)][string]$SourcePath,
    [string]$InstallPath = "$env:ProgramFiles\NexusWatch\Agent",
    # Prompted for when omitted, so that it does not end up in the command history.
    [System.Security.SecureString]$EnrollmentToken,
    [string[]]$WatchedServices = @(),
    # Grants the service account read access to IIS configuration (sites, bindings, pool identity metadata).
    [switch]$IisConfigurationAccess,
    # IIS log folder to analyse; read access is granted to the service account.
    [string]$IisLogPath,
    # Only for a lab without TLS. The agent credential then crosses the network unencrypted.
    [switch]$AllowInsecureHttp
)
$ErrorActionPreference = 'Stop'
$serviceName = 'NexusWatchAgent'
$account = "NT SERVICE\$serviceName"
$dataPath = Join-Path $env:ProgramData 'NexusWatch\Agent'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated (Administrator) PowerShell.'
}
$uri = [Uri]$ServerUrl
if ($uri.Scheme -ne 'https' -and -not $uri.IsLoopback -and -not $AllowInsecureHttp) {
    throw 'ServerUrl must use https. Use -AllowInsecureHttp only in an isolated lab.'
}
$exe = Join-Path $SourcePath 'NexusWatch.Agent.Windows.exe'
if (-not (Test-Path $exe)) { throw "NexusWatch.Agent.Windows.exe was not found in $SourcePath. Run scripts\publish.ps1 first." }

function Invoke-Checked([string]$File, [string[]]$Arguments) {
    & $File @Arguments | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "$File $($Arguments -join ' ') failed with exit code $LASTEXITCODE." }
}

$existing = Get-Service $serviceName -ErrorAction SilentlyContinue
if ($existing -and $existing.Status -ne 'Stopped') { Stop-Service $serviceName -Force }

New-Item -ItemType Directory -Force $InstallPath, $dataPath | Out-Null
Copy-Item (Join-Path $SourcePath '*') $InstallPath -Recurse -Force

$binary = "`"$(Join-Path $InstallPath 'NexusWatch.Agent.Windows.exe')`""
if (-not $existing) {
    New-Service -Name $serviceName -BinaryPathName $binary -DisplayName 'NexusWatch Monitoring Agent' -StartupType Automatic `
        -Description 'Collects server metrics and sends them to the NexusWatch server. Read-only monitoring.' | Out-Null
}
Invoke-Checked sc.exe @('config', $serviceName, 'obj=', $account, 'start=', 'delayed-auto')
Invoke-Checked sc.exe @('sidtype', $serviceName, 'unrestricted')
Invoke-Checked sc.exe @('failure', $serviceName, 'reset=', '86400', 'actions=', 'restart/10000/restart/60000/restart/300000')

# Read-only collection groups, addressed by SID because their names are localised:
# Performance Monitor Users (S-1-5-32-558) and Event Log Readers (S-1-5-32-573).
foreach ($sid in 'S-1-5-32-558', 'S-1-5-32-573') {
    $group = (New-Object Security.Principal.SecurityIdentifier($sid)).Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
    try { Add-LocalGroupMember -Group $group -Member $account }
    catch { if ($_.FullyQualifiedErrorId -notlike 'MemberExists*') { throw } }
}

# The data folder holds the protected credential and the offline buffer: Administrators, SYSTEM and the service only.
Invoke-Checked icacls.exe @($dataPath, '/inheritance:r', '/grant:r', '*S-1-5-32-544:(OI)(CI)F', '*S-1-5-18:(OI)(CI)F', "${account}:(OI)(CI)M")
Invoke-Checked icacls.exe @($InstallPath, '/grant', "${account}:(OI)(CI)RX")

$logDirectories = @()
if ($IisLogPath) {
    if (-not (Test-Path $IisLogPath)) { throw "IIS log path $IisLogPath does not exist." }
    Invoke-Checked icacls.exe @($IisLogPath, '/grant', "${account}:(OI)(CI)RX")
    $logDirectories = @($IisLogPath)
}
if ($IisConfigurationAccess) {
    Write-Warning 'Granting read access to IIS configuration. Passwords stored there stay encrypted; the agent never reads them.'
    Invoke-Checked icacls.exe @("$env:windir\System32\inetsrv\config", '/grant', "${account}:(OI)(CI)R")
}

$identityFile = Join-Path $dataPath 'identity.dat'
if (-not (Test-Path $identityFile)) {
    if (-not $EnrollmentToken) { $EnrollmentToken = Read-Host 'Enrollment token (from Agent Management)' -AsSecureString }
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($EnrollmentToken)
    try {
        # Single use and short lived; the agent deletes this file after registering.
        [IO.File]::WriteAllText((Join-Path $dataPath 'enroll.token'), [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer).Trim())
    }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}

$configFile = Join-Path $dataPath 'appsettings.json'
$config = @{
    Agent = @{
        ServerUrl = $ServerUrl
        EnrollmentTokenFile = (Join-Path $dataPath 'enroll.token')
        AllowInsecureHttp = [bool]$AllowInsecureHttp
        WatchedServices = @($WatchedServices)
        Iis = @{ Enabled = $true; LogDirectories = @($logDirectories) }
    }
}
$config | ConvertTo-Json -Depth 5 | Set-Content -Encoding UTF8 $configFile

Start-Service $serviceName
(Get-Service $serviceName).WaitForStatus('Running', '00:00:30')
Write-Host "Service '$serviceName' is running as $account."
Write-Host 'Confirm in the web UI (Agent Management) that the agent is Online and review every collector status.'
Write-Host "Configuration: $configFile    Logs: Windows Event Log (Application)."
