using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LammeCAD.Application.DataExplorer;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Explorateur de données du projet (fenêtre non modale, une seule à la fois) : repères, fils, bornes et câbles en tableaux triables (clic sur
/// l'en-tête) et filtrables ; une colonne modifiable reçoit une valeur sur toutes les lignes sélectionnées en une étape d'annulation
/// (<see cref="ProjectDataTables.Apply"/>) ; double-clic ou Entrée : montrer l'élément sur son folio. Suit les modifications du projet.
/// </summary>
public sealed class DataExplorerWindow : Window
{
    private static DataExplorerWindow? _current;
    private readonly MainViewModel _vm;
    private readonly ComboBox _table = new() { MinWidth = 180, Margin = new Thickness(4, 0, 12, 0) };
    private readonly TextBox _filter = new() { MinWidth = 180, Margin = new Thickness(4, 0, 12, 0) };
    private readonly DataGrid _grid = new()
    {
        AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserReorderColumns = true, CanUserSortColumns = true, IsReadOnly = true,
        SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow, HeadersVisibility = DataGridHeadersVisibility.Column,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, Margin = new Thickness(4), EnableRowVirtualization = true, EnableColumnVirtualization = true,
    };
    private readonly ComboBox _column = new() { MinWidth = 150, Margin = new Thickness(4, 0, 8, 0) };
    private readonly TextBox _value = new() { MinWidth = 180, Margin = new Thickness(4, 0, 8, 0) };
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 4, 8, 4), TextWrapping = TextWrapping.Wrap };
    private ProjectDocument? _doc;
    private bool _refreshQueued;
    private List<DataRow> _rows = new();
    private string _message = "";

    internal DataGrid Grid => _grid;
    internal DataTableKind Kind => (DataTableKind)((ComboBoxItem)_table.SelectedItem).Tag;
    internal IReadOnlyList<DataRow> Rows => _rows;

    internal static void ShowSingle(MainViewModel vm, Window? owner)
    {
        if (_current != null) { _current.Activate(); return; }
        _current = new DataExplorerWindow(vm) { Owner = owner };
        _current.Closed += (_, _) => _current = null;
        _current.Show();
    }

    public DataExplorerWindow(MainViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("data.title");
        Width = 980; Height = 640; MinWidth = 640; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        foreach (var k in Enum.GetValues<DataTableKind>()) _table.Items.Add(new ComboBoxItem { Content = Text.Get("data.table." + k), Tag = k });
        _table.SelectedIndex = 0;
        _table.SelectionChanged += (_, _) => Rebuild(keepSelection: false);
        _filter.TextChanged += (_, _) => ApplyFilter();
        NumericColumns.Track(_grid);
        _grid.SelectionChanged += (_, _) => UpdateStatus();
        _grid.MouseDoubleClick += (_, e) => { if (e.OriginalSource is DependencyObject d && FindParent<DataGridRow>(d) != null) ShowOnFolio(); };
        _grid.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { ShowOnFolio(); e.Handled = true; } };
        AutomationProperties.SetName(_table, Text.Get("data.table"));
        AutomationProperties.SetName(_filter, Text.Get("data.filter"));
        AutomationProperties.SetName(_column, Text.Get("data.column"));
        AutomationProperties.SetName(_value, Text.Get("data.value"));
        AutomationProperties.SetName(_grid, Text.Get("data.title"));

        var top = new WrapPanel { Margin = new Thickness(4, 6, 4, 0) };
        top.Children.Add(Label("data.table", _table));
        top.Children.Add(_table);
        top.Children.Add(Label("data.filter", _filter));
        top.Children.Add(_filter);

        var apply = new Button { Content = Text.Get("data.apply"), MinWidth = 120, Padding = new Thickness(8, 2, 8, 2) };
        apply.Click += (_, _) => ApplyValue();
        _value.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyValue(); e.Handled = true; } };
        var edit = new WrapPanel { Margin = new Thickness(4, 0, 4, 4) };
        edit.Children.Add(Label("data.column", _column));
        edit.Children.Add(_column);
        edit.Children.Add(Label("data.value", _value));
        edit.Children.Add(_value);
        edit.Children.Add(apply);

        var hint = new TextBlock { Text = Text.Get("data.hint"), Margin = new Thickness(8, 0, 8, 4), TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
        var bottom = new StackPanel();
        bottom.Children.Add(edit);
        bottom.Children.Add(_status);
        bottom.Children.Add(hint);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(_grid);
        Content = root;

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        Attach();
        _vm.PropertyChanged += OnVmChanged;
        Closed += (_, _) => { _vm.PropertyChanged -= OnVmChanged; Detach(); };
        Rebuild(keepSelection: false);
    }

    private static Label Label(string key, UIElement target) =>
        new() { Content = Text.Get(key), Target = target, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 0, 2, 0) };

    private void Attach() { _doc = _vm.Doc; if (_doc != null) _doc.Changed += OnDocChanged; }
    private void Detach() { if (_doc != null) _doc.Changed -= OnDocChanged; _doc = null; }

    private void OnVmChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.Doc) || ReferenceEquals(_doc, _vm.Doc)) return;
        Detach(); Attach();
        Rebuild(keepSelection: false);
    }

    /// <summary>Plusieurs modifications de suite (transaction, annulation) : une seule reconstruction, au repos.</summary>
    private void OnDocChanged(object? s, DocumentChangedEventArgs e)
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(() => { _refreshQueued = false; Rebuild(keepSelection: true); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Recharge les lignes du tableau choisi ; colonnes refaites si le tableau a changé ; sélection gardée par identifiant.</summary>
    internal void Rebuild(bool keepSelection)
    {
        if (_vm.Doc == null) return;
        var kind = Kind;
        var keep = keepSelection ? SelectedIds().ToHashSet() : new HashSet<EntityId>();
        var columns = ProjectDataTables.Columns(kind);
        if (!keepSelection || _grid.Columns.Count != columns.Count)
        {
            _grid.Columns.Clear();
            for (int i = 0; i < columns.Count; i++)
                _grid.Columns.Add(new DataGridTextColumn
                {
                    Header = Text.Get("data.col." + columns[i].Key), Binding = new Binding($"Cells[{i}]"), SortMemberPath = $"Cells[{i}]",
                    Width = new DataGridLength(1, DataGridLengthUnitType.Auto), MinWidth = 70,
                });
            _column.Items.Clear();
            foreach (var c in columns.Where(c => c.Editable)) _column.Items.Add(new ComboBoxItem { Content = Text.Get("data.col." + c.Key), Tag = c.Key });
            _column.SelectedIndex = _column.Items.Count > 0 ? 0 : -1;
        }
        _rows = ProjectDataTables.Rows(_vm.Doc, kind).ToList();
        var view = new ListCollectionView(_rows);
        if (_grid.ItemsSource is ListCollectionView old) foreach (var sd in old.SortDescriptions) view.SortDescriptions.Add(sd);
        _grid.ItemsSource = view;
        ApplyFilter();
        foreach (var r in _rows.Where(r => keep.Contains(r.Id))) _grid.SelectedItems.Add(r);
        UpdateStatus();
    }

    private void ApplyFilter()
    {
        if (_grid.ItemsSource is not ListCollectionView view) return;
        var f = _filter.Text;
        view.Filter = string.IsNullOrWhiteSpace(f) ? null : o => ((DataRow)o).Matches(f);
        UpdateStatus();
    }

    private IEnumerable<EntityId> SelectedIds() => _grid.SelectedItems.OfType<DataRow>().Select(r => r.Id);

    private void UpdateStatus()
    {
        int shown = _grid.ItemsSource is ListCollectionView v ? v.Count : 0;
        var count = Text.Format("data.count", shown, _rows.Count, _grid.SelectedItems.Count);
        _status.Text = _message.Length > 0 ? count + " — " + _message : count;
    }

    /// <summary>Valeur saisie appliquée à la colonne choisie sur les lignes sélectionnées (une étape d'annulation) ; refus affiché, rien modifié.</summary>
    internal void ApplyValue()
    {
        var ids = SelectedIds().ToList();
        if (ids.Count == 0 || _column.SelectedItem is not ComboBoxItem { Tag: string column }) { _message = Text.Get("data.none"); UpdateStatus(); return; }
        var error = ProjectDataTables.Apply(_vm.Doc, Kind, ids, column, _value.Text);
        _message = error == null ? Text.Format("data.applied", ids.Count, ((ComboBoxItem)_column.SelectedItem).Content, _value.Text.Trim()) : Text.Format("data.refused", error);
        Rebuild(keepSelection: true);
    }

    internal void SetEdit(string column, string value)
    {
        _column.SelectedItem = _column.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == column);
        _value.Text = value;
    }

    internal string Status => _status.Text;

    /// <summary>Montre l'élément de la ligne courante sur son folio (s'il est dessiné).</summary>
    private void ShowOnFolio()
    {
        if (_grid.SelectedItem is DataRow { Drawn: { } id }) _vm.NavigateTo(id);
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        return d as T;
    }
}
