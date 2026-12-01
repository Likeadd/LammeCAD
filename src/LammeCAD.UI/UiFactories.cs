using System.Windows;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Fabriques de fenêtres posées par le lot propriétaire (initialiseur de module de son fichier) ; nulles = sans effet.
/// <see cref="ImportAssistant"/> : L7-g ; <see cref="GlobalSearch"/> : L7-c.
/// </summary>
public static class UiFactories
{
    public static Action<MainViewModel, Window?>? ImportAssistant, GlobalSearch;
}
