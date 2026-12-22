using LammeCAD.Application.Localization;
using System.Windows;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Processus de conversion d'un .dwg lancé par l'application elle-même : ni fenêtre, ni réglages.
        if (Infrastructure.Import.DwgConverter.RunChild(e.Args) is { } code) Environment.Exit(code);
        Infrastructure.Import.DwgConverter.HostExecutable = Environment.ProcessPath;
        base.OnStartup(e);
        Text.Current = Text.ForLanguage(UiSettings.Load().EffectiveLanguage());
        // Langue des composants tiers (menus des panneaux AvalonDock, menus contextuels WPF) : celle de l'interface, pas celle de Windows.
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = Text.Current;
        System.Threading.Thread.CurrentThread.CurrentUICulture = Text.Current;
        DispatcherUnhandledException += (_, a) =>
        {
            if (a.Exception is LammeCAD.Application.Documents.DocumentReadOnlyException)
            {
                // geste de dessin sur un projet en lecture seule : rien n'a été écrit, le bandeau l'explique déjà
                (MainWindow?.DataContext as MainViewModel)?.Log(Text.Get("ro.refused"));
                a.Handled = true;
                return;
            }
            (MainWindow?.DataContext as MainViewModel)?.EventLog?.Append(DateTime.Now, "ERREUR " + a.Exception);
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LammeCAD");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"), DateTime.Now.ToString("O") + Environment.NewLine + a.Exception + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            MessageWindow.Show(MainWindow, a.Exception.Message, MessageButtons.Ok, MessageKind.Error, Text.Get("appxaml.001"));
            a.Handled = true;
        };
        ScreenFit.Register();   // chaque fenêtre tient dans l'écran qui l'affiche, quelle que soit sa taille
        LammeCAD.UI.MainWindow.AdaptToScreen = true;   // petit écran : panneaux empilés regroupés en onglets
        var vm = new MainViewModel();
        if (vm.Chrome.IsFirstRun) vm.SimpleView = true;   // tout premier lancement : menus réduits, « Tout afficher » les rend complets
        var splash = new SplashWindow();
        splash.Show();
        // .vcad (projet), .vlib (base d'articles) ou .vtb (cartouche) : associations de l'installeur, traitées par MainViewModel.Startup
        var win = new MainWindow(vm, MainViewModel.StartupFileOf(e.Args));
        win.WindowState = WindowState.Maximized;   // grande fenêtre dès le lancement
        MainWindow = win;
        splash.CloseWhenRendered(win);
        win.Show();
        OpenGettingStartedOnFirstFolio(vm);
    }

    /// <summary>La mise en route s'ouvre dès qu'un premier folio est affiché, à chaque lancement tant que l'utilisateur ne l'a pas désactivée.</summary>
    private void OpenGettingStartedOnFirstFolio(MainViewModel vm)
    {
        System.ComponentModel.PropertyChangedEventHandler? handler = null;
        handler = (_, a) =>
        {
            if (a.PropertyName != nameof(MainViewModel.ActiveFolio) || vm.ActiveFolio == null) return;
            vm.PropertyChanged -= handler;
            Dispatcher.BeginInvoke(vm.GettingStarted.OpenAtStartup, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        };
        vm.PropertyChanged += handler;
    }
}
