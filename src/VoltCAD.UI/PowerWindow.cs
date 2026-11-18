using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

/// <summary>
/// « Tableaux et circuits » : bilan par tableau, grille de circuits, anomalies, calcul du circuit sélectionné.
/// Le bandeau d'avertissement est permanent. La logique est dans <see cref="PowerPanelViewModel"/> et les commandes du registre.
/// </summary>
public sealed class PowerWindow : Window
{
    public PowerWindow(MainViewModel vm)
    {
        var p = vm.Power;
        Title = "Tableaux et circuits";
        Width = 1250; Height = 780;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var banner = new Border { Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xCD)), BorderBrush = Brushes.Goldenrod, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(8, 4, 8, 4) };
        banner.Child = new TextBlock { Text = p.Disclaimer + " " + p.IndicativeNote, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black };

        var tools = new WrapPanel { Margin = new Thickness(4) };
        foreach (var (id, text) in new[]
        {
            ("power.board.new", "Nouveau tableau"), ("power.board.edit", "Modifier le tableau"), ("power.board.delete", "Supprimer le tableau"),
            ("power.circuit.new", "Nouveau circuit"), ("power.circuit.edit", "Modifier le circuit"), ("power.circuit.delete", "Supprimer le circuit"),
            ("power.balance", "Équilibrer les phases…"), ("power.network.settings", "Données de réseau…"), ("power.calc", "Calculer"),
            ("sld.generate", "Générer l'unifilaire"), ("power.export", "Exporter…"),
        })
            tools.Children.Add(new Button { Content = text, Command = vm.Cmd[id], Margin = new Thickness(2), Padding = new Thickness(8, 2, 8, 2) });

        var status = new TextBlock { Margin = new Thickness(6, 2, 6, 2) };
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(PowerPanelViewModel.Status)));

        var boards = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.Boards, MinHeight = 90, SelectionMode = DataGridSelectionMode.Single };
        foreach (var (h, path) in new[]
        {
            ("Tableau", nameof(BoardBalanceRow.Tag)), ("Pinst", nameof(BoardBalanceRow.Installed)), ("Pu", nameof(BoardBalanceRow.Used)), ("P demandée", nameof(BoardBalanceRow.Demand)),
            ("S", nameof(BoardBalanceRow.Apparent)), ("Ib", nameof(BoardBalanceRow.Current)), ("Courants par phase", nameof(BoardBalanceRow.Phases)),
            ("Déséquilibre", nameof(BoardBalanceRow.Imbalance)), ("Remarque", nameof(BoardBalanceRow.Note)),
        })
            boards.Columns.Add(new DataGridTextColumn { Header = h, Binding = new Binding(path) });
        boards.SelectionChanged += (_, _) => p.SelectedBoard = (boards.SelectedItem as BoardBalanceRow)?.Board;

        var circuits = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.Circuits, SelectionMode = DataGridSelectionMode.Single };
        for (int i = 0; i < p.Columns.Count; i++)
            circuits.Columns.Add(new DataGridTextColumn { Header = p.Columns[i], Binding = new Binding($"Cells[{i}]") });
        circuits.SelectionChanged += (_, _) => p.SelectedCircuit = (circuits.SelectedItem as GridRow)?.Circuit;

        var issues = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.Issues };
        issues.Columns.Add(new DataGridTextColumn { Header = "Type", Binding = new Binding(nameof(PowerIssueRow.KindText)), Width = 260 });
        issues.Columns.Add(new DataGridTextColumn { Header = "Sujet", Binding = new Binding(nameof(PowerIssueRow.Subject)), Width = 160 });
        issues.Columns.Add(new DataGridTextColumn { Header = "Détail", Binding = new Binding(nameof(PowerIssueRow.Detail)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        var provisionalStyle = new Style(typeof(DataGridRow));
        var trigger = new DataTrigger { Binding = new Binding(nameof(PowerIssueRow.IsProvisional)), Value = true };
        trigger.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0x99))));
        trigger.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Bold));
        provisionalStyle.Triggers.Add(trigger);
        issues.RowStyle = provisionalStyle;

        var lines = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.CalcLines };
        lines.Columns.Add(new DataGridTextColumn { Header = "Calcul", Binding = new Binding(nameof(CalcLineRow.Name)), Width = 230 });
        lines.Columns.Add(new DataGridTextColumn { Header = "Verdict (indicatif)", Binding = new Binding(nameof(CalcLineRow.Verdict)), Width = 170 });
        lines.Columns.Add(new DataGridTextColumn { Header = "Valeur", Binding = new Binding(nameof(CalcLineRow.Value)), Width = 300 });
        lines.Columns.Add(new DataGridTextColumn
        {
            Header = "Raisons", Binding = new Binding(nameof(CalcLineRow.Reasons)), Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap) } },
        });

        var defaultStyle = new Style(typeof(TextBlock));
        var defaultTrigger = new DataTrigger { Binding = new Binding(nameof(AssumptionRow.IsDefault)), Value = true };
        defaultTrigger.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
        defaultTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.DarkOrange));
        defaultStyle.Triggers.Add(defaultTrigger);
        var cell = new FrameworkElementFactory(typeof(TextBlock));
        cell.SetBinding(TextBlock.TextProperty, new Binding(nameof(AssumptionRow.Text)));
        cell.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        cell.SetValue(FrameworkElement.StyleProperty, defaultStyle);
        var assumptions = new ListBox { ItemsSource = p.Assumptions, MinHeight = 80, MaxHeight = 120, ItemTemplate = new DataTemplate(typeof(AssumptionRow)) { VisualTree = cell } };
        var hint = new TextBlock { Text = "Hypothèses (en gras orange : valeur prise par défaut, à confirmer)", Margin = new Thickness(4) };
        var calcPanel = new DockPanel();
        DockPanel.SetDock(hint, Dock.Bottom);
        DockPanel.SetDock(assumptions, Dock.Bottom);
        calcPanel.Children.Add(hint);
        calcPanel.Children.Add(assumptions);
        calcPanel.Children.Add(lines);

        var tabs = new TabControl { Height = 280 };
        tabs.Items.Add(new TabItem { Header = "Anomalies de puissance", Content = issues });
        tabs.Items.Add(new TabItem { Header = "Calcul du circuit sélectionné", Content = calcPanel });

        var head = new StackPanel { Children = { banner, tools, status } };
        var split = new Grid();
        split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(130) });
        split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(circuits, 1);
        split.Children.Add(boards);
        split.Children.Add(circuits);
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(tabs, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(tabs);
        root.Children.Add(split);
        Content = root;
        Loaded += (_, _) => p.Refresh();
    }
}
