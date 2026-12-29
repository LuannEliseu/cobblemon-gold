using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LauncherGold;

/// <summary>Conteúdo do launcher.json: tudo que muda de um modpack para outro.</summary>
public sealed class PackConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Minecraft { get; set; } = "";
    public string Fabric { get; set; } = "";
    public string Server { get; set; } = "";
    /// <summary>URL do manifest.json hospedado. Vazio = só funciona com a pasta do modpack ao lado do .exe.</summary>
    public string PackUrl { get; set; } = "";
    /// <summary>Chave pública que confere a assinatura do pacote baixado.</summary>
    public string PublicKey { get; set; } = "";
    public List<string> Include { get; set; } = [];
    public List<string> Exclude { get; set; } = [];
    /// <summary>Arquivos do jogador: instalados só se ainda não existirem.</summary>
    public List<string> Once { get; set; } = [];
    /// <summary>Arquivos que o jogador baixa da página oficial, e não deste servidor: caminho -> endereço.</summary>
    public Dictionary<string, string> Links { get; set; } = [];
}

public sealed class PackFile
{
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Size { get; set; }
    public bool Once { get; set; }
    /// <summary>Arquivo pequeno, que vai dentro do zip único em vez de ser baixado sozinho.</summary>
    public bool Bundled { get; set; }
}

public sealed class Manifest
{
    public PackConfig Pack { get; set; } = new();
    /// <summary>JSON de versão do Fabric, já com os arquivos de que o Minecraft Launcher precisa.</summary>
    public JsonObject Version { get; set; } = [];
    public PackFile? Bundle { get; set; }
    public List<PackFile> Files { get; set; } = [];
}

public sealed class PlayerOptions
{
    public int RamGb { get; set; }
    public bool AutoJoin { get; set; } = true;
    public bool CloseAfterLaunch { get; set; } = true;
}

/// <summary>Erro com mensagem pronta para mostrar ao jogador.</summary>
public class LauncherException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>O Minecraft Launcher está aberto e apagaria o perfil ao fechar.</summary>
public sealed class OfficialLauncherOpenException()
    : LauncherException("Feche o Minecraft Launcher e clique em JOGAR de novo.");

public readonly record struct Progress(string Text, double? Fraction);

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static T Parse<T>(string text) =>
        JsonSerializer.Deserialize<T>(text, Options) ?? throw new LauncherException("Arquivo JSON vazio.");

    /// <summary>Grava em um temporário e troca, para uma queda não deixar o arquivo pela metade.</summary>
    public static void WriteAtomic(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }
}
