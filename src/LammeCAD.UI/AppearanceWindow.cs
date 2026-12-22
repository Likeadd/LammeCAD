using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Scène d'exemple du folio (papier, grille, fils, symbole, broches, sélection, texte discret) peinte avec la palette du brouillon : aperçu 320 × 200.</summary>
public static class FolioSamplePainter
{
    public const int Width = 320, Height = 200;

    /// <summary>Peint la scène à la taille de la surface (coordonnées de référence 320 × 200).</summary>
    public static void Paint(SKCanvas canvas, int pixelWidth, int pixelHeight, Theme theme)
    {
        canvas.Clear(theme.Background);
        canvas.Save();
        canvas.Scale(pixelWidth / (float)Width, pixelHeight / (float)Height);
        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
        fill.Color = theme.Paper;
        canvas.DrawRect(new SKRect(10, 10, Width - 10, Height - 10), fill);
        fill.Color = theme.Grid;
        for (int x = 20; x < Width - 10; x += 10)
            for (int y = 20; y < Height - 10; y += 10) canvas.DrawCircle(x, y, 0.7f, fill);
        // fils
        stroke.Color = theme.Wire;
        using (var wire = new SKPath())
        {
            wire.MoveTo(30, 100); wire.LineTo(110, 100);
            wire.MoveTo(170, 100); wire.LineTo(290, 100); wire.LineTo(290, 60);
            wire.MoveTo(140, 40); wire.LineTo(140, 20);
            canvas.DrawPath(wire, stroke);
        }
        // symbole : contacteur (bobine et contact) en encre
        stroke.Color = theme.Ink; stroke.StrokeWidth = 1.8f;
        canvas.DrawRect(new SKRect(110, 70, 170, 130), stroke);
        canvas.DrawLine(125, 100, 155, 100, stroke);
        canvas.DrawLine(140, 100, 152, 82, stroke);
        using var font = new SKFont(SKTypeface.Default, 11);
        using var text = new SKPaint { IsAntialias = true, Color = theme.Ink };
        canvas.DrawText("-KM1", 116, 146, font, text);
        text.Color = theme.Muted;
        canvas.DrawText("24 V", 116, 160, font, text);
        // broches
        fill.Color = theme.Pin;
        foreach (var (x, y) in new[] { (110f, 100f), (170f, 100f), (140f, 40f), (290f, 60f) }) canvas.DrawCircle(x, y, 3.2f, fill);
        // sélection (accent)
        stroke.Color = theme.Accent; stroke.StrokeWidth = 1.2f;
        stroke.PathEffect = SKPathEffect.CreateDash(new[] { 4f, 3f }, 0);
        canvas.DrawRect(new SKRect(104, 64, 176, 136), stroke);
        stroke.PathEffect = null;
        canvas.Restore();
    }
}

/// <summary>Élément Skia de l'aperçu du folio (palette du brouillon de l'apparence).</summary>
internal sealed class FolioSampleCanvas : SKElement
{
    private readonly Func<Theme> _theme;

    public FolioSampleCanvas(Func<Theme> theme)
    {
        _theme = theme;
        Width = FolioSamplePainter.Width; Height = FolioSamplePainter.Height;
        HorizontalAlignment = HorizontalAlignment.Left;
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        FolioSamplePainter.Paint(e.Surface.Canvas, e.Info.Width, e.Info.Height, _theme());
    }
}

/// <summary>
/// Fenêtre « Apparence » (P16/L6-d, spec 17) : onglets Interface / Folio / Thèmes, aperçu en direct sur la fenêtre principale (modale : ShowDialog),
/// folio d'aperçu Skia et échantillon de l'interface. OK enregistre, Annuler ou la fermeture restaurent exactement l'état d'avant.
/// Aucune couleur n'est posée à la main : tout vient des jetons <c>Volt.*</c> (les pastilles de couleur sont des <see cref="Shape"/>, hors audit des pinceaux d'interface).
/// </summary>
public sealed class AppearanceWindow : Window
{
    private readonly AppearanceViewModel _vm;
    private bool _syncing;

