# Builds artifacts\Goatload-Setup-<version>.exe: fetches the engines, runs the tests, publishes, compiles installer\Goatload.iss.
#   pwsh scripts/build-installer.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

& (Join-Path $PSScriptRoot 'get-tools.ps1')

foreach ($t in 'Goatload.Core.Tests', 'Goatload.Integration.Tests') {
    dotnet test (Join-Path $root "tests/$t") -c Release
    if ($LASTEXITCODE -ne 0) { throw "$t failed" }
}

$publish = Join-Path $root 'artifacts\publish'
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish (Join-Path $root 'src/Goatload.App') -c Release -r win-x64 --self-contained false -p:PublishReadyToRun=true -o $publish
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
# The command line, cli\goatload.exe: its own folder, since Windows names ignore case and Goatload.exe is the app.
dotnet publish (Join-Path $root 'src/Goatload.Cli') -c Release -r win-x64 --self-contained false -o (Join-Path $publish 'cli')
if ($LASTEXITCODE -ne 0) { throw 'publish of the command line failed' }

$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
$iscc = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'ISCC.exe not found: install Inno Setup 6 (winget install JRSoftware.InnoSetup)' }

# The "Get Goatload for <browser>" checkboxes: one define per store page whose ID is set (store-pages.ps1).
$storePages = @(& (Join-Path $PSScriptRoot 'store-pages.ps1'))
& $iscc (Join-Path $root 'installer\Goatload.iss') "/DVersion=$version" @storePages
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }

$setup = Join-Path $root "artifacts\Goatload-Setup-$version.exe"
if (-not (Test-Path $setup)) { throw "$setup was not made" }
Write-Host "Built $setup ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"
