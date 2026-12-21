using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Articles;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Ligne de la liste des versions du catalogue.</summary>
public sealed record CatalogVersionRow(long Id, string Date, string Kind, string Label, string Source, string Profile, int Added, int Changed, int Obsoleted, int Removed);

/// <summary>Ligne du détail d'une version : article et nature du changement.</summary>
public sealed record CatalogChangeRow(string Key, string Change, string Detail);

/// <summary>
/// Versions du catalogue (liste, détail des changements d'une version, retour à une version). Le retour passe par la commande
/// <c>catalog.rollback</c> (aperçu et confirmation) : « non annulable par Ctrl+Z, réversible par une nouvelle version ».
/// </summary>
public sealed class CatalogVersionsWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly DataGrid _versions = new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single };
    private readonly DataGrid _changes = new() { AutoGenerateColumns = false, IsReadOnly = true };
    private readonly TextBlock _status = new() { Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap };
    private readonly Button _rollback = new() { Content = Text.Get("p15.l5b.btn.rollback"), MinWidth = 90, Margin = new Thickness(4), IsEnabled = false };

    public CatalogVersionsWindow(MainViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("cmd.catalog.versions");
        Width = 1100; Height = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        foreach (var (h, p, w) in new[]
        {
            (Text.Get("p15.l5b.col.version"), nameof(CatalogVersionRow.Id), 50.0), (Text.Get("p15.l5b.col.date"), nameof(CatalogVersionRow.Date), 130.0),
            (Text.Get("p15.l5b.col.kind"), nameof(CatalogVersionRow.Kind), 110.0), (Text.Get("p15.l5b.col.label"), nameof(CatalogVersionRow.Label), 320.0),
            (Text.Get("p15.l5b.col.source"), nameof(CatalogVersionRow.Source), 150.0), (Text.Get("p15.l5b.col.profile"), nameof(CatalogVersionRow.Profile), 110.0),
            (Text.Get("p15.l5b.col.added"), nameof(CatalogVersionRow.Added), 70.0), (Text.Get("p15.l5b.col.changed"), nameof(CatalogVersionRow.Changed), 70.0),
            (Text.Get("p15.l5b.col.obsoleted"), nameof(CatalogVersionRow.Obsoleted), 70.0), (Text.Get("p15.l5b.col.removed"), nameof(CatalogVersionRow.Removed), 70.0),
        })
            // libellé en largeur restante : toutes les colonnes tiennent dans la fenêtre (la dernière était coupée)
            _versions.Columns.Add(new DataGridTextColumn { Header = h, Binding = new Binding(p), Width = p == nameof(CatalogVersionRow.Label) ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(w), MinWidth = Math.Min(w, 160) });
        _changes.Columns.Add(new DataGridTextColumn { Header = Text.Get("p15.l5b.col.key"), Binding = new Binding(nameof(CatalogChangeRow.Key)), Width = 200 });
        _changes.Columns.Add(new DataGridTextColumn { Header = Text.Get("p15.l5b.col.change"), Binding = new Binding(nameof(CatalogChangeRow.Change)), Width = 110 });
        _changes.Columns.Add(new DataGridTextColumn { Header = Text.Get("p15.l5b.col.detail"), Binding = new Binding(nameof(CatalogChangeRow.Detail)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });

        System.Windows.Automation.AutomationProperties.SetName(_versions, Text.Get("cmd.catalog.versions"));
        System.Windows.Automation.AutomationProperties.SetName(_changes, Text.Get("p15.l5b.col.change"));
        _versions.SelectionChanged += (_, _) => ShowChanges();
        _rollback.Click += (_, _) =>
        {
            if (_versions.SelectedItem is CatalogVersionRow r) { _vm.Registry.Execute("catalog.rollback", r.Id); Reload(); }
        };
        var close = new Button { Content = Text.Get("importwindow.012"), IsCancel = true, MinWidth = 90, Margin = new Thickness(4) };
        close.Click += (_, _) => Close();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { _rollback, close } };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_versions, 0);
        var split = new GridSplitter { Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(split, 1); Grid.SetRow(_changes, 2);
        grid.Children.Add(_versions); grid.Children.Add(split); grid.Children.Add(_changes);

        var root = new DockPanel { Margin = new Thickness(6) };
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(_status, Dock.Top);
        root.Children.Add(_status); root.Children.Add(bar); root.Children.Add(grid);
        Content = root;
        Reload();
    }

    private void Reload()
    {
        try
        {
            var rows = _vm.CatalogVersionSvc.Versions().Reverse()
                .Select(v => new CatalogVersionRow(v.Id, v.CreatedUtc.ToLocalTime().ToString("g"), MainViewModel.KindText(v.Kind), v.Label, v.Source, v.Profile, v.Added, v.Changed, v.Obsoleted, v.Removed)).ToList();
            _versions.ItemsSource = rows;
            _changes.ItemsSource = null;
            _rollback.IsEnabled = _vm.CatalogVersionSvc.HistoryUsable && rows.Count > 0;
            _status.Text = _vm.CatalogVersionSvc.HistoryUsable ? Text.Format("p15.l5b.versions.count", rows.Count) : Text.Get("p15.l5b.history.unusable");
        }
        catch (InvalidOperationException ex) { _status.Text = ex.Message; _versions.ItemsSource = null; _rollback.IsEnabled = false; }
    }

    private void ShowChanges()
    {
        if (_versions.SelectedItem is not CatalogVersionRow r) { _changes.ItemsSource = null; return; }
        try
        {
            _changes.ItemsSource = _vm.CatalogVersionSvc.Changes(r.Id).Take(5000).Select(c => new CatalogChangeRow(
                (c.After ?? c.Before)!.Reference,
                Text.Get(c.Before == null ? "p15.l5b.change.added" : c.After == null ? "p15.l5b.change.removed" : "p15.l5b.change.modified"),
                Describe(c.Before, c.After))).ToList();
        }
        catch (InvalidOperationException ex) { _status.Text = ex.Message; _changes.ItemsSource = null; }
    }

    /// <summary>Champs modifiés d'un article (valeur avant → après), texte court.</summary>
    private static string Describe(Article? before, Article? after)
    {
        if (before == null || after == null) return (after ?? before)!.Designation;
        var l = new List<string>();
        void D(string n, object? a, object? b) { if (!Equals(a, b)) l.Add($"{n}: « {a} » → « {b} »"); }
        D("Fabricant", before.Manufacturer, after.Manufacturer); D("Famille", before.Family, after.Family); D("Désignation", before.Designation, after.Designation);
        D("Fournisseur", before.Supplier, after.Supplier); D("Réf. fournisseur", before.SupplierReference, after.SupplierReference);
        D("Prix", before.Price, after.Price); D("Obsolète", before.Obsolete, after.Obsolete); D("Remplacement", before.Replacement, after.Replacement);
        return l.Count > 0 ? string.Join(" ; ", l) : Text.Get("p15.l5b.change.other");
    }
}

