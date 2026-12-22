using LammeCAD.Application.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// « Tableaux et circuits » : bilan par tableau, grille de circuits, anomalies, calcul du circuit sélectionné.
/// Le bandeau d'avertissement est permanent. La logique est dans <see cref="PowerPanelViewModel"/> et les commandes du registre.
/// </summary>
public sealed class PowerWindow : Window
{
    public PowerWindow(MainViewModel vm)
    {
        var p = vm.Power;
        Title = Text.Get("powerwindow.025");
        Width = 1250; Height = 780;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var banner = new Border { Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xCD)), BorderBrush = Brushes.Goldenrod, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(8, 4, 8, 4) };
        banner.Child = new TextBlock { Text = p.Disclaimer + " " + p.IndicativeNote, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black };

        var tools = new WrapPanel { Margin = new Thickness(4) };
        foreach (var (id, text) in new[]
        {
            ("power.board.new", Text.Get("powerwindow.024")), ("power.board.edit", Text.Get("powerwindow.023")), ("power.board.delete", Text.Get("powerwindow.022")),
            ("power.circuit.new", Text.Get("powerwindow.021")), ("power.circuit.edit", Text.Get("powerwindow.020")), ("power.circuit.delete", Text.Get("powerwindow.019")),
            ("power.balance", Text.Get("powerwindow.018")), ("power.network.settings", Text.Get("powerwindow.017")), ("power.calc", Text.Get("powerwindow.016")),
            ("sld.generate", Text.Get("powerwindow.015")), ("sld.synoptic.generate", Text.Get("powerwindow.026")), ("power.export", Text.Get("dialogs.014")),
        })
            tools.Children.Add(new Button { Content = text, Command = vm.Cmd[id], Margin = new Thickness(2), Padding = new Thickness(8, 2, 8, 2) });

        var status = new TextBlock { Margin = new Thickness(6, 2, 6, 2) };
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(PowerPanelViewModel.Status)));

        var boards = NumericColumns.Track(new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.Boards, MinHeight = 90, SelectionMode = DataGridSelectionMode.Single });
        foreach (var (h, path) in new[]
        {
            (Text.Get("powerwindow.014"), nameof(BoardBalanceRow.Tag)), (Text.Get("powerwindow.013"), nameof(BoardBalanceRow.Installed)), ("Pu", nameof(BoardBalanceRow.Used)), (Text.Get("powerwindow.012"), nameof(BoardBalanceRow.Demand)),
            ("S", nameof(BoardBalanceRow.Apparent)), ("Ib", nameof(BoardBalanceRow.Current)), (Text.Get("powerwindow.011"), nameof(BoardBalanceRow.Phases)),
            (Text.Get("powerwindow.010"), nameof(BoardBalanceRow.Imbalance)), (Text.Get("powerwindow.009"), nameof(BoardBalanceRow.Note)),
        })
            boards.Columns.Add(new DataGridTextColumn { Header = h, Binding = new Binding(path) });
        GridKit.Named(boards, Text.Get("power.boards"));
        boards.SelectionChanged += (_, _) => p.SelectedBoard = (boards.SelectedItem as BoardBalanceRow)?.Board;

        var circuits = NumericColumns.Track(new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.Circuits, SelectionMode = DataGridSelectionMode.Single });
        for (int i = 0; i < p.Columns.Count; i++)
            circuits.Columns.Add(new DataGridTextColumn { Header = p.Columns[i], Binding = new Binding($"Cells[{i}]") });
        GridKit.Named(circuits, Text.Get("power.circuits"));
        circuits.SelectionChanged += (_, _) => p.SelectedCircuit = (circuits.SelectedItem as GridRow)?.Circuit;

        var issues = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.Issues };
        issues.Columns.Add(new DataGridTextColumn { Header = Text.Get("powerwindow.008"), Binding = new Binding(nameof(PowerIssueRow.KindText)), Width = 260 });
        issues.Columns.Add(new DataGridTextColumn { Header = Text.Get("layoutwindow.002"), Binding = new Binding(nameof(PowerIssueRow.Subject)), Width = 160 });
        issues.Columns.Add(new DataGridTextColumn { Header = Text.Get("layoutwindow.001"), Binding = new Binding(nameof(PowerIssueRow.Detail)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        var provisionalStyle = new Style(typeof(DataGridRow));
        var trigger = new DataTrigger { Binding = new Binding(nameof(PowerIssueRow.IsProvisional)), Value = true };
        trigger.Setters.Add(new Setter(Control.BackgroundProperty, new System.Windows.DynamicResourceExtension("Volt.WarningBg")));
        trigger.Setters.Add(new Setter(Control.ForegroundProperty, new System.Windows.DynamicResourceExtension("Volt.WarningText")));
        trigger.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Bold));
        provisionalStyle.Triggers.Add(trigger);
        issues.RowStyle = provisionalStyle;
        GridKit.Named(issues, Text.Get("powerwindow.002"));

        var lines = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = p.CalcLines };
        lines.Columns.Add(new DataGridTextColumn { Header = Text.Get("powerwindow.007"), Binding = new Binding(nameof(CalcLineRow.Name)), Width = 230 });
        lines.Columns.Add(new DataGridTextColumn { Header = Text.Get("powerwindow.006"), Binding = new Binding(nameof(CalcLineRow.Verdict)), Width = 170 });
        lines.Columns.Add(new DataGridTextColumn { Header = Text.Get("powerwindow.005"), Binding = new Binding(nameof(CalcLineRow.Value)), Width = 300 });
        lines.Columns.Add(new DataGridTextColumn
        {
            Header = Text.Get("powerwindow.004"), Binding = new Binding(nameof(CalcLineRow.Reasons)), Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap) } },
        });

        GridKit.Named(lines, Text.Get("powerwindow.001"));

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
        GridKit.Named(assumptions, Text.Get("power.assumptions"));
        var hint = new TextBlock { Text = Text.Get("powerwindow.003"), Margin = new Thickness(4) };
        var calcPanel = new DockPanel();
        DockPanel.SetDock(hint, Dock.Bottom);
        DockPanel.SetDock(assumptions, Dock.Bottom);
        calcPanel.Children.Add(hint);
        calcPanel.Children.Add(assumptions);
        calcPanel.Children.Add(lines);

        var tabs = new TabControl { Height = 280 };
        tabs.Items.Add(new TabItem { Header = Text.Get("powerwindow.002"), Content = issues });
        tabs.Items.Add(new TabItem { Header = Text.Get("powerwindow.001"), Content = calcPanel });

        var head = new StackPanel { Children = { banner, tools, status } };
        var split = new Grid();
        split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(130) });
        split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(circuits, 1);
        split.Children.Add(boards);
        split.Children.Add(circuits);
        var root = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(tabs, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(tabs);
        root.Children.Add(split);
        Content = root;
        Loaded += (_, _) => p.Refresh();
    }
}
