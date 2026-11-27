using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using VoltCAD.Application.Localization;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI.Panels;

/// <summary>
/// Carte de propriétés flottante (spec 19 § 6) : visible quand la sélection du folio n'est pas vide (ou épinglée), 3 à 5 champs essentiels tirés de l'inspecteur
/// existant (<see cref="PropertyCardRows"/>, mêmes lignes, mêmes règles de validation et de transaction), lien vers l'inspecteur complet. Elle ne prend jamais le focus
/// du canevas : seuls ses champs le prennent, sur clic. Reçoit le <see cref="FolioViewModel"/> par <c>DataContext</c>.
/// </summary>
public partial class PropertyCard : UserControl
{
    private FolioViewModel? _folio;
    private bool _queued;

    public PropertyCard()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
        PinButton.Click += (_, _) => { if (_folio != null) _folio.Owner.Chrome.CardPinned = PinButton.IsChecked == true; };
        AllProperties.Click += (_, _) => _folio?.Owner.ShowPanel?.Invoke("properties");
        DataContextChanged += (_, e) => Bind(e.NewValue as FolioViewModel);
        Loaded += (_, _) => Bind(DataContext as FolioViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    /// <summary>Champs affichés (zones de saisie), dans l'ordre.</summary>
    internal IReadOnlyList<TextBox> FieldBoxes => Fields.Items.OfType<Grid>().Select(g => g.Children.OfType<TextBox>().First()).ToList();

    /// <summary>Lignes de l'inspecteur affichées.</summary>
    internal IReadOnlyList<PropertyRow> ShownRows { get; private set; } = Array.Empty<PropertyRow>();

    internal string HeaderText => CardHeader.Text;
    internal string LinkText => AllProperties.Content as string ?? "";
    internal ToggleButton Pin => PinButton;
    internal Button AllPropertiesButton => AllProperties;

    /// <summary>Vrai si la carte doit être montrée : habillage épuré, option active, folio actif et sélection non vide (ou carte épinglée).</summary>
    internal static bool ShouldShow(bool epure, bool enabled, bool active, int selected, bool pinned) => epure && enabled && active && (selected > 0 || pinned);

    private void Bind(FolioViewModel? folio)
    {
        if (ReferenceEquals(_folio, folio)) return;
        if (_folio != null)
        {
            _folio.Selection.Changed -= OnChanged;
            _folio.Owner.Chrome.PropertyChanged -= OnChromeChanged;
            _folio.Owner.PropertyChanged -= OnOwnerChanged;
            _folio.Owner.Properties.PropertyChanged -= OnPropertiesChanged;
            _folio.Owner.Properties.Rows.CollectionChanged -= OnRowsChanged;
        }
        _folio = folio;
        if (_folio == null) return;
        _folio.Selection.Changed += OnChanged;
        _folio.Owner.Chrome.PropertyChanged += OnChromeChanged;
        _folio.Owner.PropertyChanged += OnOwnerChanged;
        _folio.Owner.Properties.PropertyChanged += OnPropertiesChanged;
        _folio.Owner.Properties.Rows.CollectionChanged += OnRowsChanged;
        Update();
    }

    private void OnChanged(object? sender, EventArgs e) => Queue();
    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Queue();
    private void OnPropertiesChanged(object? sender, PropertyChangedEventArgs e) => Queue();

    private void OnChromeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChromeViewModel.IsEpure) or nameof(ChromeViewModel.ShowCard) or nameof(ChromeViewModel.CardPinned)) Queue();
    }

    private void OnOwnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ActiveFolio)) Queue();
    }

    /// <summary>Une seule reconstruction après une rafale de notifications (l'inspecteur vide puis remplit ses lignes).</summary>
    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; Update(); }, DispatcherPriority.Background);
    }

    private void Update()
    {
        if (_folio == null) return;
        var vm = _folio.Owner;
        var chrome = vm.Chrome;
        bool show = ShouldShow(chrome.IsEpure, chrome.ShowCard, ReferenceEquals(vm.ActiveFolio, _folio), _folio.Selection.Count, chrome.CardPinned);
        PinButton.IsChecked = chrome.CardPinned;
        if (!show)
        {
            Visibility = Visibility.Collapsed;
            return;
        }
        var rows = PropertyCardRows.Pick(vm.Properties.Rows);
        CardHeader.Text = string.IsNullOrWhiteSpace(vm.Properties.Header) ? Text.Get("chrome.card.name") : vm.Properties.Header;
        AllProperties.Content = Text.Format("chrome.card.all", vm.Properties.Rows.Count);
        AutomationProperties.SetName(AllProperties, (string)AllProperties.Content);
        if (!rows.SequenceEqual(ShownRows))
        {
            ShownRows = rows;
            Fields.Items.Clear();
            foreach (var row in rows) Fields.Items.Add(Field(row));
        }
        Visibility = Visibility.Visible;
    }

    private Grid Field(PropertyRow row)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var label = new TextBlock { Text = row.Name, ToolTip = row.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        var box = new TextBox { DataContext = row, IsReadOnly = row.ReadOnly };
        box.SetBinding(TextBox.TextProperty, new Binding(nameof(PropertyRow.Draft)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        System.Windows.Controls.Validation.SetErrorTemplate(box, null);
        AutomationProperties.SetName(box, row.Name);
        box.LostFocus += (_, _) => row.Commit();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { row.Commit(); FocusCanvas(); e.Handled = true; }
            else if (e.Key == Key.Escape) { if (row.HasPending || row.HasErrors) row.Revert(); FocusCanvas(); e.Handled = true; }
        };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, FontSize = 11 };
        error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorInk");
        void SyncError()
        {
            error.Visibility = row.HasErrors ? Visibility.Visible : Visibility.Collapsed;
            error.Text = "⚠ " + row.Error;
        }
        row.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(PropertyRow.Error) or nameof(PropertyRow.HasErrors)) SyncError(); };
        SyncError();
        Grid.SetColumn(box, 1);
        Grid.SetRow(error, 1);
        Grid.SetColumn(error, 1);
        grid.Children.Add(label);
        grid.Children.Add(box);
        grid.Children.Add(error);
        return grid;
    }

    private void FocusCanvas()
    {
        for (DependencyObject? d = this; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is FolioHost host) { host.FocusCanvas(); return; }
    }
}
