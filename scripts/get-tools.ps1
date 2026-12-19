# Fetches the pinned engines into tools\ and checks each download's SHA-256.
# tools\ is git-ignored; run this once after cloning.
$ErrorActionPreference = 'Stop'

$tools = @(
    @{
        Name   = 'aria2'
        Url    = 'https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-64bit-build1.zip'
        Sha256 = '67d015301eef0b612191212d564c5bb0a14b5b9c4796b76454276a4d28d9b288'
        Pick   = 'aria2c.exe'          # file to take out of the zip
        Target = 'aria2\aria2c.exe'    # path under tools\
    }
)

$root = Split-Path -Parent $PSScriptRoot
$toolsDir = Join-Path $root 'tools'

foreach ($t in $tools) {
    $target = Join-Path $toolsDir $t.Target
    if (Test-Path $target) { Write-Host "$($t.Name): already present"; continue }

    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("goatload-" + [Guid]::NewGuid())
    New-Item -ItemType Directory -Path $tmp | Out-Null
    try {
        $zip = Join-Path $tmp 'download.zip'
        Write-Host "$($t.Name): downloading $($t.Url)"
        Invoke-WebRequest -Uri $t.Url -OutFile $zip -UseBasicParsing
        $hash = (Get-FileHash -Algorithm SHA256 $zip).Hash.ToLowerInvariant()
        if ($hash -ne $t.Sha256) {
            Remove-Item $zip -Force
            throw "$($t.Name): SHA-256 mismatch (got $hash, expected $($t.Sha256))"
        }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            $entry = $archive.Entries | Where-Object { $_.Name -eq $t.Pick } | Select-Object -First 1
            if (-not $entry) { throw "$($t.Name): $($t.Pick) not found in the archive" }
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target)
        } finally { $archive.Dispose() }
        Write-Host "$($t.Name): installed to $target"
    } finally {
        Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
    }
}
