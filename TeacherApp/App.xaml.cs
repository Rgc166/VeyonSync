using System.Windows;
using VeyonSync.Desktop;

namespace VeyonSync.TeacherApp;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Palette.Thc.Apply(Resources);
        ShellState.Current.Init("thc");
        DispatcherUnhandledException += (_, ex) =>
        {
            Notice.Error("Erro inesperado: " + ex.Exception.Message);
            ex.Handled = true;
        };
        var w = new MainWindow();
        AppIcon.TryApply(w);
        MainWindow = w;
        var i = Array.IndexOf(e.Args, "--page");
        if (i >= 0 && i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var page)) w.GoTo(page);
        w.Show();
    }
}
