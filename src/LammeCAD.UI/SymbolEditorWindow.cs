using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using LammeCAD.Application.Localization;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain.Geometry;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Canevas Skia de l'éditeur de symboles : caméra (molette = zoom, bouton du milieu = panoramique), conversion des événements en mm.</summary>
public sealed class SymbolEditorCanvas : SKElement
{
    private readonly SymbolEditorViewModel _vm;
    private readonly Func<Theme> _theme;
    private readonly SymbolEditorRenderer _renderer = new();
    private readonly Camera _cam = new();
    private bool _fitted;
    private double _scale = 1;
    private Point? _pan;

    public SymbolEditorCanvas(SymbolEditorViewModel vm, Func<Theme> theme)
    {
        _vm = vm; _theme = theme;
        Focusable = true;
        Cursor = Cursors.Cross;
        AutomationProperties.SetName(this, Text.Get("symed.canvas"));
        vm.Redraw += InvalidateVisual;
        Unloaded += (_, _) => { vm.Redraw -= InvalidateVisual; _renderer.Dispose(); };
    }

    public void FitView()
    {
        _fitted = false;
        InvalidateVisual();
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        _scale = ActualWidth > 0 ? e.Info.Width / ActualWidth : 1;
        if (!_fitted && e.Info.Width > 0)
        {
            var fit = SymbolEditorRenderer.FitCamera(_vm.Model.Symbol, e.Info.Width, e.Info.Height);
            _cam.SetView(fit.Origin, fit.Zoom);
            _fitted = true;
        }
        _renderer.Render(e.Surface.Canvas, e.Info.Width, e.Info.Height, _cam, _vm.Scene(), _theme());
    }

    private Point2 World(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        return _cam.ViewToWorld(p.X * _scale, p.Y * _scale);
    }

    private double Tolerance => 6 * _scale / _cam.Zoom;

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space)))
        {
            _pan = e.GetPosition(this);
            CaptureMouse();
            return;
        }
        if (e.ChangedButton == MouseButton.Right) { _vm.Finish(); return; }
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2) { _vm.Finish(); return; }
        CaptureMouse();
        _vm.PointerDown(World(e), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), Tolerance);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pan is { } from)
        {
            var p = e.GetPosition(this);
            _cam.PanByPixels((p.X - from.X) * _scale, (p.Y - from.Y) * _scale);
            _pan = p;
            InvalidateVisual();
            return;
        }
        _vm.PointerMove(World(e));
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (_pan != null) { _pan = null; return; }
        if (e.ChangedButton == MouseButton.Left) _vm.PointerUp(World(e));
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var p = e.GetPosition(this);
        _cam.ZoomAt(p.X * _scale, p.Y * _scale, e.Delta > 0 ? 1.2 : 1 / 1.2);
        InvalidateVisual();
    }
}

/// <summary>Fenêtre de l'éditeur de symboles (spec 21 § 6) : outils, canevas, propriétés, métadonnées, anomalies cliquables, enregistrement.</summary>
public sealed class SymbolEditorWindow : Window
{
    private readonly SymbolEditorViewModel _vm;
    private readonly MainViewModel _main;
    private readonly SymbolEditorCanvas _canvas;

    public static void Show(SymbolEditorViewModel vm)
    {
        var w = new SymbolEditorWindow(vm) { Owner = System.Windows.Application.Current?.MainWindow };
        w.Show();
    }

    internal SymbolEditorWindow(SymbolEditorViewModel vm)
    {
        _vm = vm;
        _main = vm.Main;
        DataContext = vm;
        Width = 1180; Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Volt.Surface");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        SetBinding(TitleProperty, new Binding(nameof(SymbolEditorViewModel.Title)));
        _canvas = new SymbolEditorCanvas(vm, () => _main.Options.Theme);

        var root = new DockPanel { LastChildFill = true };
        var toolbar = Toolbar();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        var bottom = BottomBar();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        var side = SidePanel();
        DockPanel.SetDock(side, Dock.Right);
        root.Children.Add(side);
        var frame = new Border { BorderThickness = new Thickness(1), Margin = new Thickness(4), Child = _canvas };
        frame.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        root.Children.Add(frame);
        Content = root;

        PreviewKeyDown += OnKey;
        Closing += OnClosing;
        _main.ThemeChanged += _canvas.InvalidateVisual;
        Closed += (_, _) => _main.ThemeChanged -= _canvas.InvalidateVisual;
    }

