# Gera o CobblemonGoldLauncher.exe na pasta do modpack. O launcher.json fica embutido nele.
# Com -PackUrl, grava antes o link do manifest.json hospedado, depois de conferir se ele abre.
param([string]$PackUrl)
$ErrorActionPreference = 'Stop'
$raiz = Split-Path $PSScriptRoot
$obj = Join-Path $env:TEMP 'cobblemon-gold-launcher'
if ($PackUrl) {
    if ($PackUrl -notmatch '^(https://|http://127\.0\.0\.1[:/])\S+/manifest\.json$') { throw 'Use um link https:// que termine em /manifest.json' }
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    $c = New-Object Net.WebClient
    $c.Encoding = [Text.Encoding]::UTF8
    $m = $c.DownloadString($PackUrl) | ConvertFrom-Json
    if (-not $m.files) { throw 'O link abriu, mas o conteúdo não é o manifest.json do modpack.' }
    $cfg = Join-Path $raiz 'launcher.json'
    $novo = [IO.File]::ReadAllText($cfg) -replace '("packUrl":\s*)"[^"]*"', ('$1"' + $PackUrl.Replace('$', '$$') + '"')
    [IO.File]::WriteAllText($cfg, $novo)
}
dotnet publish "$PSScriptRoot\App\App.csproj" -c Release -o "$obj\saida" --artifacts-path "$obj\build"
if ($LASTEXITCODE -ne 0) { exit 1 }
Copy-Item "$obj\saida\CobblemonGoldLauncher.exe" $raiz -Force
Write-Host "Pronto: $raiz\CobblemonGoldLauncher.exe"
