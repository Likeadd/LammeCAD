using System.Windows;
using LammeCAD.Application.Localization;
using LammeCAD.UI.Panels;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Panneau Macros dans une fenêtre (habillage classique : pas de rail) ; même vue et mêmes commandes que l'espace Macros.</summary>
public static class MacroWindows
{
    private static Window? _open;

    public static void Show(MainViewModel vm)
    {
        if (_open is { IsLoaded: true }) { _open.Activate(); return; }
        _open = new Window
        {
            Title = Text.Get("p20.panel.name"), Width = 340, Height = 560, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = System.Windows.Application.Current?.MainWindow, ShowInTaskbar = false,
            Content = new MacroPanel { DataContext = vm, Margin = new Thickness(6) },
        };
        _open.SetResourceReference(Window.BackgroundProperty, "Volt.Surface");
        _open.Show();
    }
}
