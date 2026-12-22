using LammeCAD.Application.Localization;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Printing;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Nombre saisi avec virgule ou point ; message français en cas de refus (rien n'est écrit).</summary>
internal static class Input
{
    public static bool Number(string text, string what, out double value, out string? error)
    {
        error = null;
        var t = (text ?? "").Trim().Replace(',', '.');
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value)) return true;
        error = Text.Format("outputwindows.047", what, text);
        return false;
    }
}

/// <summary>
/// Export : listes (Excel/CSV), PDF ou DXF. À gauche l'aperçu des folios (même rendu que le canevas, papier blanc), à droite le format (tuiles, changeable dans
/// la fenêtre), la sélection de folios (<c>tous</c>, <c>1-3;5;7-</c>) et les options du format ; dossier ou fichier demandés à la validation, remplacement explicite.
/// </summary>
public sealed class ExportWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly StackPanel _options = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _title = new() { FontSize = 22, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly Image _preview = new() { Stretch = System.Windows.Media.Stretch.Uniform };
    private readonly TextBlock _page = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
    private readonly List<(Button Tile, Border Frame, ExportMode Mode)> _tiles = new();
    private readonly List<(CheckBox Box, ExchangeKind Kind)> _kinds = new();
    private readonly List<LammeCAD.Domain.Entities.Folio> _folios;
    private int _folioIndex;

