using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Panneau Macros (spec 20 § 6) : liste à vignettes, recherche, favoris ; double clic / Entrée = <c>macro.insert</c>, glisser vers le canevas,
/// menu : insérer, favori, modifier, renommer, supprimer, exporter (macros de départ en lecture seule). Reçoit le ViewModel par <c>DataContext</c>.
/// </summary>
public partial class MacroPanel : UserControl
{
    private Point _pressAt;
    private MacroItem? _pressed;

    public MacroPanel()
    {
        InitializeComponent();
        Search.TextChanged += (_, _) => SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        IsVisibleChanged += (_, _) => { if (IsVisible) Vm?.Macros.Refresh(); };
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>Données glissées vers le canevas : le nom de la macro au format interne.</summary>
    internal static DataObject DragData(string name) => new(DragFormats.MacroName, name);

    internal ListBox MacroList => List;

    private MacroItem? Current => List.SelectedItem as MacroItem;

    private void Insert(MacroItem? m)
    {
        if (m != null) Vm?.Registry.Execute("macro.insert", new MacroInsertArgs(m.Name));
    }

    private void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemAt(e.OriginalSource) != null) Insert(Current);
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Current is not { } m) return;
        Insert(m);
        e.Handled = true;
    }

    private static ListBoxItem? ItemAt(object source)
    {
        var d = source as DependencyObject;
        while (d != null && d is not ListBoxItem) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as ListBoxItem;
    }

    private void List_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressAt = e.GetPosition(this);
        _pressed = ItemAt(e.OriginalSource)?.DataContext as MacroItem;
    }

    private void List_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed == null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(this) - _pressAt;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var name = _pressed.Name;
        _pressed = null;
        DragDrop.DoDragDrop(List, DragData(name), DragDropEffects.Copy);
    }

    private void List_RightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemAt(e.OriginalSource) is { } item) item.IsSelected = true;
    }

    private void Menu_Opened(object sender, RoutedEventArgs e)
    {
        var m = Current;
        InsertItem.IsEnabled = FavoriteItem.IsEnabled = ExportItem.IsEnabled = m != null;
        EditItem.IsEnabled = RenameItem.IsEnabled = DeleteItem.IsEnabled = ReplaceItem.IsEnabled = m is { IsStarter: false };
        UpdateItem.IsEnabled = m != null;
        FavoriteItem.Header = Text.Get(m is { IsFavorite: true } ? "p20.menu.favorite.remove" : "p20.menu.favorite.add");
    }

    private void Insert_Click(object sender, RoutedEventArgs e) => Insert(Current);

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { } m) Vm?.Macros.ToggleFavorite(m.Name);
    }

    private void Edit_Click(object sender, RoutedEventArgs e) => Run("macro.edit");
    private void Rename_Click(object sender, RoutedEventArgs e) => Run("macro.rename");
    private void Delete_Click(object sender, RoutedEventArgs e) => Run("macro.delete");
    private void Export_Click(object sender, RoutedEventArgs e) => Run("macro.export");
    private void Replace_Click(object sender, RoutedEventArgs e) => Run("macro.replace");
    private void UpdateOccurrences_Click(object sender, RoutedEventArgs e) => Run("macro.occurrences.update");

    private void Run(string id)
    {
        if (Current != null) Vm?.Registry.Execute(id, null);
    }
}
