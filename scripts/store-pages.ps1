# The store pages Setup offers on its last page, as ISCC defines, one per line: /D<Browser>Store=<url>.
# installer\store-pages.json holds the addresses. A page with an "id" is left out until extension\ids.json sets that ID,
# so a store still in review (Edge's) turns on by filling in its ID there, with no other change.
#   pwsh scripts/store-pages.ps1                 (build-installer.ps1 runs it)
param(
    [string]$Ids = (Join-Path (Split-Path -Parent $PSScriptRoot) 'extension\ids.json'),
    [string]$Pages = (Join-Path (Split-Path -Parent $PSScriptRoot) 'installer\store-pages.json')
)
$ErrorActionPreference = 'Stop'

$idValues = Get-Content $Ids -Raw | ConvertFrom-Json
foreach ($page in (Get-Content $Pages -Raw | ConvertFrom-Json).PSObject.Properties) {
    $url = $page.Value.url
    if ($page.Value.id) {
        $id = $idValues.($page.Value.id)
        if (-not $id) {
            Write-Host "No $($page.Value.id) in ids.json yet: Setup won't offer the $($page.Name) store page."
            continue
        }
        $url = $url.Replace('{id}', $id)
    }
    "/D$($page.Name)Store=$url"
}
