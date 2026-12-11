using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Articles;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// « Choisir le matériel » : recherche par référence ou mots-clés en haut, catégories à gauche, critères en cascade au centre (boutons, ou liste
/// au-delà de <see cref="MaxChips"/> valeurs), résultats et fiche à droite. La logique est dans <see cref="EquipmentPickerViewModel"/>.
/// </summary>
public sealed class EquipmentPickerWindow : Window
{
    private const int MaxChips = 12;

    private readonly EquipmentPickerViewModel _vm;
    private readonly ListBox _categories = new() { BorderThickness = new Thickness(0) };
    private readonly StackPanel _facets = new();
    private readonly DataGrid _results = GridKit.Grid();
    private readonly StackPanel _sheet = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _widen = new(), _clear = new(), _free = new(), _accept = new() { IsDefault = true };
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private bool _filling;

    internal TextBox SearchBox { get; } = new();
    internal TextBox QuantityBox { get; } = new() { Width = 64 };
    internal CheckBox ReplaceBox { get; } = new() { VerticalAlignment = VerticalAlignment.Center };
    internal Button AcceptButton => _accept;
    internal DataGrid ResultGrid => _results;
    internal ListBox CategoryList => _categories;
    internal StackPanel FacetPanel => _facets;

    public EquipmentPickerWindow(EquipmentPickerViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("equip.title");
        Resources.MergedDictionaries.Add(Visuals.Styles());
        Modal(this, 1180, 740, 820, 500);
        foreach (var b in new[] { _widen, _clear, _free }) b.Style = (Style)Resources["Modern.Outline"];
        _accept.Style = (Style)Resources["Modern.Primary"];

        Content = Build();
        _typing.Tick += (_, _) => FlushSearch();
        _vm.PropertyChanged += OnChanged;
        Closed += (_, _) => { _typing.Stop(); _vm.PropertyChanged -= OnChanged; };
        Fill();
        Loaded += (_, _) => { SearchBox.Focus(); Keyboard.Focus(SearchBox); };
    }

    /// <summary>Fenêtre modale : taille à l'échelle d'interface bornée par l'écran, police et couleurs du thème.</summary>
    internal static void Modal(Window w, double width, double height, double minWidth, double minHeight)
    {
        double scale = System.Windows.Application.Current?.TryFindResource("Volt.Scale") is double s && s > 0 ? s : 1;
        var area = SystemParameters.WorkArea;
        w.Width = Math.Min(width * scale, area.Width * 0.95); w.Height = Math.Min(height * scale, area.Height * 0.95);
        w.MinWidth = Math.Min(minWidth * scale, w.Width); w.MinHeight = Math.Min(minHeight * scale, w.Height);
        w.ResizeMode = ResizeMode.CanResize;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        w.ShowInTaskbar = false;
        w.SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        w.SetResourceReference(FontSizeProperty, "Volt.FontSize");
        w.SetResourceReference(BackgroundProperty, "Volt.Bg");
        w.SetResourceReference(ForegroundProperty, "Volt.Text");
    }

