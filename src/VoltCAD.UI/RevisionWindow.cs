using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

/// <summary>
/// Révisions : liste, création, renommage, suppression (non annulable), comparaison (une révision : contre l'état courant ; deux révisions :
/// la plus ancienne contre la plus récente) et restauration avec aperçu. Logique dans <see cref="RevisionsViewModel"/> et les commandes <c>project.revision.*</c>.
/// </summary>
public sealed class RevisionWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly DataGrid _list = GridKit.Grid();
    private readonly DataGrid _diff = GridKit.Grid();

    public RevisionWindow(MainViewModel vm)
    {
        _vm = vm;
        Title = "Révisions du projet";
        Width = 980; Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        DataContext = vm.RevisionPanel;

        _list.ItemsSource = vm.RevisionPanel.Rows;
        GridKit.Columns(_list, ("Nom", nameof(RevisionRow.Name)), ("Créée le", nameof(RevisionRow.CreatedText)), ("Entités", nameof(RevisionRow.CountText)),
            ("Note", nameof(RevisionRow.Note)), ("État", nameof(RevisionRow.StateText)));
        _list.MaxHeight = 220;
        _list.SelectionChanged += (_, _) => vm.RevisionPanel.SelectedId = (_list.SelectedItem as RevisionRow)?.Id;

        var bar = new WrapPanel
        {
            Children =
            {
                GridKit.Btn("Créer…", () => vm.Registry.Execute("project.revision.create")),
                GridKit.Btn("Renommer…", () => { if (Selected().FirstOrDefault() is { } r) vm.RenameRevision(r.Id); }),
                GridKit.Btn("Comparer", Compare),
                GridKit.Btn("Restaurer…", () => { if (Selected().FirstOrDefault() is { } r) vm.Registry.Execute("project.revision.restore", new RevisionArgs(r.Id)); }),
                GridKit.Btn("Supprimer…", () => { if (Selected().FirstOrDefault() is { } r) vm.Registry.Execute("project.revision.delete", new RevisionArgs(r.Id)); }),
            },
        };
        var note = new TextBlock
        {
            Text = "Une révision est un instantané du projet : elle n'est pas annulable (créer, renommer, supprimer) ; sa restauration s'annule en une étape. " +
                   "Les révisions sont enregistrées avec le projet.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 6, 2),
        };

        var filter = GridKit.Field(nameof(RevisionsViewModel.FilterText), 260);
        var hide = new CheckBox { Content = "Masquer le contenu généré", Margin = new Thickness(8, 4, 0, 0), IsChecked = true };
        hide.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(RevisionsViewModel.HideGenerated)) { Mode = BindingMode.TwoWay });
        var filterBar = new WrapPanel { Children = { new TextBlock { Text = "Filtre :", Margin = new Thickness(6, 5, 2, 0) }, filter, hide } };

        _diff.ItemsSource = vm.RevisionPanel.DiffRows;
        GridKit.Columns(_diff, ("Différence", nameof(EntityDiffRow.KindText)), ("Type", nameof(EntityDiffRow.TypeText)), ("Désignation", nameof(EntityDiffRow.Designation)),
            ("Folio", nameof(EntityDiffRow.FolioText)), ("Propriétés modifiées", nameof(EntityDiffRow.PropertiesText)));
        _diff.ToolTip = "Double-clic : aller à l'entité courante";
        _diff.MouseDoubleClick += (_, _) =>
        {
            if (_diff.SelectedItem is EntityDiffRow row && !vm.RevisionPanel.NavigateTo(row)) vm.Ui.Warn("Cette entité n'existe plus dans l'état courant.");
        };

        var top = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(note, Dock.Bottom);
        top.Children.Add(bar); top.Children.Add(note); top.Children.Add(_list);
        var summary = GridKit.Bound(nameof(RevisionsViewModel.DiffSummary));
        var bottom = new DockPanel();
        DockPanel.SetDock(filterBar, Dock.Top); DockPanel.SetDock(summary, Dock.Top);
        bottom.Children.Add(filterBar); bottom.Children.Add(summary); bottom.Children.Add(_diff);

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(bottom, 1);
        grid.Children.Add(top); grid.Children.Add(bottom);
        Content = grid;
    }

    private IEnumerable<RevisionRow> Selected() => _list.SelectedItems.OfType<RevisionRow>();

    private void Compare()
    {
        var sel = Selected().OrderBy(r => r.Info.CreatedUtc).ToList();
        if (sel.Count == 0) { _vm.Ui.Info("Sélectionnez une révision (comparée à l'état courant) ou deux révisions."); return; }
        if (sel.Count > 2) { _vm.Ui.Info("Sélectionnez au plus deux révisions."); return; }
        _vm.Registry.Execute("project.revision.compare", new RevisionArgs(sel[0].Id, sel.Count == 2 ? sel[1].Id : null));
    }
}
