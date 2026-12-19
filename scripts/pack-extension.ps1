# Builds artifacts\goatload-edge-<version>.zip for Edge Add-ons: the extension without tests, scripts, package.json,
# ids.json and the dev "key", then checks the zip's contents.
#   pwsh scripts/pack-extension.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root 'extension'
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
$manifestVersion = (Get-Content (Join-Path $src 'manifest.json') -Raw | ConvertFrom-Json).version
if ($manifestVersion -ne $version) { throw "manifest.json version $manifestVersion differs from Directory.Build.props $version" }

$tmp = Join-Path ([IO.Path]::GetTempPath()) "goatload-pack-$([guid]::NewGuid().ToString('N'))"
$stage = Join-Path $tmp 'stage'
try {
    Copy-Item $src $stage -Recurse
    foreach ($x in 'test', 'scripts', 'package.json', 'ids.json') { Remove-Item (Join-Path $stage $x) -Recurse -Force -ErrorAction SilentlyContinue }
    $m = Get-Content (Join-Path $stage 'manifest.json') -Raw | ConvertFrom-Json
    $m.PSObject.Properties.Remove('key')
    $m | ConvertTo-Json -Depth 20 | Set-Content (Join-Path $stage 'manifest.json') -Encoding utf8

    $out = Join-Path $root "artifacts\goatload-edge-$version.zip"
    New-Item (Split-Path $out) -ItemType Directory -Force | Out-Null
    Remove-Item $out -Force -ErrorAction SilentlyContinue
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $out

    # Check the zip itself.
    $check = Join-Path $tmp 'check'
    Expand-Archive $out $check
    $z = Get-Content (Join-Path $check 'manifest.json') -Raw | ConvertFrom-Json
    if ($z.PSObject.Properties.Name -contains 'key') { throw 'zip manifest still has a key' }
    foreach ($x in 'test', 'scripts', 'package.json', 'ids.json') { if (Test-Path (Join-Path $check $x)) { throw "zip contains $x" } }
    $refs = @($z.background.service_worker, $z.action.default_popup) + $z.content_scripts.js + $z.icons.PSObject.Properties.Value
    foreach ($r in $refs) { if (-not (Test-Path (Join-Path $check $r))) { throw "zip is missing $r" } }
    Write-Host "OK $out (version $version, $($refs.Count) manifest files present, no key)"
}
finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
