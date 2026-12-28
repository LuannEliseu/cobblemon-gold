using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace LauncherGold;

/// <summary>Deixa a pasta do jogo igual ao manifesto, baixando só o que falta ou mudou.</summary>
public sealed class Installer(IPackSource source, Manifest manifest, string minecraftDir)
{
    sealed record Installed(string Sha256, long Size, long Mtime);

    public string GameDir { get; } = Path.Combine(minecraftDir, "modpacks", manifest.Pack.Id);
    string StatePath => Path.Combine(GameDir, ".launcher-state.json");

    public async Task RunAsync(bool verifyAll, IProgress<Progress> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(GameDir);
        progress.Report(new("Verificando arquivos...", null));

        var old = LoadState();
        var state = new ConcurrentDictionary<string, Installed>();
        var missing = new ConcurrentBag<PackFile>();
        await Parallel.ForEachAsync(manifest.Files, ct, async (f, c) =>
        {
            if (await IsCurrentAsync(f, old.GetValueOrDefault(f.Path), verifyAll, c)) state[f.Path] = Snapshot(f);
            else missing.Add(f);
        });

        if (!missing.IsEmpty)
        {
            CheckDisk(missing.Sum(f => f.Size) + (manifest.Bundle?.Size ?? 0));
            await DownloadAsync([.. missing], state, progress, ct);
        }

        RemoveOld(old);
        Json.WriteAtomic(StatePath, JsonSerializer.Serialize(state, Json.Options));
        progress.Report(new("Modpack atualizado.", 1));
    }

    async Task<bool> IsCurrentAsync(PackFile f, Installed? known, bool verifyAll, CancellationToken ct)
    {
        var info = new FileInfo(Target(f.Path));
        if (!info.Exists) return false;
        if (f.Once) return true;
        // O jogo e o jogador alteram as configs: só troca quando o modpack trouxer uma versão nova.
        if (f.Path.StartsWith("config/") && known is not null) return known.Sha256 == f.Sha256;
        if (info.Length != f.Size) return false;
        if (!verifyAll && known?.Sha256 == f.Sha256 && known.Mtime == info.LastWriteTimeUtc.Ticks) return true;
        await using var s = info.OpenRead();
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(s, ct)) == f.Sha256;
    }

    async Task DownloadAsync(PackFile[] files, ConcurrentDictionary<string, Installed> state,
        IProgress<Progress> progress, CancellationToken ct)
    {
        var bundled = files.Where(f => f.Bundled).ToArray();
        var single = files.Where(f => !f.Bundled).ToArray();
        long total = single.Sum(f => f.Size) + (bundled.Length > 0 ? manifest.Bundle!.Size : 0), done = 0, last = 0;

        void Count(long n)
        {
            var d = Interlocked.Add(ref done, n);
            var now = Environment.TickCount64;
            var prev = Interlocked.Read(ref last);
            if (now - prev < 100 || Interlocked.CompareExchange(ref last, now, prev) != prev) return;
            progress.Report(new($"Instalando modpack: {d / 1048576.0:N0} de {total / 1048576.0:N0} MB",
                total == 0 ? null : Math.Clamp((double)d / total, 0, 1)));
        }

        var work = single.ToList();
        if (bundled.Length > 0) work.Insert(0, manifest.Bundle!);
        await Parallel.ForEachAsync(work, new ParallelOptions { MaxDegreeOfParallelism = 5, CancellationToken = ct }, async (f, c) =>
        {
            if (f != manifest.Bundle)
            {
                await FetchAsync(f, Target(f.Path), Count, c);
                state[f.Path] = Snapshot(f);
                return;
            }
            var zipPath = Path.Combine(GameDir, ".bundle.zip");
            await FetchAsync(f, zipPath, Count, c);
            using (var zip = ZipFile.OpenRead(zipPath))
                // Gravar um a um é lento, porque o antivírus examina cada arquivo.
                await Parallel.ForEachAsync(bundled, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = c }, async (b, c2) =>
                {
                    var data = new MemoryStream();
                    lock (zip) // ZipArchive não aceita leituras simultâneas
                    {
                        var entry = zip.GetEntry(b.Sha256) ?? throw new LauncherException($"O pacote está incompleto: falta {b.Path}.");
                        using var s = entry.Open();
                        s.CopyTo(data);
                    }
                    data.Position = 0;
                    await SaveAsync(b, data, Target(b.Path), _ => { }, c2);
                    state[b.Path] = Snapshot(b);
                });
            File.Delete(zipPath);
        });
    }

    async Task FetchAsync(PackFile f, string target, Action<long> count, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            long got = 0;
            try
            {
                await using var s = await source.OpenAsync(f, ct);
                await SaveAsync(f, s, target, n => { got += n; count(n); }, ct);
                return;
            }
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or OperationCanceledException or InvalidDataException)
            {
                ct.ThrowIfCancellationRequested();
                count(-got);
                if (attempt == 4) throw new LauncherException($"Não consegui instalar {f.Path}: {e.Message}", e);
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
            }
        }
    }

    /// <summary>Grava em um .part, confere o hash e só então coloca no lugar.</summary>
    static async Task SaveAsync(PackFile f, Stream input, string target, Action<long> count, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = target + ".part";
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using (var o = File.Create(part))
        {
            var buf = new byte[128 * 1024];
            while (true)
            {
                stall.CancelAfter(TimeSpan.FromSeconds(45)); // conexão parada: tenta de novo
                var n = await input.ReadAsync(buf, stall.Token);
                if (n == 0) break;
                hash.AppendData(buf, 0, n);
                await o.WriteAsync(buf.AsMemory(0, n), ct);
                count(n);
            }
        }
        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != f.Sha256)
        {
            File.Delete(part);
            throw new InvalidDataException("o arquivo chegou corrompido");
        }
        try { File.Move(part, target, overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new LauncherException($"{f.Path} está em uso. Feche o jogo e tente de novo.", e);
        }
    }

    /// <summary>Apaga mods e packs que este launcher instalou e que saíram do modpack.</summary>
    void RemoveOld(Dictionary<string, Installed> old)
    {
        var current = manifest.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in old.Keys)
        {
            if (current.Contains(path) || !path.Contains('/') || path.StartsWith("config/")) continue;
            try { File.Delete(Target(path)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new LauncherException($"{path} está em uso. Feche o jogo e tente de novo.", e);
            }
        }
    }

    Dictionary<string, Installed> LoadState()
    {
        try { return Json.Parse<Dictionary<string, Installed>>(File.ReadAllText(StatePath)); }
        catch (Exception e) when (e is IOException or JsonException or LauncherException) { return []; }
    }

    Installed Snapshot(PackFile f)
    {
        var i = new FileInfo(Target(f.Path));
        return new(f.Sha256, i.Length, i.LastWriteTimeUtc.Ticks);
    }

    /// <summary>O manifesto vem da internet: nenhum caminho pode sair da pasta do jogo.</summary>
    string Target(string relative)
    {
        var root = Path.GetFullPath(GameDir) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            ? full : throw new LauncherException($"Caminho inválido no modpack: {relative}");
    }

    void CheckDisk(long bytes)
    {
        var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(GameDir))!).AvailableFreeSpace;
        if (free < bytes + 300L * 1048576)
            throw new LauncherException($"Falta espaço em disco: são necessários {(bytes >> 20) + 300:N0} MB e há {free >> 20:N0} MB livres.");
    }
}
