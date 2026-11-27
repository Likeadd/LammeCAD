using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using VoltCAD.Application.Localization;
using VoltCAD.Application.Tools;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI.Panels;

/// <summary>
/// Barre contextuelle du canevas (spec 18 § 7) : commandes de l'outil courant (<see cref="ContextToolbarCatalog"/>) et cases d'accrochage,
/// sur une ligne ; ce qui ne tient pas passe dans « Plus ». Reçoit le <see cref="FolioViewModel"/> par <c>DataContext</c>.
/// </summary>
public partial class ContextToolbar : UserControl
{
    private const string SnapId = "view.snap.toggle";

    private readonly Menu _more = new() { IsMainMenu = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly MenuItem _moreRoot = new();
    private ResourceDictionary? _icons;
    private FolioViewModel? _folio;
    private bool _moreQueued;

    public ContextToolbar()
    {
        InitializeComponent();
        _moreRoot.Header = Text.Get("ctx.more");
        AutomationProperties.SetName(_moreRoot, Text.Get("ctx.more"));
        _more.Items.Add(_moreRoot);
        GridSnapBox = Box("ctx.snap.grid", "ctx.snap.grid.tip");
        ObjectSnapBox = Box("ctx.snap.objects", "ctx.snap.objects.tip");
        GridSnapBox.Click += (_, _) => { _folio?.Owner.Registry.Execute(SnapId); SyncChecks(); };
        ObjectSnapBox.Click += (_, _) =>
        {
            if (_folio != null) _folio.Owner.ObjectSnapEnabled = ObjectSnapBox.IsChecked == true;
        };
        Row.OverflowChanged += QueueMore;
        DataContextChanged += (_, e) => Bind(e.NewValue as FolioViewModel);
        Loaded += (_, _) => Bind(DataContext as FolioViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    private bool _floating;

    /// <summary>Mini-barre flottante (habillage épuré) : actions de l'outil ou de la sélection seulement, sans bordure, coins de 8 px, ombre douce.</summary>
    internal bool Floating
    {
        get => _floating;
        set
        {
            if (_floating == value) return;
            _floating = value;
            Frame.BorderThickness = new Thickness(value ? 0 : 1);
            Frame.CornerRadius = new CornerRadius(value ? 8 : 4);
            Frame.Padding = value ? new Thickness(5, 3, 5, 3) : new Thickness(3, 1, 3, 1);
            Frame.Effect = value ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.28, Color = System.Windows.Media.Colors.Black } : null;
            Rebuild();
        }
    }

    internal CheckBox GridSnapBox { get; }
    internal CheckBox ObjectSnapBox { get; }

    /// <summary>Commandes montrées pour l'outil courant.</summary>
    internal IReadOnlyList<string> CommandIds { get; private set; } = Array.Empty<string>();

    private static CheckBox Box(string textKey, string tipKey)
    {
        var box = new CheckBox { Content = Text.Get(textKey), ToolTip = Text.Get(tipKey), Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, Text.Get(tipKey));
        return box;
    }

    private void Bind(FolioViewModel? folio)
    {
        if (ReferenceEquals(_folio, folio)) return;
        if (_folio != null)
        {
            _folio.ToolChanged -= Rebuild;
            _folio.Redraw -= SyncChecks;
            _folio.Owner.MenusChanged -= Rebuild;
        }
        _folio = folio;
        if (_folio == null) return;
        _folio.ToolChanged += Rebuild;
        _folio.Redraw += SyncChecks;
        _folio.Owner.MenusChanged += Rebuild;
        Rebuild();
    }

    private void Rebuild()
    {
        if (_folio == null) return;
        var vm = _folio.Owner;
        _icons ??= MenuBuilder.LoadIcons();
        CommandIds = _floating ? ContextToolbarCatalog.ForFloating(_folio.Tool.Id) : ContextToolbarCatalog.For(_folio.Tool.Id);
        Row.Children.Clear();
        foreach (var id in CommandIds)
        {
            if (id == SnapId)
            {
                Row.Children.Add(GridSnapBox);
                Row.Children.Add(ObjectSnapBox);
            }
            else if (vm.Registry.Find(id) != null) Row.Children.Add(MenuBuilder.BuildCommandButton(vm, _icons, id));
        }
        Row.Overflow = _more;
        Row.Children.Add(_more);
        SyncChecks();
        Row.InvalidateMeasure();
        QueueMore();
    }

    private void SyncChecks()
    {
        if (_folio == null) return;
        GridSnapBox.IsChecked = _folio.Owner.Snapper.GridEnabled;
        ObjectSnapBox.IsChecked = _folio.Owner.Snapper.ObjectSnapEnabled;
    }

    private void QueueMore()
    {
        if (_moreQueued) return;
        _moreQueued = true;
        Dispatcher.BeginInvoke(BuildMore, DispatcherPriority.Loaded);   // hors de la passe de mise en page
    }

    private void BuildMore()
    {
        _moreQueued = false;
        if (_folio == null) return;
        var vm = _folio.Owner;
        _moreRoot.Items.Clear();
        foreach (var element in Row.Children.OfType<FrameworkElement>().Where(c => Row.Hidden.Contains(c)))
        {
            if (element is Button { Tag: string id }) _moreRoot.Items.Add(MenuBuilder.MakeItem(vm, id, _icons!));
            else if (element is CheckBox box)
            {
                var item = new MenuItem { Header = AutomationProperties.GetName(box), IsChecked = box.IsChecked == true };
                AutomationProperties.SetName(item, AutomationProperties.GetName(box));
                item.Click += (_, _) =>
                {
                    box.IsChecked = box.IsChecked != true;
                    box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    QueueMore();
                };
                _moreRoot.Items.Add(item);
            }
        }
    }
}
