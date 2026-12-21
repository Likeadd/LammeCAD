using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Variants;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Menu rapide de la barre d'état : variante active, tout le projet, gestion.</summary>
internal static class VariantMenu
{
    internal static ContextMenu Build(MainViewModel vm)
    {
        var menu = new ContextMenu();
        var t = VariantTable.Of(vm.Doc.Info);
        void Add(string header, string? id)
        {
            var item = new MenuItem { Header = header.Replace("_", "__"), IsChecked = t.Active?.Id == id, IsEnabled = !vm.Doc.IsReadOnly, Tag = id ?? "" };
            item.Click += (_, _) => vm.Registry.Execute("variant.activate", id);
            menu.Items.Add(item);
        }
        Add(Text.Get("variant.all"), null);
        foreach (var v in t.Variants) Add(v.Name, v.Id);
        menu.Items.Add(new Separator());
        var manage = new MenuItem { Header = vm.Registry.Title("variant.manage"), Tag = "variant.manage" };
        manage.Click += (_, _) => vm.Registry.Execute("variant.manage");
        menu.Items.Add(manage);
        return menu;
    }

    internal static void Open(FrameworkElement target, MainViewModel vm)
    {
        var menu = Build(vm);
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }
}

/// <summary>Variantes du projet : liste à gauche, variante choisie et comparaison des nomenclatures à droite. Non modale : le dessin reste accessible.</summary>
public sealed class VariantsWindow : Window
{
    private static VariantsWindow? _current;
    private readonly VariantsViewModel _vm;
    private readonly StackPanel _list = new();
    private readonly StackPanel _head = new();
    private readonly ComboBox _with = new() { MinWidth = 200, DisplayMemberPath = nameof(VariantRow.Name) };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly Button _export;
    private LammeCAD.Application.Documents.ProjectDocument _doc;
    private bool _queued, _filling;

    internal StackPanel VariantList => _list;
    internal StackPanel Head => _head;
    internal ComboBox CompareBox => _with;

    internal static void ShowSingle(MainViewModel vm)
    {
        if (_current != null) { _current.Activate(); return; }
        _current = new VariantsWindow(new VariantsViewModel(vm)) { Owner = System.Windows.Application.Current?.MainWindow };
        _current.Closed += (_, _) => _current = null;
        _current.Show();
    }

    public VariantsWindow(VariantsViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("variant.title");
        Resources.MergedDictionaries.Add(Visuals.Styles());
        EquipmentPickerWindow.Modal(this, 980, 640, 760, 440);
        _export = Make("variant.compare.export", _vm.Export);
        _with.SelectionChanged += (_, _) => { if (!_filling && _with.SelectedItem is VariantRow r) _vm.CompareWith = r.Id; };
        AutomationProperties.SetName(_with, Text.Get("variant.compare"));
        Content = Build();
        _vm.Changed += Fill;
        _doc = _vm.Main.Doc;
        _doc.Changed += OnDocChanged;
        _vm.Main.PropertyChanged += OnMainChanged;
        Closed += (_, _) => { _doc.Changed -= OnDocChanged; _vm.Main.PropertyChanged -= OnMainChanged; };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        Fill();
    }

    private void OnDocChanged(object? sender, EventArgs e) => QueueRefresh();

