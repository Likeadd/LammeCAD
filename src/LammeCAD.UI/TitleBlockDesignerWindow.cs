using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Printing;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Outil actif de l'éditeur de cartouche.</summary>
public enum TitleBlockTool { Select, Label, Field, Image, Line, Frame, Fill }

/// <summary>Canevas Skia de l'éditeur de cartouche : conversion souris → mm, outils, zoom (molette) et panoramique (bouton du milieu). Toute la logique est dans <see cref="TitleBlockDesigner"/>.</summary>
public sealed class TitleBlockDesignerCanvas : SKElement
{
    private readonly MainViewModel _main;
    private readonly TitleBlockDesigner _d;
    private DesignerView _view;
    private bool _fitted;
    private double _scale = 1;
    private Point? _pan;
    private Point2? _rubberFrom, _rubberTo;

    public TitleBlockTool Tool { get; set; } = TitleBlockTool.Select;
    /// <summary>Levé après un ajout (l'outil repasse sur la sélection) ou un changement de sélection.</summary>
    public event Action? ToolFinished;
    public event Action<string>? Hint;

    public TitleBlockDesignerCanvas(MainViewModel main, TitleBlockDesigner d)
    {
        _main = main; _d = d;
        Focusable = true;
        Cursor = Cursors.Cross;
        AutomationProperties.SetName(this, Text.Get("tbd.canvas"));
        d.Changed += InvalidateVisual;
    }

