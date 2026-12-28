# Gera os arquivos do modpack para hospedar. Exemplo: .\launcher\empacotar.ps1 D:\pacote
param([Parameter(Mandatory)][string]$Saida)
$ErrorActionPreference = 'Stop'
$obj = Join-Path $env:TEMP 'cobblemon-gold-launcher'
dotnet run --project "$PSScriptRoot\Cli\Cli.csproj" --artifacts-path "$obj\cli" -- empacotar (Split-Path $PSScriptRoot) $Saida
exit $LASTEXITCODE
