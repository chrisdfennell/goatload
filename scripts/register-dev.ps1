# Dev setup: builds Goatload (Debug) and runs its --setup (native host for Edge and Chrome, this user only).
#   pwsh scripts/register-dev.ps1              register the extension IDs in extension/ids.json
#   pwsh scripts/register-dev.ps1 -Unregister  --uninstall-cleanup: remove registry entries (the data folder stays)
#   add -Handlers to also register the .torrent and magnet: handlers (off by default: it takes over those links)
param([switch]$Unregister, [switch]$Handlers)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

dotnet build (Join-Path $root 'src/Goatload.App') -c Debug -v q
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
$exe = Join-Path $root 'src/Goatload.App/bin/Debug/net10.0-windows/Goatload.exe'

$a = if ($Unregister) { @('--uninstall-cleanup') } elseif ($Handlers) { @('--setup', '--handlers') } else { @('--setup') }
$p = Start-Process $exe -ArgumentList $a -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "Goatload.exe $($a -join ' ') exited with $($p.ExitCode)" }
if ($Unregister) { Write-Host 'Unregistered (native host, handlers, autostart).' } else { Write-Host "Setup done: $($a -join ' ')" }