    internal ComboBox Format { get; } = new() { Margin = new Thickness(0, 4, 0, 8) };
    internal TextBox Selection { get; } = new() { Text = "tous", Margin = new Thickness(0, 4, 0, 10) };
    internal CheckBox Layout { get; } = new() { Margin = new Thickness(0, 4, 0, 4) };
    internal CheckBox Mono { get; } = new() { Margin = new Thickness(0, 4, 0, 4) };
    internal CheckBox Overwrite { get; } = new() { Margin = new Thickness(0, 4, 0, 4) };
    internal CheckBox Bookmarks { get; } = new() { IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
    internal CheckBox Links { get; } = new() { IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
    internal CheckBox Attachments { get; } = new() { IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
    internal CheckBox PdfA { get; } = new() { Margin = new Thickness(0, 4, 0, 4) };
    internal Button ExportButton { get; } = new() { IsDefault = true, MinWidth = 130, Padding = new Thickness(16, 7, 16, 7) };
    internal ExportMode Mode { get; private set; }
    internal IReadOnlyList<Button> FormatTiles => _tiles.Select(t => t.Tile).ToList();
    internal IEnumerable<CheckBox> KindBoxes => _kinds.Select(k => k.Box);
    internal bool HasPreview => _preview.Source != null;

    public ExportWindow(MainViewModel vm, ExportMode mode)
    {
        _vm = vm;
        _folios = LammeCAD.Application.Variants.VariantProjection.Current(vm.Doc).Folios.ToList();
        Resources.MergedDictionaries.Add(Visuals.Styles());
        Width = 960; Height = 640; MinWidth = 820; MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Volt.Bg");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        SetResourceReference(FontSizeProperty, "Volt.FontSize");
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorText");

        Format.ItemsSource = new[] { Text.Get("outputwindows.045"), Text.Get("outputwindows.044") };
        Format.SelectedIndex = 0;
        // libellés longs : retour à la ligne (la colonne des réglages a une largeur fixe)
        static TextBlock Wrap(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 300 };   // le modèle de case à cocher ne contraint pas la largeur
        foreach (var (box, key) in new[] { (Layout, "outputwindows.043"), (Mono, "outputwindows.032"), (Overwrite, "outputwindows.042"), (Bookmarks, "pdf.bookmarks"), (Links, "pdf.links"), (Attachments, "pdf.attachments"), (PdfA, "pdf.pdfa") })
        {
            box.Content = Wrap(Text.Get(key));
            box.VerticalContentAlignment = VerticalAlignment.Top;
            System.Windows.Automation.AutomationProperties.SetName(box, Text.Get(key));
        }
        PdfA.ToolTip = Text.Get("p26.pdf.pdfa.note");
        foreach (var (label, k) in new[] { (Text.Get("importwindow.037"), ExchangeKind.Components), (Text.Get("importwindow.036"), ExchangeKind.Terminals), (Text.Get("importwindow.035"), ExchangeKind.Cables), (Text.Get("outputwindows.041"), ExchangeKind.Articles) })
            _kinds.Add((new CheckBox { Content = label, IsChecked = true, Margin = new Thickness(0, 4, 0, 4) }, k));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
        var left = PreviewColumn();
        var right = SettingsColumn();
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        Content = grid;
        SetMode(mode);
        ShowFolio(0);
    }

    private FrameworkElement PreviewColumn()
    {
        var caption = new TextBlock { Text = Text.Get("export.preview"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        var paper = new Border { Child = _preview, Padding = new Thickness(10), CornerRadius = new CornerRadius(8) };
        paper.SetResourceReference(Border.BackgroundProperty, "Volt.SurfaceAlt");
        Button Nav(string glyph, int delta, string key)
        {
            var b = new Button { Content = glyph, MinWidth = 34, Padding = new Thickness(8, 3, 8, 3) };
            b.Style = (Style)Resources["Modern.Outline"];
            System.Windows.Automation.AutomationProperties.SetName(b, Text.Get(key));
            b.Click += (_, _) => ShowFolio(_folioIndex + delta);
            return b;
        }
        var nav = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0), Children = { Nav("‹", -1, "export.prev"), _page, Nav("›", 1, "export.next") } };
        var dock = new DockPanel();
        DockPanel.SetDock(caption, Dock.Top);
        DockPanel.SetDock(nav, Dock.Bottom);
        dock.Children.Add(caption);
        dock.Children.Add(nav);
        dock.Children.Add(paper);
        return new Border { Padding = new Thickness(28, 26, 14, 22), Child = Visuals.Card(dock, new Thickness(16)) };
    }

    private FrameworkElement SettingsColumn()
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18), Children = { StartWindow.Logo(28), _title } };
        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-4, 0, -4, 14) };
        foreach (var (m, icon, key) in new[] { (ExportMode.Pdf, "file.export.pdf", "export.format.pdf"), (ExportMode.Dxf, "view.layers.panel", "export.format.dxf"), (ExportMode.Dwg, "view.layers.panel", "export.format.dwg"), (ExportMode.Lists, "cable.list.report", "export.format.lists") })
            tiles.Children.Add(FormatTile(m, icon, Text.Get(key)));
        var formatLabel = new TextBlock { Text = Text.Get("export.format"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };

        var cancel = new Button { Content = Text.Get("dialogs.009"), IsCancel = true, MinWidth = 100, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 10, 0) };
        ExportButton.Content = Text.Get("export.go");
        ExportButton.Click += (_, _) => Export();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ExportButton } };

        var stack = new StackPanel { Children = { head, formatLabel, tiles, _options, _error } };
        var dock = new DockPanel { Margin = new Thickness(14, 26, 28, 22) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        dock.Children.Add(buttons);
        dock.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 14) });
        return dock;
    }

    private Button FormatTile(ExportMode mode, string icon, string label)
    {
        var glyph = Visuals.Icon(icon, 22, "Volt.Accent");
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var frame = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.5), Padding = new Thickness(8, 12, 8, 10), Height = 78,
            Child = new StackPanel { Children = { glyph, new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) } } } };
        frame.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        var tile = new Button { Content = frame, Padding = new Thickness(0), Margin = new Thickness(4), ToolTip = label, Tag = mode, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        tile.Style = (Style)Resources["Modern.Flat"];
        System.Windows.Automation.AutomationProperties.SetName(tile, label);
        tile.Click += (_, _) => SetMode(mode);
        _tiles.Add((tile, frame, mode));
        return tile;
    }

    /// <summary>Change de format sans fermer la fenêtre : titre, tuile mise en évidence et options du format.</summary>
    internal void SetMode(ExportMode mode)
    {
        Mode = mode;
        Title = mode switch { ExportMode.Lists => Text.Get("outputwindows.037"), ExportMode.Pdf => Text.Get("outputwindows.035"), ExportMode.Dwg => Text.Get("export.title.dwg"), _ => Text.Get("outputwindows.046") };
        _title.Text = Title;
        System.Windows.Automation.AutomationProperties.SetName(this, Title);
        foreach (var (_, frame, m) in _tiles) frame.SetResourceReference(Border.BorderBrushProperty, m == mode ? "Volt.Accent" : "Volt.Border");
        foreach (var child in _options.Children.OfType<Panel>()) child.Children.Clear();
        _options.Children.Clear();
        TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2), TextWrapping = TextWrapping.Wrap };
        if (mode == ExportMode.Lists)
        {
            _options.Children.Add(Label(Text.Get("export.lists")));
            foreach (var (box, _) in _kinds) _options.Children.Add(box);
            _options.Children.Add(Label(Text.Get("export.fileformat")));
            _options.Children.Add(GridKit.Named(Format, Text.Get("export.fileformat")));
        }
        else
        {
            _options.Children.Add(Label(Text.Get("outputwindows.040")));
            _options.Children.Add(GridKit.Named(Selection, Text.Get("outputwindows.040")));
            _options.Children.Add(Label(Text.Get("export.options")));
            if (mode == ExportMode.Pdf) { _options.Children.Add(Layout); _options.Children.Add(Bookmarks); _options.Children.Add(Links); _options.Children.Add(Attachments); _options.Children.Add(PdfA); }
            else _options.Children.Add(Mono);
        }
        _options.Children.Add(Overwrite);
        _error.Text = "";
    }

    private void ShowFolio(int index)
    {
        if (_folios.Count == 0) { _page.Text = "—"; _preview.Source = null; return; }
        _folioIndex = Math.Clamp(index, 0, _folios.Count - 1);
        var folio = _folios[_folioIndex];
        _page.Text = Text.Format("export.page", _folioIndex + 1, _folios.Count, folio.Name);
        try
        {
            const int w = 900, h = 636;
            var cam = new Camera();
            cam.Fit(new LammeCAD.Domain.Geometry.Rect2(0, 0, folio.Width, folio.Height), w, h, 4);
            var png = new SceneRenderer(_vm.Doc, _vm.Index).RenderPng(folio.Id, w, h, cam,
                new RenderOptions { Theme = Theme.Light with { Background = SkiaSharp.SKColors.White }, ShowGrid = false, ShowUnconnectedPins = false, HideAbsent = true });
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(png);
            bmp.EndInit();
            bmp.Freeze();
            _preview.Source = bmp;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _preview.Source = null; }   // aperçu indisponible : l'export reste possible
    }

    /// <summary>Demande le fichier ou le dossier puis exécute la commande d'export du format choisi ; une erreur reste affichée dans la fenêtre.</summary>
    internal void Export()
    {
        try
        {
            switch (Mode)
            {
                case ExportMode.Lists:
                    var chosen = _kinds.Where(k => k.Box.IsChecked == true).Select(k => k.Kind).ToList();
                    bool xlsx = Format.SelectedIndex == 0;
                    var path = _vm.Ui.PickSaveFile(xlsx ? Text.Get("outputwindows.039") : Text.Get("outputwindows.038"), Text.Get("outputwindows.037"), xlsx ? ".xlsx" : ".csv", "listes");
                    if (path == null) return;
                    _vm.Registry.Execute("file.export.data", new ExportListsArgs(path, chosen, xlsx ? ListFormat.Xlsx : ListFormat.Csv, Overwrite.IsChecked == true));
                    break;
                case ExportMode.Pdf:
                    var pdf = _vm.Ui.PickSaveFile(Text.Get("outputwindows.036"), Text.Get("outputwindows.035"), ".pdf", _vm.Doc.Info?.Name ?? "projet");
                    if (pdf == null) return;
                    _vm.Registry.Execute("file.export.pdf", new ExportPdfArgs(pdf, Selection.Text, Layout.IsChecked == true, true, Bookmarks.IsChecked == true, Links.IsChecked == true, PdfA.IsChecked == true, Attachments.IsChecked == true));
                    break;
                default:
                    var dlg = new OpenFolderDialog { Title = Text.Get("outputwindows.034") };
                    if (dlg.ShowDialog(this) != true) return;
                    _vm.Registry.Execute(Mode == ExportMode.Dwg ? "file.export.dwg" : "file.export.dxf", new ExportDxfArgs(dlg.FolderName, Selection.Text, Mono.IsChecked == true, Overwrite.IsChecked == true));
                    break;
            }
            if (IsVisible) DialogResult = true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { _error.Text = ex.Message; }
    }
}

