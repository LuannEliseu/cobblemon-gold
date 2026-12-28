# Launcher do Cobblemon Gold

`CobblemonGoldLauncher.exe` instala o modpack em `.minecraft\modpacks\cobblemon-gold`, cria a versão
`cobblemon-gold` (Minecraft 1.21.1 + Fabric 0.19.5) e o perfil "Cobblemon Gold", e abre o Minecraft Launcher oficial.

## Testar neste PC

Abra o `.exe` nesta pasta. Com `launcher.json` e `mods` ao lado, ele instala direto daqui, sem baixar o modpack.

## Distribuir para os jogadores (GitHub Releases)

1. Gere o pacote em uma pasta vazia, fora do OneDrive (ocupa cerca de 1,1 GB):
   `powershell -ExecutionPolicy Bypass -File launcher\empacotar.ps1 C:\pacote-novo`
2. No GitHub, crie um repositório **público** e nele uma release (**Releases > Create a new release**, tag `v1`).
3. Arraste **todos** os arquivos do pacote para a release, espere terminar e clique em **Publish release**.
   Não renomeie nada: os nomes compridos são o código de verificação de cada arquivo.
4. Grave o link no launcher:
   `powershell -ExecutionPolicy Bypass -File launcher\compilar.ps1 -PackUrl https://github.com/LuannEliseu/cobblemon-gold/releases/latest/download/manifest.json`
5. Envie aos jogadores só o `CobblemonGoldLauncher.exe`. Eles precisam do Minecraft Launcher oficial instalado.

Qualquer outro servidor de arquivos HTTPS serve, desde que todos os arquivos fiquem juntos em links diretos.

## Atualizar o modpack

Mude os arquivos aqui, gere um pacote novo e publique outra release (`v2`, `v3`...) com **todos** os arquivos dele.
O link aponta sempre para a release mais recente, então não é preciso recompilar nem reenviar o `.exe`, a menos que
o endereço do pacote mude. Os jogadores baixam só o que mudou ao clicar em JOGAR.

- Mods, resource packs e datapacks retirados do pacote são apagados do PC do jogador. Os que ele adicionou ficam.
- As configs só são trocadas quando mudam no pacote.
- `options.txt` e `servers.dat` só são instalados na primeira vez.
- `exclude`, no `launcher.json`, lista o que não vai para os jogadores.
