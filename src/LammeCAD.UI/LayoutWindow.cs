using LammeCAD.Application.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// « Implantation d'armoire » : armoires, liste « À placer » (double-clic = placer sur la vue du folio actif), liste d'implantation,
/// anomalies et exports. Le bandeau d'avertissement est permanent : contrôles géométriques sur seuils saisis, ni IEC 61439 ni distance
/// d'isolement. La logique est dans <see cref="LayoutPanelViewModel"/> et les commandes du registre.
/// </summary>
public sealed class LayoutWindow : Window
{
    public LayoutWindow(MainViewModel vm)
    {
        var p = vm.LayoutPanel;
        Title = Text.Get("layoutwindow.020");
        Width = 1250; Height = 780;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var banner = new Border { Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xCD)), BorderBrush = Brushes.Goldenrod, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(8, 4, 8, 4) };
        banner.Child = new TextBlock { Text = p.Disclaimer, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black };

        var tools = new WrapPanel { Margin = new Thickness(4) };
        foreach (var (id, text) in new[]
        {
            ("layout.panel.place", Text.Get("layoutwindow.019")), ("layout.panel.edit", Text.Get("layoutwindow.018")), ("layout.view.place", Text.Get("layoutwindow.017")), ("layout.panel.delete", Text.Get("layoutwindow.016")),
            ("layout.component.place", Text.Get("layoutwindow.015")), ("layout.rail.add", Text.Get("layoutwindow.014")), ("layout.duct.add", Text.Get("layoutwindow.013")), ("layout.accessory.add", Text.Get("layoutwindow.012")),
            ("layout.item.rotate", Text.Get("layoutwindow.011")), ("layout.item.mount", Text.Get("layoutwindow.010")), ("layout.item.delete", Text.Get("layoutwindow.009")), ("layout.dimension.add", Text.Get("layoutwindow.008")),
            ("layout.grid.toggle", Text.Get("layoutwindow.007")), ("layout.check", Text.Get("layoutwindow.006")), ("layout.export", Text.Get("dialogs.014")),
            ("layout.generate", Text.Get("lgen.btn.generate")), ("layout.dimension.auto", Text.Get("lgen.btn.dims")), ("layout.bom.sync", Text.Get("lp.btn.sync")), ("layout.auto.arrange", Text.Get("lp.btn.arrange")), ("layout.component.autoplace", Text.Get("lp.btn.autoplace")),
            ("layout.zone.create", Text.Get("lp.btn.zone")), ("layout.orphans.remove", Text.Get("lp.btn.orphans")),
            ("layout.zone.assign", Text.Get("lp25.btn.zoneassign")), ("layout.item.sheet", Text.Get("lp25.btn.sheet")),
            ("layout.duct.attach", Text.Get("lp25.btn.attach")), ("layout.ductfill.settings", Text.Get("lp25.btn.fill")),
            ("layout.plate.size", Text.Get("lp26.btn.plate")), ("layout.door.size", Text.Get("cab.btn.door")), ("layout.door.position", Text.Get("cab.btn.doorpos")), ("layout.sheet.link", Text.Get("lp26.btn.link")),
            ("layout.view.side", Text.Get("lp26.btn.side")), ("layout.view.drilling", Text.Get("lp26.btn.drill")), ("layout.drilling.export", Text.Get("lp26.btn.drillexport")),
            ("layout.thermal", Text.Get("lp26.btn.thermal")), ("layout.thermal.settings", Text.Get("lp26.btn.thermalsettings")), ("layout.thermal.export", Text.Get("lp26.btn.thermalexport")),
        })
            tools.Children.Add(new Button { Content = text, Command = vm.Cmd[id], Margin = new Thickness(2), Padding = new Thickness(8, 2, 8, 2) });

        var status = new TextBlock { Margin = new Thickness(6, 2, 6, 2), TextWrapping = TextWrapping.Wrap };
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(LayoutPanelViewModel.Status)));

        var enclosures = new ListBox { ItemsSource = p.Enclosures, DisplayMemberPath = nameof(EnclosureRow.Text), MinHeight = 90 };
        enclosures.SelectionChanged += (_, _) =>
        {
            p.SelectedEnclosure = (enclosures.SelectedItem as EnclosureRow)?.Id;
            p.Refresh();
        };

        var toPlace = new ListBox { ItemsSource = p.ToPlace, DisplayMemberPath = nameof(PlaceRow.Text) };
        toPlace.SelectionChanged += (_, _) => p.SelectedPlaceable = toPlace.SelectedItem as PlaceRow;
        toPlace.MouseDoubleClick += (_, _) =>
        {
            if (toPlace.SelectedItem is PlaceRow row && vm.Registry.CanExecute("layout.component.place", row.Item)) vm.Registry.Execute("layout.component.place", row.Item);
        };
        System.Windows.Automation.AutomationProperties.SetName(enclosures, Text.Get("layoutwindow.004"));
        System.Windows.Automation.AutomationProperties.SetName(toPlace, Text.Get("layoutwindow.005"));
        var left = new DockPanel { Width = 330 };
        var toPlaceTitle = new TextBlock { Text = Text.Get("layoutwindow.005"), Margin = new Thickness(4), FontWeight = FontWeights.SemiBold };
        var enclosuresTitle = new TextBlock { Text = Text.Get("layoutwindow.004"), Margin = new Thickness(4), FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(enclosuresTitle, Dock.Top);
        DockPanel.SetDock(enclosures, Dock.Top);
        DockPanel.SetDock(toPlaceTitle, Dock.Top);
        left.Children.Add(enclosuresTitle);
        left.Children.Add(enclosures);
        left.Children.Add(toPlaceTitle);
        left.Children.Add(toPlace);

        var grid = NumericColumns.Track(new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.Rows, SelectionMode = DataGridSelectionMode.Single });
        for (int i = 0; i < p.Columns.Count; i++)
            grid.Columns.Add(new DataGridTextColumn { Header = p.Columns[i], Binding = new Binding($"Cells[{i}]") });

        var issues = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.Issues, Height = 170 };
        issues.Columns.Add(new DataGridTextColumn { Header = Text.Get("layoutwindow.003"), Binding = new Binding(nameof(LayoutIssueRow.KindText)), Width = 260 });
        issues.Columns.Add(new DataGridTextColumn { Header = Text.Get("layoutwindow.002"), Binding = new Binding(nameof(LayoutIssueRow.Subject)), Width = 200 });
        issues.Columns.Add(new DataGridTextColumn { Header = Text.Get("layoutwindow.001"), Binding = new Binding(nameof(LayoutIssueRow.Detail)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        System.Windows.Automation.AutomationProperties.SetName(grid, Text.Get("layoutwindow.020"));
        System.Windows.Automation.AutomationProperties.SetName(issues, Text.Get("layoutwindow.003"));
        issues.MouseDoubleClick += (_, _) =>
        {
            if (issues.SelectedItem is LayoutIssueRow row)
                vm.NavigateTo(row.Target);
        };

        var head = new StackPanel { Children = { banner, tools, status } };
        var root = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(issues, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(head);
        root.Children.Add(issues);
        root.Children.Add(left);
        root.Children.Add(grid);
        Content = root;

        Loaded += (_, _) => { vm.LayoutPanelActive = true; p.Refresh(); };
        Closed += (_, _) => vm.LayoutPanelActive = false;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F5) p.Refresh(); };
    }
}
