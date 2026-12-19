# Dev setup: builds Goatload (Debug) and registers its native messaging host for Edge and Chrome, for this user only.
#   pwsh scripts/register-dev.ps1              register the extension IDs in extension/ids.json
#   pwsh scripts/register-dev.ps1 -Unregister  remove the registration
#   add -Handlers to also (un)register the .torrent and magnet: handlers (off by default: it takes over those links)
param([switch]$Unregister, [switch]$Handlers)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

dotnet build (Join-Path $root 'src/Goatload.App') -c Debug -v q
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
$exe = Join-Path $root 'src/Goatload.App/bin/Debug/net10.0-windows/Goatload.exe'

if ($Unregister) {
    $p = Start-Process $exe -ArgumentList '--unregister-native-host' -Wait -PassThru
} else {
    $ids = (Get-Content (Join-Path $root 'extension/ids.json') -Raw | ConvertFrom-Json).PSObject.Properties.Value | Where-Object { $_ }
    $p = Start-Process $exe -ArgumentList (@('--register-native-host') + $ids) -Wait -PassThru
}
if ($p.ExitCode -ne 0) { throw "Goatload.exe exited with $($p.ExitCode)" }
if ($Handlers) {
    $flag = if ($Unregister) { '--unregister-handlers' } else { '--register-handlers' }
    $h = Start-Process $exe -ArgumentList $flag -Wait -PassThru
    if ($h.ExitCode -ne 0) { throw "Goatload.exe $flag exited with $($h.ExitCode)" }
    Write-Host "Handlers: $flag done."
}
if ($Unregister) { Write-Host 'Native host unregistered.' } else { Write-Host "Native host registered for: $($ids -join ', ')" }