    private static TextBlock Label(string key) => new() { Text = Text.Get(key), Margin = new Thickness(0, 4, 6, 2), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

    private UIElement Toolbar()
    {
        var bar = new WrapPanel { Margin = new Thickness(4, 4, 12, 0) };   // marge droite : les outils ne touchent pas le bord
        foreach (var tool in Enum.GetValues<SymbolEditorTool>())
        {
            var b = new RadioButton { GroupName = "symed-tools", Content = Text.Get("symed.tool." + tool.ToString().ToLowerInvariant()), Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(6, 2, 6, 2) };
            b.SetResourceReference(StyleProperty, "Volt.ToolToggleButton");
            b.ToolTip = Text.Get("symed.tool.hint." + tool.ToString().ToLowerInvariant());
            AutomationProperties.SetName(b, (string)b.Content);
            b.IsChecked = _vm.Tool == tool;
            b.Checked += (_, _) => _vm.Tool = tool;
            _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SymbolEditorViewModel.Tool)) b.IsChecked = _vm.Tool == tool; };
            bar.Children.Add(b);
        }
        bar.Children.Add(new Separator { Width = 12, Visibility = Visibility.Hidden });
        bar.Children.Add(Label("symed.snap"));
        var snap = new ComboBox { ItemsSource = SymbolEditorViewModel.SnapChoices, MinWidth = 60, ItemStringFormat = "0.# mm" };
        snap.SetBinding(Selector.SelectedItemProperty, new Binding(nameof(SymbolEditorViewModel.Snap)));
        AutomationProperties.SetName(snap, Text.Get("symed.snap"));
        bar.Children.Add(snap);
        foreach (var (key, action) in new[] { ("symed.cmd.undo", "edit.undo"), ("symed.cmd.redo", "edit.redo"), ("symed.cmd.rotate", "edit.rotate"),
                     ("symed.cmd.mirror", "edit.mirror"), ("symed.cmd.copy", "edit.copy"), ("symed.cmd.paste", "edit.paste"), ("symed.cmd.delete", "edit.delete") })
        {
            var b = new Button { Content = Text.Get(key), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
            AutomationProperties.SetName(b, Text.Get(key));
            b.Click += (_, _) => { _vm.Execute(action); _canvas.Focus(); };
            bar.Children.Add(b);
        }
        var fit = new Button { Content = Text.Get("symed.cmd.fit"), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
        fit.Click += (_, _) => _canvas.FitView();
        bar.Children.Add(fit);
        var preview = new CheckBox { Content = Text.Get("symed.placement"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        preview.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(SymbolEditorViewModel.ShowPlacement)));
        bar.Children.Add(preview);
        return bar;
    }

    private UIElement BottomBar()
    {
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(SymbolEditorViewModel.Status)));
        status.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        var save = new Button { Content = Text.Get("symed.save"), MinWidth = 110, Margin = new Thickness(0, 0, 6, 0), IsDefault = false };
        save.SetBinding(IsEnabledProperty, new Binding(nameof(SymbolEditorViewModel.CanSave)));
        AutomationProperties.SetName(save, Text.Get("symed.save"));
        save.Click += (_, _) => _vm.Save();
        var close = new Button { Content = Text.Get("symed.close"), MinWidth = 90, IsCancel = false };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (_vm.SameOnFolios > 1)
        {
            var all = new CheckBox { Content = Text.Format("bases.dest.all", _vm.SameOnFolios), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            all.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(SymbolEditorViewModel.ReplaceAll)));
            buttons.Children.Add(all);
        }
        var into = new ComboBox { ItemsSource = _vm.Destinations, DisplayMemberPath = "Name", MinWidth = 170, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
        into.SetBinding(Selector.SelectedItemProperty, new Binding(nameof(SymbolEditorViewModel.Destination)));
        AutomationProperties.SetName(into, Text.Get("bases.dest"));
        buttons.Children.Add(Label("bases.dest"));
        buttons.Children.Add(into);
        buttons.Children.Add(save);
        buttons.Children.Add(close);
        var dock = new DockPanel { Margin = new Thickness(6) };
        DockPanel.SetDock(buttons, Dock.Right);
        dock.Children.Add(buttons);
        dock.Children.Add(status);
        return dock;
    }

    private UIElement SidePanel()
    {
        var tabs = new TabControl { Width = 340, Margin = new Thickness(0, 4, 4, 4) };
        tabs.Items.Add(new TabItem { Header = Text.Get("symed.tab.properties"), Content = PropertiesView() });
        tabs.Items.Add(new TabItem { Header = Text.Get("symed.tab.metadata"), Content = MetadataView() });
        var issues = new ListBox { MinHeight = 120, MaxHeight = 220, DisplayMemberPath = nameof(SymbolIssueRow.Message) };
        issues.ItemsSource = _vm.Issues;
        AutomationProperties.SetName(issues, Text.Get("symed.issues"));
        issues.ItemContainerStyle = IssueStyle();
        issues.SelectionChanged += (_, _) => { _vm.FocusIssue(issues.SelectedItem as SymbolIssueRow); };
        var panel = new DockPanel();
        var header = Label("symed.issues");
        var list = new StackPanel { Children = { header, issues } };
        DockPanel.SetDock(list, Dock.Bottom);
        panel.Children.Add(list);
        panel.Children.Add(tabs);
        return panel;
    }

    private static Style IssueStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        var trigger = new DataTrigger { Binding = new Binding(nameof(SymbolIssueRow.IsBlocking)), Value = true };
        trigger.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("Volt.ErrorText")));
        style.Triggers.Add(trigger);
        var warn = new DataTrigger { Binding = new Binding(nameof(SymbolIssueRow.IsBlocking)), Value = false };
        warn.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("Volt.WarningText")));
        style.Triggers.Add(warn);
        return style;
    }

    private UIElement PropertiesView()
    {
        var items = new ItemsControl { ItemsSource = _vm.Properties, Margin = new Thickness(6) };
        var template = new DataTemplate(typeof(SymbolPropertyRow));
        var grid = new FrameworkElementFactory(typeof(Grid));
        var c0 = new FrameworkElementFactory(typeof(ColumnDefinition)); c0.SetValue(ColumnDefinition.WidthProperty, new GridLength(120));
        var c1 = new FrameworkElementFactory(typeof(ColumnDefinition)); c1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
        grid.AppendChild(c0); grid.AppendChild(c1);
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(SymbolPropertyRow.Label)));
        label.SetValue(MarginProperty, new Thickness(0, 3, 6, 3));
        label.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var box = new FrameworkElementFactory(typeof(ComboBox));
        box.SetValue(ComboBox.IsEditableProperty, true);
        box.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(SymbolPropertyRow.Choices)));
        box.SetBinding(ComboBox.TextProperty, new Binding(nameof(SymbolPropertyRow.Value)) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
        box.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(SymbolPropertyRow.Label)));
        box.SetValue(Grid.ColumnProperty, 1);
        box.SetValue(MarginProperty, new Thickness(0, 2, 0, 2));
        grid.AppendChild(label);
        grid.AppendChild(box);
        template.VisualTree = grid;
        items.ItemTemplate = template;
        var hint = new TextBlock { Text = Text.Get("symed.properties.hint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new StackPanel { Children = { items, hint } } };
    }

    private UIElement MetadataView()
    {
        var grid = new Grid { Margin = new Thickness(6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void Row(string key, Control editor)
        {
            int r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Label(key);
            AutomationProperties.SetName(editor, l.Text);
            editor.Margin = new Thickness(0, 2, 0, 2);
            Grid.SetRow(l, r); Grid.SetRow(editor, r); Grid.SetColumn(editor, 1);
            grid.Children.Add(l); grid.Children.Add(editor);
        }
        TextBox Box(string path, BindingMode mode = BindingMode.TwoWay)
        {
            var t = new TextBox();
            t.SetBinding(TextBox.TextProperty, new Binding(path) { Mode = mode, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            return t;
        }
        ComboBox Choice(string path, System.Collections.IEnumerable items)
        {
            var c = new ComboBox { ItemsSource = items };
            c.SetBinding(Selector.SelectedItemProperty, new Binding(path));
            return c;
        }
        Row("symed.meta.key", Box(nameof(SymbolEditorViewModel.Key)));
        Row("symed.meta.namefr", Box(nameof(SymbolEditorViewModel.NameFr)));
        Row("symed.meta.nameen", Box(nameof(SymbolEditorViewModel.NameEn)));
        Row("symed.meta.category", Box(nameof(SymbolEditorViewModel.Category)));
        Row("symed.meta.standard", Choice(nameof(SymbolEditorViewModel.Standard), SymbolEditorViewModel.Standards));
        Row("symed.meta.role", Choice(nameof(SymbolEditorViewModel.Role), SymbolEditorViewModel.Roles));
        Row("symed.meta.letter", Box(nameof(SymbolEditorViewModel.FunctionLetter)));
        Row("symed.meta.family", Box(nameof(SymbolEditorViewModel.Family)));
        Row("symed.meta.associated", Box(nameof(SymbolEditorViewModel.Associated)));
        Row("symed.meta.keywords", Box(nameof(SymbolEditorViewModel.Keywords)));
        Row("symed.meta.tagpos", Box(nameof(SymbolEditorViewModel.TagTextPosition)));
        var source = Box(nameof(SymbolEditorViewModel.SourceKey), BindingMode.OneWay);
        source.IsReadOnly = true;
        Row("symed.meta.source", source);
        var origin = new Button { Content = Text.Get("symed.meta.origin"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 2, 6, 2) };
        origin.Click += (_, _) => { _vm.Tool = SymbolEditorTool.Origin; _canvas.Focus(); };
        Row("symed.meta.insertion", origin);
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = grid };
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var gesture = Gestures.From(e);
        if (gesture == null) return;
        bool typing = Keyboard.FocusedElement is TextBoxBase or ComboBox or ComboBoxItem;
        if (typing && gesture != "Ctrl+S") return;
        if (gesture == "Enter") { _vm.Finish(); e.Handled = true; return; }
        if (SymbolEditorShortcuts.Find(gesture) is { } action)
        {
            if (action == "view.zoom.fit") _canvas.FitView();
            else _vm.Execute(action);
            e.Handled = true;
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_vm.Model.IsDirty) return;
        var answer = _main.Ui.AskYesNoCancel(Text.Get("symed.close.unsaved"));
        if (answer == null) { e.Cancel = true; return; }
        if (answer == true && !_vm.Save()) e.Cancel = true;
    }
}
