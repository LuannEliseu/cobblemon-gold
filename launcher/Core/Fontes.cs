using System.IO.Compression;
using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace LauncherGold;

/// <summary>De onde vêm o manifesto e os arquivos do modpack.</summary>
public interface IPackSource
{
    Task<Manifest> LoadAsync(CancellationToken ct);
    Task<Stream> OpenAsync(PackFile file, CancellationToken ct);
}

public static class Net
{
    public static readonly HttpClient Http = Create();

    static HttpClient Create()
    {
        // O tempo limite vale até chegarem os cabeçalhos; a leitura do corpo tem o seu (ver Installer).
        var c = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(20) })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("modpack-launcher/1.0");
        return c;
    }
}

/// <summary>Pacote hospedado: manifest.json e, na mesma pasta, um arquivo por hash.</summary>
public sealed class HttpSource(string manifestUrl, string publicKey) : IPackSource
{
    readonly Uri _manifest = new(manifestUrl);

    public async Task<Manifest> LoadAsync(CancellationToken ct) =>
        SignedManifest.Open(await Net.Http.GetStringAsync(_manifest, ct), publicKey);

    public async Task<Stream> OpenAsync(PackFile file, CancellationToken ct)
    {
        var r = await Net.Http.GetAsync(new Uri(_manifest, file.Sha256), HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadAsStreamAsync(ct);
    }
}

/// <summary>Pasta do modpack (mods, config...) com um launcher.json, direto no disco.</summary>
public sealed class FolderSource(string root) : IPackSource
{
    public static bool IsPack(string dir) =>
        File.Exists(Path.Combine(dir, "launcher.json")) && Directory.Exists(Path.Combine(dir, "mods"));

    public Task<Stream> OpenAsync(PackFile file, CancellationToken ct) =>
        Task.FromResult<Stream>(File.OpenRead(Path.Combine(root, file.Path)));

    public async Task<Manifest> LoadAsync(CancellationToken ct)
    {
        var pack = Json.Parse<PackConfig>(await File.ReadAllTextAsync(Path.Combine(root, "launcher.json"), ct));
        var paths = new List<string>();
        foreach (var item in pack.Include)
        {
            var full = Path.Combine(root, item);
            if (File.Exists(full)) paths.Add(item);
            else if (Directory.Exists(full))
                paths.AddRange(Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')));
            else throw new LauncherException($"\"{item}\" está no launcher.json, mas não existe em {root}.");
        }
        paths.RemoveAll(p => pack.Exclude.Any(x => FileSystemName.MatchesSimpleExpression(x, p)));

        var files = new PackFile[paths.Count];
        await Parallel.ForAsync(0, paths.Count, ct, async (i, c) =>
        {
            await using var s = File.OpenRead(Path.Combine(root, paths[i]));
            files[i] = new PackFile
            {
                Path = paths[i],
                Size = s.Length,
                Sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(s, c)),
                Once = pack.Once.Contains(paths[i]),
            };
        });
        return new Manifest { Pack = pack, Version = await FabricVersionAsync(pack, ct), Files = [.. files] };
    }

    static async Task<JsonObject> FabricVersionAsync(PackConfig pack, CancellationToken ct)
    {
        var url = $"https://meta.fabricmc.net/v2/versions/loader/{pack.Minecraft}/{pack.Fabric}/profile/json";
        var json = JsonNode.Parse(await Net.Http.GetStringAsync(url, ct))!.AsObject();
        json["id"] = pack.Id;
        return json;
    }
}

public static class Packer
{
    const long BundleLimit = 1024 * 1024;

    /// <summary>Gera a pasta para hospedar: manifest.json, um arquivo por hash e um zip com os pequenos.</summary>
    public static async Task<Manifest> PackAsync(string packDir, string outDir, CancellationToken ct = default)
    {
        // Pode ser a pasta que já está no ar: arquivos têm o hash no nome, e o manifesto é trocado por último.
        if (Directory.Exists(outDir) && !File.Exists(Path.Combine(outDir, "manifest.json")) && Directory.EnumerateFileSystemEntries(outDir).Any())
            throw new LauncherException($"A pasta de saída tem outros arquivos: {outDir}");
        Directory.CreateDirectory(outDir);
        var m = await new FolderSource(packDir).LoadAsync(ct);
        foreach (var path in m.Pack.Links.Keys)
            if (!m.Files.Any(f => f.Path == path)) throw new LauncherException($"\"{path}\" está em links, mas não está no modpack.");

        var zipTmp = Path.Combine(outDir, "bundle.tmp");
        File.Delete(zipTmp);
        using (var zip = ZipFile.Open(zipTmp, ZipArchiveMode.Create))
        {
            var done = new HashSet<string>();
            foreach (var f in m.Files)
            {
                // O servidor responde com um desvio; o hash assinado garante que chegou o arquivo certo.
                if (m.Pack.Links.TryGetValue(f.Path, out var url))
                {
                    Json.WriteAtomic(Path.Combine(outDir, f.Sha256 + ".url"), url);
                    continue;
                }
                f.Bundled = f.Size < BundleLimit;
                if (!done.Add(f.Sha256)) continue;
                var src = Path.Combine(packDir, f.Path);
                if (f.Bundled) zip.CreateEntryFromFile(src, f.Sha256);
                else if (!File.Exists(Path.Combine(outDir, f.Sha256)))
                {
                    var tmp = Path.Combine(outDir, "copia.tmp");
                    File.Copy(src, tmp, overwrite: true);
                    File.Move(tmp, Path.Combine(outDir, f.Sha256));
                }
            }
        }
        string hash;
        await using (var s = File.OpenRead(zipTmp)) hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(s, ct));
        m.Bundle = new PackFile { Path = "bundle.zip", Sha256 = hash, Size = new FileInfo(zipTmp).Length };
        File.Move(zipTmp, Path.Combine(outDir, hash), overwrite: true);
        Json.WriteAtomic(Path.Combine(outDir, "manifest.json"), SignedManifest.Sign(m));
        return m;
    }
}
