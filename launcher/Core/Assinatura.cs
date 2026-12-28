using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LauncherGold;

/// <summary>Manifesto assinado: o launcher só aceita pacotes feitos com a chave privada do dono.</summary>
public sealed class SignedManifest
{
    public string Payload { get; set; } = "";
    public string Signature { get; set; } = "";

    /// <summary>Fica fora do projeto, para nunca ir para o GitHub nem para o pacote.</summary>
    public static string KeyPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cobblemon-gold", "chave-privada.pem");

    /// <summary>Cria a chave, se ainda não existir, e devolve a parte pública.</summary>
    public static string EnsureKey()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (File.Exists(KeyPath)) key.ImportFromPem(File.ReadAllText(KeyPath));
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(KeyPath)!);
            File.WriteAllText(KeyPath, key.ExportPkcs8PrivateKeyPem());
        }
        return Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }

    public static string Sign(Manifest m)
    {
        if (!File.Exists(KeyPath)) throw new LauncherException("Falta a chave de assinatura. Rode antes: launcher-cli chave");
        using var key = ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(KeyPath));
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        if (publicKey != m.Pack.PublicKey)
            throw new LauncherException("A chave deste PC não é a do launcher.json. Os jogadores recusariam este pacote.");
        var payload = JsonSerializer.Serialize(m, Json.Options);
        var signature = key.SignData(Encoding.UTF8.GetBytes(payload), HashAlgorithmName.SHA256);
        return JsonSerializer.Serialize(
            new SignedManifest { Payload = payload, Signature = Convert.ToBase64String(signature) }, Json.Options);
    }

    public static Manifest Open(string text, string publicKey)
    {
        try
        {
            var s = Json.Parse<SignedManifest>(text);
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            if (key.VerifyData(Encoding.UTF8.GetBytes(s.Payload), Convert.FromBase64String(s.Signature), HashAlgorithmName.SHA256))
                return Json.Parse<Manifest>(s.Payload);
        }
        catch (Exception e) when (e is JsonException or FormatException or CryptographicException) { }
        throw new LauncherException("O modpack recebido não tem a assinatura correta. Nada foi instalado.");
    }
}
