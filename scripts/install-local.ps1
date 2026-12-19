# Installs Goatload for this user at a fixed place, so a taskbar pin, the native host and the
# unpacked extension keep working wherever the source folder moves. Run it again after changes.
#   pwsh scripts/install-local.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Goatload'

if (Get-Process Goatload -ErrorAction SilentlyContinue) { throw 'Goatload is running: quit it from the tray icon first, then run this again.' }

dotnet publish (Join-Path $root 'src/Goatload.App') -c Release -o $dest -v q
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
dotnet publish (Join-Path $root 'src/Goatload.Cli') -c Release -o (Join-Path $dest 'cli') -v q
if ($LASTEXITCODE -ne 0) { throw 'publish of the command line failed' }
# goatload from any new terminal, as the installer does.
$cli = Join-Path $dest 'cli'
$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
if (-not (($userPath -split ';') -contains $cli)) {
    [Environment]::SetEnvironmentVariable('Path', (@($userPath, $cli) | Where-Object { $_ }) -join ';', 'User')
}

# The engines (aria2, yt-dlp, ffmpeg) and the extension travel with the app (ToolPaths looks in <app>\tools first).
foreach ($tool in 'aria2\aria2c.exe', 'yt-dlp\yt-dlp.exe', 'ffmpeg\ffmpeg.exe', 'ffmpeg\ffprobe.exe') {
    if (-not (Test-Path (Join-Path $root "tools\$tool"))) { throw "tools\$tool missing: run scripts/get-tools.ps1 first" }
}
New-Item -ItemType Directory -Force (Join-Path $dest 'tools') | Out-Null
Copy-Item (Join-Path $root 'tools/*') (Join-Path $dest 'tools') -Recurse -Force
$ext = Join-Path $dest 'extension'
if (Test-Path $ext) { Remove-Item $ext -Recurse -Force }
New-Item -ItemType Directory $ext | Out-Null
Copy-Item (Join-Path $root 'extension/*') $ext -Recurse -Exclude 'test', 'scripts', 'package.json'

$exe = Join-Path $dest 'Goatload.exe'
$ids = (Get-Content (Join-Path $root 'extension/ids.json') -Raw | ConvertFrom-Json).PSObject.Properties.Value | Where-Object { $_ }
$p = Start-Process $exe -ArgumentList (@('--register-native-host') + $ids) -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "native host registration failed ($($p.ExitCode))" }

$lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Goatload.lnk'
$sh = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
$sh.TargetPath = $exe
$sh.WorkingDirectory = $dest
$sh.IconLocation = "$exe,0"
$sh.Description = 'Goatload download manager'
$sh.Save()

Write-Host "Installed to $dest"
Write-Host "Start Menu shortcut: $lnk"
Write-Host "Unpacked extension for Edge: $ext"
Write-Host "Command line: $cli (on your PATH in new terminals: goatload --help)"
