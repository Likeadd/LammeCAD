using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using VoltCAD.Application.Localization;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI.Panels;

/// <summary>Panneau Résultats : anomalies, repérage, électrique, raccordement, vérification, journal. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class DiagnosticsPanel : UserControl
{
    private MainViewModel? _bound;

    public DiagnosticsPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => Bind(e.NewValue as MainViewModel);
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void Bind(MainViewModel? vm)
    {
        if (vm == null || ReferenceEquals(vm, _bound)) return;
        _bound = vm;
        CheckRoot.DataContext = vm.CheckPanel;
        if (CollectionViewSource.GetDefaultView(vm.CheckPanel.Rows) is { } checkView)
        {
            // regroupement par gravité puis module (les constats arrivent déjà triés dans cet ordre)
            checkView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FindingRow.SeverityText)));
            checkView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FindingRow.Module)));
        }
        vm.Results.CollectionChanged += (_, _) =>
        {
            if (ResultsList.Items.Count > 0) ResultsList.ScrollIntoView(ResultsList.Items[^1]);
        };
    }

    private void IssuesList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm is { } vm && IssuesList.SelectedItem is IssueRow row && !vm.NavigateTo(row)) vm.Log(Text.Get("mainwindowxaml.005"));
    }

    private void FindingsList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm is { } vm && FindingsList.SelectedItem is FindingRow row && !vm.NavigateToFinding(row)) vm.Log(Text.Get("mainwindowxaml.004"));
    }

    private void TagIssuesList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm is { } vm && TagIssuesList.SelectedItem is TagIssueRow row && !vm.NavigateTo(row)) vm.Log(Text.Get("mainwindowxaml.003"));
    }

    private void ElectricalIssuesList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm is { } vm && ElectricalIssuesList.SelectedItem is ElectricalIssueRow row && !vm.NavigateTo(row)) vm.Log(Text.Get("mainwindowxaml.002"));
    }
}
