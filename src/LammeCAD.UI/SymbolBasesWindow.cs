using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Liste virtualisée de symboles : vignette, nom, détail et, à droite, un état facultatif.</summary>
internal static class SymbolListKit
{
    public static ListBox Create(string name, SelectionMode mode, string? stateColumn = null)
    {
        var list = new ListBox { SelectionMode = mode, BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(list, name);
        list.SetResourceReference(Control.BackgroundProperty, "Volt.Surface");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        TextSearch.SetTextPath(list, "Name");

        var image = new FrameworkElementFactory(typeof(Image));
        image.SetValue(FrameworkElement.WidthProperty, 40.0);
        image.SetValue(FrameworkElement.HeightProperty, 40.0);
        image.SetBinding(Image.SourceProperty, new Binding("Thumbnail"));
        var tile = new FrameworkElementFactory(typeof(Border));
        tile.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        tile.SetResourceReference(Border.BackgroundProperty, "Volt.SurfaceAlt");
        tile.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        tile.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        tile.SetValue(Border.PaddingProperty, new Thickness(3));
        tile.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 10, 2));
        tile.SetValue(DockPanel.DockProperty, Dock.Left);
        tile.AppendChild(image);

        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new Binding("Name"));
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        var detail = new FrameworkElementFactory(typeof(TextBlock));
        detail.SetBinding(TextBlock.TextProperty, new Binding("Detail"));
        detail.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        detail.SetResourceReference(TextBlock.FontSizeProperty, "Volt.FontSecondary");
        var texts = new FrameworkElementFactory(typeof(StackPanel));
        texts.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        texts.AppendChild(title);
        texts.AppendChild(detail);

        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.AppendChild(tile);
        if (stateColumn != null)
        {
            var state = new FrameworkElementFactory(typeof(TextBlock));
            state.SetBinding(TextBlock.TextProperty, new Binding(stateColumn));
            state.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            state.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 6, 0));
            state.SetValue(DockPanel.DockProperty, Dock.Right);
            state.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
            row.AppendChild(state);
        }
        row.AppendChild(texts);
        list.ItemTemplate = new DataTemplate { VisualTree = row };
        return list;
    }

    /// <summary>Champ de recherche : la liste suit la frappe après un court délai ; Entrée l'applique aussitôt.</summary>
    public static TextBox Search(string hint, Action<string> apply, out Grid host, out Action flush)
    {
        var box = new TextBox { ToolTip = hint };
        AutomationProperties.SetName(box, hint);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        void Apply() { timer.Stop(); apply(box.Text); }
        timer.Tick += (_, _) => Apply();
        box.TextChanged += (_, _) => { timer.Stop(); timer.Start(); };
        flush = () => { if (timer.IsEnabled) Apply(); };
        var placeholder = Visuals.Muted(hint);
        placeholder.IsHitTestVisible = false;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Margin = new Thickness(12, 0, 12, 0);
        box.TextChanged += (_, _) => placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        host = new Grid { Children = { box, placeholder } };
        return box;
    }
}

/// <summary>
/// « Bases de symboles » (non modale, une seule à la fois) : à gauche les bases et leur case « active dans ce projet », à droite le contenu de la
/// base choisie et ses actions. Toute la logique est dans <see cref="SymbolBasesViewModel"/>.
/// </summary>
public sealed class SymbolBasesWindow : Window
{
    private static SymbolBasesWindow? _current;
    private readonly SymbolBasesViewModel _vm;
    private readonly StackPanel _bases = new();
    private readonly StackPanel _head = new();
    private readonly WrapPanel _symbolActions = new();
    private readonly StackPanel _kinds = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
    private readonly StackPanel _notices = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly ListBox _symbols;
    private readonly Action _flushSearch;
    private readonly Grid _searchRow;
    private bool _queued;

    internal StackPanel BaseList => _bases;
    internal ListBox SymbolList => _symbols;
    internal TextBox SearchBox { get; }
    internal string StatusText => _status.Text;

    internal static void ShowSingle(MainViewModel vm)
    {
        if (_current != null) { _current.Activate(); return; }
        _current = new SymbolBasesWindow(new SymbolBasesViewModel(vm)) { Owner = System.Windows.Application.Current?.MainWindow };
        _current.Closed += (_, _) => _current = null;
        _current.Show();
    }

