#Requires -Version 5.1
# Removes the service and program files. Revoke the agent in the web UI as well.
[CmdletBinding()]
param(
    [string]$InstallPath = "$env:ProgramFiles\NexusWatch\Agent",
    # Also deletes the stored credential, configuration and any unsent buffered metrics.
    [switch]$RemoveData
)
$ErrorActionPreference = 'Stop'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated (Administrator) PowerShell.'
}
$service = Get-Service NexusWatchAgent -ErrorAction SilentlyContinue
if ($service) {
    if ($service.Status -ne 'Stopped') { Stop-Service NexusWatchAgent -Force }
    sc.exe delete NexusWatchAgent | Out-Null
}
if (Test-Path (Join-Path $InstallPath 'NexusWatch.Agent.Windows.exe')) { Remove-Item $InstallPath -Recurse -Force }
if ($RemoveData) {
    $data = Join-Path $env:ProgramData 'NexusWatch\Agent'
    if (Test-Path $data) { Remove-Item $data -Recurse -Force }
}
Write-Host 'Agent removed. Remember to revoke it under Agent Management.'
