using LammeCAD.Application.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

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
        Title = Text.Get("revisionwindow.020");
        Width = 980; Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        DataContext = vm.RevisionPanel;

        _list.ItemsSource = vm.RevisionPanel.Rows;
        GridKit.Columns(_list, (Text.Get("pluginwindow.012"), nameof(RevisionRow.Name)), (Text.Get("revisionwindow.019"), nameof(RevisionRow.CreatedText)), (Text.Get("revisionwindow.018"), nameof(RevisionRow.CountText)),
            (Text.Get("revisionwindow.017"), nameof(RevisionRow.Note)), (Text.Get("pluginwindow.009"), nameof(RevisionRow.StateText)));
        _list.MinHeight = 110; _list.MaxHeight = 220;   // vide, la liste garderait sinon la seule hauteur de son en-tête
        System.Windows.Automation.AutomationProperties.SetName(_list, Text.Get("revisionwindow.020"));
        _list.SelectionChanged += (_, _) => vm.RevisionPanel.SelectedId = (_list.SelectedItem as RevisionRow)?.Id;

        var bar = new WrapPanel
        {
            Children =
            {
                GridKit.Btn(Text.Get("revisionwindow.016"), () => vm.Registry.Execute("project.revision.create")),
                GridKit.Btn(Text.Get("revisionwindow.015"), () => { if (Selected().FirstOrDefault() is { } r) vm.RenameRevision(r.Id); }),
                GridKit.Btn(Text.Get("revisionwindow.014"), Compare),
                GridKit.Btn(Text.Get("revisionwindow.013"), () => { if (Selected().FirstOrDefault() is { } r) vm.Registry.Execute("project.revision.restore", new RevisionArgs(r.Id)); }),
                GridKit.Btn(Text.Get("revisionwindow.012"), () => { if (Selected().FirstOrDefault() is { } r) vm.Registry.Execute("project.revision.delete", new RevisionArgs(r.Id)); }),
            },
        };
        var note = new TextBlock
        {
            Text = Text.Get("revisionwindow.011") +
                   Text.Get("revisionwindow.010"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 6, 2),
        };

        var filter = GridKit.Field(nameof(RevisionsViewModel.FilterText), 260);
        var hide = new CheckBox { Content = Text.Get("revisionwindow.009"), Margin = new Thickness(8, 4, 0, 0), IsChecked = true };
        hide.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(RevisionsViewModel.HideGenerated)) { Mode = BindingMode.TwoWay });
        System.Windows.Automation.AutomationProperties.SetName(filter, Text.Get("revisionwindow.008").TrimEnd(' ', ':'));
        var filterBar = new WrapPanel { Children = { new TextBlock { Text = Text.Get("revisionwindow.008"), Margin = new Thickness(6, 5, 2, 0) }, filter, hide } };

        _diff.ItemsSource = vm.RevisionPanel.DiffRows;
        GridKit.Columns(_diff, (Text.Get("revisionwindow.007"), nameof(EntityDiffRow.KindText)), (Text.Get("powerwindow.008"), nameof(EntityDiffRow.TypeText)), (Text.Get("reportwindows.023"), nameof(EntityDiffRow.Designation)),
            (Text.Get("revisionwindow.006"), nameof(EntityDiffRow.FolioText)), (Text.Get("revisionwindow.005"), nameof(EntityDiffRow.PropertiesText)));
        _diff.ToolTip = Text.Get("revisionwindow.004");
        System.Windows.Automation.AutomationProperties.SetName(_diff, Text.Get("revisionwindow.014"));
        _diff.MouseDoubleClick += (_, _) =>
        {
            if (_diff.SelectedItem is EntityDiffRow row && !vm.RevisionPanel.NavigateTo(row)) vm.Ui.Warn(Text.Get("revisionwindow.003"));
        };

        var top = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(note, Dock.Bottom);
        top.Children.Add(bar); top.Children.Add(note); top.Children.Add(_list);
        var summary = GridKit.Bound(nameof(RevisionsViewModel.DiffSummary));
        var bottom = new DockPanel();
        DockPanel.SetDock(filterBar, Dock.Top); DockPanel.SetDock(summary, Dock.Top);
        bottom.Children.Add(filterBar); bottom.Children.Add(summary); bottom.Children.Add(_diff);

        var grid = new Grid { Margin = new Thickness(8) };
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
        if (sel.Count == 0) { _vm.Ui.Info(Text.Get("revisionwindow.002")); return; }
        if (sel.Count > 2) { _vm.Ui.Info(Text.Get("revisionwindow.001")); return; }
        _vm.Registry.Execute("project.revision.compare", new RevisionArgs(sel[0].Id, sel.Count == 2 ? sel[1].Id : null));
    }
}