/// <summary>Mise en page d'impression (papier, orientation, marges, échelle, recouvrement, monochrome, pied de page) et cartouche (modèle et saisies).</summary>
public sealed class PageSetupWindow : Window
{
    private readonly Dictionary<string, TextBox> _t = new();

    public PageSetupWindow(MainViewModel vm, bool titleBlockFirst)
    {
        Title = Text.Get("outputwindows.033");
        Width = 520; SizeToContent = SizeToContent.Height; MaxHeight = 820;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var (s, warnings) = vm.PrintSvc.Settings;
        var paper = Choices(s.Paper);
        var orient = Choices(s.Orientation);
        var scale = Choices(s.Scale);
        var mono = new CheckBox { Content = Text.Get("outputwindows.032"), IsChecked = s.Monochrome };
        var footer = new CheckBox { Content = Text.Get("outputwindows.031"), IsChecked = s.Footer };
        string F(double v) => v.ToString("0.###", CultureInfo.GetCultureInfo("fr-FR"));
        TextBox Box(string key, string text) => _t[key] = new TextBox { Text = text };
        var info = vm.Doc.Info;
        var tbDefs = vm.PrintSvc.Definitions;
        var template = new ComboBox { ItemsSource = TitleBlocks.BuiltIns.Select(t => t.Id).Concat(tbDefs.Select(d => d.Template.Id)).ToList(), SelectedItem = (info != null && info.Settings.TryGetValue(TitleBlocks.SettingTemplate, out var tbId) ? TitleBlocks.Find(tbId, tbDefs) : null)?.Id ?? TitleBlocks.Fallback.Id };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var rows = new (string, FrameworkElement)[]
        {
            (Text.Get("outputwindows.030"), paper), (Text.Get("outputwindows.029"), Box("cw", F(s.CustomWidth))), (Text.Get("outputwindows.028"), Box("ch", F(s.CustomHeight))), (Text.Get("outputwindows.027"), orient),
            (Text.Get("outputwindows.026"), Box("mt", F(s.Margins.Top))), (Text.Get("outputwindows.025"), Box("mr", F(s.Margins.Right))), (Text.Get("outputwindows.024"), Box("mb", F(s.Margins.Bottom))), (Text.Get("outputwindows.023"), Box("ml", F(s.Margins.Left))),
            (Text.Get("outputwindows.022"), scale), (Text.Get("outputwindows.021"), Box("f", F(s.Factor))), (Text.Get("outputwindows.020"), Box("o", F(s.Overlap))), ("", mono), ("", footer),
            (Text.Get("outputwindows.019"), template),
            (Text.Get("outputwindows.018"), Box("c", Get(info, "titleblock.company"))), (Text.Get("outputwindows.017"), Box("d", Get(info, "titleblock.drawnBy"))), (Text.Get("outputwindows.016"), Box("v", Get(info, "titleblock.checkedBy"))),
            (Text.Get("outputwindows.015"), Box("dt", Get(info, "titleblock.date"))), (Text.Get("outputwindows.014"), Box("n", Get(info, "titleblock.projectNumber"))),
        };
        for (int i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = rows[i].Item1, Margin = new Thickness(0, 4, 6, 4), VerticalAlignment = VerticalAlignment.Center };
            rows[i].Item2.Margin = new Thickness(0, 2, 0, 2);
            if (rows[i].Item1.Length > 0) System.Windows.Automation.AutomationProperties.SetLabeledBy(rows[i].Item2, l);
            Grid.SetRow(l, i); Grid.SetRow(rows[i].Item2, i); Grid.SetColumn(rows[i].Item2, 1);
            grid.Children.Add(l); grid.Children.Add(rows[i].Item2);
        }
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = string.Join("\n", warnings) };
        error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorText");
        var ok = new Button { Content = Text.Get("dialog.verb.apply"), IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) };
        ok.Click += (_, _) =>
        {
            var nums = new Dictionary<string, double>();
            foreach (var (key, what) in new[] { ("cw", Text.Get("outputwindows.013")), ("ch", Text.Get("outputwindows.012")), ("mt", Text.Get("outputwindows.011")), ("mr", Text.Get("outputwindows.010")), ("mb", Text.Get("outputwindows.009")), ("ml", Text.Get("outputwindows.008")), ("f", Text.Get("outputwindows.007")), ("o", Text.Get("outputwindows.006")) })
            {
                if (!Input.Number(_t[key].Text, what, out var v, out var e)) { error.Text = e!; return; }
                nums[key] = v;
            }
            try
            {
                var next = new PrintSettings
                {
                    Paper = Chosen<PaperKind>(paper), Orientation = Chosen<PaperOrientation>(orient), Scale = Chosen<ScaleMode>(scale),
                    CustomWidth = nums["cw"], CustomHeight = nums["ch"], Margins = new Margins(nums["mt"], nums["mr"], nums["mb"], nums["ml"]),
                    Factor = nums["f"], Overlap = nums["o"], Monochrome = mono.IsChecked == true, Footer = footer.IsChecked == true,
                };
                if (next.Error() is { } err) { error.Text = err; return; }
                vm.PrintSvc.SetSettings(next);
                vm.PrintSvc.SetTitleBlock(TitleBlocks.Find((string)template.SelectedItem, vm.PrintSvc.Definitions) ?? TitleBlocks.Standard, new Dictionary<string, string>
                {
                    ["titleblock.company"] = _t["c"].Text, ["titleblock.drawnBy"] = _t["d"].Text, ["titleblock.checkedBy"] = _t["v"].Text,
                    ["titleblock.date"] = _t["dt"].Text, ["titleblock.projectNumber"] = _t["n"].Text,
                });
                DialogResult = true;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { error.Text = ex.Message; }
        };
        var cancel = new Button { Content = Text.Get("dialogs.009"), IsCancel = true, MinWidth = 90 };
        Content = new StackPanel
        {
            Margin = new Thickness(12),
            Children = { new ScrollViewer { Content = grid, MaxHeight = 640, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, error,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { ok, cancel } } },
        };
        _ = titleBlockFirst;
    }

    private static string Get(LammeCAD.Domain.Entities.ProjectInfo? info, string key) => info != null && info.Settings.TryGetValue(key, out var v) ? v : "";

    /// <summary>Valeur d'énumération et son libellé traduit (<c>print.choice.&lt;Type&gt;.&lt;Valeur&gt;</c>).</summary>
    private sealed record Choice<T>(T Value, string Label) where T : struct, Enum
    {
        public override string ToString() => Label;
    }

    internal static string Label<T>(T value) where T : struct, Enum => Text.Get($"print.choice.{typeof(T).Name}.{value}");

    private static ComboBox Choices<T>(T current) where T : struct, Enum
    {
        var items = Enum.GetValues<T>().Select(v => new Choice<T>(v, Label(v))).ToList();
        return new ComboBox { ItemsSource = items, SelectedItem = items.Single(c => c.Value.Equals(current)) };
    }

    private static T Chosen<T>(ComboBox box) where T : struct, Enum => ((Choice<T>)box.SelectedItem).Value;
}

