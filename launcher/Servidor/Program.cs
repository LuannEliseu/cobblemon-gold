// Servidor de download do modpack. Só entrega manifest.json e arquivos cujo nome é um hash:
// não há banco de dados, login, upload nem comando, e nenhum caminho do pedido chega ao disco.
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;

if (args is not [var pasta, var portaTexto, var mbTexto]
    || !ushort.TryParse(portaTexto, out var porta) || !int.TryParse(mbTexto, out var mb) || mb < 1
    || !File.Exists(Path.Combine(pasta, "manifest.json")))
{
    Console.Error.WriteLine("Uso: servidor-modpack <pasta do pacote> <porta> <MB por segundo>");
    return 2;
}
pasta = Path.GetFullPath(pasta);
Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; // os servidores de jogo vêm primeiro

var b = WebApplication.CreateSlimBuilder();
b.Logging.ClearProviders();
b.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.ListenAnyIP(porta);
    k.Limits.MaxConcurrentConnections = 150;
    k.Limits.MaxRequestBodySize = 0;
    k.Limits.MaxRequestLineSize = 512;
    k.Limits.MaxRequestHeadersTotalSize = 4096;
    k.Limits.MaxRequestHeaderCount = 20;
    k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(8); // contra conexões lentas de propósito
    k.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(20);
});

static string Ip(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "?";
b.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.GlobalLimiter = PartitionedRateLimiter.CreateChained(
        // Uma instalação completa faz cerca de 75 pedidos, 5 por vez.
        PartitionedRateLimiter.Create<HttpContext, string>(c => RateLimitPartition.GetFixedWindowLimiter(Ip(c),
            _ => new() { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) })),
        PartitionedRateLimiter.Create<HttpContext, string>(c => RateLimitPartition.GetConcurrencyLimiter(Ip(c),
            _ => new() { PermitLimit = 10, QueueLimit = 5 })),
        PartitionedRateLimiter.Create<HttpContext, int>(_ => RateLimitPartition.GetConcurrencyLimiter(0,
            _ => new() { PermitLimit = 80, QueueLimit = 0 })));
});

// Teto somado de todos os downloads, para sobrar internet para o jogo.
const int Bloco = 64 * 1024;
var porTique = Math.Max(1, mb * 1024 * 1024 / Bloco / 10);
using var banda = new TokenBucketRateLimiter(new()
{
    TokenLimit = porTique * 2, TokensPerPeriod = porTique, ReplenishmentPeriod = TimeSpan.FromMilliseconds(100),
    QueueLimit = 1000, QueueProcessingOrder = QueueProcessingOrder.OldestFirst, AutoReplenishment = true,
});

var app = b.Build();
app.UseRateLimiter();
app.Run(async c =>
{
    var nome = c.Request.Path.Value?.TrimStart('/') ?? "";
    c.Response.Headers.XContentTypeOptions = "nosniff";
    if (!HttpMethods.IsGet(c.Request.Method)) { c.Response.StatusCode = 405; return; }
    if (!Regex.IsMatch(nome, @"\A([0-9a-f]{64}|manifest\.json)\z")) { c.Response.StatusCode = 404; return; }

    var desvio = Path.Combine(pasta, nome + ".url"); // escrito pelo empacotador
    if (File.Exists(desvio)) { c.Response.Redirect((await File.ReadAllTextAsync(desvio)).Trim()); return; }

    FileStream f;
    try { f = new FileStream(Path.Combine(pasta, nome), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, true); }
    catch (IOException) { c.Response.StatusCode = 404; return; }

    await using (f)
    {
        c.Response.ContentType = "application/octet-stream";
        c.Response.ContentLength = f.Length;
        if (nome == "manifest.json")
        {
            c.Response.Headers.CacheControl = "no-cache";
            Console.WriteLine($"{DateTime.Now:dd/MM HH:mm:ss} {Ip(c)} verificou o modpack");
        }
        var buf = new byte[Bloco];
        try
        {
            int n;
            while ((n = await f.ReadAsync(buf, c.RequestAborted)) > 0)
            {
                using var vez = await banda.AcquireAsync(1, c.RequestAborted);
                if (!vez.IsAcquired) { c.Abort(); return; }
                await c.Response.Body.WriteAsync(buf.AsMemory(0, n), c.RequestAborted);
            }
        }
        catch (OperationCanceledException) { } // o jogador fechou ou perdeu a conexão
    }
});
Console.WriteLine($"Servindo {pasta} na porta {porta}, até {mb} MB/s no total. Ctrl+C para parar.");
app.Run();
return 0;
