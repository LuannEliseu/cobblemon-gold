
# Liga o servidor de download do modpack. Exemplo com outro limite: .\launcher\servidor.ps1 -MBporSegundo 5
param([string]$Pasta = "$env:USERPROFILE\cobblemon-gold-pacote", [int]$Porta = 8090, [int]$MBporSegundo = 10)
$obj = Join-Path $env:TEMP 'cobblemon-gold-launcher'
dotnet run -c Release --project "$PSScriptRoot\Servidor\Servidor.csproj" --artifacts-path "$obj\servidor" -- $Pasta $Porta $MBporSegundo
exit $LASTEXITCODE