    private readonly ComboBox _mode = new(), _density = new(), _icons = new(), _font = new() { IsEditable = true }, _folioSource = new();
    private readonly ComboBox _frame = new();
    private readonly TextBlock _frameNote = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 4) };
    private readonly Slider _size = new(), _scale = new(), _corners = new();
    private readonly TextBlock _sizeText = new(), _scaleText = new(), _cornersText = new();
    private readonly TextBlock _textContrast = new(), _accentContrast = new();
    private readonly TextBox _accentBox = new() { Width = 90, Visibility = Visibility.Collapsed };
    private readonly List<(FolioRole Role, Rectangle Swatch, TextBox Box, TextBlock Contrast)> _roleRows = new();
    private readonly ListBox _themes = new() { MinHeight = 160 };
    private readonly Border _messageBar = new() { Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly FolioSampleCanvas _folio;
    private readonly Button _ok = new();

    public AppearanceWindow(AppearanceViewModel vm)
    {
        _vm = vm;
        _folio = new FolioSampleCanvas(() => _vm.FolioTheme);
        Title = Text.Get("appearance.title");
        Width = 900; Height = 680; MinWidth = 760; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Named(this, Text.Get("appearance.title"));

        var tabs = new TabControl { Margin = new Thickness(0, 0, 10, 0) };
        tabs.Items.Add(new TabItem { Header = Text.Get("appearance.tab.interface"), Content = Scroll(BuildInterfaceTab()) });
        tabs.Items.Add(new TabItem { Header = Text.Get("appearance.tab.folio"), Content = Scroll(BuildFolioTab()) });
        tabs.Items.Add(new TabItem { Header = Text.Get("appearance.tab.themes"), Content = Scroll(BuildThemesTab()) });
        foreach (TabItem t in tabs.Items) Named(t, (string)t.Header);
        Named(tabs, Text.Get("appearance.title"));

        var preview = BuildPreview();
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.Children.Add(tabs);
        Grid.SetColumn(preview, 1);
        body.Children.Add(preview);

        _message.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorText");
        _messageBar.Child = _message;
        _messageBar.SetResourceReference(Border.BackgroundProperty, "Volt.ErrorBg");

        var reset = Button(Text.Get("appearance.reset.button"), () => _vm.Reset());
        _ok.Content = Text.Get("dialog.verb.apply"); _ok.IsDefault = true; _ok.MinWidth = 80; _ok.Margin = new Thickness(0, 0, 6, 0);
        Named(_ok, Text.Get("dialog.verb.apply"));
        _ok.Click += (_, _) => { if (_vm.Ok()) Accept(); };
        // pas d'IsCancel seul : il ne ferme pas une fenêtre ouverte par Show ; Annuler et Échap passent par Dismiss (modale ou non)
        var cancel = new Button { Content = Text.Get("dialogs.009"), MinWidth = 80 };
        Named(cancel, Text.Get("dialogs.009"));
        cancel.Click += (_, _) => Dismiss();
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Dismiss(); } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { _ok, cancel } };
        var footer = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(right, 1);
        footer.Children.Add(reset);
        footer.Children.Add(right);

        // ordre de création = ordre visuel = ordre de tabulation : onglets, message, pied
        var root = new Grid { Margin = new Thickness(12) };
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_messageBar, 1);
        Grid.SetRow(footer, 2);
        root.Children.Add(body);
        root.Children.Add(_messageBar);
        root.Children.Add(footer);
        Content = root;

        _vm.Changed += OnChanged;
        Closing += (_, _) => _vm.Cancel();      // fermeture sans OK (croix, Échap, Annuler) : restauration exacte de l'état d'avant
        Closed += (_, _) => _vm.Changed -= OnChanged;
        Sync();
    }

    internal AppearanceViewModel ViewModel => _vm;
    internal Button OkButton => _ok;

    /// <summary>Annuler : ferme sans enregistrer (la fermeture restaure l'état d'avant) ; DialogResult si modale, Close sinon.</summary>
    private void Dismiss()
    {
        try { DialogResult = false; }
        catch (InvalidOperationException) { Close(); }
    }

    /// <summary>Ferme après OK : DialogResult si la fenêtre est modale ; sinon (ouverte par Show) <see cref="Window.Close"/> (DialogResult n'y est pas permis).</summary>
    private void Accept()
    {
        try { DialogResult = true; }
        catch (InvalidOperationException) { Close(); }
    }

    // ---------- fabrique de contrôles ----------

    private static T Named<T>(T element, string name) where T : DependencyObject { AutomationProperties.SetName(element, name); return element; }

    private static ScrollViewer Scroll(UIElement content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8) };

    private Button Button(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0), MinWidth = 70 };
        Named(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 8, 3), TextWrapping = TextWrapping.Wrap };

    /// <summary>Grille « libellé | éditeur » ; le nom d'automatisation de l'éditeur est le libellé (C3).</summary>
    private static Grid Rows(IReadOnlyList<(string Label, UIElement Editor)> rows)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = Label(rows[i].Label);
            Grid.SetRow(label, i);
            Grid.SetRow(rows[i].Editor, i);
            Grid.SetColumn(rows[i].Editor, 1);
            if (rows[i].Editor is DependencyObject d) { if (AutomationProperties.GetName(d).Length == 0) AutomationProperties.SetName(d, rows[i].Label); AutomationProperties.SetLabeledBy(d, label); }
            grid.Children.Add(label);
            grid.Children.Add(rows[i].Editor);
        }
        return grid;
    }

    private void ConfigureSlider(Slider slider, double min, double max, double step, Action<double> set)
    {
        slider.Minimum = min; slider.Maximum = max; slider.TickFrequency = step; slider.SmallChange = step; slider.LargeChange = step * 2;
        slider.IsSnapToTickEnabled = true; slider.VerticalAlignment = VerticalAlignment.Center; slider.Margin = new Thickness(0, 3, 8, 3);
        slider.ValueChanged += (_, e) => { if (!_syncing) set(e.NewValue); };
    }

    private static Grid SliderRow(Slider slider, TextBlock value)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        value.VerticalAlignment = VerticalAlignment.Center; value.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(value, 1);
        grid.Children.Add(slider); grid.Children.Add(value);
        return grid;
    }

    /// <summary>Le cadre personnalisé n'est proposé que hors contraste élevé (choisi ou Windows) : sinon le cadre natif est imposé.</summary>
    internal static bool FrameSelectable(ThemeMode mode, bool windowsHighContrast) => mode != ThemeMode.HighContrast && !windowsHighContrast;

    private Rectangle Swatch(RgbColor color, double size = 18)
    {
        var r = new Rectangle { Width = size, Height = size, Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B)), StrokeThickness = 1, RadiusX = 2, RadiusY = 2 };
        r.SetResourceReference(Shape.StrokeProperty, "Volt.Border");
        return r;
    }

    private static void SetFill(Rectangle r, RgbColor c) => r.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(c.R, c.G, c.B));

    // ---------- onglet Interface ----------

    private UIElement BuildInterfaceTab()
    {
        foreach (var m in AppearanceViewModel.Modes) _mode.Items.Add(Text.Get("appearance.mode." + AppearanceViewModel.ModeId(m)));
        _mode.SelectionChanged += (_, _) => { if (!_syncing && _mode.SelectedIndex >= 0) _vm.Mode = AppearanceViewModel.Modes[_mode.SelectedIndex]; };

        var accent = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var color in AppearanceViewModel.AccentPresets)
        {
            var dot = new Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B)), StrokeThickness = 1 };
            dot.SetResourceReference(Shape.StrokeProperty, "Volt.Border");
            var b = new Button { Content = dot, Padding = new Thickness(0), Width = 30, Height = 30, MinHeight = 0, Margin = new Thickness(0, 0, 4, 4) };
            Named(b, color.ToString());
            b.Click += (_, _) => _vm.TrySetAccent(color.ToString());
            accent.Children.Add(b);
        }
        accent.Children.Add(Button(Text.Get("appearance.accent.default"), () => _vm.TrySetAccent(null)));
        accent.Children.Add(Button(Text.Get("appearance.accent.custom"), () => { _accentBox.Visibility = Visibility.Visible; _accentBox.Focus(); _accentBox.SelectAll(); }));
        Named(_accentBox, Text.Get("appearance.accent.custom"));
        CommitOnEnterOrLostFocus(_accentBox, () => _vm.TrySetAccent(_accentBox.Text));
        accent.Children.Add(_accentBox);

        _font.Items.Add(Text.Get("appearance.font.system"));
        foreach (var f in _vm.Fonts) _font.Items.Add(f);
        _font.SelectionChanged += (_, _) =>
        {
            if (_syncing || _font.SelectedItem is not string s) return;
            _vm.FontFamily = _font.SelectedIndex == 0 ? null : s;
        };
        _font.KeyDown += (_, e) => { if (e.Key == Key.Enter && !_syncing) CommitFont(); };
        _font.LostKeyboardFocus += (_, _) => { if (!_syncing && !_font.IsDropDownOpen) CommitFont(); };

        _density.Items.Add(Text.Get("appearance.density.compact")); _density.Items.Add(Text.Get("appearance.density.normal")); _density.Items.Add(Text.Get("appearance.density.comfortable"));
        _density.SelectionChanged += (_, _) => { if (!_syncing && _density.SelectedIndex >= 0) _vm.Density = (Density)_density.SelectedIndex; };
        _icons.Items.Add(Text.Get("appearance.icons.thin")); _icons.Items.Add(Text.Get("appearance.icons.regular")); _icons.Items.Add(Text.Get("appearance.icons.bold")); _icons.Items.Add(Text.Get("appearance.icons.filled"));
        _icons.SelectionChanged += (_, _) => { if (!_syncing && _icons.SelectedIndex >= 0) _vm.Icons = (IconStyle)_icons.SelectedIndex; };

        _frame.Items.Add(Text.Get("appearance.frame.native")); _frame.Items.Add(Text.Get("appearance.frame.custom"));
        _frame.SelectionChanged += (_, _) => { if (!_syncing && _frame.SelectedIndex >= 0) _vm.WindowFrame = (WindowFrameMode)_frame.SelectedIndex; };
        Named(_frame, Text.Get("appearance.frame"));
        _frameNote.Text = Text.Get("appearance.frame.note");
        var frame = new StackPanel { Children = { _frame, _frameNote } };

        // valeurs discrètes (bornes et pas de la spec) en curseurs thématisés, utilisables au clavier, avec la valeur affichée
        ConfigureSlider(_size, 10, 18, 0.5, v => _vm.FontSize = v);
        ConfigureSlider(_scale, 0.8, 2.0, 0.05, v => _vm.Scale = v);
        ConfigureSlider(_corners, 0, 8, 1, v => _vm.CornerRadius = v);
        Named(_size, Text.Get("appearance.size")); Named(_scale, Text.Get("appearance.scale")); Named(_corners, Text.Get("appearance.corners"));

        var stack = new StackPanel();
        stack.Children.Add(Rows(new (string, UIElement)[]
        {
            (Text.Get("appearance.mode"), _mode),
            (Text.Get("appearance.accent"), accent),
            (Text.Get("appearance.font"), _font),
            (Text.Get("appearance.size"), SliderRow(_size, _sizeText)),
            (Text.Get("appearance.density"), _density),
            (Text.Get("appearance.scale"), SliderRow(_scale, _scaleText)),
            (Text.Get("appearance.corners"), SliderRow(_corners, _cornersText)),
            (Text.Get("appearance.icons"), _icons),
            (Text.Get("appearance.frame"), frame),
        }));
        _textContrast.Margin = new Thickness(0, 8, 0, 0); _accentContrast.Margin = new Thickness(0, 2, 0, 0);
        stack.Children.Add(_textContrast); stack.Children.Add(_accentContrast);
        return stack;
    }

    private void CommitFont()
    {
        var text = _font.Text?.Trim();
        _vm.FontFamily = string.IsNullOrEmpty(text) || text == Text.Get("appearance.font.system") ? null : text;
    }

    private static void CommitOnEnterOrLostFocus(TextBox box, Action commit)
    {
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { commit(); e.Handled = true; } };
        box.LostKeyboardFocus += (_, _) => commit();
    }

    // ---------- onglet Folio ----------

    private UIElement BuildFolioTab()
    {
        foreach (var id in AppearanceViewModel.FolioSourceIds)
            _folioSource.Items.Add(Text.Get(id == "follow" ? "appearance.folio.follow" : "appearance.preset." + id));
        _folioSource.SelectionChanged += (_, _) => { if (!_syncing && _folioSource.SelectedIndex >= 0) _vm.SetFolioSource(AppearanceViewModel.FolioSourceIds[_folioSource.SelectedIndex]); };
        var stack = new StackPanel();
        stack.Children.Add(Rows(new (string, UIElement)[] { (Text.Get("appearance.folio.source"), _folioSource) }));
        stack.Children.Add(new TextBlock { Text = Text.Get("appearance.folio.roles"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) });

        var grid = new Grid();
        for (int c = 0; c < 4; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c switch { 0 => new GridLength(150), 1 => GridLength.Auto, 2 => new GridLength(90), _ => GridLength.Auto } });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        int row = 0;
        foreach (var role in Enum.GetValues<FolioRole>())
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = Text.Get("appearance.role." + role.ToString().ToLowerInvariant());
            var label = Label(name);
            var swatch = Swatch(default, 20);
            swatch.Margin = new Thickness(0, 0, 8, 0);
            var box = new TextBox { Width = 84, Margin = new Thickness(0, 2, 6, 2) };
            Named(box, name); AutomationProperties.SetLabeledBy(box, label);
            var captured = role;
            CommitOnEnterOrLostFocus(box, () => { if (!_syncing && box.Text != BoxHex(captured)) _vm.TrySetRoleColor(captured, box.Text); else if (!_syncing) Sync(); });
            var reset = Button(Text.Get("appearance.default"), () => _vm.TrySetRoleColor(captured, null));
            Named(reset, Text.Get("appearance.default") + " – " + name);
            var contrast = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            var cells = new UIElement[] { label, swatch, box, reset, contrast };
            for (int c = 0; c < cells.Length; c++) { Grid.SetRow(cells[c], row); Grid.SetColumn(cells[c], c); grid.Children.Add(cells[c]); }
            _roleRows.Add((role, swatch, box, contrast));
            row++;
        }
        stack.Children.Add(grid);
        return stack;
    }

    private string BoxHex(FolioRole role) => _vm.Roles.First(r => r.Role == role).Hex;

    // ---------- onglet Thèmes ----------

    private UIElement BuildThemesTab()
    {
        Named(_themes, Text.Get("appearance.themes.list"));
        _themes.MouseDoubleClick += (_, _) => _vm.ApplyTheme(_themes.SelectedItem as string);
        var apply = Button(Text.Get("appearance.apply"), () => _vm.ApplyTheme(_themes.SelectedItem as string));
        var save = Button(Text.Get("cmd.appearance.theme.save"), () => { _vm.SaveThemeAs(null); FillThemes(); });
        var import = Button(Text.Get("cmd.appearance.theme.import"), () => { _vm.ImportTheme(); FillThemes(); });
        var export = Button(Text.Get("cmd.appearance.theme.export"), () => { if (_themes.SelectedItem is string n) _vm.ExportTheme(n); });
        var delete = Button(Text.Get("cmd.appearance.theme.delete"), () => { if (_themes.SelectedItem is string n) { _vm.DeleteTheme(n); FillThemes(); } });
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), Children = { apply, save, import, export, delete } };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = Text.Get("appearance.themes.list"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        stack.Children.Add(_themes);
        stack.Children.Add(buttons);
        FillThemes();
        return stack;
    }

    private void FillThemes()
    {
        var selected = _themes.SelectedItem as string;
        _themes.ItemsSource = _vm.ThemeNames;
        if (selected != null && _themes.Items.Contains(selected)) _themes.SelectedItem = selected;
    }

    // ---------- aperçu ----------

    private UIElement BuildPreview()
    {
        var folioBox = new Border { BorderThickness = new Thickness(1), Child = _folio, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
        folioBox.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        Named(_folio, Text.Get("appearance.preview"));
        _folio.Focusable = false;

        var list = new ListBox { Height = 70, IsTabStop = false };
        for (int i = 1; i <= 3; i++) list.Items.Add(Text.Format("appearance.sample.item", i));
        list.SelectedIndex = 0;
        Named(list, Text.Get("appearance.sample.title"));
        var sample = new StackPanel { Margin = new Thickness(6) };
        var button = new Button { Content = Text.Get("appearance.sample.button"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 2, 10, 2), IsTabStop = false };
        var check = new CheckBox { Content = Text.Get("appearance.sample.check"), IsChecked = true, Margin = new Thickness(0, 6, 0, 0), IsTabStop = false };
        var box = new TextBox { Text = Text.Get("appearance.sample.text"), Margin = new Thickness(0, 6, 0, 6), IsTabStop = false };
        Named(button, Text.Get("appearance.sample.button")); Named(check, Text.Get("appearance.sample.check")); Named(box, Text.Get("appearance.sample.text"));
        sample.Children.Add(button); sample.Children.Add(check); sample.Children.Add(box); sample.Children.Add(list);

        return new StackPanel
        {
            Width = FolioSamplePainter.Width + 20,
            Children =
            {
                new GroupBox { Header = Text.Get("appearance.preview"), Content = new StackPanel { Margin = new Thickness(6), Children = { folioBox } } },
                new GroupBox { Header = Text.Get("appearance.sample.title"), Content = sample, Margin = new Thickness(0, 6, 0, 0) },
            },
        };
    }

    // ---------- synchronisation modèle → contrôles ----------

    private void OnChanged() => Sync();

    private void Sync()
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            var i = _vm.Draft.Interface;
            _mode.SelectedIndex = AppearanceViewModel.Modes.ToList().IndexOf(i.Mode);
            _density.SelectedIndex = (int)i.Density;
            _icons.SelectedIndex = (int)i.Icons;
            _size.Value = i.FontSize; _sizeText.Text = i.FontSize.ToString("0.#");
            _scale.Value = i.Scale; _scaleText.Text = $"{(int)Math.Round(i.Scale * 100)} %";
            _corners.Value = i.CornerRadius; _cornersText.Text = i.CornerRadius.ToString("0");
            bool selectable = FrameSelectable(i.Mode, SystemParameters.HighContrast);
            _frame.IsEnabled = selectable;
            _frame.SelectedIndex = selectable ? (int)i.WindowFrame : (int)WindowFrameMode.Native;
            _frameNote.Visibility = selectable ? Visibility.Collapsed : Visibility.Visible;
            if (!_font.IsKeyboardFocusWithin) _font.Text = i.FontFamily ?? Text.Get("appearance.font.system");
            if (!_accentBox.IsKeyboardFocused) _accentBox.Text = _vm.AccentText ?? "";
            if (_vm.AccentText != null) _accentBox.Visibility = Visibility.Visible;
            _textContrast.Text = _vm.TextContrastText; _accentContrast.Text = _vm.AccentContrastText;
            _folioSource.SelectedIndex = AppearanceViewModel.FolioSourceIds.ToList().IndexOf(_vm.FolioSourceId);
            var roles = _vm.Roles;
            foreach (var (role, swatch, box, contrast) in _roleRows)
            {
                var r = roles.First(x => x.Role == role);
                SetFill(swatch, r.Color);
                if (!box.IsKeyboardFocused) box.Text = r.Hex;
                contrast.Text = r.Ratio is { } ratio ? Text.Format("appearance.contrast.ok", ratio) + (r.Low ? " !" : "") : "";
            }
            _message.Text = _vm.Message ?? "";
            _messageBar.Visibility = _vm.Message == null ? Visibility.Collapsed : Visibility.Visible;
            var key = _vm.MessageIsError ? ("Volt.ErrorBg", "Volt.ErrorText") : ("Volt.WarningBg", "Volt.WarningText");
            _messageBar.SetResourceReference(Border.BackgroundProperty, key.Item1);
            _message.SetResourceReference(TextBlock.ForegroundProperty, key.Item2);
            _folio.InvalidateVisual();
        }
        finally { _syncing = false; }
    }
}