/// <summary>Aperçu avant impression : vignettes PNG par <see cref="DrawingPainter"/> (même dessin que le PDF), navigation de pages, sélection de folios.</summary>
public sealed class PrintPreviewWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly Image _image = new() { Stretch = System.Windows.Media.Stretch.Uniform };
    private readonly TextBox _selection = new() { Text = "tous", Width = 90 };
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    private Application.Printing.PrintPlan? _plan;
    private int _index;

    public PrintPreviewWindow(MainViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("outputwindows.005");
        Width = 1000; Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Resources.MergedDictionaries.Add(Visuals.Styles());
        SetResourceReference(BackgroundProperty, "Volt.Bg");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        SetResourceReference(FontSizeProperty, "Volt.FontSize");
        Button Make(string text, string style, double left = 8)
        {
            var b = new Button { Content = text, Margin = new Thickness(left, 0, 0, 0), Padding = new Thickness(12, 5, 12, 5), MinWidth = 36 };
            b.Style = (Style)Resources[style];
            return b;
        }
        var prev = Make("‹", "Modern.Outline");
        var next = Make("›", "Modern.Outline", 4);
        var refresh = Make(Text.Get("outputwindows.004"), "Modern.Outline");
        var print = Make(Text.Get("outputwindows.003"), "Modern.Primary", 16);
        System.Windows.Automation.AutomationProperties.SetName(prev, Text.Get("export.prev"));
        System.Windows.Automation.AutomationProperties.SetName(next, Text.Get("export.next"));
        prev.Click += (_, _) => Go(-1);
        next.Click += (_, _) => Go(1);
        refresh.Click += (_, _) => Load();
        print.Click += (_, _) => { if (_plan != null) vm.Ui.PrintPages(vm, _plan); };
        var title = new TextBlock { Text = Title, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 20, 0) };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        var label = new TextBlock { Text = Text.Get("outputwindows.002"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        System.Windows.Automation.AutomationProperties.SetLabeledBy(_selection, label);
        var leftBar = new StackPanel { Orientation = Orientation.Horizontal, Children = { StartWindow.Logo(26), title, label, _selection, refresh, prev, next, _status } };
        var bar = new DockPanel { Margin = new Thickness(16, 12, 16, 12) };
        DockPanel.SetDock(print, Dock.Right);
        bar.Children.Add(print);
        bar.Children.Add(leftBar);
        var barHost = new Border { Child = bar, BorderThickness = new Thickness(0, 0, 0, 1) };
        barHost.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        barHost.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        var root = new DockPanel();
        DockPanel.SetDock(barHost, Dock.Top);
        root.Children.Add(barHost);
        var stage = new Border { Padding = new Thickness(24), Child = _image };
        stage.SetResourceReference(Border.BackgroundProperty, "Volt.SurfaceAlt");
        root.Children.Add(stage);
        Content = root;
        Loaded += (_, _) => Load();
    }

    private void Load()
    {
        try
        {
            _plan = _vm.PlanPrint(_selection.Text);
            _index = 0;
            ShowPage();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _plan = null;
            _image.Source = null;
            _status.Text = ex.Message;
        }
    }

    private void Go(int delta)
    {
        if (_plan == null) return;
        _index = Math.Clamp(_index + delta, 0, _plan.Pages.Count - 1);
        ShowPage();
    }

    private void ShowPage()
    {
        if (_plan == null || _plan.Pages.Count == 0) return;
        var (drawing, page) = _plan.Pages[_index];
        var png = DrawingPainter.RenderPagePng(drawing, page, 1.5, _plan.Settings.Monochrome);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = new MemoryStream(png);
        bmp.EndInit();
        bmp.Freeze();
        _image.Source = bmp;
        _status.Text = Text.Format("outputwindows.001", page.Index, page.Count, page.PaperWidth, page.PaperHeight, page.Scale);
    }
}