    public void FitView() { _fitted = false; InvalidateVisual(); }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        _scale = ActualWidth > 0 ? e.Info.Width / ActualWidth : 1;
        if (!_fitted && e.Info.Width > 0)
        {
            _view = DesignerView.Fit(_d.Template.Width, _d.Template.Height, e.Info.Width, e.Info.Height);
            _fitted = true;
        }
        var items = _main.TitleBlockDesign.Preview(_d.Template, _d.PreviewFields);
        var canvas = e.Surface.Canvas;
        TitleBlockDesignerRenderer.Render(canvas, _d, items, _view, _main.Options.Theme);
        if (_rubberFrom is { } a && _rubberTo is { } b)
        {
            canvas.Save();
            canvas.Translate((float)_view.OffsetX, (float)_view.OffsetY);
            canvas.Scale((float)_view.Scale);
            using var p = new SKPaint { Color = new SKColor(0x1E, 0x6F, 0xE6), Style = SKPaintStyle.Stroke, StrokeWidth = (float)(1.5 / _view.Scale), IsAntialias = true };
            if (Tool is TitleBlockTool.Frame or TitleBlockTool.Fill) canvas.DrawRect((float)Math.Min(a.X, b.X), (float)Math.Min(a.Y, b.Y), (float)Math.Abs(b.X - a.X), (float)Math.Abs(b.Y - a.Y), p);
            else canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, p);
            canvas.Restore();
        }
    }

    private Point2 Mm(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        return _view.ToMm(p.X * _scale, p.Y * _scale);
    }

    private double Tolerance => 6 * _scale / Math.Max(0.01, _view.Scale);

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space)))
        {
            _pan = e.GetPosition(this); CaptureMouse(); return;
        }
        if (e.ChangedButton != MouseButton.Left) return;
        var at = Mm(e);
        try
        {
            switch (Tool)
            {
                case TitleBlockTool.Select:
                    if (_d.HitTest(at, Tolerance) is { } hit) { _d.BeginDrag(hit, at); CaptureMouse(); }
                    else _d.Select(null);
                    ToolFinished?.Invoke();
                    break;
                case TitleBlockTool.Label: _d.AddCell(NewCellKind.Label, at); Finish(); break;
                case TitleBlockTool.Field: _d.AddCell(NewCellKind.Field, at); Finish(); break;
                case TitleBlockTool.Image: _d.AddCell(NewCellKind.Image, at); Finish(); break;
                default:
                    _rubberFrom = new Point2(_d.Snap(at.X), _d.Snap(at.Y)); _rubberTo = _rubberFrom; CaptureMouse(); break;
            }
        }
        catch (InvalidOperationException ex) { Hint?.Invoke(ex.Message); }
    }

    private void Finish() { Tool = TitleBlockTool.Select; ToolFinished?.Invoke(); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pan is { } from)
        {
            var p = e.GetPosition(this);
            _view = _view with { OffsetX = _view.OffsetX + ((p.X - from.X) * _scale), OffsetY = _view.OffsetY + ((p.Y - from.Y) * _scale) };
            _pan = p; InvalidateVisual(); return;
        }
        var at = Mm(e);
        Hint?.Invoke(string.Format(CultureInfo.CurrentCulture, "X {0:0.##}  Y {1:0.##} mm", _d.Snap(at.X), _d.Snap(at.Y)));
        if (_d.IsDragging) _d.DragTo(at);
        else if (_rubberFrom != null) { _rubberTo = new Point2(_d.Snap(at.X), _d.Snap(at.Y)); InvalidateVisual(); }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (_pan != null) { _pan = null; return; }
        if (e.ChangedButton != MouseButton.Left) return;
        if (_d.IsDragging) { _d.EndDrag(); ToolFinished?.Invoke(); return; }
        if (_rubberFrom is { } a && _rubberTo is { } b)
        {
            _rubberFrom = _rubberTo = null;
            try
            {
                if (Tool == TitleBlockTool.Line) _d.AddLine(a, b);
                else if (Tool == TitleBlockTool.Fill) _d.AddFill(a, b);
                else _d.AddFrame(a, b);
            }
            catch (InvalidOperationException ex) { Hint?.Invoke(ex.Message); }
            InvalidateVisual();
            ToolFinished?.Invoke();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var p = e.GetPosition(this);
        double f = e.Delta > 0 ? 1.2 : 1 / 1.2, px = p.X * _scale, py = p.Y * _scale;
        double s = Math.Clamp(_view.Scale * f, 0.5, 400);
        f = s / _view.Scale;
        _view = new DesignerView(s, px - ((px - _view.OffsetX) * f), py - ((py - _view.OffsetY) * f));
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 5 : _d.Grid;
        bool handled = true;
        switch (e.Key)
        {
            case Key.Delete: _d.Delete(); break;
            case Key.Left: _d.Nudge(-step, 0); break;
            case Key.Right: _d.Nudge(step, 0); break;
            case Key.Up: _d.Nudge(0, -step); break;
            case Key.Down: _d.Nudge(0, step); break;
            case Key.Escape: if (_d.IsDragging) _d.CancelDrag(); _rubberFrom = _rubberTo = null; Tool = TitleBlockTool.Select; ToolFinished?.Invoke(); InvalidateVisual(); break;
            case Key.Z when Keyboard.Modifiers.HasFlag(ModifierKeys.Control): _d.Undo(); break;
            case Key.Y when Keyboard.Modifiers.HasFlag(ModifierKeys.Control): _d.Redo(); break;
            default: handled = false; break;
        }
        e.Handled = handled;
    }
}

