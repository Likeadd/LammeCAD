using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Carte de propriétés flottante (spec 19 § 6) : visible quand la sélection du folio n'est pas vide (ou épinglée), 3 à 5 champs essentiels tirés de l'inspecteur
/// existant (<see cref="PropertyCardRows"/>, mêmes lignes, mêmes règles de validation et de transaction), lien vers l'inspecteur complet. Elle ne prend jamais le focus
/// du canevas : seuls ses champs le prennent, sur clic. Reçoit le <see cref="FolioViewModel"/> par <c>DataContext</c>.
/// </summary>
public partial class PropertyCard : UserControl
{
    private FolioViewModel? _folio;
    private bool _queued;
    private readonly List<Action> _cleanup = new();   // désabonnements des lignes de l'inspecteur (elles survivent à la carte)

    public PropertyCard()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
        PinIcon.Data = MenuBuilder.IconGeometry("card.pin");
        PinButton.Click += (_, _) => { if (_folio != null) _folio.Owner.Chrome.CardPinned = PinButton.IsChecked == true; };
        AllProperties.Click += (_, _) => _folio?.Owner.ShowPanel?.Invoke("properties");
        ChooseArticle.Click += (_, _) => _folio?.Owner.Registry.Execute("component.article.choose");
        DataContextChanged += (_, e) => Bind(e.NewValue as FolioViewModel);
        Loaded += (_, _) => Bind(DataContext as FolioViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    /// <summary>Champs affichés (zones de saisie), dans l'ordre.</summary>
    internal IReadOnlyList<TextBox> FieldBoxes => Fields.Items.OfType<StackPanel>().SelectMany(g => g.Children.OfType<TextBox>()).ToList();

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
            foreach (var undo in _cleanup) undo();
            _cleanup.Clear();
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
        ApplyDock(chrome.CardPinned);
        bool none = _folio.Selection.Count == 0;
        EmptyText.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        AllProperties.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        var rows = PropertyCardRows.Pick(vm.Properties.Rows);
        CardHeader.Text = TitleOf(_folio);
        AllProperties.Content = Text.Format("chrome.card.all", vm.Properties.Rows.Count);
        AutomationProperties.SetName(AllProperties, (string)AllProperties.Content);
        if (!rows.SequenceEqual(ShownRows))
        {
            foreach (var undo in _cleanup) undo();
            _cleanup.Clear();
            ShownRows = rows;
            Fields.Items.Clear();
            foreach (var row in rows) Fields.Items.Add(Field(row));
        }
        ShowArticle(vm);
        Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Carte épinglée = panneau Propriétés ancré au bord droit sur toute la hauteur (angles droits, filet à gauche, sans ombre) ; sinon carte flottante en haut à droite.
    /// </summary>
    internal bool IsDocked { get; private set; }

    private void ApplyDock(bool docked)
    {
        if (IsDocked == docked && Root.ReadLocalValue(Border.CornerRadiusProperty) != DependencyProperty.UnsetValue) return;
        IsDocked = docked;
        VerticalAlignment = docked ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        Margin = docked ? new Thickness(0) : new Thickness(0, 14, 14, 0);
        Root.CornerRadius = new CornerRadius(docked ? 0 : 12);
        Root.BorderThickness = new Thickness(docked ? 1 : 0, 0, 0, 0);
        Root.Padding = docked ? new Thickness(16, 14, 14, 14) : new Thickness(12, 10, 12, 10);
        if (docked) Root.Effect = null; else Root.SetResourceReference(EffectProperty, "Volt.Shadow");
    }

    /// <summary>Indicateur de la référence affectée à l'élément sélectionné (un seul) : article trouvé (fabricant, référence, désignation) ou absent de la base.</summary>
    private void ShowArticle(MainViewModel vm)
    {
        if (_folio!.Selection.Count != 1 || vm.Doc.Get(_folio.Selection.Ids.First()) is not { } entity || !LammeCAD.Domain.Articles.ProjectArticleRefs.CanHold(entity)) { ArticleInfo.Visibility = ChooseArticle.Visibility = Visibility.Collapsed; return; }
        ChooseArticle.Visibility = vm.ArticleCatalog != null ? Visibility.Visible : Visibility.Collapsed;
        // symbole d'un appareil : la référence est portée par le composant (comme l'affectation et la nomenclature)
        if (entity is LammeCAD.Domain.Entities.SymbolInstance { ComponentId: { } c } && vm.Doc.Get<LammeCAD.Domain.Entities.Component>(c) is { } component) entity = component;
        var info = ArticleIndicator.Describe(LammeCAD.Domain.Articles.ProjectArticleRefs.Read(entity), vm.ArticleCatalog);
        ArticleInfo.Text = info.Message;
        ArticleInfo.SetResourceReference(TextBlock.ForegroundProperty, info.State is ArticleIndicatorState.Unknown ? "Volt.ErrorInk" : "Volt.TextMuted");
        ArticleInfo.Visibility = Visibility.Visible;
    }

    /// <summary>Libellé en français : clé <c>chrome.card.field.&lt;nom&gt;</c> si elle existe (ex. « Tag » → « Repère »), sinon le libellé de l'inspecteur.</summary>
    internal static string LabelOf(PropertyRow row) =>
        Text.Has("chrome.card.field." + row.Name, Text.Current) ? Text.Get("chrome.card.field." + row.Name) : row.Name;

    /// <summary>Booléen de l'inspecteur (affiché « true » / « false ») : case à cocher, jamais le texte brut.</summary>
    internal static bool IsBoolean(PropertyRow row) => row.Text is "true" or "false";

    /// <summary>Titre lisible : « -K1 · Contacteur – bobine » pour un symbole, sinon l'intitulé de l'inspecteur.</summary>
    internal static string TitleOf(FolioViewModel folio)
    {
        var vm = folio.Owner;
        if (folio.Selection.Count == 1 && vm.Doc.Get(folio.Selection.Ids.First()) is SymbolInstance s)
        {
            var name = vm.Catalog.Find(s.SymbolKey)?.Name;
            var tag = string.IsNullOrWhiteSpace(s.Tag) ? "" : (s.Tag.StartsWith('-') ? s.Tag : "-" + s.Tag);
            var title = string.Join(" · ", new[] { tag, name ?? "" }.Where(x => x.Length > 0));
            if (title.Length > 0) return title;
        }
        return string.IsNullOrWhiteSpace(vm.Properties.Header) ? Text.Get("chrome.card.name") : vm.Properties.Header;
    }

    private StackPanel Field(PropertyRow row)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var text = LabelOf(row);
        if (IsBoolean(row))
        {
            var check = new CheckBox { Content = text, IsChecked = row.Text == "true", IsEnabled = !row.ReadOnly, Focusable = false };
            AutomationProperties.SetName(check, text);
            check.Click += (_, _) => row.Text = check.IsChecked == true ? "true" : "false";
            PropertyChangedEventHandler onCheck = (_, e) =>
            {
                if (e.PropertyName == nameof(PropertyRow.Text)) check.IsChecked = row.Text == "true";
                else if (e.PropertyName == nameof(PropertyRow.ReadOnly)) check.IsEnabled = !row.ReadOnly;
            };
            row.PropertyChanged += onCheck;
            _cleanup.Add(() => row.PropertyChanged -= onCheck);
            panel.Children.Add(check);
            return panel;
        }
        var label = new TextBlock { Text = text, ToolTip = text, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 0, 0, 3), FontSize = 11 };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        var box = new TextBox { DataContext = row, IsReadOnly = row.ReadOnly, Style = (Style)Resources["CardField"] };
        box.SetBinding(TextBox.TextProperty, new Binding(nameof(PropertyRow.Draft)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        System.Windows.Controls.Validation.SetErrorTemplate(box, null);
        AutomationProperties.SetName(box, text);
        box.LostFocus += (_, _) => row.Commit();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { row.Commit(); FocusCanvas(); e.Handled = true; }
            else if (e.Key == Key.Escape) { if (row.HasPending || row.HasErrors) row.Revert(); FocusCanvas(); e.Handled = true; }
        };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, FontSize = 11, Margin = new Thickness(2, 2, 0, 0) };
        error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorInk");
        void SyncError()
        {
            error.Visibility = row.HasErrors ? Visibility.Visible : Visibility.Collapsed;
            error.Text = "⚠ " + row.Error;
        }
        PropertyChangedEventHandler onRow = (_, e) =>
        {
            if (e.PropertyName is nameof(PropertyRow.Error) or nameof(PropertyRow.HasErrors)) SyncError();
            else if (e.PropertyName == nameof(PropertyRow.ReadOnly)) box.IsReadOnly = row.ReadOnly;   // la cible devient (non) modifiable : le champ suit
        };
        row.PropertyChanged += onRow;
        _cleanup.Add(() => row.PropertyChanged -= onRow);
        SyncError();
        panel.Children.Add(label);
        panel.Children.Add(box);
        panel.Children.Add(error);
        return panel;
    }

    private void FocusCanvas()
    {
        for (DependencyObject? d = this; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is FolioHost host) { host.FocusCanvas(); return; }
    }
}
