using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Éléments communs aux fenêtres des automatismes.</summary>
internal static class AutomationKitUi
{
    internal static Button Make(Window w, MainViewModel vm, string text, Action click, string style = "Modern.Outline", string? icon = null)
    {
        var b = new Button
        {
            Content = icon == null ? text : Visuals.IconText(icon, text, style == "Modern.Primary" ? "Volt.OnAccent" : "Volt.Text"),
            Style = (Style)w.Resources[style], Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => vm.Guard(click);
        return b;
    }

    internal static DockPanel Header(string icon, string title, string subtitle)
    {
        var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Visuals.Title(title, 17));
        titles.Children.Add(Visuals.Muted(subtitle, wrap: true));
        return new DockPanel { Margin = new Thickness(0, 0, 0, 14), Children = { Visuals.Tile(icon), titles } };
    }

    internal static DockPanel Root(UIElement top, UIElement bottom, UIElement body)
    {
        var root = new DockPanel { Margin = new Thickness(22, 18, 22, 16) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        foreach (var e in new[] { top, bottom, body }) root.Children.Add(e);
        return root;
    }

    internal static void CloseOnEscape(Window w) => w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { w.Close(); e.Handled = true; } };
}

/// <summary>Propositions sur le schéma. Non modale : le dessin reste accessible, et la liste suit ses modifications.</summary>
public sealed class ProposalsWindow : Window
{
    private static ProposalsWindow? _current;
    private readonly ProposalsViewModel _vm;
    private readonly StackPanel _list = new();
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _all;
    private LammeCAD.Application.Documents.ProjectDocument _doc;
    private bool _queued;

    internal StackPanel Items => _list;
    internal Button AllButton => _all;

    internal static void ShowSingle(MainViewModel vm)
    {
        if (_current != null) { _current.Activate(); return; }
        _current = new ProposalsWindow(new ProposalsViewModel(vm)) { Owner = System.Windows.Application.Current?.MainWindow };
        _current.Closed += (_, _) => _current = null;
        _current.Show();
    }

    public ProposalsWindow(ProposalsViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("auto.proposals.title");
        Resources.MergedDictionaries.Add(Visuals.Styles());
        EquipmentPickerWindow.Modal(this, 820, 600, 560, 360);
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        _all = AutomationKitUi.Make(this, vm.Main, Text.Format("auto.proposals.all", 0), vm.ApplyAll, "Modern.Primary");
        var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(_all, Dock.Right);
        bottom.Children.Add(_all);
        bottom.Children.Add(new StackPanel { Children = { _summary, Visuals.Muted(Text.Get("auto.validate"), wrap: true) } });
        Content = AutomationKitUi.Root(AutomationKitUi.Header("auto.proposals", Title, Text.Get("auto.proposals.subtitle")), bottom,
            new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        _vm.Changed += Fill;
        _doc = vm.Main.Doc;
        _doc.Changed += OnDocChanged;
        vm.Main.PropertyChanged += OnMainChanged;
        Closed += (_, _) => { _doc.Changed -= OnDocChanged; _vm.Main.PropertyChanged -= OnMainChanged; };
        AutomationKitUi.CloseOnEscape(this);
        Fill();
    }

    private void OnDocChanged(object? sender, EventArgs e) => QueueRefresh();

    private void OnMainChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ArticleCatalog)) QueueRefresh();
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
        Dispatcher.BeginInvoke(() => { _queued = false; if (IsVisible) _vm.Refresh(); }, DispatcherPriority.Background);
    }

    private void Fill()
    {
        _list.Children.Clear();
        foreach (var r in _vm.Rows)
        {
            var show = AutomationKitUi.Make(this, _vm.Main, Text.Get("auto.show"), () => _vm.Show(r), "Modern.Flat");
            var run = AutomationKitUi.Make(this, _vm.Main, r.Action, () => _vm.Run(r));
            run.IsEnabled = !_vm.IsReadOnly;
            AutomationProperties.SetHelpText(run, r.Message);
            AutomationProperties.SetHelpText(show, r.Message);
            var row = new DockPanel();
            foreach (var b in new[] { run, show }) { DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); }
            row.Children.Add(new TextBlock { Text = r.Message, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            var card = Visuals.Card(row, new Thickness(12, 8, 10, 8));
            card.Margin = new Thickness(0, 0, 8, 6);
            _list.Children.Add(card);
        }
        _summary.Text = _vm.Summary;
        var all = Text.Format("auto.proposals.all", _vm.AutomaticCount);
        _all.Content = all;
        AutomationProperties.SetName(_all, all);
        _all.IsEnabled = _vm.AutomaticCount > 0 && !_vm.IsReadOnly;
    }
}

/// <summary>Liste des récepteurs, matériel choisi à mesure de la saisie, puis dessin des folios.</summary>
public sealed class InstallationWindow : Window
{
    private static readonly double[] Widths = { 2, 1, 1.6, 1, 1, 1, 2.6, 1.3 };
    private readonly InstallationViewModel _vm;
    private readonly StackPanel _list = new();

    internal StackPanel Items => _list;

    internal static void ShowSingle(MainViewModel vm) => new InstallationWindow(new InstallationViewModel(vm)) { Owner = System.Windows.Application.Current?.MainWindow }.ShowDialog();

