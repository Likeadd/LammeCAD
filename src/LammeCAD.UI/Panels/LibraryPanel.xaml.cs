using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Bibliothèque de symboles : recherche, arbre à vignettes virtualisées, insertion (double clic, Entrée, glisser), favoris.
/// Reçoit le ViewModel par <c>DataContext</c>.
/// </summary>
public partial class LibraryPanel : UserControl
{
    private Point _pressAt;
    private SymbolNode? _pressed;

    public LibraryPanel()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (Vm is { } vm) vm.ThumbnailDpi = VisualTreeHelper.GetDpi(this).DpiScaleX; };
        SearchIcon.Data = MenuBuilder.IconGeometry("tools.search");
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old) old.Library.PropertyChanged -= OnLibraryChanged;
            if (e.NewValue is MainViewModel vm) { vm.Library.PropertyChanged += OnLibraryChanged; ShowBases(); }
        };
        LibSearch.TextChanged += (_, _) => SearchHint.Visibility = LibSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void OnLibraryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.StatusText)) ShowBases();
    }

    /// <summary>« Bases : toutes », ou la liste des bases actives du projet ouvert.</summary>
    internal void ShowBases()
    {
        if (Vm is not { Doc: not null } vm) return;
        var active = vm.ActiveBases();
        BasesText.Text = Text.Format("bases.button.text", active.Count == vm.KnownBases().Count ? Text.Get("bases.all") : string.Join(", ", active.Select(b => b.Name)));
    }

    /// <summary>Menu des bases : une case par base (le menu reste ouvert pour en cocher plusieurs), puis la fenêtre complète.</summary>
    internal ContextMenu BuildBasesMenu(MainViewModel vm)
    {
        var menu = new ContextMenu { PlacementTarget = BasesButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var b in vm.KnownBases())
        {
            var item = new MenuItem { Header = new TextBlock { Text = b.Name }, IsCheckable = true, StaysOpenOnClick = true, IsChecked = vm.ActiveBases().Any(a => a.Id == b.Id) };
            System.Windows.Automation.AutomationProperties.SetName(item, b.Name);
            item.Click += (_, _) =>
            {
                var ids = vm.ActiveBases().Select(a => a.Id).Where(i => i != b.Id).ToList();
                if (item.IsChecked) ids.Add(b.Id);
                if (vm.SetActiveBases(ids) is not { } refused) return;
                item.IsChecked = !item.IsChecked;
                vm.Ui.Warn(refused);
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var manage = new MenuItem { Header = Text.Get("bases.manage") };
        manage.Click += (_, _) => vm.Registry.Execute("symbol.bases");
        menu.Items.Add(manage);
        return menu;
    }

    private void Bases_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is { Doc: not null } vm) BuildBasesMenu(vm).IsOpen = true;
    }

    private bool _airy;

    /// <summary>Présentation du panneau volant (spec 19) : champ sans bordure, arbre aéré (lignes de 28 px), jamais de barre de défilement horizontale, pied sur une ligne.</summary>
    internal bool Airy
    {
        get => _airy;
        set
        {
            if (_airy == value) return;
            _airy = value;
            if (!value) return;
            LibSearch.BorderThickness = new Thickness(0);
            LibSearch.Height = 30;
            LibSearch.VerticalContentAlignment = VerticalAlignment.Center;
            LibSearch.SetResourceReference(Control.BackgroundProperty, "Volt.Field");
            LibSearch.SetResourceReference(Control.BorderBrushProperty, "Volt.Field");
            ScrollViewer.SetHorizontalScrollBarVisibility(LibTree, ScrollBarVisibility.Disabled);
            var style = new Style(typeof(TreeViewItem), (Style)LibTree.ItemContainerStyle);
            style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 28.0));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            LibTree.ItemContainerStyle = style;
            LibStatus.TextWrapping = TextWrapping.NoWrap;
            LibStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (Vm is { } vm) vm.ThumbnailDpi = newDpi.DpiScaleX;
    }

    /// <summary>Données glissées vers le canevas : la clé du symbole au format interne.</summary>
    internal static DataObject DragData(string key) => new(DragFormats.SymbolKey, key);

    private void LibTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (Vm is { } vm) vm.Library.SelectedKey = (e.NewValue as SymbolNode)?.Key;
    }

    private void Insert(SymbolNode? n)
    {
        if (n != null) Vm?.Registry.Execute("symbol.insert", n.Key);
    }

    private void LibTree_DoubleClick(object sender, MouseButtonEventArgs e) => Insert(LibTree.SelectedItem as SymbolNode);

    private void LibTree_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || LibTree.SelectedItem is not SymbolNode n) return;
        Insert(n);
        e.Handled = true;
    }

    private static TreeViewItem? ItemAt(object source)
    {
        var d = source as DependencyObject;
        while (d != null && d is not TreeViewItem) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as TreeViewItem;
    }

    private void LibTree_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressAt = e.GetPosition(this);
        _pressed = ItemAt(e.OriginalSource)?.DataContext as SymbolNode;
    }

    private void LibTree_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed == null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(this) - _pressAt;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var key = _pressed.Key;
        _pressed = null;
        DragDrop.DoDragDrop(LibTree, DragData(key), DragDropEffects.Copy);
    }

    private void LibTree_RightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemAt(e.OriginalSource) is { } item) item.IsSelected = true;
    }

    private void Menu_Opened(object sender, RoutedEventArgs e)
    {
        var n = LibTree.SelectedItem as SymbolNode;
        InsertItem.IsEnabled = FavoriteItem.IsEnabled = n != null;
        FavoriteItem.Header = Text.Get(n is { IsFavorite: true } ? "library.favorite.remove" : "library.favorite.add");
        CopySymbolItem.IsEnabled = n != null;
        bool user = n != null && Vm?.IsUserSymbol(n.Key) == true;
        EditSymbolItem.IsEnabled = ExportSymbolItem.IsEnabled = DeleteSymbolItem.IsEnabled = user;
    }

    private void NewSymbol_Click(object sender, RoutedEventArgs e) => Vm?.Registry.Execute("symbol.editor.new", null);

    private void CopySymbol_Click(object sender, RoutedEventArgs e)
    {
        if (LibTree.SelectedItem is SymbolNode n) Vm?.Registry.Execute("symbol.editor.copy", n.Key);
    }

    private void EditSymbol_Click(object sender, RoutedEventArgs e)
    {
        if (LibTree.SelectedItem is SymbolNode n) Vm?.Registry.Execute("symbol.editor.edit", n.Key);
    }

    private void ExportSymbol_Click(object sender, RoutedEventArgs e)
    {
        if (LibTree.SelectedItem is SymbolNode n) Vm?.Registry.Execute("symbol.user.export", new SymbolFileArgs(n.Key));
    }

    private void DeleteSymbol_Click(object sender, RoutedEventArgs e)
    {
        if (LibTree.SelectedItem is SymbolNode n) Vm?.Registry.Execute("symbol.user.delete", new SymbolFileArgs(n.Key));
    }

    private void Insert_Click(object sender, RoutedEventArgs e) => Insert(LibTree.SelectedItem as SymbolNode);

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (LibTree.SelectedItem is SymbolNode n) Vm?.Library.ToggleFavorite(n.Key);
    }
}
