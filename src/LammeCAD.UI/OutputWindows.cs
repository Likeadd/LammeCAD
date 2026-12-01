using LammeCAD.Application.Localization;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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

/// <summary>Export : listes (Excel/CSV), PDF ou DXF. Sélection de folios (<c>tous</c>, <c>1-3;5;7-</c>), dossier ou fichier, remplacement explicite.</summary>
public sealed class ExportWindow : Window
{
    public ExportWindow(MainViewModel vm, ExportMode mode)
    {
        Title = mode switch { ExportMode.Lists => Text.Get("outputwindows.037"), ExportMode.Pdf => Text.Get("outputwindows.035"), _ => Text.Get("outputwindows.046") };
        Width = 520; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(12) };
        var error = new TextBlock { Foreground = System.Windows.Media.Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };

        var kinds = new List<(CheckBox Box, ExchangeKind Kind)>();
        var format = new ComboBox { ItemsSource = new[] { Text.Get("outputwindows.045"), Text.Get("outputwindows.044") }, SelectedIndex = 0, Margin = new Thickness(0, 4, 0, 4) };
        var selection = new TextBox { Text = "tous", Margin = new Thickness(0, 4, 0, 4) };
        var layout = new CheckBox { Content = Text.Get("outputwindows.043"), Margin = new Thickness(0, 4, 0, 4) };
        var mono = new CheckBox { Content = Text.Get("outputwindows.032"), Margin = new Thickness(0, 4, 0, 4) };
        var overwrite = new CheckBox { Content = Text.Get("outputwindows.042"), Margin = new Thickness(0, 4, 0, 4) };
        var bookmarks = new CheckBox { Content = Text.Get("pdf.bookmarks"), IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
        var links = new CheckBox { Content = Text.Get("pdf.links"), IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
        var pdfA = new CheckBox { Content = Text.Get("pdf.pdfa"), Margin = new Thickness(0, 4, 0, 4), ToolTip = Text.Get("p26.pdf.pdfa.note") };
        if (mode == ExportMode.Lists)
        {
            foreach (var (label, k) in new[] { (Text.Get("importwindow.037"), ExchangeKind.Components), (Text.Get("importwindow.036"), ExchangeKind.Terminals), (Text.Get("importwindow.035"), ExchangeKind.Cables), (Text.Get("outputwindows.041"), ExchangeKind.Articles) })
            {
                var b = new CheckBox { Content = label, IsChecked = true };
                kinds.Add((b, k));
                panel.Children.Add(b);
            }
            panel.Children.Add(format);
        }
        else
        {
            panel.Children.Add(new TextBlock { Text = Text.Get("outputwindows.040") });
            panel.Children.Add(selection);
            panel.Children.Add(mode == ExportMode.Pdf ? layout : mono);
            if (mode == ExportMode.Pdf)
            {
                panel.Children.Add(bookmarks);
                panel.Children.Add(links);
                panel.Children.Add(pdfA);
            }
        }
        panel.Children.Add(overwrite);
        panel.Children.Add(error);

        var ok = new Button { Content = Text.Get("dialogs.014"), IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) };
        ok.Click += (_, _) =>
        {
            try
            {
                switch (mode)
                {
                    case ExportMode.Lists:
                        var chosen = kinds.Where(k => k.Box.IsChecked == true).Select(k => k.Kind).ToList();
                        bool xlsx = format.SelectedIndex == 0;
                        var path = vm.Ui.PickSaveFile(xlsx ? Text.Get("outputwindows.039") : Text.Get("outputwindows.038"), Text.Get("outputwindows.037"), xlsx ? ".xlsx" : ".csv", "listes");
                        if (path == null) return;
                        vm.Registry.Execute("file.export.data", new ExportListsArgs(path, chosen, xlsx ? ListFormat.Xlsx : ListFormat.Csv, overwrite.IsChecked == true));
                        break;
                    case ExportMode.Pdf:
                        var pdf = vm.Ui.PickSaveFile(Text.Get("outputwindows.036"), Text.Get("outputwindows.035"), ".pdf", vm.Doc.Info?.Name ?? "projet");
                        if (pdf == null) return;
                        vm.Registry.Execute("file.export.pdf", new ExportPdfArgs(pdf, selection.Text, layout.IsChecked == true, true, bookmarks.IsChecked == true, links.IsChecked == true, pdfA.IsChecked == true));
                        break;
                    default:
                        var dlg = new OpenFolderDialog { Title = Text.Get("outputwindows.034") };
                        if (dlg.ShowDialog(this) != true) return;
                        vm.Registry.Execute("file.export.dxf", new ExportDxfArgs(dlg.FolderName, selection.Text, mono.IsChecked == true, overwrite.IsChecked == true));
                        break;
                }
                DialogResult = true;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { error.Text = ex.Message; }
        };
        var cancel = new Button { Content = Text.Get("dialogs.009"), IsCancel = true, MinWidth = 90 };
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { ok, cancel } });
        Content = panel;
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
        var paper = new ComboBox { ItemsSource = Enum.GetValues<PaperKind>(), SelectedItem = s.Paper };
        var orient = new ComboBox { ItemsSource = Enum.GetValues<PaperOrientation>(), SelectedItem = s.Orientation };
        var scale = new ComboBox { ItemsSource = Enum.GetValues<ScaleMode>(), SelectedItem = s.Scale };
        var mono = new CheckBox { Content = Text.Get("outputwindows.032"), IsChecked = s.Monochrome };
        var footer = new CheckBox { Content = Text.Get("outputwindows.031"), IsChecked = s.Footer };
        string F(double v) => v.ToString("0.###", CultureInfo.GetCultureInfo("fr-FR"));
        TextBox Box(string key, string text) => _t[key] = new TextBox { Text = text };
        var info = vm.Doc.Info;
        var tbDefs = vm.PrintSvc.Definitions;
        var template = new ComboBox { ItemsSource = new[] { "standard", "extended", "full" }.Concat(tbDefs.Select(d => d.Template.Id)).ToList(), SelectedItem = (info != null && info.Settings.TryGetValue(TitleBlocks.SettingTemplate, out var tbId) ? TitleBlocks.Find(tbId, tbDefs) : null)?.Id ?? TitleBlocks.Standard.Id };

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
            Grid.SetRow(l, i); Grid.SetRow(rows[i].Item2, i); Grid.SetColumn(rows[i].Item2, 1);
            grid.Children.Add(l); grid.Children.Add(rows[i].Item2);
        }
        var error = new TextBlock { Foreground = System.Windows.Media.Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Text = string.Join("\n", warnings) };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) };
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
                    Paper = (PaperKind)paper.SelectedItem, Orientation = (PaperOrientation)orient.SelectedItem, Scale = (ScaleMode)scale.SelectedItem,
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
}

