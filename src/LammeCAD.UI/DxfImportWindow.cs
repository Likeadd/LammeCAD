using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Scene;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Domain.Geometry;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Fenêtre d'import d'un dessin DXF : fichier, options (folio cible, placement, échelle, origine, mode de calques), aperçu Skia, compteurs, éléments ignorés par type,
/// avertissements et refus. Le fichier n'est lu qu'une fois ; les options replanifient sur le même modèle. « Importer » = une étape d'annulation.
/// La logique est dans <see cref="DxfImportService"/> ; aucun objet électrique n'est jamais créé.
/// </summary>
public sealed class DxfImportWindow : Window
{
    private const double PreviewPx = 2.2;
    private readonly MainViewModel _vm;
    private readonly TextBox _path = new() { Width = 420 };
    private readonly ComboBox _folio = new() { Width = 200 }, _placement = new() { Width = 170 }, _layers = new() { Width = 140 };
    private readonly TextBox _scale = new() { Width = 70, Text = "1" }, _ox = new() { Width = 70, Text = "0" }, _oy = new() { Width = 70, Text = "0" },
        _unitless = new() { Width = 70, Text = "1" }, _name = new() { Width = 130, Text = "DXF-" };
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _summary = new() { Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap };
    private readonly Button _apply = new() { Content = Text.Get("p15.l5c.w.import"), IsEnabled = false, MinWidth = 90, Margin = new Thickness(4) };
    private readonly List<Folio> _folios = new();
    private DxfImportPreview? _preview;

    public DxfImportWindow(MainViewModel vm, string path)
    {
        _vm = vm;
        Title = Text.Get("p15.l5c.w.title");
        Width = 1100; Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _folio.Items.Add(Text.Get("p15.l5c.w.newfolio"));
        _folios.AddRange(vm.Doc.Folios);
        foreach (var f in _folios) _folio.Items.Add($"{f.Number} — {f.Name}");
        _folio.SelectedIndex = 0;
        foreach (var p in new[] { Text.Get("p15.l5c.w.fit"), Text.Get("p15.l5c.w.scale") }) _placement.Items.Add(p);
        _placement.SelectedIndex = 0;
        foreach (var l in new[] { Text.Get("p15.l5c.w.keep"), Text.Get("p15.l5c.w.prefix"), Text.Get("p15.l5c.w.single") }) _layers.Items.Add(l);
        _layers.SelectedIndex = 0;
        _path.Text = path;

        var browse = new Button { Content = Text.Get("p15.l5c.w.browse"), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        browse.Click += (_, _) =>
        {
            var f = _vm.Ui.PickOpenFile(Text.Get("p15.l5c.filter"), Text.Get("p15.l5c.pick"));
            if (f != null) { _path.Text = f; Reload(); }
        };
        var top = new WrapPanel { Margin = new Thickness(4) };
        // libellé et champs dans un même groupe : le retour à la ligne ne les sépare jamais ; le libellé nomme les champs (lecteur d'écran)
        void Row(string label, params FrameworkElement[] cs)
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 12, 2) };
            var text = new TextBlock { Text = label, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            group.Children.Add(text);
            foreach (var c in cs)
            {
                if (c is Control { } field && c is not Button) System.Windows.Automation.AutomationProperties.SetLabeledBy(field, text);
                if (group.Children.Count > 1) c.Margin = new Thickness(4, 0, 0, 0);
                group.Children.Add(c);
            }
            top.Children.Add(group);
        }
        Row(Text.Get("p15.l5c.w.file"), _path, browse);
        Row(Text.Get("p15.l5c.w.folio"), _folio);
        Row(Text.Get("p15.l5c.w.placement"), _placement);
        Row(Text.Get("p15.l5c.w.scalex"), _scale);
        Row(Text.Get("p15.l5c.w.origin"), _ox, _oy);
        Row(Text.Get("p15.l5c.w.unitless"), _unitless);
        Row(Text.Get("p15.l5c.w.layers"), _layers);
        Row(Text.Get("p15.l5c.w.prefixtext"), _name);

        _path.LostFocus += (_, _) => { if (_preview == null || _preview.FileName != Path.GetFileName(_path.Text.Trim())) Reload(); };
        foreach (var c in new Selector[] { _folio, _placement, _layers }) c.SelectionChanged += (_, _) => Replan();
        foreach (var t in new[] { _scale, _ox, _oy, _unitless, _name }) t.LostFocus += (_, _) => Replan();