    public InstallationWindow(InstallationViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        Title = Text.Get("auto.inst.title");
        Resources.MergedDictionaries.Add(Visuals.Styles());
        EquipmentPickerWindow.Modal(this, 1180, 640, 940, 420);

        var voltage = Field(nameof(InstallationViewModel.Voltage), Text.Get("auto.f.voltage"));
        voltage.Width = 70;
        var manufacturer = new ComboBox { ItemsSource = vm.Manufacturers, MinWidth = 170 };
        manufacturer.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedIndexProperty, new Binding(nameof(InstallationViewModel.ManufacturerIndex)));
        AutomationProperties.SetName(manufacturer, Text.Get("auto.f.manufacturer"));
        var options = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var e in new FrameworkElement[]
                 {
                     Label("auto.f.voltage"), voltage, Label("auto.f.manufacturer"), manufacturer,
                     Check("auto.inst.supply", nameof(InstallationViewModel.Supply)), Check("auto.inst.estop", nameof(InstallationViewModel.EmergencyStop)),
                 })
        {
            e.Margin = new Thickness(0, 0, 14, 6);
            options.Children.Add(e);
        }
        var head = Columns(new[] { "auto.inst.col.name", "auto.f.power", "auto.inst.col.type", "auto.f.current", "auto.f.length", "auto.inst.col.current", "auto.inst.col.equipment", "auto.inst.col.section" }
            .Select(k => (FrameworkElement)Visuals.Muted(Text.Get(k), wrap: true)).ToList(), new FrameworkElement());
        head.Margin = new Thickness(13, 0, 19, 4);
        var top = new StackPanel { Children = { AutomationKitUi.Header("auto.installation", Title, Text.Get("auto.inst.subtitle")), options, head } };

        var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(InstallationViewModel.Status)));
        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { AutomationKitUi.Make(this, vm.Main, Text.Get("auto.inst.add"), vm.Add, icon: "dock.add"), AutomationKitUi.Make(this, vm.Main, Text.Get("auto.inst.import"), () => vm.Import()), status } };
        ((Button)left.Children[0]).Margin = new Thickness(0);
        var draw = AutomationKitUi.Make(this, vm.Main, Text.Get("auto.inst.generate"), () => { if (_vm.Generate()) Close(); }, "Modern.Primary");
        var actions = new DockPanel();
        DockPanel.SetDock(draw, Dock.Right);
        actions.Children.Add(draw);
        actions.Children.Add(left);
        var note = Visuals.Muted(Text.Get("auto.current.source") + " " + Text.Get("auto.validate"), wrap: true);
        note.Margin = new Thickness(0, 10, 0, 0);
        var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0), Children = { actions, note } };

        Content = AutomationKitUi.Root(top, bottom, new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Visible });
        vm.Rows.CollectionChanged += (_, _) => Fill();
        AutomationKitUi.CloseOnEscape(this);
        Fill();
    }

    private static TextBlock Label(string key) => new() { Text = Text.Get(key), VerticalAlignment = VerticalAlignment.Center };

    private static TextBox Field(string path, string name)
    {
        var t = new TextBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        t.SetBinding(TextBox.TextProperty, new Binding(path) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        AutomationProperties.SetName(t, name);
        return t;
    }

    private static CheckBox Check(string key, string path)
    {
        var c = new CheckBox { Content = Text.Get(key), VerticalAlignment = VerticalAlignment.Center };
        c.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(path));
        AutomationProperties.SetName(c, Text.Get(key));
        return c;
    }

    private static TextBlock Computed(string path)
    {
        var t = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) };
        t.SetBinding(TextBlock.TextProperty, new Binding(path));
        t.SetBinding(ToolTipProperty, new Binding(nameof(ReceiverRow.Notes)));
        return t;
    }

    private static Grid Columns(IReadOnlyList<FrameworkElement> cells, FrameworkElement last)
    {
        var g = new Grid();
        for (int i = 0; i < cells.Count; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Widths[i], GridUnitType.Star) });
            Grid.SetColumn(cells[i], i);
            g.Children.Add(cells[i]);
        }
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        Grid.SetColumn(last, cells.Count);
        g.Children.Add(last);
        return g;
    }

    private void Fill()
    {
        _list.Children.Clear();
        foreach (var r in _vm.Rows)
        {
            var start = new ComboBox { ItemsSource = _vm.Starts, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            start.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedIndexProperty, new Binding(nameof(ReceiverRow.StartIndex)));
            AutomationProperties.SetName(start, Text.Get("auto.inst.col.type"));
            var row = Columns(new FrameworkElement[]
            {
                Field(nameof(ReceiverRow.Name), Text.Get("auto.inst.col.name")), Field(nameof(ReceiverRow.Power), Text.Get("auto.f.power")), start,
                Field(nameof(ReceiverRow.Amps), Text.Get("auto.f.current")), Field(nameof(ReceiverRow.Length), Text.Get("auto.f.length")), Computed(nameof(ReceiverRow.Current)), Computed(nameof(ReceiverRow.Equipment)), Computed(nameof(ReceiverRow.Section)),
            }, AutomationKitUi.Make(this, _vm.Main, Text.Get("auto.inst.remove"), () => _vm.Remove(r), "Modern.Flat"));
            row.DataContext = r;
            var card = Visuals.Card(row, new Thickness(12, 6, 6, 6));
            card.Margin = new Thickness(0, 0, 8, 6);
            _list.Children.Add(card);
        }
    }
}