    public SymbolBasesWindow(SymbolBasesViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("bases.title");
        Resources.MergedDictionaries.Add(Visuals.Styles());
        EquipmentPickerWindow.Modal(this, 1080, 720, 820, 480);
        _symbols = SymbolListKit.Create(Text.Get("bases.symbols"), SelectionMode.Extended, nameof(BaseSymbolRow.State));
        _symbols.SelectionChanged += (_, _) => FillSymbolActions();
        _symbols.MouseDoubleClick += (_, _) => { if (Keys is [var k]) { _vm.Insert(k); Owner?.Activate(); } };
        SearchBox = SymbolListKit.Search(Text.Get("bases.search"), t => _vm.Search = t, out _searchRow, out _flushSearch);
        Content = Build();
        _vm.Changed += Fill;
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SymbolBasesViewModel.Status)) _status.Text = _vm.Status; };
        _doc = _vm.Main.Doc;
        _doc.Changed += OnDocChanged;
        _vm.Main.PropertyChanged += OnMainChanged;
        _vm.Main.BaseContentChanged += QueueRefresh;
        Closed += (_, _) => { _doc.Changed -= OnDocChanged; _vm.Main.PropertyChanged -= OnMainChanged; _vm.Main.BaseContentChanged -= QueueRefresh; };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Delete && _symbols.IsKeyboardFocusWithin && Keys.Count > 0 && _vm.Selected.CanWrite && _vm.ComparedWith == null) { _vm.Delete(Keys); e.Handled = true; }
        };
        Fill();
    }

    private LammeCAD.Application.Documents.ProjectDocument _doc;

    /// <summary>Autre projet ouvert : la fenêtre montre ses bases.</summary>
    private void OnMainChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (ReferenceEquals(_doc, _vm.Main.Doc)) return;
        _doc.Changed -= OnDocChanged;
        _doc = _vm.Main.Doc;
        _doc.Changed += OnDocChanged;
        QueueRefresh();
    }

    /// <summary>Annulation ou modification faite ailleurs : la liste suit (une fois par rafale).</summary>
    private void OnDocChanged(object? sender, EventArgs e) => QueueRefresh();

    private void QueueRefresh()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; _vm.Refresh(); }, DispatcherPriority.Background);
    }

    private IReadOnlyList<string> Keys => _symbols.SelectedItems.OfType<BaseSymbolRow>().Select(r => r.Key).ToList();

    private Button Make(string textKey, Action click, string style = "Modern.Outline", string? icon = null, string? hint = null)
    {
        var text = Text.Get(textKey);
        var b = new Button { Content = icon == null ? text : Visuals.IconText(icon, text, style == "Modern.Primary" ? "Volt.OnAccent" : "Volt.Text"), Style = (Style)Resources[style], Margin = new Thickness(0, 0, 6, 6), ToolTip = hint == null ? null : Text.Get(hint) };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => _vm.Main.Guard(click);
        return b;
    }

    private DockPanel Build()
    {
        var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Visuals.Title(Text.Get("bases.title"), 17));
        titles.Children.Add(Visuals.Muted(Text.Get("bases.subtitle"), wrap: true));
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        top.Children.Add(Visuals.Tile("symbol.bases"));
        top.Children.Add(titles);

        var add = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        add.Children.Add(Make("bases.new", () => _vm.Create(), "Modern.Primary", "dock.add"));
        add.Children.Add(Make("bases.link", () => _vm.Link(), hint: "bases.link.hint"));
        var left = new DockPanel { Width = 320, Margin = new Thickness(0, 0, 18, 0) };
        DockPanel.SetDock(add, Dock.Bottom);
        left.Children.Add(add);
        left.Children.Add(new ScrollViewer { Content = _bases, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var right = new DockPanel();
        foreach (var e in new FrameworkElement[] { _notices, _head, _kinds, _searchRow }) { DockPanel.SetDock(e, Dock.Top); right.Children.Add(e); }
        _searchRow.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(_symbolActions, Dock.Bottom);
        _symbolActions.Margin = new Thickness(0, 10, 0, 0);
        right.Children.Add(_symbolActions);
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Child = _symbols };
        frame.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        frame.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        right.Children.Add(frame);

        var close = Make("bases.close", Close, "Modern.Primary");
        close.Margin = new Thickness(0);
        var defaults = Make("bases.default", _vm.UseForNewProjects, hint: "bases.default.hint");
        defaults.Margin = new Thickness(0, 0, 8, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { defaults, close } };
        DockPanel.SetDock(buttons, Dock.Right);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        _status.Margin = new Thickness(0, 0, 12, 0);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0), Children = { buttons, _status } };

        var root = new DockPanel { Margin = new Thickness(22, 18, 22, 16) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(top);
        root.Children.Add(foot);
        root.Children.Add(left);
        root.Children.Add(right);
        return root;
    }

    private void Fill()
    {
        var focused = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;
        _bases.Children.Clear();
        foreach (var r in _vm.Rows) _bases.Children.Add(Card(r));
        if (focused != null && _bases.Children.OfType<Border>().SelectMany(b => Descend(b.Child)).OfType<FrameworkElement>().FirstOrDefault(e => Equals(e.Tag, focused)) is { } again) again.Focus();
        FillNotices();
        FillHead();
        FillKinds();
        _symbols.ItemsSource = _vm.Symbols;
        FillSymbolActions();
        _status.Text = _vm.Status;
    }

    internal StackPanel Kinds => _kinds;

    /// <summary>Symboles, blocs ou macros : le type de contenu affiché à droite.</summary>
    private void FillKinds()
    {
        bool focus = _kinds.IsKeyboardFocusWithin;
        _kinds.Children.Clear();
        foreach (var kind in Enum.GetValues<BaseContentKind>())
        {
            bool current = kind == _vm.Kind;
            var b = new RadioButton { Content = Text.Get("bases.kind." + kind.ToString().ToLowerInvariant()), IsChecked = current, Margin = new Thickness(0, 4, 18, 4), VerticalContentAlignment = VerticalAlignment.Center };
            b.Checked += (_, _) => _vm.Main.Guard(() => _vm.Kind = kind);
            _kinds.Children.Add(b);
            if (current && focus) b.Focus();
        }
    }

    private static IEnumerable<DependencyObject> Descend(DependencyObject d) =>
        LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>().SelectMany(Descend).Prepend(d);

    private Border Card(SymbolBaseRow r)
    {
        var active = new CheckBox
        {
            IsChecked = r.IsActive, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Tag = "active:" + r.Id,
            IsEnabled = !r.IsProject && r.IsAvailable, ToolTip = Text.Get("bases.active.hint"),
        };
        AutomationProperties.SetName(active, Text.Format("bases.active", r.Name));
        active.Click += (_, _) => _vm.Main.Guard(() => _vm.SetActive(r.Id, active.IsChecked == true));
        var name = new TextBlock { Text = r.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = r.Id == _vm.Selected.Id ? FontWeights.SemiBold : FontWeights.Normal };
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, Visuals.Muted(r.Detail) } };
        var pick = new Button { Content = texts, Style = (Style)Resources["Modern.Flat"], HorizontalContentAlignment = HorizontalAlignment.Left, Tag = "base:" + r.Id, Padding = new Thickness(6, 4, 6, 4) };
        AutomationProperties.SetName(pick, r.Name + ", " + r.Detail);
        pick.Click += (_, _) => _vm.Select(r.Id);
        var dock = new DockPanel();
        DockPanel.SetDock(active, Dock.Left);
        dock.Children.Add(active);
        if (r.IsActive && !r.IsProject)
        {
            var order = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var (glyph, delta, key) in new[] { ("↑", -1, "bases.up"), ("↓", 1, "bases.down") })
            {
                var b = new Button { Content = glyph, Style = (Style)Resources["Modern.Flat"], Padding = new Thickness(6, 2, 6, 2), ToolTip = Text.Get(key), Tag = key + r.Id };
                AutomationProperties.SetName(b, Text.Get(key) + " : " + r.Name);
                b.Click += (_, _) => _vm.Main.Guard(() => _vm.Move(r.Id, delta));
                order.Children.Add(b);
            }
            DockPanel.SetDock(order, Dock.Right);
            dock.Children.Add(order);
        }
        dock.Children.Add(pick);
        var card = Visuals.Card(dock, new Thickness(10, 3, 4, 3));
        card.Margin = new Thickness(0, 0, 8, 6);
        if (r.Id == _vm.Selected.Id) card.SetResourceReference(Border.BorderBrushProperty, "Volt.Accent");
        return card;
    }

    private void FillNotices()
    {
        _notices.Children.Clear();
        void Notice(string text, Button? action)
        {
            var dock = new DockPanel();
            if (action != null) { action.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(action, Dock.Right); dock.Children.Add(action); }
            dock.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            var card = Visuals.Card(dock, new Thickness(12, 8, 8, 8));
            card.Margin = new Thickness(0, 0, 0, 10);
            card.SetResourceReference(Border.BorderBrushProperty, "Volt.Warning");
            _notices.Children.Add(card);
        }
        if (_vm.Outdated is > 0 and var n) Notice(Text.Format("bases.outdated", n), Make("bases.update", _vm.UpdateProject));
        if (_vm.HasMissing) Notice(_vm.MissingText, null);
    }

    private void FillHead()
    {
        _head.Children.Clear();
        var r = _vm.Selected;
        var title = Visuals.Title(_vm.ComparedWith is { } other ? Text.Format("bases.diff.title", r.Name, other.Name) : r.Name, 15);
        _head.Children.Add(title);
        if (r.Description.Length > 0) { var d = Visuals.Muted(r.Description, wrap: true); d.Margin = new Thickness(0, 2, 0, 0); _head.Children.Add(d); }
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        if (_vm.ComparedWith != null) actions.Children.Add(Make("bases.diff.stop", () => _vm.Compare(null)));
        else
        {
            if (r.CanWrite && !r.IsWorking) actions.Children.Add(Make("bases.working", () => _vm.SetWorking(r.Id), hint: "bases.working.hint"));
            if (r.CanManage && r.IsAvailable) actions.Children.Add(Make("bases.rename", () => _vm.Rename()));
            if (r.CanWrite) actions.Children.Add(Make("bases.import", () => _vm.Import()));
            if (!r.IsShipped && r.Count > 0) actions.Children.Add(Make("bases.export", () => _vm.Export()));
            if (!r.IsShipped && r.IsAvailable) actions.Children.Add(Choice("bases.compare", _vm.Rows.Where(x => x.Id != r.Id && !x.IsShipped && x.IsAvailable), x => _vm.Compare(x.Id)));
            if (r.CanManage) actions.Children.Add(Make("bases.remove", () => _vm.Remove(), "Modern.Flat"));
        }
        _head.Children.Add(actions);
    }

    /// <summary>Bouton qui ouvre la liste des bases possibles.</summary>
    private Button Choice(string textKey, IEnumerable<SymbolBaseRow> rows, Action<SymbolBaseRow> pick)
    {
        var menu = new ContextMenu();
        foreach (var x in rows)
        {
            var item = new MenuItem { Header = new TextBlock { Text = x.Name } };   // TextBlock : un « _ » du nom n'est pas un raccourci
            AutomationProperties.SetName(item, x.Name);
            item.Click += (_, _) => _vm.Main.Guard(() => pick(x));
            menu.Items.Add(item);
        }
        var b = Make(textKey, () => { menu.IsOpen = true; });
        b.ContextMenu = menu;
        menu.PlacementTarget = b;
        b.IsEnabled = menu.Items.Count > 0;
        return b;
    }

    private void FillSymbolActions()
    {
        _symbolActions.Children.Clear();
        var keys = Keys;
        if (keys.Count == 0) { _symbolActions.Children.Add(Visuals.Muted(Text.Get("bases.select"), wrap: true)); return; }
        var r = _vm.Selected;
        if (_vm.ComparedWith is { } other)
        {
            // un symbole n'est copiable que depuis la base où il existe
            if (other.CanWrite) _symbolActions.Children.Add(Named(Text.Format("bases.copy.into", other.Name), () => _vm.CopyTo(other.Id, keys)));
            if (r.CanWrite) _symbolActions.Children.Add(Named(Text.Format("bases.copy.into", r.Name), () => _vm.CopyTo(r.Id, keys)));
            return;
        }
        if (keys.Count == 1)
        {
            _symbolActions.Children.Add(Make("bases.insert", () => { _vm.Insert(keys[0]); Owner?.Activate(); }, "Modern.Primary"));
            if (_vm.Kind != BaseContentKind.Symbols)
            {
                if (r.CanWrite) _symbolActions.Children.Add(Make("bases.rename", () => _vm.RenameItem(keys[0])));
            }
            else _symbolActions.Children.Add(Make(r.CanWrite && r.IsActive ? "bases.edit" : "bases.edit.copy", () => _vm.Edit(keys[0])));
        }
        _symbolActions.Children.Add(Choice("bases.copy", _vm.Targets, x => _vm.CopyTo(x.Id, keys)));
        if (r.CanWrite)
        {
            _symbolActions.Children.Add(Choice("bases.move", _vm.Targets, x => _vm.CopyTo(x.Id, keys, move: true)));
            _symbolActions.Children.Add(Make("bases.delete", () => _vm.Delete(keys), "Modern.Flat"));
        }
    }

    private Button Named(string text, Action click)
    {
        var b = new Button { Content = new TextBlock { Text = text }, Style = (Style)Resources["Modern.Outline"], Margin = new Thickness(0, 0, 6, 6) };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => _vm.Main.Guard(click);
        return b;
    }

    internal void FlushSearch() => _flushSearch();
}