        _apply.Click += (_, _) => Apply();
        var close = new Button { Content = Text.Get("p15.l5c.w.close"), IsCancel = true, MinWidth = 90, Margin = new Thickness(4) };
        close.Click += (_, _) => Close();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { _apply, close } };

        var head = new StackPanel { Children = { top, _summary } };
        var root = new DockPanel { Margin = new Thickness(6) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(bar);
        root.Children.Add(new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = _image });
        Content = root;
        Loaded += (_, _) => Reload();
    }

    /// <summary>Options saisies ; nul si un nombre est illisible (message dans le résumé).</summary>
    private DxfImportOptions? Options()
    {
        bool Num(TextBox t, out double v) => double.TryParse(t.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        if (!Num(_scale, out var scale) || !Num(_ox, out var ox) || !Num(_oy, out var oy) || !Num(_unitless, out var unitless))
        {
            _summary.Text = Text.Get("p15.l5c.w.badnumber");
            _apply.IsEnabled = false;
            return null;
        }
        var mode = _layers.SelectedIndex switch { 1 => DxfLayerMode.Prefix, 2 => DxfLayerMode.Single, _ => DxfLayerMode.Keep };
        var folio = _folio.SelectedIndex > 0 && _folio.SelectedIndex - 1 < _folios.Count ? _folios[_folio.SelectedIndex - 1].Id : (EntityId?)null;
        return new DxfImportOptions(folio, _placement.SelectedIndex == 1 ? DxfPlacement.Scale : DxfPlacement.Fit, scale, new Point2(ox, oy), unitless, mode,
            mode == DxfLayerMode.Single ? _name.Text.Trim() : "DXF", mode == DxfLayerMode.Prefix ? _name.Text : "DXF-");
    }

    private void Reload()
    {
        if (string.IsNullOrWhiteSpace(_path.Text)) return;
        var o = Options();
        if (o == null) return;
        try
        {
            _preview = _vm.DxfImportSvc.Preview(_path.Text.Trim(), o);
            ShowPlan();
        }
        catch (Exception ex) when (ex is ImportException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _preview = null;
            _image.Source = null;
            _apply.IsEnabled = false;
            _summary.Text = ex.Message;
        }
    }

    private void Replan()
    {
        if (_preview == null) return;
        var o = Options();
        if (o == null) return;
        try
        {
            _preview = _vm.DxfImportSvc.Replan(_preview, o);
            ShowPlan();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _summary.Text = ex.Message;
            _apply.IsEnabled = false;
        }
    }

    private void ShowPlan()
    {
        var p = _preview!;
        var plan = p.Plan;
        var lines = new List<string>
        {
            Text.Format("p15.l5c.w.summary", plan.ShapeCount, plan.TextCount, plan.NewLayerCount, plan.UnitMillimeters.ToString("0.###", CultureInfo.CurrentCulture)),
        };
        if (plan.IgnoredCounts.Count > 0) lines.Add(Text.Format("p15.l5c.w.ignored", string.Join(", ", plan.IgnoredCounts.Select(kv => $"{kv.Key} × {kv.Value}"))));
        if (plan.IsRefused) { lines.Add(Text.Get("p15.l5c.w.refused")); lines.AddRange(plan.Refusals.Select(r => "• " + r)); }
        if (plan.Warnings.Count > 0) { lines.Add(Text.Get("p15.l5c.w.warnings")); lines.AddRange(plan.Warnings.Select(w => "• " + w)); }
        _summary.Text = string.Join(Environment.NewLine, lines);
        _apply.IsEnabled = !plan.IsRefused;
        _image.Source = plan.IsRefused ? null : Render(plan);
    }

    /// <summary>Aperçu Skia : les entités du plan sur une feuille du format cible, dans un document jetable (le document réel n'est pas touché).</summary>
    private BitmapSource? Render(DxfImportPlan plan)
    {
        var folio = plan.Added.OfType<Folio>().FirstOrDefault() ?? _vm.Doc.Get<Folio>(plan.FolioId);
        if (folio == null) return null;
        var tmp = new ProjectDocument();
        var content = new List<Entity> { new ProjectInfo { Id = EntityId.New() }, folio };
        content.AddRange(_vm.Doc.All<LayerDefinition>());
        content.AddRange(plan.Added.Where(e => e is not Folio));
        try { tmp.Load(content); }
        catch (InvalidDataException) { return null; }
        using var index = new SceneIndex(tmp, _vm.Catalog);
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), PreviewPx);
        var png = new SceneRenderer(tmp, index).RenderPng(folio.Id, (int)Math.Ceiling(folio.Width * PreviewPx), (int)Math.Ceiling(folio.Height * PreviewPx), cam,
            new LammeCAD.Rendering.RenderOptions { Theme = Theme.Light with { Background = SKColors.White }, ShowGrid = false, ShowUnconnectedPins = false });
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = new MemoryStream(png);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private void Apply()
    {
        if (_preview == null) return;
        try
        {
            _vm.ApplyDxfImport(_preview);
            _vm.Ui.Info(Text.Get("p15.l5c.w.done"));
            Close();
        }
        catch (StalePlanException)
        {
            _vm.Ui.Warn(Text.Get("p15.l5c.w.stale"));
            Replan();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException)
        {
            _vm.Ui.Warn(ex.Message);
        }
    }
}
