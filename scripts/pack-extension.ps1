# Builds the store packages from extension\, without tests, scripts, package.json, ids.json and the dev "key",
# then checks each zip's contents:
#   artifacts\goatload-chrome-<version>.zip   Chrome Web Store  } the same Chromium package, manifest from
#   artifacts\goatload-edge-<version>.zip     Edge Add-ons      } extension\scripts\chromium-manifest.mjs
#   artifacts\goatload-firefox-<version>.zip  addons.mozilla.org (manifest from extension\scripts\firefox-manifest.mjs)
#   pwsh scripts/pack-extension.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root 'extension'
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
$manifestVersion = (Get-Content (Join-Path $src 'manifest.json') -Raw | ConvertFrom-Json).version
if ($manifestVersion -ne $version) { throw "manifest.json version $manifestVersion differs from Directory.Build.props $version" }
$dropped = 'test', 'scripts', 'package.json', 'ids.json'

function Pack([string]$name, [scriptblock]$transform) {
    $tmp = Join-Path ([IO.Path]::GetTempPath()) "goatload-pack-$([guid]::NewGuid().ToString('N'))"
    $stage = Join-Path $tmp 'stage'
    try {
        Copy-Item $src $stage -Recurse
        foreach ($x in $dropped) { Remove-Item (Join-Path $stage $x) -Recurse -Force -ErrorAction SilentlyContinue }
        & $transform (Join-Path $stage 'manifest.json')

        $out = Join-Path $root "artifacts\goatload-$name-$version.zip"
        New-Item (Split-Path $out) -ItemType Directory -Force | Out-Null
        Remove-Item $out -Force -ErrorAction SilentlyContinue
        Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $out

        # Check the zip itself.
        $check = Join-Path $tmp 'check'
        Expand-Archive $out $check
        # Stores read zip entries with "/" only; Windows PowerShell 5.1's Compress-Archive writes "\".
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::OpenRead($out)
        try { $bad = @($zip.Entries.FullName | Where-Object { $_ -like '*\*' }) } finally { $zip.Dispose() }
        if ($bad) { throw "$name zip has backslash paths ($($bad[0])); run with pwsh 7" }
        $z = Get-Content (Join-Path $check 'manifest.json') -Raw | ConvertFrom-Json
        if ($z.PSObject.Properties.Name -contains 'key') { throw "$name zip manifest still has a key" }
        foreach ($x in $dropped) { if (Test-Path (Join-Path $check $x)) { throw "$name zip contains $x" } }
        $refs = @($z.background.service_worker) + $z.background.scripts + @($z.action.default_popup) + $z.content_scripts.js + $z.icons.PSObject.Properties.Value |
            Where-Object { $_ }
        foreach ($r in $refs) { if (-not (Test-Path (Join-Path $check $r))) { throw "$name zip is missing $r" } }
        Write-Host "OK $out (version $version, $($refs.Count) manifest files present, no key)"
    }
    finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

$chromium = {
    param($path)
    node (Join-Path $src 'scripts\chromium-manifest.mjs') $path
    if ($LASTEXITCODE -ne 0) { throw 'chromium-manifest.mjs failed' }
}
Pack 'chrome' $chromium
Pack 'edge' $chromium
Pack 'firefox' {
    param($path)
    node (Join-Path $src 'scripts\firefox-manifest.mjs') $path
    if ($LASTEXITCODE -ne 0) { throw 'firefox-manifest.mjs failed' }
}