/// <summary>Choix d'un symbole par son dessin (remplacer un symbole) : recherche en haut, symboles compatibles d'abord, Entrée ou double clic pour valider.</summary>
public sealed class SymbolPickerWindow : Window
{
    private readonly SymbolPickerViewModel _vm;
    private readonly ListBox _list;
    private readonly Action _flush;

    internal TextBox SearchBox { get; }
    internal ListBox List => _list;
    internal Button AcceptButton { get; } = new() { IsDefault = true };

    public SymbolPickerWindow(SymbolPickerViewModel vm)
    {
        _vm = vm;
        Title = vm.Title;
        Resources.MergedDictionaries.Add(Visuals.Styles());
        EquipmentPickerWindow.Modal(this, 560, 640, 420, 420);
        _list = SymbolListKit.Create(Text.Get("bases.symbols"), SelectionMode.Single);
        _list.SelectionChanged += (_, _) => { if (_list.SelectedItem is SymbolPickRow r) _vm.Selected = r; AcceptButton.IsEnabled = _vm.Selected != null; };
        _list.MouseDoubleClick += (_, _) => Accept();
        SearchBox = SymbolListKit.Search(Text.Get("bases.search"), t => _vm.Search = t, out var searchRow, out _flush);
        // flèches : la liste défile sans quitter la saisie
        SearchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Down or Key.Up) || _list.Items.Count == 0) return;
            _flush();
            _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, _list.Items.Count - 1);
            _list.ScrollIntoView(_list.SelectedItem);
            e.Handled = true;
        };

        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        top.Children.Add(Visuals.Title(vm.Title, 16));
        searchRow.Margin = new Thickness(0, 10, 0, 0);
        top.Children.Add(searchRow);
        if (vm.Current != null)
        {
            var only = new CheckBox { Content = Text.Get("bases.pick.only"), IsChecked = vm.CompatibleOnly, Margin = new Thickness(0, 8, 0, 0) };
            only.Click += (_, _) => _vm.CompatibleOnly = only.IsChecked == true;
            top.Children.Add(only);
        }
        AcceptButton.Content = Text.Get(vm.Current == null ? "bases.pick.ok" : "bases.pick.replace.ok");
        AcceptButton.Style = (Style)Resources["Modern.Primary"];
        AcceptButton.Click += (_, _) => Accept();
        var cancel = new Button { Content = Text.Get("equip.cancel"), IsCancel = true, Style = (Style)Resources["Modern.Outline"], Margin = new Thickness(0, 0, 8, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { cancel, AcceptButton } };
        DockPanel.SetDock(buttons, Dock.Right);
        var status = Visuals.Muted("", wrap: true);
        status.VerticalAlignment = VerticalAlignment.Center;
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(SymbolPickerViewModel.Status)) { Source = vm });
        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { buttons, status } };
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Child = _list };
        frame.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        frame.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(foot);
        root.Children.Add(frame);
        Content = root;
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SymbolPickerViewModel.Results)) Fill(); };
        Fill();
        Loaded += (_, _) => { SearchBox.Focus(); Keyboard.Focus(SearchBox); };
    }

    private void Fill()
    {
        var keep = _vm.Selected;
        _list.ItemsSource = _vm.Results;
        _vm.Selected = keep;
        _list.SelectedItem = keep;
        AcceptButton.IsEnabled = keep != null;
    }

    private void Accept()
    {
        _flush();
        if (_vm.Selected != null) DialogResult = true;
    }
}