/// <summary>Fenêtre « Éditeur de cartouche » : outils, canevas, propriétés du cartouche et de la cellule, anomalies, enregistrement dans le projet et export .vtb. Fine : toute la logique est dans <see cref="TitleBlockDesigner"/>.</summary>
public sealed class TitleBlockDesignerWindow : Window
{
    private readonly MainViewModel _main;
    private readonly TitleBlockDesigner _d;
    private readonly TitleBlockDesignerCanvas _canvas;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    private readonly TextBlock _errors = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _value = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4), FontStyle = FontStyles.Italic };
    private readonly StackPanel _cellPanel = new(), _fillPanel = new();
    private readonly StackPanel _textOnly = new(), _imageOnly = new();
    private readonly Dictionary<string, TextBox> _boxes = new();
    private readonly Dictionary<TitleBlockTool, RadioButton> _tools = new();
    private TextBox _id = null!, _name = null!;
    private ComboBox _field = null!, _anchor = null!, _color = null!, _showIf = null!, _fillColor = null!;
    private CheckBox _bold = null!, _outline = null!;
    private IReadOnlyList<TitleBlockFieldInfo> _fields = Array.Empty<TitleBlockFieldInfo>();
    private bool _updating;
    private Button _undo = null!, _redo = null!;

    public static void Show(MainViewModel main, TitleBlockDesigner d) =>
        new TitleBlockDesignerWindow(main, d) { Owner = System.Windows.Application.Current?.MainWindow }.Show();

    internal TitleBlockDesignerWindow(MainViewModel main, TitleBlockDesigner d)
    {
        _main = main; _d = d;
        _errors.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorInk");
        Title = Text.Get("tbd.title");
        Width = 1200; Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Volt.Surface");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        _fields = main.TitleBlockDesign.AvailableFields();
        _canvas = new TitleBlockDesignerCanvas(main, d);
        _canvas.ToolFinished += () => { SyncTools(); Refresh(); };
        _canvas.Hint += s => _status.Text = s;

        var root = new DockPanel { LastChildFill = true };
        var bar = Toolbar();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        var bottom = BottomBar();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        var side = new ScrollViewer { Width = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = SidePanel(), Margin = new Thickness(0, 4, 4, 4) };
        DockPanel.SetDock(side, Dock.Right);
        root.Children.Add(side);
        var frame = new Border { BorderThickness = new Thickness(1), Margin = new Thickness(4), Child = _canvas };
        frame.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        root.Children.Add(frame);
        Content = root;

        d.Changed += Refresh;
        main.ThemeChanged += _canvas.InvalidateVisual;
        Closing += OnClosing;
        Closed += (_, _) => { d.Close(); d.Changed -= Refresh; main.ThemeChanged -= _canvas.InvalidateVisual; };
        Refresh();
    }

    private static Button Btn(string key, Action run)
    {
        var b = new Button { Content = Text.Get(key), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
        AutomationProperties.SetName(b, Text.Get(key));
        b.Click += (_, _) => run();
        return b;
    }

    private UIElement Toolbar()
    {
        var bar = new WrapPanel { Margin = new Thickness(4, 4, 4, 0) };
        foreach (var tool in Enum.GetValues<TitleBlockTool>())
        {
            var key = "tbd.tool." + tool.ToString().ToLowerInvariant();
            var r = new RadioButton { GroupName = "tbd-tools", Content = Text.Get(key), Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(6, 2, 6, 2), ToolTip = Text.Get(key + ".hint") };
            r.SetResourceReference(StyleProperty, "Volt.ToolToggleButton");
            AutomationProperties.SetName(r, Text.Get(key));
            r.IsChecked = tool == _canvas.Tool;
            r.Checked += (_, _) => { _canvas.Tool = tool; _canvas.Focus(); };
            _tools[tool] = r;
            bar.Children.Add(r);
        }
        _undo = Btn("tbd.undo", () => { _d.Undo(); _canvas.Focus(); });
        _redo = Btn("tbd.redo", () => { _d.Redo(); _canvas.Focus(); });
        bar.Children.Add(_undo); bar.Children.Add(_redo);
        bar.Children.Add(Btn("tbd.delete", () => { _d.Delete(); _canvas.Focus(); }));
        bar.Children.Add(Btn("tbd.fit", () => _canvas.FitView()));
        bar.Children.Add(Btn("tbd.images", () => _main.ProjectImagesOpener?.Invoke(_main)));
        return bar;
    }

    private void SyncTools()
    {
        if (_tools.TryGetValue(_canvas.Tool, out var r) && r.IsChecked != true) r.IsChecked = true;
    }

    private UIElement BottomBar()
    {
        var save = new Button { Content = Text.Get("tbd.save"), MinWidth = 110, Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(save, Text.Get("tbd.save"));
        save.Click += (_, _) => Save();
        var export = new Button { Content = Text.Get("tbd.export"), MinWidth = 110, Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(export, Text.Get("tbd.export"));
        export.Click += (_, _) => Report(_main.ExportTitleBlockDesign(_d), Text.Get("tbd.exported"));
        var close = new Button { Content = Text.Get("tbd.close"), MinWidth = 90 };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { save, export, close } };
        var dock = new DockPanel { Margin = new Thickness(6) };
        DockPanel.SetDock(buttons, Dock.Right);
        dock.Children.Add(buttons);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        dock.Children.Add(_status);
        return dock;
    }

    private bool Save()
    {
        var err = _main.SaveTitleBlockDesign(_d);
        Report(err, Text.Get("tbd.saved"));
        return err == null;
    }

    private void Report(string? error, string ok)
    {
        _status.Text = error ?? ok;
        if (error != null) _errors.Text = error;
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_d.IsDirty) return;
        switch (_main.Ui.AskYesNoCancel(Text.Get("tbd.close.ask")))
        {
            case true: if (!Save()) e.Cancel = true; break;
            case null: e.Cancel = true; break;
        }
    }

    private static TextBlock Label(string key) => new() { Text = Text.Get(key), Margin = new Thickness(0, 4, 6, 2), TextWrapping = TextWrapping.Wrap };

    /// <summary>Champ numérique : valide à la perte du focus ou à Entrée ; valeur illisible = ancienne valeur réaffichée.</summary>
    private TextBox Num(string key, Func<double> get, Func<double, bool> set)
    {
        var tb = new TextBox { Margin = new Thickness(0, 0, 0, 2) };
        AutomationProperties.SetName(tb, Text.Get(key));
        void Commit()
        {
            if (_updating) return;
            if (double.TryParse(tb.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var v) && double.IsFinite(v)) set(v);
            Refresh();
        }
        tb.LostFocus += (_, _) => Commit();
        tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        _boxes[key] = tb;
        tb.Tag = get;
        return tb;
    }

    private StackPanel Row(string key, Control editor) => new() { Children = { Label(key), editor } };

    private int Sel => _d.Selected is { Kind: DesignKind.Cell } s ? s.Index : -1;
    private int FillSel => _d.Selected is { Kind: DesignKind.Fill } s ? s.Index : -1;

    private sealed record Choice(string Key, string Label);

    /// <summary>Liste de rôles de couleur (libellés localisés <c>tbd.color.&lt;rôle&gt;</c>).</summary>
    private static ComboBox Choices(string key, IEnumerable<string> roles)
    {
        var cb = new ComboBox
        {
            ItemsSource = roles.Select(r => new Choice(r, Text.Get("tbd.color." + (r.Length == 0 ? "default" : r)))).ToList(),
            SelectedValuePath = nameof(Choice.Key), DisplayMemberPath = nameof(Choice.Label),
        };
        AutomationProperties.SetName(cb, Text.Get(key));
        return cb;
    }

    private UIElement SidePanel()
    {
        var root = new StackPanel { Margin = new Thickness(4) };
        // cartouche
        root.Children.Add(new TextBlock { Text = Text.Get("tbd.group.template"), FontWeight = FontWeights.SemiBold });
        _id = new TextBox { IsEnabled = _d.DefinitionId == null };
        AutomationProperties.SetName(_id, Text.Get("tbd.id"));
        _id.LostFocus += (_, _) => { if (!_updating && _d.DefinitionId == null) _d.SetId(_id.Text); };
        _name = new TextBox();
        AutomationProperties.SetName(_name, Text.Get("tbd.name"));
        _name.LostFocus += (_, _) => { if (!_updating) _d.Name = _name.Text; };
        root.Children.Add(Row("tbd.id", _id));
        root.Children.Add(Row("tbd.name", _name));
        foreach (var (key, get, set) in new (string, Func<double>, Func<double, bool>)[]
                 {
                     ("tbd.width", () => _d.Template.Width, v => _d.SetSize(v, _d.Template.Height)),
                     ("tbd.height", () => _d.Template.Height, v => _d.SetSize(_d.Template.Width, v)),
                     ("tbd.right", () => _d.Template.RightOffset, v => _d.SetOffsets(v, _d.Template.BottomOffset)),
                     ("tbd.bottom", () => _d.Template.BottomOffset, v => _d.SetOffsets(_d.Template.RightOffset, v)),
                 })
            root.Children.Add(Row(key, Num(key, get, set)));
        _outline = new CheckBox { Content = Text.Get("tbd.outline"), Margin = new Thickness(0, 4, 0, 2) };
        _outline.Click += (_, _) => { if (!_updating) _d.SetOutline(_outline.IsChecked == true); };
        root.Children.Add(_outline);
        Rect2 K() => _d.Template.KeepOut;
        foreach (var (key, get, set) in new (string, Func<double>, Func<double, bool>)[]
                 {
                     ("tbd.kx", () => K().X, v => _d.SetKeepOut(K() with { X = v })),
                     ("tbd.ky", () => K().Y, v => _d.SetKeepOut(K() with { Y = v })),
                     ("tbd.kw", () => K().Width, v => _d.SetKeepOut(K() with { Width = v })),
                     ("tbd.kh", () => K().Height, v => _d.SetKeepOut(K() with { Height = v })),
                 })
            root.Children.Add(Row(key, Num(key, get, set)));

        // aplat
        _fillPanel.Children.Add(new TextBlock { Text = Text.Get("tbd.group.fill"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
        _fillColor = Choices("tbd.fillcolor", TitleBlockColors.FillRoles);
        _fillColor.SelectionChanged += (_, _) => { if (!_updating && FillSel >= 0 && _fillColor.SelectedValue is string r) _d.SetFillColor(FillSel, r); };
        _fillPanel.Children.Add(Row("tbd.fillcolor", _fillColor));
        Rect2 F() => _d.Template.Fills[FillSel].Box;
        foreach (var (key, get, set) in new (string, Func<double>, Func<double, bool>)[]
                 {
                     ("tbd.fx", () => FillSel >= 0 ? F().X : 0, v => _d.SetFillBox(FillSel, v, F().Y, F().Width, F().Height)),
                     ("tbd.fy", () => FillSel >= 0 ? F().Y : 0, v => _d.SetFillBox(FillSel, F().X, v, F().Width, F().Height)),
                     ("tbd.fw", () => FillSel >= 0 ? F().Width : 0, v => _d.SetFillBox(FillSel, F().X, F().Y, v, F().Height)),
                     ("tbd.fh", () => FillSel >= 0 ? F().Height : 0, v => _d.SetFillBox(FillSel, F().X, F().Y, F().Width, v)),
                 })
            _fillPanel.Children.Add(Row(key, Num(key, get, set)));
        root.Children.Add(_fillPanel);

        // cellule
        _cellPanel.Children.Add(new TextBlock { Text = Text.Get("tbd.group.cell"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
        var label = new TextBox();
        AutomationProperties.SetName(label, Text.Get("tbd.label"));
        label.LostFocus += (_, _) => { if (!_updating && Sel >= 0) _d.SetLabel(Sel, label.Text); };
        _boxes["tbd.label"] = label;
        _field = new ComboBox { DisplayMemberPath = null, SelectedValuePath = nameof(TitleBlockFieldInfo.Field) };
        AutomationProperties.SetName(_field, Text.Get("tbd.field"));
        _field.ItemTemplate = FieldTemplate();
        _field.SelectionChanged += (_, _) => { if (!_updating && Sel >= 0 && _field.SelectedValue is string f) _d.SetField(Sel, f); };
        _cellPanel.Children.Add(Row("tbd.label", label));
        _cellPanel.Children.Add(Row("tbd.field", _field));
        _cellPanel.Children.Add(new TextBlock { Text = Text.Get("tbd.value"), Margin = new Thickness(0, 2, 0, 0) });
        _cellPanel.Children.Add(_value);

        _textOnly.Children.Add(Row("tbd.textheight", Num("tbd.textheight", () => Sel >= 0 ? _d.Template.Cells[Sel].TextHeight : 0, v => _d.SetTextHeight(Sel, v))));
        _bold = new CheckBox { Content = Text.Get("tbd.bold"), Margin = new Thickness(0, 2, 0, 2) };
        _bold.Click += (_, _) => { if (!_updating && Sel >= 0) _d.SetBold(Sel, _bold.IsChecked == true); };
        _textOnly.Children.Add(_bold);
        _anchor = new ComboBox { ItemsSource = Enum.GetValues<TextAnchor>() };
        AutomationProperties.SetName(_anchor, Text.Get("tbd.anchor"));
        _anchor.SelectionChanged += (_, _) => { if (!_updating && Sel >= 0 && _anchor.SelectedItem is TextAnchor a) _d.SetAnchor(Sel, a); };
        _textOnly.Children.Add(Row("tbd.anchor", _anchor));
        _textOnly.Children.Add(Row("tbd.maxchars", Num("tbd.maxchars", () => Sel >= 0 ? _d.Template.Cells[Sel].MaxChars : 0, v => _d.SetMaxChars(Sel, (int)Math.Clamp(Math.Round(v), -1, 100000)))));
        _textOnly.Children.Add(Row("tbd.maxlines", Num("tbd.maxlines", () => Sel >= 0 ? _d.Template.Cells[Sel].MaxLines : 1, v => _d.SetMaxLines(Sel, (int)Math.Clamp(Math.Round(v), 0, 1000)))));
        _color = Choices("tbd.color", TitleBlockColors.CellRoles);
        _color.SelectionChanged += (_, _) => { if (!_updating && Sel >= 0 && _color.SelectedValue is string r) _d.SetColor(Sel, r); };
        _textOnly.Children.Add(Row("tbd.color", _color));
        _showIf = new ComboBox { SelectedValuePath = nameof(TitleBlockFieldInfo.Field), ItemTemplate = FieldTemplate(), ToolTip = Text.Get("tbd.showif.hint") };
        AutomationProperties.SetName(_showIf, Text.Get("tbd.showif"));
        _showIf.SelectionChanged += (_, _) => { if (!_updating && Sel >= 0 && _showIf.SelectedValue is string f) _d.SetShowIf(Sel, f); };
        _cellPanel.Children.Add(Row("tbd.showif", _showIf));
        _textOnly.Children.Add(Row("tbd.x", Num("tbd.x", () => Sel >= 0 ? _d.Template.Cells[Sel].Box.X : 0, v => _d.SetCellPosition(Sel, v, _d.Template.Cells[Sel].Box.Y))));
        _textOnly.Children.Add(Row("tbd.y", Num("tbd.y", () => Sel >= 0 ? _d.Template.Cells[Sel].Box.Y : 0, v => _d.SetCellPosition(Sel, _d.Template.Cells[Sel].Box.X, v))));
        _cellPanel.Children.Add(_textOnly);

        Rect2 B() => _d.Template.Cells[Sel].Box;
        foreach (var (key, get, set) in new (string, Func<double>, Func<double, bool>)[]
                 {
                     ("tbd.ix", () => Sel >= 0 ? B().X : 0, v => _d.SetImageBox(Sel, v, B().Y, B().Width, B().Height)),
                     ("tbd.iy", () => Sel >= 0 ? B().Y : 0, v => _d.SetImageBox(Sel, B().X, v, B().Width, B().Height)),
                     ("tbd.iw", () => Sel >= 0 ? B().Width : 0, v => _d.SetImageBox(Sel, B().X, B().Y, v, B().Height)),
                     ("tbd.ih", () => Sel >= 0 ? B().Height : 0, v => _d.SetImageBox(Sel, B().X, B().Y, B().Width, v)),
                 })
            _imageOnly.Children.Add(Row(key, Num(key, get, set)));
        _cellPanel.Children.Add(_imageOnly);
        root.Children.Add(_cellPanel);
        root.Children.Add(_errors);
        return root;
    }

    private static DataTemplate FieldTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding { Converter = new FieldDisplayConverter() });
        return new DataTemplate { VisualTree = text };
    }

    private sealed class FieldDisplayConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is TitleBlockFieldInfo f ? (f.Field.Length == 0 ? Text.Get("tbd.field.none") : f.Value.Length > 0 ? f.Field + " — " + f.Value : f.Field) : "";

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>Recopie le modèle dans les contrôles (sans réécrire le modèle) et recalcule les anomalies.</summary>
    private void Refresh()
    {
        _updating = true;
        try
        {
            _id.Text = _d.Template.Id; _id.IsEnabled = _d.DefinitionId == null;
            _name.Text = _d.Name;
            _undo.IsEnabled = _d.CanUndo; _redo.IsEnabled = _d.CanRedo;
            int sel = Sel, fillSel = FillSel;
            _cellPanel.Visibility = sel >= 0 ? Visibility.Visible : Visibility.Collapsed;
            _fillPanel.Visibility = fillSel >= 0 ? Visibility.Visible : Visibility.Collapsed;
            _outline.IsChecked = _d.Template.Outline;
            if (fillSel >= 0) _fillColor.SelectedValue = _d.Template.Fills[fillSel].Color;
            foreach (var (key, tb) in _boxes)
                if (!tb.IsKeyboardFocused)
                    tb.Text = key == "tbd.label" ? (sel >= 0 ? _d.Template.Cells[sel].Label : "")
                        : tb.Tag is Func<double> get ? get().ToString("0.##", CultureInfo.CurrentCulture) : tb.Text;
            if (sel >= 0)
            {
                var c = _d.Template.Cells[sel];
                bool image = TitleBlocks.IsImageField(c.Field);
                _textOnly.Visibility = image ? Visibility.Collapsed : Visibility.Visible;
                _imageOnly.Visibility = image ? Visibility.Visible : Visibility.Collapsed;
                _fields = _main.TitleBlockDesign.AvailableFields();
                var list = new List<TitleBlockFieldInfo> { new("", "", "") };
                list.AddRange(_fields);
                if (c.Field.Length > 0 && !_fields.Any(f => f.Field == c.Field)) list.Add(new TitleBlockFieldInfo(c.Field, "", ""));
                _field.ItemsSource = list;
                _field.SelectedValue = c.Field;
                var conditions = new List<TitleBlockFieldInfo> { new("", "", "") };
                conditions.AddRange(_fields.Where(f => TitleBlocks.IsTextField(f.Field)));
                if (c.ShowIf.Length > 0 && !conditions.Any(f => f.Field == c.ShowIf)) conditions.Add(new TitleBlockFieldInfo(c.ShowIf, "", ""));
                _showIf.ItemsSource = conditions;
                _showIf.SelectedValue = c.ShowIf;
                _color.SelectedValue = c.Color;
                _bold.IsChecked = c.Bold;
                _anchor.SelectedItem = c.Anchor;
                _value.Text = image ? (_fields.FirstOrDefault(f => f.Field == c.Field)?.Value is { Length: > 0 } iv ? iv : Text.Get("tbd.image.empty")) : _d.CellText(c);
            }
            var errs = _d.Errors();
            _errors.Text = errs.Count == 0 ? "" : string.Join(Environment.NewLine, errs.Take(6));
            Title = Text.Get("tbd.title") + " — " + (_d.Name.Length > 0 ? _d.Name : _d.Template.Id) + (_d.IsDirty ? " *" : "");
        }
        finally { _updating = false; }
    }
}
