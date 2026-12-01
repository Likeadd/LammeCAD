using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Articles;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Ligne du rapport d'import : référence, sort, raison.</summary>
public sealed record CatalogImportRow(string Reference, string Result, string Reason);

/// <summary>
/// Import d'un catalogue fabricant BMEcat : fichier, table ETIM → familles, règle de fusion (ajouter seulement / mettre à jour / remplacer), « Analyser »
/// (aperçu complet : ajoutés, mis à jour, inchangés, ignorés avec raison, avertissements de lecture) puis « Importer » (une version du catalogue, réversible).
/// La logique est dans <see cref="MainViewModel"/> / <c>CatalogImportService</c> ; changer la règle replanifie sans relire le fichier.
/// </summary>
public sealed class CatalogImportWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly TextBox _path = new() { Width = 460 }, _etim = new() { Width = 460 };
    private readonly ComboBox _mode = new() { Width = 300 };
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = true };
    private readonly TextBlock _summary = new() { Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _warnings = new() { Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.DarkOrange };
    private readonly Button _apply = new() { Content = Text.Get("p22.apply"), IsEnabled = false, MinWidth = 90, Margin = new Thickness(4) };
    private BmecatPreview? _preview;

    public CatalogImportWindow(MainViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("p22.win.title");
        Width = 1050; Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        foreach (var m in new[] { Text.Get("p22.mode.add"), Text.Get("p22.mode.update"), Text.Get("p22.mode.replace") }) _mode.Items.Add(m);
        _mode.SelectedIndex = 1;
        _mode.SelectionChanged += (_, _) => Replan();

        var browse = new Button { Content = Text.Get("p22.browse"), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        browse.Click += (_, _) =>
        {
            if (_vm.Ui.PickOpenFile(Text.Get("p22.pick.filter"), Text.Get("p22.pick.title")) is { } f) { _path.Text = f; }
        };
        var browseEtim = new Button { Content = Text.Get("p22.browse"), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        browseEtim.Click += (_, _) =>
        {
            if (_vm.Ui.PickOpenFile(Text.Get("p22.pick.etim.filter"), Text.Get("p22.pick.etim.title")) is { } f) _etim.Text = f;
        };
        var analyse = new Button { Content = Text.Get("p22.analyse"), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        analyse.Click += (_, _) => Analyse();
        _apply.Click += (_, _) => Apply();
        var close = new Button { Content = Text.Get("p22.close"), IsCancel = true, MinWidth = 90, Margin = new Thickness(4) };
        close.Click += (_, _) => Close();

        StackPanel Line(string label, params FrameworkElement[] items)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
            p.Children.Add(new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center });
            // le champ de la ligne porte le libellé de la ligne comme nom accessible (les boutons ont leur texte)
            if (items.FirstOrDefault() is { } field and not Button) System.Windows.Automation.AutomationProperties.SetName(field, label.TrimEnd(' ', ':'));
            foreach (var i in items) p.Children.Add(i);
            return p;
        }
        _etim.Text = _vm.DefaultEtimMappingPath;
        var head = new StackPanel
        {
            Children =
            {
                Line(Text.Get("p22.file"), _path, browse),
                Line(Text.Get("p22.etim"), _etim, browseEtim),
                Line(Text.Get("p22.mode"), _mode, analyse),
                new TextBlock { Text = Text.Get("p22.replace.warning"), Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap, FontStyle = FontStyles.Italic },
                new TextBlock { Text = Text.Get("p22.note"), Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap },
                _summary, _warnings,
            },
        };
        foreach (var (h, p, w) in new[] { (Text.Get("p22.col.ref"), nameof(CatalogImportRow.Reference), 220.0), (Text.Get("p22.col.result"), nameof(CatalogImportRow.Result), 110.0) })
            _grid.Columns.Add(new DataGridTextColumn { Header = h, Binding = new Binding(p), Width = w });
        _grid.Columns.Add(new DataGridTextColumn { Header = Text.Get("p22.col.reason"), Binding = new Binding(nameof(CatalogImportRow.Reason)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });

        System.Windows.Automation.AutomationProperties.SetName(_grid, Text.Get("p22.win.title"));
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { _apply, close } };
        var root = new DockPanel { Margin = new Thickness(6) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(bar);
        root.Children.Add(_grid);
        Content = root;
    }

    private CatalogMergeMode Mode => _mode.SelectedIndex switch { 0 => CatalogMergeMode.AddOnly, 2 => CatalogMergeMode.Replace, _ => CatalogMergeMode.Update };

    private void Analyse()
    {
        _preview = null;
        _apply.IsEnabled = false;
        _grid.ItemsSource = null;
        _warnings.Text = "";
        if (string.IsNullOrWhiteSpace(_path.Text)) return;
        try
        {
            _preview = _vm.PreviewBmecat(_path.Text.Trim(), string.IsNullOrWhiteSpace(_etim.Text) ? null : _etim.Text.Trim(), Mode);
            ShowPlan();
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            _summary.Text = Text.Format("p22.error", ex.Message);
        }
    }

    private void Replan()
    {
        if (_preview == null) return;
        _preview = _preview with { Import = _vm.CatalogImportSvc.Replan(_preview.Import, Mode) };
        ShowPlan();
    }

    private void ShowPlan()
    {
        var pv = _preview!;
        _summary.Text = MainViewModel.BmecatSummary(pv);
        _warnings.Text = pv.Import.Warnings.Count == 0 ? "" : Text.Get("p22.warn.head") + Environment.NewLine + string.Join(Environment.NewLine, pv.Import.Warnings.Take(12));
        _grid.ItemsSource = pv.Import.Plan.Lines.Select(l => new CatalogImportRow(l.Reference, MainViewModel.OutcomeText(l.Outcome), l.Reason)).ToList();
        _apply.IsEnabled = pv.Import.CanApply;
    }

    private void Apply()
    {
        if (_preview == null) return;
        try
        {
            _vm.ApplyBmecat(_preview);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException)
        {
            _vm.Ui.Warn(Text.Format("p22.error", ex.Message));
        }
        Analyse();
    }
}
