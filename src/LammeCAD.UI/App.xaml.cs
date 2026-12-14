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
        var splash = new SplashWindow();
        splash.Show();
        // .vcad (projet), .vlib (base d'articles) ou .vtb (cartouche) : associations de l'installeur, traitées par MainViewModel.Startup
        var win = new MainWindow(vm, MainViewModel.StartupFileOf(e.Args));
        win.WindowState = WindowState.Maximized;   // grande fenêtre dès le lancement
        MainWindow = win;
        splash.CloseWhenRendered(win);
        win.Show();
        ShowShortcutsOnFirstProject(vm, win);
    }

    /// <summary>Premier lancement : l'aide-mémoire des raccourcis s'ouvre (non modal) dès qu'un premier folio est affiché, une seule fois.</summary>
    private static void ShowShortcutsOnFirstProject(MainViewModel vm, Window owner)
    {
        System.ComponentModel.PropertyChangedEventHandler? handler = null;
        handler = (_, a) =>
        {
            if (a.PropertyName != nameof(MainViewModel.ActiveFolio) || vm.ActiveFolio == null) return;
            vm.PropertyChanged -= handler;
            if (!vm.TakeFirstRunShortcutSheet()) return;
            owner.Dispatcher.BeginInvoke(() => new ShortcutSheetWindow(vm) { Owner = owner }.Show(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        };
        vm.PropertyChanged += handler;
    }
}
