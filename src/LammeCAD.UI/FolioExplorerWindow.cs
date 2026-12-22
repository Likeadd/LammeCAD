using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Ligne de l'explorateur de folios : repère calculé, nom modifiable sur place, nombre d'éléments.</summary>
public sealed class FolioExplorerRow
{
    public required FolioViewModel Folio { get; init; }
    public required string Label { get; init; }
    public string Name { get; set; } = "";
    public int Elements { get; init; }
}

/// <summary>
/// Explorateur de folios (fenêtre non modale, une seule à la fois) : liste de tous les folios du projet et toutes les actions de dossier (ouvrir, nouveau,
/// insérer, dupliquer, monter / descendre, renommer sur place, numéro, section, propriétés, supprimer, renuméroter). Chaque action passe par le registre
/// de commandes : mêmes transactions, même annulation, mêmes contrôles qu'ailleurs. Raccourcis : Entrée ouvrir, F2 renommer, Suppr supprimer,
/// Ctrl+↑ / Ctrl+↓ déplacer, Ctrl+D dupliquer, Inser insérer après, Ctrl+N nouveau, Échap fermer. Plusieurs folios (Ctrl / Maj + clic) : supprimer,
/// dupliquer, changer de section en une fois ; glisser une sélection pour réordonner.
/// </summary>
public sealed class FolioExplorerWindow : Window
{
    private static FolioExplorerWindow? _current;
    private readonly MainViewModel _vm;
    private readonly DataGrid _grid;
    private readonly TextBox _filter = new() { Width = 220, Margin = new Thickness(4, 2, 4, 2), VerticalContentAlignment = VerticalAlignment.Center };
    private bool _queued;
    private Point _dragStart;
    private FolioExplorerRow? _dragRow;
    private const string DragFormat = "LammeCAD.FolioRows";

    internal DataGrid Grid => _grid;

    internal static void ShowSingle(MainViewModel vm, Window? owner)
    {
        if (_current != null) { _current.Activate(); return; }
        _current = new FolioExplorerWindow(vm) { Owner = owner };
        _current.Closed += (_, _) => _current = null;
        _current.Show();
    }

    public FolioExplorerWindow(MainViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("folioexplorer.title");
        Width = 760; Height = 620; MinWidth = 520; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _grid = new DataGrid
        {
            AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserReorderColumns = false, CanUserSortColumns = false,
            SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow, HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, Margin = new Thickness(4),
        };
        _grid.Columns.Add(new DataGridTextColumn { Header = Text.Get("folioexplorer.col.label"), Binding = new Binding(nameof(FolioExplorerRow.Label)), IsReadOnly = true, Width = new DataGridLength(110) });
        _grid.Columns.Add(new DataGridTextColumn
        {
            Header = Text.Get("folioexplorer.col.name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            Binding = new Binding(nameof(FolioExplorerRow.Name)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
        });
        _grid.Columns.Add(new DataGridTextColumn { Header = Text.Get("folioexplorer.col.elements"), Binding = new Binding(nameof(FolioExplorerRow.Elements)), IsReadOnly = true, Width = new DataGridLength(90) });
        _grid.Loaded += (_, _) => NumericColumns.Set(_grid, (DataGridTextColumn)_grid.Columns[2], true);   // le repère, lui, reste à gauche même s'il est chiffré
        _grid.CellEditEnding += OnCellEditEnding;
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && FindParent<DataGridCell>(d) is { Column.DisplayIndex: 1 }) return;   // double clic sur le nom : édition
            Open();
        };
        _grid.PreviewKeyDown += OnGridKey;
        _grid.AllowDrop = true;
        _grid.PreviewMouseLeftButtonDown += (_, e) => { _dragStart = e.GetPosition(_grid); _dragRow = RowAt(e.OriginalSource as DependencyObject); };
        _grid.PreviewMouseMove += OnDragMove;
        _grid.DragOver += OnDragOver;
        _grid.Drop += OnDrop;

        GridKit.Named(_filter, Text.Get("folioexplorer.filter"));
        GridKit.Named(_grid, Text.Get("folioexplorer.title"));
        _filter.TextChanged += (_, _) => Rebuild();
        var top = new DockPanel { Margin = new Thickness(4, 4, 4, 0) };
        var filterLabel = new TextBlock { Text = Text.Get("folioexplorer.filter"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        top.Children.Add(filterLabel);
        top.Children.Add(_filter);
        var hint = new TextBlock { Text = Text.Get("folioexplorer.hint"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0), TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
        top.Children.Add(hint);

        var actions = new WrapPanel { Margin = new Thickness(4) };
        Action(actions, "folioexplorer.open", Open);
        Action(actions, "cmd.folio.add", () => Run("folio.add", select: Last));
        Action(actions, "cmd.folio.insert.before", () => Run("folio.insert.before", withFolio: true));
        Action(actions, "cmd.folio.insert.after", () => Run("folio.insert.after", withFolio: true));
        Action(actions, "cmd.folio.duplicate", DuplicateSelected);
        Action(actions, "cmd.folio.move.up", () => Run("folio.move.up", withFolio: true, keep: true));
        Action(actions, "cmd.folio.move.down", () => Run("folio.move.down", withFolio: true, keep: true));
        Action(actions, "folioexplorer.rename", BeginRename);
        Action(actions, "cmd.folio.number.set", () => Run("folio.number.set", withFolio: true, keep: true));
        Action(actions, "cmd.folio.section.set", SectionSelected);
        Action(actions, "cmd.folio.properties", () => Run("folio.properties", withFolio: true, keep: true));
        Action(actions, "cmd.folio.delete", DeleteSelected);
        Action(actions, "cmd.folio.renumber", () => Run("folio.renumber", keep: true));
        Action(actions, "cmd.folio.renumber.from", () => Run("folio.renumber.from", withFolio: true, keep: true));

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(actions);
        root.Children.Add(_grid);
        Content = root;

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !IsEditing) { Close(); e.Handled = true; } };
        _vm.Doc.Changed += OnDocChanged;
        Closed += (_, _) => _vm.Doc.Changed -= OnDocChanged;
        Rebuild();
        Select(_vm.ActiveFolio);
        Loaded += (_, _) => FocusSelected();
    }

