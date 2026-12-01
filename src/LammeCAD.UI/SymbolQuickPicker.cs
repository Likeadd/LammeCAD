using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Recherche rapide de symbole au curseur (touche S) : fenêtre surgissante, flèches, Entrée pose l'outil d'insertion, Échap ferme ; le focus revient au canevas.</summary>
public sealed class SymbolQuickPicker : Popup
{
    private static SymbolQuickPicker? _current;
    private readonly MainViewModel _main;
    private readonly Window _owner;

    internal SymbolQuickPicker(MainViewModel main, Window owner)
    {
        _main = main;
        _owner = owner;
        Model = new SymbolQuickSearchViewModel(main);
        QueryBox = new TextBox { Margin = new Thickness(8, 8, 8, 4) };
        AutomationProperties.SetName(QueryBox, Text.Get("quick.symbol.name"));
        QueryBox.TextChanged += (_, _) => { Model.Query = QueryBox.Text; Sync(); };
        QueryBox.PreviewKeyDown += (_, e) => { if (HandleKey(e.Key)) e.Handled = true; };
        List = new ListBox { Margin = new Thickness(8, 0, 8, 4), MaxHeight = 320, BorderThickness = new Thickness(0), MinWidth = 320 };
        AutomationProperties.SetName(List, Text.Get("quick.symbol.results"));
        ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Disabled);
        var row = new FrameworkElementFactory(typeof(DockPanel));
        var detail = new FrameworkElementFactory(typeof(TextBlock));
        detail.SetBinding(TextBlock.TextProperty, new Binding(nameof(SymbolHit.Detail)));
        detail.SetValue(DockPanel.DockProperty, Dock.Right);
        detail.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 0, 0));
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(SymbolHit.Name)));
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        row.AppendChild(detail);
        row.AppendChild(name);
        List.ItemTemplate = new DataTemplate { VisualTree = row };
        List.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem item) { Model.Selected = List.ItemContainerGenerator.IndexFromContainer(item); HandleKey(Key.Enter); }
        };
        var hint = new TextBlock { Text = Text.Get("quick.symbol.hint"), Margin = new Thickness(8, 0, 8, 8), TextWrapping = TextWrapping.Wrap };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        hint.SetResourceReference(TextBlock.FontSizeProperty, "Volt.FontSecondary");
        var panel = new DockPanel();
        DockPanel.SetDock(QueryBox, Dock.Top);
        DockPanel.SetDock(hint, Dock.Bottom);
        panel.Children.Add(QueryBox);
        panel.Children.Add(hint);
        panel.Children.Add(List);
        var border = new Border { BorderThickness = new Thickness(1), Child = panel };
        border.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        border.SetResourceReference(Border.BorderBrushProperty, "Volt.BorderStrong");
        border.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Volt.Text");
        border.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "Volt.FontFamily");
        border.SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "Volt.FontSize");
        Child = border;
        PlacementTarget = owner;
        Placement = PlacementMode.MousePoint;
        StaysOpen = false;
        Opened += (_, _) => { QueryBox.Focus(); Keyboard.Focus(QueryBox); };
        Closed += (_, _) =>
        {
            if (ReferenceEquals(_current, this)) _current = null;
            GlobalSearchPopup.FindCanvas(_owner, _main.ActiveFolio)?.Focus();
        };
        Sync();
    }

    /// <summary>Recherche ouverte (nulle si aucune).</summary>
    internal static SymbolQuickPicker? Current => _current;

    internal SymbolQuickSearchViewModel Model { get; }
    internal TextBox QueryBox { get; }
    internal ListBox List { get; }

    /// <summary>Ouvre la recherche au curseur ; faux (sans effet) si la fenêtre n'est pas chargée.</summary>
    internal static bool Show(MainViewModel vm, Window? owner)
    {
        if (owner is not { IsLoaded: true }) return false;
        if (_current != null) _current.IsOpen = false;
        _current = new SymbolQuickPicker(vm, owner) { IsOpen = true };
        return true;
    }

    internal bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Down: Model.Move(1); Sync(); return true;
            case Key.Up: Model.Move(-1); Sync(); return true;
            case Key.Escape: IsOpen = false; return true;
            case Key.Enter:
                IsOpen = false;
                Dispatcher.BeginInvoke(new Action(() => { if (Model.Accept()) GlobalSearchPopup.FindCanvas(_owner, _main.ActiveFolio)?.Focus(); }));
                return true;
            default: return false;
        }
    }

    private void Sync()
    {
        if (!ReferenceEquals(List.ItemsSource, Model.Results)) List.ItemsSource = Model.Results;
        List.SelectedIndex = Model.Selected;
        if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
    }
}
