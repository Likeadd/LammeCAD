using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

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
        Title = "Implantation d'armoire";
        Width = 1250; Height = 780;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var banner = new Border { Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xCD)), BorderBrush = Brushes.Goldenrod, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(8, 4, 8, 4) };
        banner.Child = new TextBlock { Text = p.Disclaimer, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black };

        var tools = new WrapPanel { Margin = new Thickness(4) };
        foreach (var (id, text) in new[]
        {
            ("layout.panel.place", "Placer une armoire…"), ("layout.panel.edit", "Modifier l'armoire…"), ("layout.view.place", "Afficher l'armoire…"), ("layout.panel.delete", "Supprimer l'armoire"),
            ("layout.component.place", "Placer l'objet choisi"), ("layout.rail.add", "Rail DIN…"), ("layout.duct.add", "Goulotte…"), ("layout.accessory.add", "Accessoire…"),
            ("layout.item.rotate", "Pivoter"), ("layout.item.mount", "Poser sur un rail"), ("layout.item.delete", "Supprimer l'élément"), ("layout.dimension.add", "Cote…"),
            ("layout.grid.toggle", "Grille de face"), ("layout.check", "Contrôler"), ("layout.export", "Exporter…"),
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
        var left = new DockPanel { Width = 330 };
        var toPlaceTitle = new TextBlock { Text = "À placer (double-clic = placer sur la vue)", Margin = new Thickness(4), FontWeight = FontWeights.SemiBold };
        var enclosuresTitle = new TextBlock { Text = "Armoires", Margin = new Thickness(4), FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(enclosuresTitle, Dock.Top);
        DockPanel.SetDock(enclosures, Dock.Top);
        DockPanel.SetDock(toPlaceTitle, Dock.Top);
        left.Children.Add(enclosuresTitle);
        left.Children.Add(enclosures);
        left.Children.Add(toPlaceTitle);
        left.Children.Add(toPlace);

        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.Rows, SelectionMode = DataGridSelectionMode.Single };
        for (int i = 0; i < p.Columns.Count; i++)
            grid.Columns.Add(new DataGridTextColumn { Header = p.Columns[i], Binding = new Binding($"Cells[{i}]") });

        var issues = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.Issues, Height = 170 };
        issues.Columns.Add(new DataGridTextColumn { Header = "Anomalie (indicative)", Binding = new Binding(nameof(LayoutIssueRow.KindText)), Width = 260 });
        issues.Columns.Add(new DataGridTextColumn { Header = "Sujet", Binding = new Binding(nameof(LayoutIssueRow.Subject)), Width = 200 });
        issues.Columns.Add(new DataGridTextColumn { Header = "Détail", Binding = new Binding(nameof(LayoutIssueRow.Detail)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        issues.MouseDoubleClick += (_, _) =>
        {
            if (issues.SelectedItem is LayoutIssueRow row)
                vm.NavigateTo(row.Target);
        };

        var head = new StackPanel { Children = { banner, tools, status } };
        var root = new DockPanel();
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