/// <summary>Doublons probables du catalogue (lecture seule : aucune fusion, aucune écriture).</summary>
public sealed class CatalogDuplicatesWindow : Window
{
    public CatalogDuplicatesWindow(IReadOnlyList<DuplicateGroup> groups)
    {
        Title = Text.Get("cmd.catalog.duplicates");
        Width = 800; Height = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true };
        System.Windows.Automation.AutomationProperties.SetName(grid, Text.Get("cmd.catalog.duplicates"));
        grid.Columns.Add(new DataGridTextColumn { Header = Text.Get("p15.l5b.col.reason"), Binding = new Binding("Reason"), Width = 220 });
        grid.Columns.Add(new DataGridTextColumn { Header = Text.Get("p15.l5b.col.signature"), Binding = new Binding("Signature"), Width = 160 });
        grid.Columns.Add(new DataGridTextColumn { Header = Text.Get("p15.l5b.col.keys"), Binding = new Binding("Keys"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.ItemsSource = groups.Select(g => new
        {
            Reason = Text.Get(g.Reason == DuplicateReason.CompactReference ? "p15.l5b.reason.compact" : "p15.l5b.reason.supplier"),
            g.Signature,
            Keys = string.Join(", ", g.Keys),
        }).ToList();
        var close = new Button { Content = Text.Get("importwindow.012"), IsCancel = true, MinWidth = 90, Margin = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        var root = new DockPanel { Margin = new Thickness(6) };
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close); root.Children.Add(grid);
        Content = root;
    }
}
