using LammeCAD.Application.Localization;
using System.Windows;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Text.Current = Text.ForLanguage(UiSettings.Load().EffectiveLanguage());
        DispatcherUnhandledException += (_, a) =>
        {
            if (a.Exception is LammeCAD.Application.Documents.DocumentReadOnlyException)
            {
                // geste de dessin sur un projet en lecture seule : rien n'a été écrit, le bandeau l'explique déjà
                (MainWindow?.DataContext as MainViewModel)?.Log(Text.Get("ro.refused"));
                a.Handled = true;
                return;
            }
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LammeCAD");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"), DateTime.Now.ToString("O") + Environment.NewLine + a.Exception + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            MessageBox.Show(a.Exception.Message, Text.Get("appxaml.001"), MessageBoxButton.OK, MessageBoxImage.Error);
            a.Handled = true;
        };
        var vm = new MainViewModel();
        var splash = new SplashWindow();
        splash.Show();
        // .vcad (projet), .vlib (base d'articles) ou .vtb (cartouche) : associations de l'installeur, traitées par MainViewModel.Startup
        var win = new MainWindow(vm, MainViewModel.StartupFileOf(e.Args));
        MainWindow = win;
        splash.CloseWhenRendered(win);
        win.Show();
    }
}
