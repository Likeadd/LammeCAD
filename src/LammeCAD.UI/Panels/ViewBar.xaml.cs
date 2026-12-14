using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Barre de vue en haut à droite de la zone des folios : premier / précédent / liste / suivant / dernier folio, zoom arrière / pourcentage / avant,
/// page entière, largeur de page, zoom sur la sélection, grille. État de vue seulement (aucune transaction, rien de persisté dans le document).
/// </summary>
public partial class ViewBar : UserControl
{
    /// <summary>Pourcentages proposés dans la liste du zoom (100 % = échelle réelle).</summary>
    internal static readonly int[] Presets = { 25, 50, 75, 100, 150, 200, 300, 400, 800 };

    private MainViewModel? _vm;
    private FolioViewModel? _folio;
    private ToggleButton? _grid;
    private bool _syncing;

    public ViewBar()
    {
        InitializeComponent();
        BuildButtons();
        BuildZoomPicker();
        FolioPicker.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _vm != null && FolioPicker.SelectedItem is FolioViewModel f && !ReferenceEquals(f, _vm.ActiveFolio)) _vm.ActiveFolio = f;
        };
        DataContextChanged += (_, e) => Bind(e.NewValue as MainViewModel);
        Loaded += (_, _) => Bind(DataContext as MainViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    // ---------- construction ----------

    private const string First = "M4,3 V13 M12,3 L6.5,8 L12,13", Prev = "M10.5,3 L5,8 L10.5,13", Next = "M5.5,3 L11,8 L5.5,13", Last = "M12,3 V13 M4,3 L9.5,8 L4,13";
    private const string Page = "M3,2 H10 L13,5 V14 H3 Z M10,2 V5 H13", PageWidthIcon = "M2,8 H14 M2,8 L5,5 M2,8 L5,11 M14,8 L11,5 M14,8 L11,11 M1,3 V13 M15,3 V13";
    private const string Back = "M6,4 L2,8 L6,12 M2,8 H11 A3,3 0 0 1 11,14", Forward = "M10,4 L14,8 L10,12 M14,8 H5 A3,3 0 0 0 5,14";
    private const string Explorer = "M2,3 H6 L7.5,4.5 H14 V13 H2 Z M5,7.5 H11 M5,10 H9";
    private const string Selection = "M2,5 V2 H5 M11,2 H14 V5 M14,11 V14 H11 M5,14 H2 V11 M6,6 H10 V10 H6 Z";

    private void BuildButtons()
    {
        FolioGroup.Children.Add(IconButton(First, "viewbar.folio.first", () => GoTo(0)));
        FolioGroup.Children.Add(IconButton(Prev, "cmd.window.folio.previous", () => Run("window.folio.previous")));
        FolioGroupEnd.Children.Add(IconButton(Next, "cmd.window.folio.next", () => Run("window.folio.next")));
        FolioGroupEnd.Children.Add(IconButton(Last, "viewbar.folio.last", () => GoTo(-1)));
        FolioGroupEnd.Children.Add(IconButton(Explorer, "cmd.window.folio.explorer", () => Run("window.folio.explorer")));
        ZoomGroup.Children.Add(IconButton(null, "cmd.view.zoom.out", () => Run("view.zoom.out"), "Icon.view.zoom.out"));
        ZoomGroupEnd.Children.Add(IconButton(null, "cmd.view.zoom.in", () => Run("view.zoom.in"), "Icon.view.zoom.in"));
        ViewGroup.Children.Add(IconButton(Back, "cmd.view.back", () => Run("view.back")));
        ViewGroup.Children.Add(IconButton(Forward, "cmd.view.forward", () => Run("view.forward")));
        ViewGroup.Children.Add(IconButton(Page, "viewbar.zoom.page", () => Run("view.zoom.fit")));
        ViewGroup.Children.Add(IconButton(PageWidthIcon, "viewbar.zoom.width", () => _vm?.ActiveFolio?.ZoomPageWidth()));
        ViewGroup.Children.Add(IconButton(Selection, "cmd.view.zoom.selection", () => Run("view.zoom.selection")));
        _grid = new ToggleButton { Width = 28, Height = 28, Focusable = false, Content = Glyph(null, "Icon.view.grid.toggle"), Margin = new Thickness(4, 0, 0, 0) };
        _grid.SetResourceReference(StyleProperty, ToolBar.ToggleButtonStyleKey);
        Describe(_grid, "cmd.view.grid.toggle", "view.grid.toggle");
        _grid.Click += (_, _) => { Run("view.grid.toggle"); SyncGrid(); };
        ViewGroup.Children.Add(_grid);
    }

    private Button IconButton(string? data, string textKey, Action click, string? iconKey = null)
    {
        var b = new Button { Width = 28, Height = 28, Padding = new Thickness(0), Focusable = false, Content = Glyph(data, iconKey) };
        b.SetResourceReference(StyleProperty, ToolBar.ButtonStyleKey);
        Describe(b, textKey, textKey.StartsWith("cmd.", StringComparison.Ordinal) ? textKey[4..] : null);
        b.Click += (_, _) => click();
        return b;
    }

    private static System.Windows.Shapes.Path Glyph(string? data, string? iconKey)
    {
        var p = new System.Windows.Shapes.Path { Width = 16, Height = 16, StrokeThickness = 1.4, Stretch = Stretch.None, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        if (data != null) p.Data = Geometry.Parse(data);
        else p.SetResourceReference(System.Windows.Shapes.Path.DataProperty, iconKey!);
        // le trait suit le texte du bouton : lisible aussi sur le fond d'un bouton activé (Grille)
        p.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(System.Windows.Controls.Primitives.ButtonBase), 1) });
        return p;
    }

    /// <summary>Infobulle et nom d'automatisation ; le raccourci courant de la commande (personnalisable) est ajouté à l'infobulle.</summary>
    private void Describe(FrameworkElement e, string textKey, string? commandId)
    {
        string text = Text.Get(textKey);
        AutomationProperties.SetName(e, text);
        e.Tag = commandId;
        e.ToolTip = text;
        e.ToolTipOpening += (_, _) =>
        {
            string? key = commandId == null ? null : _vm?.Registry.ShortcutOf(commandId);
            e.ToolTip = string.IsNullOrEmpty(key) ? text : $"{text}  ({key})";
        };
    }

    private void BuildZoomPicker()
    {
        foreach (int p in Presets) ZoomPicker.Items.Add(Percent(p));
        ZoomPicker.Items.Add(new Separator());
        ZoomPicker.Items.Add(Text.Get("viewbar.zoom.page"));
        ZoomPicker.Items.Add(Text.Get("viewbar.zoom.width"));
        ZoomPicker.SelectionChanged += (_, _) =>
        {
            if (_syncing || ZoomPicker.SelectedItem is not string choice) return;
            Apply(choice);
            Dispatcher.BeginInvoke(SyncZoom, System.Windows.Threading.DispatcherPriority.Background);   // la liste se referme : afficher le zoom atteint
        };
        ZoomPicker.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Apply(ZoomPicker.Text); SelectZoomText(); }   // non traité : Entrée reste au champ, aucun raccourci ne part
            else if (e.Key == Key.Escape) { SyncZoom(); e.Handled = true; }
        };
        ZoomPicker.LostKeyboardFocus += (_, _) => SyncZoom();
    }

    private void SelectZoomText()
    {
        if (ZoomPicker.Template?.FindName("PART_EditableTextBox", ZoomPicker) is TextBox box) box.SelectAll();
    }

    internal static string Percent(double p) => Math.Round(p).ToString("0", CultureInfo.InvariantCulture) + " %";

    /// <summary>Interprète un choix ou une saisie : « 150 », « 150 % », « page », « largeur ». Faux si la saisie n'est pas comprise.</summary>
    internal bool Apply(string? choice)
    {
        var f = _vm?.ActiveFolio;
        if (f == null || string.IsNullOrWhiteSpace(choice)) return false;
        if (choice == Text.Get("viewbar.zoom.page")) { f.ZoomExtents(); return true; }
        if (choice == Text.Get("viewbar.zoom.width")) { f.ZoomPageWidth(); return true; }
        if (ParsePercent(choice) is not { } p) { SyncZoom(); return false; }
        if (Percent(p) == Percent(f.ZoomPercent)) return true;   // valeur affichée revalidée : pas de dérive due à l'arrondi
        f.ZoomToPercent(p);
        _syncing = true;
        try { ZoomPicker.Text = Percent(p); }
        finally { _syncing = false; }
        return true;
    }

    /// <summary>« 150 », « 150 % », « 150,5 » ou « 150.5 » → 150 (5 % à 2000 %) ; nul sinon.</summary>
    internal static double? ParsePercent(string text)
    {
        string t = text.Replace("%", "", StringComparison.Ordinal).Replace(',', '.').Trim();
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) && v > 0
            ? Math.Clamp(v, 5, 2000) : null;
    }

    // ---------- liaison ----------

    private void Bind(MainViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm != null) { _vm.PropertyChanged -= OnVm; _vm.Registry.Executed -= OnExecuted; }
        _vm = vm;
        FolioPicker.ItemsSource = vm?.Folios;
        if (_vm != null) { _vm.PropertyChanged += OnVm; _vm.Registry.Executed += OnExecuted; }
        Attach(_vm?.ActiveFolio);
        SyncGrid();
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ActiveFolio)) Attach(_vm?.ActiveFolio);
    }

    private void OnExecuted(string id) { if (id == "view.grid.toggle") SyncGrid(); }

    private void Attach(FolioViewModel? folio)
    {
        if (_folio != null) _folio.Camera.Changed -= OnCamera;
        _folio = folio;
        if (_folio != null) _folio.Camera.Changed += OnCamera;
        _syncing = true;
        try { FolioPicker.SelectedItem = folio; }
        finally { _syncing = false; }
        IsEnabled = folio != null;
        SyncZoom();
    }

    private void OnCamera(object? sender, EventArgs e) => SyncZoom();

    /// <summary>Affiche le zoom courant, sauf pendant une saisie dans la zone de texte.</summary>
    private void SyncZoom()
    {
        if (ZoomPicker.IsKeyboardFocusWithin && !ZoomPicker.IsDropDownOpen) return;
        _syncing = true;
        try { ZoomPicker.SelectedItem = null; ZoomPicker.Text = _folio == null ? "" : Percent(_folio.ZoomPercent); }
        finally { _syncing = false; }
    }

    private void SyncGrid() { if (_grid != null) _grid.IsChecked = _vm?.Options.ShowGrid ?? false; }

    private void Run(string id) => _vm?.Registry.Execute(id);

    /// <summary>Premier (0) ou dernier (-1) folio du projet.</summary>
    private void GoTo(int index)
    {
        if (_vm == null || _vm.Folios.Count == 0) return;
        _vm.ActiveFolio = index < 0 ? _vm.Folios[^1] : _vm.Folios[index];
    }
}