    private bool IsEditing => _grid.CurrentCell.Column != null && FindParent<DataGridCell>(Keyboard.FocusedElement as DependencyObject ?? _grid) is { IsEditing: true };

    // ---------- liste ----------

    private FolioExplorerRow? Selected => _grid.SelectedItem as FolioExplorerRow;

    private void OnDocChanged(object? sender, EventArgs e)
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; if (!IsEditing) { var keep = Selected?.Folio; Rebuild(); Select(keep); } }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Rebuild()
    {
        var numbering = _vm.FolioSvc.Numbering;
        string filter = _filter.Text.Trim();
        var rows = new List<FolioExplorerRow>();
        foreach (var f in _vm.Folios)
        {
            if (_vm.Doc.Get<Folio>(f.FolioId) is not { } folio) continue;
            var row = new FolioExplorerRow { Folio = f, Label = numbering.Label(folio), Name = folio.Name, Elements = _vm.Doc.EntitiesOf(folio.Id).Count() };
            if (filter.Length > 0 && row.Label.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) < 0 && row.Name.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
            rows.Add(row);
        }
        _grid.ItemsSource = rows;
    }

    private void Select(FolioViewModel? folio, bool add = false)
    {
        if (folio == null || _grid.ItemsSource is not List<FolioExplorerRow> rows) return;
        if (rows.FirstOrDefault(r => ReferenceEquals(r.Folio, folio)) is not { } row) return;
        if (add) { if (!_grid.SelectedItems.Contains(row)) _grid.SelectedItems.Add(row); }
        else _grid.SelectedItem = row;
        _grid.ScrollIntoView(row);
    }

    private void FocusSelected()
    {
        if (Selected is not { } row) return;
        _grid.UpdateLayout();
        if (_grid.ItemContainerGenerator.ContainerFromItem(row) is DataGridRow r) r.Focus();
        _grid.CurrentCell = new DataGridCellInfo(row, _grid.Columns[1]);
    }

    private static FolioViewModel Last(MainViewModel vm) => vm.Folios[^1];

    // ---------- actions ----------

    private void Action(Panel host, string textKey, Action click)
    {
        var b = new Button { Content = Text.Get(textKey), Margin = new Thickness(2), Padding = new Thickness(10, 3, 10, 3), Focusable = false };
        b.Click += (_, _) => _vm.Guard(click);
        host.Children.Add(b);
    }

    private void Open()
    {
        if (Selected is not { } row) return;
        _vm.ActiveFolio = row.Folio;
        Owner?.Activate();
    }

    /// <summary>
    /// Exécute une commande du registre. <paramref name="withFolio"/> : le folio sélectionné en paramètre ; <paramref name="activate"/> : le folio
    /// sélectionné devient d'abord le folio actif (commandes qui portent sur l'actif) ; <paramref name="keep"/> : garder la même ligne sélectionnée.
    /// Sans <paramref name="keep"/>, la sélection suit le folio devenu actif (nouveau, inséré, dupliqué).
    /// </summary>
    private void Run(string id, bool withFolio = false, bool activate = false, bool keep = false, Func<MainViewModel, FolioViewModel>? select = null)
    {
        var folio = Selected?.Folio;
        if ((withFolio || activate) && folio == null) return;
        if (activate) _vm.ActiveFolio = folio;
        _vm.Registry.Execute(id, withFolio ? folio : null);
        Rebuild();
        Select(keep ? folio : select != null && _vm.Folios.Count > 0 ? select(_vm) : _vm.ActiveFolio);
        FocusSelected();
    }

    // ---------- plusieurs folios ----------

    /// <summary>Folios sélectionnés, dans l'ordre du dossier.</summary>
    internal IReadOnlyList<FolioExplorerRow> SelectedRows =>
        _grid.SelectedItems.OfType<FolioExplorerRow>().OrderBy(r => _vm.Folios.IndexOf(r.Folio)).ToList();

    private void DeleteSelected()
    {
        var rows = SelectedRows;
        if (rows.Count <= 1) { Run("folio.delete", activate: true); return; }
        if (rows.Count >= _vm.Folios.Count) { _vm.Ui.Info(Text.Get("folioexplorer.delete.all")); return; }
        if (!_vm.Ui.AskYesNo(Text.Format("folioexplorer.delete.many", rows.Count), warning: true)) return;
        if (rows.Any(r => ReferenceEquals(r.Folio, _vm.ActiveFolio)))
            _vm.ActiveFolio = _vm.Folios.First(f => rows.All(r => !ReferenceEquals(r.Folio, f)));
        using (var tx = _vm.Doc.Begin(Text.Format("folioexplorer.delete.tx", rows.Count)))   // une seule étape d'annulation
        {
            foreach (var r in rows) _vm.FolioSvc.Delete(r.Folio.FolioId);
            tx.Commit();
        }
        Rebuild();
        Select(_vm.ActiveFolio);
    }

    private void DuplicateSelected()
    {
        var rows = SelectedRows;
        if (rows.Count <= 1) { Run("folio.duplicate", withFolio: true); return; }
        using (var tx = _vm.Doc.Begin(Text.Format("folioexplorer.duplicate.tx", rows.Count)))
        {
            foreach (var r in rows) _vm.Registry.Execute("folio.duplicate", r.Folio);
            tx.Commit();
        }
        Rebuild();
        Select(_vm.ActiveFolio);
    }

    private void SectionSelected()
    {
        var rows = SelectedRows;
        if (rows.Count <= 1) { Run("folio.section.set", withFolio: true, keep: true); return; }
        var typed = _vm.Ui.PromptText(Text.Get("dossier.section.prompt.title"), Text.Get("dossier.section.prompt"), "");
        if (typed == null) return;
        using (var tx = _vm.Doc.Begin(Text.Get("dossier.section.prompt.title")))
        {
            foreach (var r in rows) _vm.Registry.Execute("folio.section.set", new FolioSectionArgs(r.Folio.FolioId, typed));
            tx.Commit();
        }
        Rebuild();
        foreach (var r in rows) Select(r.Folio, add: true);
    }

    // ---------- glisser pour réordonner ----------

    private FolioExplorerRow? RowAt(DependencyObject? d) => FindParent<DataGridRow>(d)?.Item as FolioExplorerRow;

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragRow == null || IsEditing) return;
        var p = e.GetPosition(_grid);
        if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var rows = _grid.SelectedItems.Contains(_dragRow) ? SelectedRows : new[] { _dragRow };
        _dragRow = null;
        DragDrop.DoDragDrop(_grid, new DataObject(DragFormat, rows.Select(r => r.Folio).ToList()), DragDropEffects.Move);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) && RowAt(e.OriginalSource as DependencyObject) != null ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Dépose avant la ligne visée (moitié haute) ou après (moitié basse), en gardant l'ordre des folios déplacés.</summary>
    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DragFormat) is not List<FolioViewModel> moved || FindParent<DataGridRow>(e.OriginalSource as DependencyObject) is not { Item: FolioExplorerRow target } row) return;
        if (moved.Any(m => ReferenceEquals(m, target.Folio))) return;
        bool after = e.GetPosition(row).Y > row.ActualHeight / 2;
        _vm.Guard(() =>
        {
            using var tx = _vm.Doc.Begin(Text.Get("folioexplorer.move.tx"));
            var anchor = target.Folio.FolioId;
            foreach (var f in moved)
            {
                _vm.FolioSvc.MoveTo(f.FolioId, anchor, after);   // avant : chacun se glisse devant la cible, l'ordre est gardé
                if (after) anchor = f.FolioId;                   // après : chacun se place derrière le précédent
            }
            tx.Commit();
        });
        Rebuild();
        foreach (var f in moved) Select(f, add: true);
        e.Handled = true;
    }

    private void BeginRename()
    {
        if (Selected == null) return;
        FocusSelected();
        _grid.CurrentCell = new DataGridCellInfo(Selected, _grid.Columns[1]);
        _grid.BeginEdit();
    }

    private void OnCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || e.Row.Item is not FolioExplorerRow row || e.EditingElement is not TextBox box) return;
        string name = box.Text;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_vm.RenameFolio(row.Folio.FolioId, name)) { Rebuild(); Select(row.Folio); }   // nom vide : on remet l'ancien
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnGridKey(object sender, KeyEventArgs e)
    {
        if (IsEditing) return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        Action? a = e.Key switch
        {
            Key.Enter => Open,
            Key.F2 => BeginRename,
            Key.Delete => DeleteSelected,
            Key.Insert => () => Run("folio.insert.after", withFolio: true),
            Key.Up when ctrl => () => Run("folio.move.up", withFolio: true, keep: true),
            Key.Down when ctrl => () => Run("folio.move.down", withFolio: true, keep: true),
            Key.D when ctrl => DuplicateSelected,
            Key.N when ctrl => () => Run("folio.add", select: Last),
            _ => null,
        };
        if (a == null) return;
        _vm.Guard(a);
        e.Handled = true;
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
