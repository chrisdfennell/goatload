# Fetches the pinned engines into tools\ and checks each download's SHA-256.
# tools\ is git-ignored; run this once after cloning.
$ErrorActionPreference = 'Stop'

$tools = @(
    @{
        Name   = 'aria2'
        Url    = 'https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-64bit-build1.zip'
        Sha256 = '67d015301eef0b612191212d564c5bb0a14b5b9c4796b76454276a4d28d9b288'
        Pick   = @('aria2c.exe', 'COPYING', 'LICENSE.OpenSSL') # files to take out of the zip; the GPL wants its license text shipped with the exe
        Target = 'aria2'               # folder under tools\
    }
    @{
        # yt-dlp's own release; hash from the release's SHA2-256SUMS.
        Name   = 'yt-dlp'
        Url    = 'https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe'
        Sha256 = '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6'
        Pick   = $null                 # not a zip: the download is the exe
        Target = 'yt-dlp'
    }
    @{
        # gyan.dev release build (essentials); hash from gyan.dev's .sha256 next to the package.
        Name   = 'ffmpeg'
        Url    = 'https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.1-essentials_build.zip'
        Sha256 = 'b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd'
        Pick   = @('ffmpeg.exe', 'ffprobe.exe', 'LICENSE')
        Target = 'ffmpeg'
    }
)

$root = Split-Path -Parent $PSScriptRoot
$toolsDir = Join-Path $root 'tools'

foreach ($t in $tools) {
    $target = Join-Path $toolsDir $t.Target
    $names = @(if ($t.Pick) { $t.Pick } else { [IO.Path]::GetFileName($t.Url) })
    if (-not ($names | Where-Object { -not (Test-Path (Join-Path $target $_)) })) { Write-Host "$($t.Name): already present"; continue }

    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("goatload-" + [Guid]::NewGuid())
    New-Item -ItemType Directory -Path $tmp | Out-Null
    try {
        $zip = Join-Path $tmp 'download.bin'
        Write-Host "$($t.Name): downloading $($t.Url)"
        Invoke-WebRequest -Uri $t.Url -OutFile $zip -UseBasicParsing -MaximumRetryCount 4 -RetryIntervalSec 15
        $hash = (Get-FileHash -Algorithm SHA256 $zip).Hash.ToLowerInvariant()
        if ($hash -ne $t.Sha256) {
            Remove-Item $zip -Force
            throw "$($t.Name): SHA-256 mismatch (got $hash, expected $($t.Sha256))"
        }
        New-Item -ItemType Directory -Force -Path $target | Out-Null
        if (-not $t.Pick) {
            Move-Item $zip (Join-Path $target $names[0]) -Force
        } else {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $archive = [IO.Compression.ZipFile]::OpenRead($zip)
            try {
                foreach ($pick in $t.Pick) {
                    $entry = $archive.Entries | Where-Object { $_.Name -eq $pick } | Select-Object -First 1
                    if (-not $entry) { throw "$($t.Name): $pick not found in the archive" }
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $target $pick), $true)
                }
            } finally { $archive.Dispose() }
        }
        Write-Host "$($t.Name): installed to $target"
    } finally {
        Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
    }
}
