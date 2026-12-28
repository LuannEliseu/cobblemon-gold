using System.Windows;

namespace LauncherGold;

public partial class App : Application
{
    Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _single = new Mutex(true, "CobblemonGoldLauncher", out var first);
        if (!first)
        {
            MessageBox.Show("O launcher já está aberto.", "Cobblemon Gold");
            Shutdown();
            return;
        }
        new MainWindow().Show();
    }
}
