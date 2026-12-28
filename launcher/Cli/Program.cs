using LauncherGold;

try
{
    switch (args)
    {
        case ["chave"]:
            Console.WriteLine(SignedManifest.EnsureKey());
            return 0;
        case ["empacotar", var pack, var saida]:
            var m = await Packer.PackAsync(pack, saida);
            Console.WriteLine($"{m.Files.Count} arquivos, {m.Files.Sum(f => f.Size) >> 20} MB. Hospede todo o conteúdo de {saida}");
            return 0;
        // Instala sem interface em um .minecraft qualquer; serve para testar o pacote.
        case ["instalar", var origem, var mc, .. var chave]:
            IPackSource src = origem.StartsWith("http") ? new HttpSource(origem, chave.FirstOrDefault() ?? "") : new FolderSource(origem);
            var manifest = await src.LoadAsync(default);
            var inst = new Installer(src, manifest, mc);
            await inst.RunAsync(false, new Progress<Progress>(), default);
            Minecraft.Register(manifest, mc, inst.GameDir, new PlayerOptions { RamGb = 6 }, null, launcherOpen: false);
            Console.WriteLine("Instalado em " + inst.GameDir);
            return 0;
        default:
            Console.WriteLine("Uso:\n  launcher-cli empacotar <pasta do modpack> <pasta de saída>\n  launcher-cli instalar <pasta ou URL do manifest.json> <.minecraft> [chave pública, para URL]\n  launcher-cli chave");
            return 2;
    }
}
catch (Exception e) when (e is LauncherException or HttpRequestException)
{
    Console.Error.WriteLine("ERRO: " + e.Message);
    return 1;
}
