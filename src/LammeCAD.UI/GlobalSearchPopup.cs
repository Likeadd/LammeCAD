using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Recherche globale (spec 18 § 4) : fenêtre surgissante non modale centrée en haut de la fenêtre. Flèches, Entrée, Échap ; à la fermeture le focus
/// revient au canevas du folio actif. Une seule à la fois par fenêtre.
/// </summary>
public sealed class GlobalSearchPopup : Popup
{
    private static GlobalSearchPopup? _current;

    private readonly MainViewModel _main;
    private readonly Window _owner;

    internal GlobalSearchPopup(MainViewModel main, Window owner)
    {
        _main = main;
        _owner = owner;
        Model = new GlobalSearchViewModel(main);
        var width = Math.Min(640, Math.Max(320, owner.ActualWidth - 40));

        QueryBox = new TextBox { Margin = new Thickness(8, 8, 8, 4) };
        AutomationProperties.SetName(QueryBox, Text.Get("search.name"));
        QueryBox.TextChanged += (_, _) => { Model.Query = QueryBox.Text; Sync(); };
        QueryBox.PreviewKeyDown += (_, e) => { if (HandleKey(e.Key)) e.Handled = true; };

        List = new ListBox { Margin = new Thickness(8, 0, 8, 4), MaxHeight = Math.Max(160, Math.Min(420, owner.ActualHeight - 200)), BorderThickness = new Thickness(0) };
        AutomationProperties.SetName(List, Text.Get("search.results"));
        ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Disabled);
        List.ItemTemplate = RowTemplate();
        var container = new Style(typeof(ListBoxItem), (Style?)owner.TryFindResource(typeof(ListBoxItem)));
        container.Setters.Add(new Setter(UIElement.IsEnabledProperty, new Binding(nameof(SearchRow.Enabled))));
        List.ItemContainerStyle = container;
        List.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem { IsEnabled: true }) HandleKey(Key.Enter);
        };

        var hint = new TextBlock { Text = Text.Get("search.hint"), Margin = new Thickness(8, 0, 8, 8), TextWrapping = TextWrapping.Wrap };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        hint.SetResourceReference(TextBlock.FontSizeProperty, "Volt.FontSecondary");

        var panel = new DockPanel();
        DockPanel.SetDock(QueryBox, Dock.Top);
        DockPanel.SetDock(hint, Dock.Bottom);
        panel.Children.Add(QueryBox);
        panel.Children.Add(hint);
        panel.Children.Add(List);

        var border = new Border { Width = width, BorderThickness = new Thickness(1), Child = panel };
        border.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        border.SetResourceReference(Border.BorderBrushProperty, "Volt.BorderStrong");
        border.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Volt.Text");
        border.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "Volt.FontFamily");
        border.SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "Volt.FontSize");

        Child = border;
        PlacementTarget = owner;
        Placement = PlacementMode.Relative;
        HorizontalOffset = Math.Max(0, (owner.ActualWidth - width) / 2);
        VerticalOffset = 8;
        StaysOpen = false;
        Opened += (_, _) => { QueryBox.Focus(); Keyboard.Focus(QueryBox); };
        Closed += (_, _) =>
        {
            if (ReferenceEquals(_current, this)) _current = null;
            ReturnFocus();
        };
        Sync();
    }

    internal GlobalSearchViewModel Model { get; }
    internal TextBox QueryBox { get; }
    internal ListBox List { get; }

    /// <summary>Pose la fabrique lue par <see cref="WpfUiServices.ShowGlobalSearch"/>.</summary>
    [ModuleInitializer]
    internal static void RegisterFactory() => UiFactories.GlobalSearch = Show;

    /// <summary>Sans fenêtre propriétaire chargée : sans effet.</summary>
    private static void Show(MainViewModel vm, Window? owner)
    {
        if (owner is not { IsLoaded: true }) return;
        if (_current != null) _current.IsOpen = false;
        _current = new GlobalSearchPopup(vm, owner) { IsOpen = true };
    }

    internal bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Down: Model.Move(1); Sync(); return true;
            case Key.Up: Model.Move(-1); Sync(); return true;
            case Key.PageDown: Model.Move(10); Sync(); return true;
            case Key.PageUp: Model.Move(-10); Sync(); return true;
            case Key.Escape: IsOpen = false; return true;
            case Key.Enter:
                Model.SelectedIndex = List.SelectedIndex;
                if (Model.SelectedIndex < 0 || !Model.Results[Model.SelectedIndex].Enabled) return true;
                IsOpen = false;
                // activation après la fermeture : une commande peut ouvrir une boîte de dialogue
                Dispatcher.BeginInvoke(() => { Model.Activate(); ReturnFocus(); });
                return true;
            default: return false;
        }
    }

    private void Sync()
    {
        if (!ReferenceEquals(List.ItemsSource, Model.Results)) List.ItemsSource = Model.Results;
        List.SelectedIndex = Model.SelectedIndex;
        if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
    }

    private void ReturnFocus()
    {
        if (!_owner.IsActive && Keyboard.FocusedElement is DependencyObject d && Window.GetWindow(d) is { } w && !ReferenceEquals(w, _owner)) return;   // une fenêtre ouverte par la commande garde le focus
        FindCanvas(_owner, _main.ActiveFolio)?.Focus();
    }

    internal static FolioCanvas? FindCanvas(DependencyObject root, FolioViewModel? folio)
    {
        if (root is FolioCanvas c && ReferenceEquals(c.DataContext, folio)) return c;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindCanvas(VisualTreeHelper.GetChild(root, i), folio) is { } found) return found;
        return null;
    }

    private static DataTemplate RowTemplate()
    {
        static FrameworkElementFactory Block(string path, Dock dock, string? brush)
        {
            var t = new FrameworkElementFactory(typeof(TextBlock));
            t.SetBinding(TextBlock.TextProperty, new Binding(path));
            t.SetValue(DockPanel.DockProperty, dock);
            t.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
            t.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            if (brush != null) t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }
        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.AppendChild(Block(nameof(SearchRow.Kind), Dock.Right, null));
        row.AppendChild(Block(nameof(SearchRow.Title), Dock.Left, null));
        row.AppendChild(Block(nameof(SearchRow.Detail), Dock.Left, null));
        return new DataTemplate { VisualTree = row };
    }
}