    private void OnMainChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (ReferenceEquals(_doc, _vm.Main.Doc)) return;
        _doc.Changed -= OnDocChanged;
        _doc = _vm.Main.Doc;
        _doc.Changed += OnDocChanged;
        QueueRefresh();
    }

    private void QueueRefresh()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; _vm.Refresh(); }, DispatcherPriority.Background);
    }

    private Button Make(string key, Action click, string style = "Modern.Outline", string? icon = null, bool enabled = true)
    {
        var text = Text.Get(key);
        var b = new Button
        {
            Content = icon == null ? text : Visuals.IconText(icon, text, style == "Modern.Primary" ? "Volt.OnAccent" : "Volt.Text"),
            Style = (Style)Resources[style], Margin = new Thickness(0, 0, 8, 8), IsEnabled = enabled, Tag = key,
        };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => _vm.Main.Guard(click);
        return b;
    }

    private DockPanel Build()
    {
        var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Visuals.Title(Text.Get("variant.title"), 17));
        titles.Children.Add(Visuals.Muted(Text.Get("variant.subtitle"), wrap: true));
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14), Children = { Visuals.Tile("variant.manage"), titles } };

        var add = Make("variant.new", () => _vm.Create(copy: false), "Modern.Primary", "dock.add", !_vm.IsReadOnly);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 8, 0, 0);
        var left = new DockPanel { Width = 290, Margin = new Thickness(0, 0, 18, 0) };
        DockPanel.SetDock(add, Dock.Bottom);
        left.Children.Add(add);
        left.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var grid = GridKit.Named(GridKit.Grid(_vm.Diff), Text.Get("variant.compare"));
        GridKit.Columns(grid, (Text.Get("reportwindows.024"), nameof(DiffRow.Reference)), (Text.Get("reportwindows.046"), nameof(DiffRow.Kind)),
            (Text.Get("reportwindows.045"), nameof(DiffRow.OldQuantity)), (Text.Get("reportwindows.044"), nameof(DiffRow.NewQuantity)),
            (Text.Get("reportwindows.043"), nameof(DiffRow.DeltaTotal)), (Text.Get("reportwindows.042"), nameof(DiffRow.Tags)));
        var label = new TextBlock { Text = Text.Get("variant.compare"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        _export.Margin = new Thickness(10, 0, 0, 0);
        var compare = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { label, _with, _export } };
        _summary.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        var right = new DockPanel();
        foreach (var e in new FrameworkElement[] { _head, compare, _summary }) { DockPanel.SetDock(e, Dock.Top); right.Children.Add(e); }
        right.Children.Add(grid);

        var close = Make("bases.close", Close, "Modern.Primary");
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 14, 0, 0);
        var root = new DockPanel { Margin = new Thickness(22, 18, 22, 16) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        foreach (var e in new UIElement[] { top, close, left, right }) root.Children.Add(e);
        return root;
    }

    private void Fill()
    {
        _filling = true;
        var focused = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;
        _list.Children.Clear();
        foreach (var r in _vm.Rows) _list.Children.Add(Card(r, focused));
        _with.ItemsSource = _vm.Rows;
        _with.SelectedItem = _vm.Rows.First(r => r.Id == _vm.CompareWith);
        _filling = false;

        var sel = _vm.Selected;
        bool rw = !_vm.IsReadOnly;
        _head.Children.Clear();
        _head.Children.Add(Visuals.Title(sel.Name, 15));
        _head.Children.Add(Visuals.Muted(sel.Id == null ? Text.Get("variant.all.desc") : sel.Detail, wrap: true));
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (!sel.IsActive) actions.Children.Add(Make("variant.use", () => _vm.Activate(sel.Id), "Modern.Primary", enabled: rw));
        if (sel.Id is { } id)
        {
            actions.Children.Add(Make("variant.copy", () => _vm.Create(copy: true), enabled: rw));
            actions.Children.Add(Make("variant.rename", _vm.Rename, enabled: rw));
            actions.Children.Add(Make("variant.delete", _vm.Delete, enabled: rw));
            actions.Children.Add(Make("variant.extract.button", () => _vm.Main.ExtractVariant(id)));
        }
        _head.Children.Add(actions);
        _summary.Text = _vm.Summary;
        _export.IsEnabled = _vm.Diff.Count > 0;
    }

    private Border Card(VariantRow r, string? focused)
    {
        bool selected = r.Id == _vm.Selected.Id;
        var active = new RadioButton
        {
            IsChecked = r.IsActive, GroupName = "variant", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Tag = "active:" + r.Id,
            IsEnabled = !_vm.IsReadOnly, ToolTip = Text.Get("variant.use"),
        };
        AutomationProperties.SetName(active, Text.Get("variant.use") + " : " + r.Name);
        active.Click += (_, _) => _vm.Main.Guard(() => _vm.Activate(r.Id));
        var name = new TextBlock { Text = r.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal };
        var pick = new Button
        {
            Content = new StackPanel { Children = { name, Visuals.Muted(r.Detail, wrap: true) } }, Style = (Style)Resources["Modern.Flat"], Tag = "pick:" + r.Id,
            HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 4, 6, 4),
        };
        AutomationProperties.SetName(pick, r.Name + ", " + r.Detail);
        pick.Click += (_, _) => _vm.Main.Guard(() => _vm.Select(r.Id));
        var dock = new DockPanel { Children = { active, pick } };
        var card = Visuals.Card(dock, new Thickness(10, 3, 4, 3));
        card.Margin = new Thickness(0, 0, 8, 6);
        if (selected) card.SetResourceReference(Border.BorderBrushProperty, "Volt.Accent");
        if (focused != null && Equals(focused, pick.Tag)) pick.Loaded += (_, _) => pick.Focus();
        else if (focused != null && Equals(focused, active.Tag)) active.Loaded += (_, _) => active.Focus();
        return card;
    }
}