    private FrameworkElement Build()
    {
        // recherche
        var placeholder = Visuals.Muted(Text.Get("equip.search.hint"));
        placeholder.IsHitTestVisible = false;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Margin = new Thickness(12, 0, 12, 0);
        SearchBox.Text = _vm.SearchText;
        AutomationProperties.SetName(SearchBox, Text.Get("equip.search"));
        SearchBox.TextChanged += (_, _) =>
        {
            placeholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!_filling) { _typing.Stop(); _typing.Start(); }
        };
        SearchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Down || _results.Items.Count == 0) return;
            FlushSearch();
            if (_results.SelectedIndex < 0) _results.SelectedIndex = 0;
            _results.Focus();
            e.Handled = true;
        };
        _free.Click += (_, _) => { FlushSearch(); if (_vm.AcceptFree()) Done(); };
        _free.Margin = new Thickness(8, 0, 0, 0);
        _free.ToolTip = Text.Get("equip.free.hint");
        var searchRow = new DockPanel();
        DockPanel.SetDock(_free, Dock.Right);
        searchRow.Children.Add(_free);
        searchRow.Children.Add(new Grid { Children = { SearchBox, placeholder } });

        var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Visuals.Title(_vm.IsBrowsing ? Text.Get("equip.title") : _vm.Context, 17));
        titles.Children.Add(Visuals.Muted(_vm.IsBrowsing ? Text.Get("equip.sub.browse") : _vm.Current.Length > 0 ? Text.Format("equip.sub.current", _vm.Current) : Text.Get("equip.sub.none")));
        var titleRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        titleRow.Children.Add(Visuals.Tile("component.article.choose"));
        titleRow.Children.Add(titles);
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12), Children = { titleRow, searchRow } };

        // catégories
        _categories.SetResourceReference(BackgroundProperty, "Volt.Surface");
        ScrollViewer.SetHorizontalScrollBarVisibility(_categories, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(_categories, Text.Get("equip.categories"));
        _categories.SelectionChanged += (_, _) =>
        {
            if (!_filling && _categories.SelectedItem is ListBoxItem { Tag: EquipmentCategoryRow r }) { FlushSearch(); _vm.SelectCategory(r.Id); }
        };

        // critères
        _clear.Content = Text.Get("equip.clear");
        _clear.Margin = new Thickness(0, 8, 0, 0);
        _clear.Click += (_, _) => { _typing.Stop(); _vm.Clear(); };
        var facetDock = new DockPanel();
        DockPanel.SetDock(_clear, Dock.Bottom);
        facetDock.Children.Add(_clear);
        facetDock.Children.Add(new ScrollViewer { Content = _facets, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        // résultats
        _results.SelectionMode = DataGridSelectionMode.Single;
        _results.HeadersVisibility = DataGridHeadersVisibility.Column;
        _results.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        _results.Columns.Add(Column("equip.col.ref", nameof(EquipmentResultRow.Reference), new DataGridLength(130), FontWeights.SemiBold));
        _results.Columns.Add(Column("equip.col.maker", nameof(EquipmentResultRow.Manufacturer), new DataGridLength(90)));
        _results.Columns.Add(Column("equip.col.des", nameof(EquipmentResultRow.Designation), new DataGridLength(3, DataGridLengthUnitType.Star)));
        _results.Columns.Add(Column("equip.col.specs", nameof(EquipmentResultRow.Summary), new DataGridLength(2, DataGridLengthUnitType.Star)));
        AutomationProperties.SetName(_results, Text.Get("equip.results"));
        _results.SelectionChanged += (_, _) => { if (!_filling) _vm.Selected = _results.SelectedItem as EquipmentResultRow; };
        _results.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject o && ItemsControl.ContainerFromElement(_results, o) is DataGridRow) AcceptSelected();
        };
        _results.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { AcceptSelected(); e.Handled = true; } };
        _widen.Content = Text.Get("equip.widen");
        _widen.Margin = new Thickness(10, 0, 0, 0);
        _widen.Click += (_, _) => _vm.Widen();
        var statusRow = new WrapPanel { Margin = new Thickness(4, 0, 4, 8), Children = { _status, _widen } };
        var sheetCard = Visuals.Card(new ScrollViewer { Content = _sheet, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 190 }, new Thickness(12, 8, 12, 8));
        sheetCard.Margin = new Thickness(0, 10, 0, 0);
        var right = new DockPanel();
        DockPanel.SetDock(statusRow, Dock.Top);
        DockPanel.SetDock(sheetCard, Dock.Bottom);
        right.Children.Add(statusRow);
        right.Children.Add(sheetCard);
        right.Children.Add(_results);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        Put(body, Pane(_categories, new Thickness(4)), 0);
        Put(body, Pane(facetDock, new Thickness(12)), 1);
        Put(body, right, 2);

        // pied : quantité, remplacement, validation
        QuantityBox.Text = _vm.Quantity;
        AutomationProperties.SetName(QuantityBox, Text.Get("equip.quantity"));
        QuantityBox.TextChanged += (_, _) => { _vm.Quantity = QuantityBox.Text; SyncAccept(); };
        ReplaceBox.Content = Text.Format("equip.replace", _vm.Current);
        ReplaceBox.Margin = new Thickness(16, 0, 0, 0);
        ReplaceBox.Visibility = _vm.Current.Length > 0 && !_vm.IsBrowsing ? Visibility.Visible : Visibility.Collapsed;
        ReplaceBox.Click += (_, _) => { _vm.Replace = ReplaceBox.IsChecked == true; SyncAccept(); };
        var cancel = new Button { Content = Text.Get("equip.cancel"), IsCancel = true, Style = (Style)Resources["Modern.Outline"], Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0) };
        _accept.Click += (_, _) => AcceptSelected();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { cancel, _accept } };
        var quantityLabel = new TextBlock { Text = Text.Get("equip.quantity"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        DockPanel.SetDock(buttons, Dock.Right);
        foot.Children.Add(buttons);
        if (!_vm.IsBrowsing) { foot.Children.Add(quantityLabel); foot.Children.Add(QuantityBox); }
        foot.Children.Add(ReplaceBox);

        var root = new DockPanel { Margin = new Thickness(20, 18, 20, 16) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(foot);
        root.Children.Add(body);
        return root;
    }

    private static void Put(Grid g, UIElement e, int column) { Grid.SetColumn(e, column); g.Children.Add(e); }

    private static Border Pane(UIElement child, Thickness padding)
    {
        var pane = Visuals.Card(child, padding);
        pane.Margin = new Thickness(0, 0, 12, 0);
        return pane;
    }

    private static DataGridTextColumn Column(string key, string path, DataGridLength width, FontWeight? weight = null)
    {
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        style.Setters.Add(new Setter(ToolTipProperty, new Binding(path)));
        style.Setters.Add(new Setter(MarginProperty, new Thickness(4, 2, 4, 2)));
        if (weight is { } w) style.Setters.Add(new Setter(TextBlock.FontWeightProperty, w));
        return new DataGridTextColumn { Header = Text.Get(key), Binding = new Binding(path), Width = width, ElementStyle = style };
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName)) Fill();
        else if (e.PropertyName == nameof(EquipmentPickerViewModel.Selected)) { FillSheet(); SyncAccept(); }
        else if (e.PropertyName == nameof(EquipmentPickerViewModel.SearchText) && SearchBox.Text != _vm.SearchText) { _filling = true; SearchBox.Text = _vm.SearchText; _filling = false; }
    }

    /// <summary>Applique tout de suite le texte en attente (Entrée juste après la frappe).</summary>
    internal void FlushSearch() { _typing.Stop(); _vm.SearchText = SearchBox.Text; }

    private void Fill()
    {
        _filling = true;
        try
        {
            FillCategories();
            FillFacets();
            _results.ItemsSource = _vm.Results;
            _results.SelectedItem = _vm.Selected;
            if (_vm.Selected != null) _results.ScrollIntoView(_vm.Selected);
        }
        finally { _filling = false; }
        _status.Text = _vm.Status;
        _widen.Visibility = _vm.CanWiden ? Visibility.Visible : Visibility.Collapsed;
        _clear.Visibility = _vm.HasChoices ? Visibility.Visible : Visibility.Collapsed;
        _free.Visibility = _vm.FreeReference != null && !_vm.IsBrowsing ? Visibility.Visible : Visibility.Collapsed;
        _free.Content = Text.Format("equip.free", _vm.FreeReference ?? "");
        FillSheet();
        SyncAccept();
    }

    private void FillCategories()
    {
        bool focused = _categories.IsKeyboardFocusWithin;
        // mêmes lignes à chaque fois : seuls les nombres changent, la position de défilement est gardée
        if (_categories.Items.Count != _vm.Categories.Count)
        {
            _categories.Items.Clear();
            foreach (var _ in _vm.Categories) _categories.Items.Add(new ListBoxItem { Style = (Style)Resources["Modern.NavItem"] });
        }
        for (int i = 0; i < _vm.Categories.Count; i++)
        {
            var row = _vm.Categories[i];
            var item = (ListBoxItem)_categories.Items[i];
            item.Tag = row;
            if (row.IsGroup)
            {
                var label = Visuals.Muted(row.Label);
                label.FontWeight = FontWeights.SemiBold;
                item.Content = label; item.IsEnabled = false; item.Focusable = false;
                item.Padding = new Thickness(10, 12, 10, 2);
                continue;
            }
            var count = Visuals.Muted(row.Count.ToString("N0", Text.Current));
            count.VerticalAlignment = VerticalAlignment.Center;
            count.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(count, Dock.Right);
            var name = new TextBlock { Text = row.Label, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = row.Label };
            if (row.Count == 0) name.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
            item.Padding = new Thickness(10, 5, 8, 5);
            item.Content = new DockPanel { Children = { count, name } };
            AutomationProperties.SetName(item, row.Label + " (" + row.Count + ")");
            item.IsSelected = row.Id == _vm.Category;
            if (item.IsSelected) { _categories.ScrollIntoView(item); if (focused) item.Focus(); }
        }
    }

    private void FillFacets()
    {
        var focusTag = (Keyboard.FocusedElement as FrameworkElement)?.Tag;
        bool restore = _facets.IsKeyboardFocusWithin;
        _facets.Children.Clear();
        FrameworkElement? focus = null;
        foreach (var f in _vm.Facets)
        {
            var label = EquipmentPickerViewModel.FacetLabel(f.Facet);
            _facets.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, _facets.Children.Count == 0 ? 0 : 12, 0, 4) });
            if (f.Options.Count <= MaxChips)
            {
                var wrap = new WrapPanel();
                foreach (var o in f.Options)
                {
                    bool on = o.Value == f.Selected;
                    var chip = new Button
                    {
                        Content = o.Value, Tag = (f.Facet, o.Value), Margin = new Thickness(0, 0, 5, 5), Padding = new Thickness(9, 3, 9, 3), MaxWidth = 205,
                        Style = (Style)Resources[on ? "Modern.Primary" : "Modern.Outline"], ToolTip = Text.Format(on ? "equip.chip.off" : "equip.chip.on", o.Count),
                    };
                    AutomationProperties.SetName(chip, label + " : " + o.Value + (on ? " ✓" : ""));
                    chip.Click += (_, _) => { FlushSearch(); _vm.Choose(f.Facet, on ? null : o.Value); };
                    if (restore && Equals(focusTag, chip.Tag)) focus = chip;
                    wrap.Children.Add(chip);
                }
                _facets.Children.Add(wrap);
                continue;
            }
            var combo = new ComboBox { Tag = f.Facet, HorizontalAlignment = HorizontalAlignment.Stretch };
            combo.Items.Add(new ComboBoxItem { Content = Text.Format("equip.any", f.Options.Count), Tag = null });
            foreach (var o in f.Options) combo.Items.Add(new ComboBoxItem { Content = o.Value + "   (" + o.Count + ")", Tag = o.Value });
            combo.SelectedIndex = f.Selected == null ? 0 : 1 + f.Options.ToList().FindIndex(o => o.Value == f.Selected);
            AutomationProperties.SetName(combo, label);
            combo.SelectionChanged += (_, _) =>
            {
                if (_filling || combo.SelectedItem is not ComboBoxItem c) return;
                // différé : la liste est reconstruite, pas pendant son propre événement
                Dispatcher.BeginInvoke(() => { FlushSearch(); _vm.Choose(f.Facet, c.Tag as string); });
            };
            if (restore && Equals(focusTag, combo.Tag)) focus = combo;
            _facets.Children.Add(combo);
        }
        if (_vm.Category == null)
        {
            var hint = Visuals.Muted(Text.Get("equip.pickcategory"), wrap: true);
            hint.Margin = new Thickness(0, 12, 0, 0);
            _facets.Children.Add(hint);
        }
        focus?.Focus();
    }

    private void FillSheet()
    {
        _sheet.Children.Clear();
        if (_vm.Selected is not { } s)
        {
            _sheet.Children.Add(Visuals.Muted(Text.Get(_vm.Results.Count > 0 ? "equip.sheet.empty" : "equip.sheet.none"), wrap: true));
            return;
        }
        _sheet.Children.Add(new TextBlock { Text = s.Reference + " — " + s.Manufacturer, FontWeight = FontWeights.SemiBold });
        _sheet.Children.Add(new TextBlock { Text = s.Designation, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) });
        var wrap = new WrapPanel();
        foreach (var (name, value) in _vm.Sheet)
        {
            var key = Visuals.Muted(name + " : ");
            wrap.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 3), Children = { key, new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 } } });
        }
        _sheet.Children.Add(wrap);
    }

    private void SyncAccept()
    {
        _accept.IsEnabled = _vm.CanAccept;
        _accept.Content = Text.Get(_vm.IsBrowsing ? "equip.copy" : _vm.Replace ? "equip.accept.replace" : "equip.accept.add");
    }

    private void AcceptSelected()
    {
        FlushSearch();
        if (_vm.Accept()) Done();
    }

    private void Done()
    {
        if (_vm.IsBrowsing && _vm.Result is { } r)
        {
            try { Clipboard.SetText(r); }
            catch (System.Runtime.InteropServices.ExternalException) { _status.Text = Text.Get("equip.copy.failed"); return; }   // presse-papiers tenu par une autre application
        }
        DialogResult = true;
    }
}
