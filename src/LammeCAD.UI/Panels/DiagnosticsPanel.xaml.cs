using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>Panneau Résultats : anomalies, repérage, électrique, raccordement, vérification, journal. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class DiagnosticsPanel : UserControl
{
    private MainViewModel? _bound;

    /// <summary>Touches de modification au moment du clic (remplaçable par les tests).</summary>
    internal Func<ModifierKeys> Modifiers { get; set; } = () => Keyboard.Modifiers;

    public DiagnosticsPanel()
    {
        InitializeComponent();
        foreach (var list in Lists)
        {
            // clic ou Entrée sur une ligne : navigation vers l'objet
            list.PreviewMouseUp += Row_MouseUp;
            list.PreviewKeyDown += Row_KeyDown;
        }
        DataContextChanged += (_, e) => Bind(e.NewValue as MainViewModel);
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private ListView[] Lists => new[] { IssuesList, TagIssuesList, ElectricalIssuesList, ConnectionList, FindingsList };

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

    private static ListViewItem? RowOf(ListView list, object source) =>
        source is DependencyObject d ? ItemsControl.ContainerFromElement(list, d) as ListViewItem : null;

    /// <summary>Vrai si l'élément appartient à une ligne d'une liste de diagnostic (Entrée y navigue, la fenêtre ne l'intercepte pas).</summary>
    internal bool IsRowSource(object source) => Lists.Any(l => RowOf(l, source) != null);

    private void Row_MouseUp(object sender, MouseButtonEventArgs e)
    {
        // Ctrl / Maj + clic : multisélection dans la liste, sans quitter le folio
        if (e.ChangedButton == MouseButton.Left && (Modifiers() & (ModifierKeys.Control | ModifierKeys.Shift)) == 0 && RowOf((ListView)sender, e.OriginalSource) is { } item) Vm?.NavigateToDiagnostic(item.Content);
    }

    private void Row_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || RowOf((ListView)sender, e.OriginalSource) is not { } item) return;
        Vm?.NavigateToDiagnostic(item.Content);
        e.Handled = true;
    }
}