/// <summary>Aperçu avant impression : vignettes PNG par <see cref="DrawingPainter"/> (même dessin que le PDF), navigation de pages, sélection de folios.</summary>
public sealed class PrintPreviewWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly Image _image = new() { Stretch = System.Windows.Media.Stretch.Uniform };
    private readonly TextBox _selection = new() { Text = "tous", Width = 160 };
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    private Application.Printing.PrintPlan? _plan;
    private int _index;

    public PrintPreviewWindow(MainViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("outputwindows.005");
        Width = 1000; Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var prev = new Button { Content = "◀", MinWidth = 36 };
        var next = new Button { Content = "▶", MinWidth = 36 };
        var refresh = new Button { Content = Text.Get("outputwindows.004"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        var print = new Button { Content = Text.Get("outputwindows.003"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        prev.Click += (_, _) => Go(-1);
        next.Click += (_, _) => Go(1);
        refresh.Click += (_, _) => Load();
        print.Click += (_, _) => { if (_plan != null) vm.Ui.PrintPages(vm, _plan); };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6), Children = { new TextBlock { Text = Text.Get("outputwindows.002"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) }, _selection, refresh, prev, next, _status, print } };
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(new Border { Background = System.Windows.Media.Brushes.Gray, Padding = new Thickness(8), Child = _image });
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
