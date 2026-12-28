using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace LauncherGold;

public partial class MainWindow : Window
{
    readonly PackConfig _pack;
    readonly IPackSource? _source;
    // "--minecraft <pasta>" usa outra pasta no lugar do .minecraft padrão.
    readonly string _dir = Environment.GetCommandLineArgs() is [_, "--minecraft", var dir] ? dir : Minecraft.DefaultDir;
    readonly PlayerOptions _options;
    readonly CancellationTokenSource _cts = new();
    bool _ready;

    string GameDir => Path.Combine(_dir, "modpacks", _pack.Id);
    string OptionsPath => Path.Combine(GameDir, ".launcher-options.json");

    public MainWindow()
    {
        InitializeComponent();

        // Com a pasta do modpack ao lado do .exe, usa ela; senão, baixa do endereço embutido.
        var here = AppContext.BaseDirectory;
        if (FolderSource.IsPack(here))
        {
            _pack = Json.Parse<PackConfig>(File.ReadAllText(Path.Combine(here, "launcher.json")));
            _source = new FolderSource(here);
        }
        else
        {
            using var r = new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("launcher.json")!);
            _pack = Json.Parse<PackConfig>(r.ReadToEnd());
            if (_pack.PackUrl != "") _source = new HttpSource(_pack.PackUrl, _pack.PublicKey);
        }

        var totalGb = (int)Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0);
        Ram.Maximum = Math.Clamp(totalGb - 2, 4, 16);
        _options = LoadOptions() ?? new PlayerOptions { RamGb = Math.Clamp(totalGb / 2, 4, 8) };
        _options.RamGb = Math.Clamp(_options.RamGb, 4, (int)Ram.Maximum);
        Ram.Value = _options.RamGb;
        RamTexto.Text = $"{_options.RamGb} GB";
        Entrar.IsChecked = _options.AutoJoin;
        FecharDepois.IsChecked = _options.CloseAfterLaunch;
        _ready = true;

        if (_source is null) Status.Text = "Falta configurar o endereço do modpack (packUrl) no launcher.json.";
        Loaded += async (_, _) => await ConsultarServidorAsync();
        Closed += (_, _) => _cts.Cancel();
    }

    async void JogarClick(object s, RoutedEventArgs e)
    {
        if (!await ExecutarAsync(verifyAll: false, launch: true)) return;
        if (_options.CloseAfterLaunch)
        {
            await Task.Delay(2500);
            Close();
        }
    }

    async void VerificarArquivos(object s, RoutedEventArgs e) => await ExecutarAsync(verifyAll: true, launch: false);

    async Task<bool> ExecutarAsync(bool verifyAll, bool launch)
    {
        if (_source is null) return false;
        Jogar.IsEnabled = Verificar.IsEnabled = false;
        Painel.Visibility = Visibility.Collapsed;
        Barra.Visibility = Visibility.Visible;
        Barra.IsIndeterminate = true;
        Status.Text = "Procurando atualizações...";
        var running = true;
        var progress = new Progress<Progress>(p =>
        {
            if (!running) return; // relatório atrasado não pode cobrir a mensagem final
            Status.Text = p.Text;
            Barra.IsIndeterminate = p.Fraction is null;
            Barra.Value = p.Fraction ?? 0;
        });
        try
        {
            await Task.Run(async () =>
            {
                var manifest = await _source.LoadAsync(_cts.Token);
                var installer = new Installer(_source, manifest, _dir);
                await installer.RunAsync(verifyAll, progress, _cts.Token);
                if (launch)
                    Minecraft.Register(manifest, _dir, installer.GameDir, _options, IconUri(), Minecraft.IsOfficialLauncherOpen());
            });
            running = false;
            if (!launch) Status.Text = "Todos os arquivos estão certos.";
            else if (Minecraft.OpenOfficialLauncher())
                Status.Text = $"Abrindo o Minecraft Launcher. Escolha \"{_pack.Name}\" e clique em Jogar.";
            else
            {
                Status.Text = "Instale o Minecraft Launcher oficial e clique em JOGAR de novo.";
                Abrir("https://www.minecraft.net/pt-br/download");
                return false;
            }
            return true;
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { return false; }
        catch (Exception ex)
        {
            running = false;
            Status.Text = ex switch
            {
                LauncherException => ex.Message,
                HttpRequestException or TaskCanceledException => "Não consegui baixar o modpack. Confira sua internet e tente de novo.",
                _ => "Algo deu errado: " + ex.Message,
            };
            return false;
        }
        finally
        {
            running = false;
            Barra.Visibility = Visibility.Hidden;
            Jogar.IsEnabled = Verificar.IsEnabled = true;
        }
    }

    async Task ConsultarServidorAsync()
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(8));
            var (online, max) = await Minecraft.PingAsync(_pack.Server, limit.Token);
            Servidor.Text = $"{_pack.Server}: online, {online} de {max} jogadores";
            Luz.Fill = new SolidColorBrush(Color.FromRgb(0x5F, 0xCB, 0x5A));
        }
        catch (Exception)
        {
            Servidor.Text = $"{_pack.Server}: sem resposta";
            Luz.Fill = new SolidColorBrush(Color.FromRgb(0xE0, 0x5A, 0x4E));
        }
    }

    static string IconUri()
    {
        using var s = Application.GetResourceStream(new Uri("Assets/perfil.png", UriKind.Relative)).Stream;
        using var m = new MemoryStream();
        s.CopyTo(m);
        return "data:image/png;base64," + Convert.ToBase64String(m.ToArray());
    }

    PlayerOptions? LoadOptions()
    {
        try { return Json.Parse<PlayerOptions>(File.ReadAllText(OptionsPath)); }
        catch (Exception e) when (e is IOException or JsonException or LauncherException) { return null; }
    }

    void SalvarOpcoes()
    {
        if (!_ready) return;
        _options.RamGb = (int)Ram.Value;
        _options.AutoJoin = Entrar.IsChecked == true;
        _options.CloseAfterLaunch = FecharDepois.IsChecked == true;
        try { Json.WriteAtomic(OptionsPath, JsonSerializer.Serialize(_options, Json.Options)); }
        catch (IOException e) { Status.Text = "Não consegui salvar as opções: " + e.Message; }
    }

    void RamMudou(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        RamTexto.Text = $"{(int)Ram.Value} GB";
        SalvarOpcoes();
    }

    void OpcaoMudou(object s, RoutedEventArgs e) => SalvarOpcoes();

    void AlternarOpcoes(object s, RoutedEventArgs e) =>
        Painel.Visibility = Painel.IsVisible ? Visibility.Collapsed : Visibility.Visible;

    void AbrirPasta(object s, RoutedEventArgs e)
    {
        Directory.CreateDirectory(GameDir);
        Abrir(GameDir);
    }

    static void Abrir(string alvo) => Process.Start(new ProcessStartInfo(alvo) { UseShellExecute = true })?.Dispose();

    void Arrastar(object s, MouseButtonEventArgs e) => DragMove();
    void Minimizar(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Fechar(object s, RoutedEventArgs e) => Close();
}
