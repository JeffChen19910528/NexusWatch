# Builds deployable packages into <repo>\publish:
#   server          framework-dependent, with the web UI in wwwroot (IIS or Kestrel; needs the ASP.NET Core 10 runtime)
#   agent-windows   self-contained win-x64
#   agent-linux     self-contained linux-x64
[CmdletBinding()]
param([switch]$SkipWeb)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'publish'

function Assert-Ok($what) { if ($LASTEXITCODE -ne 0) { throw "$what failed." } }

Push-Location $root
try {
    foreach ($name in 'server', 'agent-windows', 'agent-linux') {
        $target = Join-Path $out $name
        if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    }
    if (-not $SkipWeb) {
        Push-Location web
        try { npm ci --no-audit --no-fund; Assert-Ok 'npm ci'; npm run build; Assert-Ok 'Web build' } finally { Pop-Location }
    }
    dotnet publish src\NexusWatch.Server -c Release -o "$out\server" --nologo; Assert-Ok 'Server publish'
    New-Item -ItemType Directory -Force "$out\server\wwwroot" | Out-Null
    Copy-Item web\dist\* "$out\server\wwwroot" -Recurse -Force
    dotnet publish src\NexusWatch.Agent.Windows -c Release -r win-x64 --self-contained true -o "$out\agent-windows" --nologo; Assert-Ok 'Windows agent publish'
    dotnet publish src\NexusWatch.Agent.Linux -c Release -r linux-x64 --self-contained true -o "$out\agent-linux" --nologo; Assert-Ok 'Linux agent publish'
    Copy-Item scripts\windows\*.ps1 "$out\agent-windows"
    foreach ($file in Get-ChildItem scripts\linux) {
        # Shell scripts and unit files must have LF line endings.
        [IO.File]::WriteAllText((Join-Path "$out\agent-linux" $file.Name), [IO.File]::ReadAllText($file.FullName).Replace("`r`n", "`n"))
    }
}
finally { Pop-Location }
Write-Host "Packages are in $out"
