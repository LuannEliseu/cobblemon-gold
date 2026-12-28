using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LauncherGold;

/// <summary>Cria a versão e o perfil no .minecraft e abre o Minecraft Launcher oficial.</summary>
public static class Minecraft
{
    const string StorePackage = "Microsoft.4297127D64EC6_8wekyb3d8bbwe";

    public static string DefaultDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");

    /// <param name="launcherOpen">Se o launcher oficial está aberto; nesse caso ele desfaria a mudança.</param>
    public static void Register(Manifest m, string dir, string gameDir, PlayerOptions opt, string? icon, bool launcherOpen)
    {
        var id = m.Pack.Id;
        var version = m.Version.DeepClone().AsObject();
        if (opt.AutoJoin && m.Pack.Server != "")
        {
            // Sem "rules", o argumento vale sempre: ao clicar em Jogar, entra direto no servidor.
            var game = version["arguments"]!["game"]!.AsArray();
            game.Add("--quickPlayMultiplayer");
            game.Add(m.Pack.Server);
        }
        var versionPath = Path.Combine(dir, "versions", id, id + ".json");
        var versionText = version.ToJsonString(Json.Options);
        var versionChanged = !File.Exists(versionPath) || File.ReadAllText(versionPath) != versionText;

        var wanted = new Dictionary<string, string>
        {
            ["name"] = m.Pack.Name,
            ["type"] = "custom",
            ["lastVersionId"] = id,
            ["gameDir"] = gameDir,
            ["javaArgs"] = $"-Xmx{opt.RamGb}G -XX:+UnlockExperimentalVMOptions -XX:+UseG1GC -XX:G1NewSizePercent=20 " +
                           "-XX:G1ReservePercent=20 -XX:MaxGCPauseMillis=50 -XX:G1HeapRegionSize=32M",
            ["icon"] = icon ?? "Gold_Block",
        };

        // A versão da Microsoft Store pode usar um arquivo próprio.
        var files = new[] { "launcher_profiles.json", "launcher_profiles_microsoft_store.json" }
            .Select(n => Path.Combine(dir, n)).Where(File.Exists).ToList();
        if (files.Count == 0) files.Add(Path.Combine(dir, "launcher_profiles.json"));
        var docs = files.Select(f => (Path: f, Root: ReadProfiles(f))).ToList();
        var profilesChanged = docs.Any(d => wanted.Any(w =>
            d.Root["profiles"]?[id]?[w.Key] is not JsonValue v || !v.TryGetValue<string>(out var s) || s != w.Value));

        if (launcherOpen)
        {
            if (versionChanged || profilesChanged) throw new OfficialLauncherOpenException();
            return;
        }

        if (versionChanged) Json.WriteAtomic(versionPath, versionText);
        var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        foreach (var (path, root) in docs)
        {
            if (root["profiles"] is not JsonObject profiles) root["profiles"] = profiles = [];
            if (profiles[id] is not JsonObject p) profiles[id] = p = new JsonObject { ["created"] = now };
            foreach (var (k, v) in wanted) p[k] = v;
            p["lastUsed"] = now; // o mais recente aparece primeiro na lista
            if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
            Json.WriteAtomic(path, root.ToJsonString(Json.Options));
        }
    }

    static JsonObject ReadProfiles(string path)
    {
        if (!File.Exists(path)) return new JsonObject { ["profiles"] = new JsonObject(), ["settings"] = new JsonObject(), ["version"] = 3 };
        try { return JsonNode.Parse(File.ReadAllText(path))!.AsObject(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException)
        {
            throw new LauncherException($"{Path.GetFileName(path)} está corrompido. Abra e feche o Minecraft Launcher e tente de novo.", e);
        }
    }

    public static bool IsOfficialLauncherOpen()
    {
        var found = Process.GetProcessesByName("MinecraftLauncher").Concat(Process.GetProcessesByName("Minecraft")).ToArray();
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>Abre o Minecraft Launcher (Store ou instalador antigo). Devolve false se não estiver instalado.</summary>
    public static bool OpenOfficialLauncher()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (Directory.Exists(Path.Combine(local, "Packages", StorePackage)))
        {
            Process.Start("explorer.exe", $@"shell:AppsFolder\{StorePackage}!Minecraft")?.Dispose();
            return true;
        }
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
        {
            var exe = Path.Combine(Environment.GetFolderPath(root), "Minecraft Launcher", "MinecraftLauncher.exe");
            if (!File.Exists(exe)) continue;
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose();
            return true;
        }
        return false;
    }

    /// <summary>Consulta a lista de servidores: devolve jogadores online e máximo.</summary>
    public static async Task<(int Online, int Max)> PingAsync(string address, CancellationToken ct)
    {
        var parts = address.Split(':');
        var port = parts.Length > 1 ? ushort.Parse(parts[1]) : (ushort)25565;
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(parts[0], port, ct);
        await using var s = tcp.GetStream();

        var host = Encoding.UTF8.GetBytes(parts[0]);
        var p = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(p, port);
        byte[] hello = [0, .. VarInt(767), .. VarInt(host.Length), .. host, .. p, 1];
        await s.WriteAsync((byte[])[.. VarInt(hello.Length), .. hello, 1, 0], ct);

        await ReadVarInt(s, ct); // tamanho do pacote
        await ReadVarInt(s, ct); // id do pacote
        var len = await ReadVarInt(s, ct);
        if (len is < 2 or > 1_000_000) throw new InvalidDataException();
        var data = new byte[len];
        await s.ReadExactlyAsync(data, ct);
        var players = JsonNode.Parse(data)!["players"]!;
        return ((int)players["online"]!, (int)players["max"]!);
    }

    static byte[] VarInt(int value)
    {
        var v = (uint)value;
        var r = new List<byte>();
        for (; v > 127; v >>= 7) r.Add((byte)(v | 128));
        r.Add((byte)v);
        return [.. r];
    }

    static async Task<int> ReadVarInt(Stream s, CancellationToken ct)
    {
        var b = new byte[1];
        for (int r = 0, shift = 0; shift < 35; shift += 7)
        {
            await s.ReadExactlyAsync(b, ct);
            r |= (b[0] & 127) << shift;
            if (b[0] < 128) return r;
        }
        throw new InvalidDataException();
    }
}
