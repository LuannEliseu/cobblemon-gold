# Launcher do Cobblemon Gold

`CobblemonGoldLauncher.exe` instala o modpack em `.minecraft\modpacks\cobblemon-gold`, cria a versão
`cobblemon-gold` (Minecraft 1.21.1 + Fabric 0.19.5) e o perfil "Cobblemon Gold", e abre o Minecraft Launcher oficial.

## Testar neste PC

Abra o `.exe` nesta pasta. Com `launcher.json` e `mods` ao lado, ele instala direto daqui, sem baixar o modpack.

## Distribuir para os jogadores (servidor neste PC)

1. Gere o pacote: `powershell -ExecutionPolicy Bypass -File launcher\empacotar.ps1 $env:USERPROFILE\cobblemon-gold-pacote`
2. Ligue o servidor de download: `powershell -ExecutionPolicy Bypass -File launcher\servidor.ps1`
   Ele usa a porta TCP 8090 e no máximo 10 MB/s no total. Para mudar: `-MBporSegundo 5`.
3. No roteador, redirecione a porta TCP 8090 para o IP deste PC na rede local.
4. Compile e envie aos jogadores só o `.exe`: `powershell -ExecutionPolicy Bypass -File launcher\compilar.ps1`

O PC e a janela do servidor precisam ficar ligados para os jogadores instalarem ou atualizarem.

## Atualizar o modpack

Mude os arquivos aqui e gere o pacote de novo na mesma pasta. Não precisa parar o servidor nem reenviar o `.exe`,
a menos que o endereço ou a chave mudem. Os jogadores baixam só o que mudou ao clicar em JOGAR.

## Segurança

- O pacote é assinado com `%USERPROFILE%\.cobblemon-gold\chave-privada.pem`, e o launcher recusa o que não tiver essa
  assinatura. Guarde uma cópia da chave e **nunca a compartilhe**. Em outro PC, `launcher-cli chave` cria uma chave
  nova, e aí é preciso trocar `publicKey` no `launcher.json`, recompilar e reenviar o `.exe`.
- O servidor só lê a pasta do pacote, só aceita GET e limita conexões, pedidos e banda.

## Regras de atualização

- Mods, resource packs e datapacks retirados do pacote são apagados do PC do jogador. Os que ele adicionou ficam.
- As configs só são trocadas quando mudam no pacote.
- `options.txt` e `servers.dat` só são instalados na primeira vez.
- `exclude`, no `launcher.json`, lista o que não vai para os jogadores.
- `links`, no `launcher.json`, lista arquivos que o jogador baixa direto da página oficial (Modrinth), e não deste PC.
  Eles também precisam estar na pasta do modpack, para o launcher conferir se chegou o arquivo certo.
