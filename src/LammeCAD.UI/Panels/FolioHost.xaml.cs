using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Contenu d'un onglet de document : le canevas du folio et ses surimpressions. En habillage classique, la barre contextuelle reste en haut à gauche ; en habillage
/// épuré (spec 19) elle devient une mini-barre flottante au-dessus de la sélection (masquée sans sélection, pendant un glisser et pendant un zoom), accompagnée
/// de la carte de propriétés, du dock d'outils et de la surimpression d'état. Aucune surimpression ne change la taille du canevas.
/// </summary>
public partial class FolioHost : UserControl
{
    /// <summary>Mouvement du pointeur, en pixels, à partir duquel un appui devient un glisser.</summary>
    private const double DragThreshold = 4;

    private FolioViewModel? _folio;
    private bool _queued, _pressed, _dragging;
    private Point _pressAt;
    private (int Selected, double Zoom, double Ox, double Oy, double W, double H, int Revision, string Tool, bool Busy) _signature;

    public FolioHost()
    {
        InitializeComponent();
        // gestionnaires « même si traité » : le canevas marque ses événements de souris comme traités
        Canvas.AddHandler(MouseDownEvent, new MouseButtonEventHandler(OnCanvasDown), handledEventsToo: true);
        Canvas.AddHandler(MouseMoveEvent, new MouseEventHandler(OnCanvasMove), handledEventsToo: true);
        Canvas.AddHandler(MouseUpEvent, new MouseButtonEventHandler((_, _) => EndPress()), handledEventsToo: true);
        OverlayVariant.Click += (_, _) => { if (_folio != null) VariantMenu.Open(OverlayVariant, _folio.Owner); };
        OverlayObjects.Click += (_, _) => { if (_folio != null) { _folio.Owner.ObjectSnapEnabled = !_folio.Owner.ObjectSnapEnabled; UpdateFloating(); } };
        Canvas.LostMouseCapture += (_, _) => EndPress();
        Canvas.SizeChanged += (_, _) => Queue(force: true);
        BottomRow.SizeChanged += (_, _) => { if (_folio != null) _folio.BottomInset = BottomRow.ActualHeight + BottomRow.Margin.Bottom; PlaceMap(); };
        Card.SizeChanged += (_, _) => SyncRightInset();
        Toolbar.SizeChanged += (_, _) => SyncTopInset();
        Toolbar.IsVisibleChanged += (_, _) => SyncTopInset();
        Card.IsVisibleChanged += (_, _) => SyncRightInset();
        // la surimpression « position » vit même quand la barre d'état est masquée : le pointeur est relu ici
        Canvas.MouseMove += (_, e) =>
        {
            if (DataContext is FolioViewModel f && f.Owner.Chrome.IsEpure)
                f.Owner.StatusBarState.SetCursor(f, StatusPanel.WorldAt(f, e.GetPosition(Canvas), VisualTreeHelper.GetDpi(Canvas).PixelsPerDip));
        };
        DataContextChanged += (_, e) => Bind(e.NewValue as FolioViewModel);
        Loaded += (_, _) => Bind(DataContext as FolioViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    /// <summary>Rend le focus au canevas (fin de saisie dans la carte de propriétés).</summary>
    internal void FocusCanvas() => Canvas.Focus();

    /// <summary>Un glisser (appui puis déplacement) est en cours sur le canevas.</summary>
    internal bool IsDragging => _dragging;

    /// <summary>Barre contextuelle (classique : haut gauche ; épuré : mini-barre flottante).</summary>
    internal ContextToolbar MiniBar => Toolbar;

    internal PropertyCard PropertyCardView => Card;
    internal ToolDock Dock => ToolDock;

    private void Bind(FolioViewModel? folio)
    {
        if (ReferenceEquals(_folio, folio)) return;
        if (_folio != null)
        {
            StopGpu();
            _folio.Redraw -= OnRedraw;
            _folio.ToolChanged -= OnToolChanged;
            _folio.Selection.Changed -= OnSelectionChanged;
            _folio.Owner.Chrome.PropertyChanged -= OnChromeChanged;
            _folio.Owner.PropertyChanged -= OnOwnerChanged;
        }
        _folio = folio;
        Map.Folio = folio;
        if (_folio == null) return;
        _folio.Owner.PropertyChanged += OnOwnerChanged;
        _folio.Redraw += OnRedraw;
        _folio.ToolChanged += OnToolChanged;
        _folio.Selection.Changed += OnSelectionChanged;
        _folio.Owner.Chrome.PropertyChanged += OnChromeChanged;
        _folio.BottomInset = BottomRow.ActualHeight + BottomRow.Margin.Bottom;
        SyncRightInset();
        SyncTopInset();
        UpdateFloating();
        UpdateGpu();
    }

    // ---------- carte graphique (ADR-0024) ----------

    /// <summary>Pose ou retire la couche dessinée par la carte graphique selon le réglage. Tout refus ramène au dessin habituel, avec un message.</summary>
    private void UpdateGpu()
    {
        if (_folio == null) return;
        if (!_folio.Owner.GpuCanvas) { StopGpu(); return; }
        if (Canvas.GpuLayer != null) return;
        var layer = GpuCanvasLayer.TryCreate(Canvas.PaintTo, OnGpuFailed, out var reason);
        if (layer == null) { OnGpuFailed(reason); return; }
        Layers.Children.Insert(0, layer);
        _folio.UseSurfaces(layer);
        Canvas.GpuLayer = layer;
    }

    private void StopGpu()
    {
        if (Canvas.GpuLayer is not { } layer) return;
        Canvas.GpuLayer = null;
        _folio?.UseSurfaces(null);
        Layers.Children.Remove(layer);
        layer.Dispose();
    }

    /// <summary>Carte absente ou en panne : le réglage est coupé (toutes les vues reviennent au dessin habituel) et le motif va au journal.</summary>
    private void OnGpuFailed(string reason)
    {
        var owner = _folio?.Owner;
        StopGpu();
        if (owner == null) return;
        owner.GpuCanvas = false;
        owner.Log(Text.Format("gpu.failed", reason));
    }

    /// <summary>Barre contextuelle visible : le cadrage de la feuille commence sous elle.</summary>
    private void SyncTopInset()
    {
        if (_folio != null) _folio.TopInset = Toolbar.IsVisible ? Toolbar.ActualHeight + Toolbar.Margin.Top : 0;
    }

    /// <summary>Panneau Propriétés ancré : le cadrage de la feuille et la rangée du bas (dock, état) s'arrêtent à son bord gauche.</summary>
    private void SyncRightInset()
    {
        double inset = Card.IsVisible && Card.IsDocked ? Card.ActualWidth : 0;
        BottomRow.Margin = new Thickness(14, 0, 14 + inset, 12);
        if (_folio != null) _folio.RightInset = inset;
        PlaceMap();
    }

    private void OnOwnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.MiniMapVisible)) Queue(force: true);
        else if (e.PropertyName == nameof(MainViewModel.GpuCanvas)) UpdateGpu();
    }

    /// <summary>Mini-carte au-dessus de la rangée du bas, à gauche du panneau Propriétés ancré.</summary>
    private void PlaceMap()
    {
        double inset = Card.IsVisible && Card.IsDocked ? Card.ActualWidth : 0;
        Map.Margin = new Thickness(0, 0, 14 + inset, BottomRow.ActualHeight + BottomRow.Margin.Bottom + 8);
    }

    private void OnRedraw() => Queue(force: false);
    private void OnToolChanged() => Queue(force: true);
    private void OnSelectionChanged(object? sender, EventArgs e) => Queue(force: true);

    private void OnChromeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChromeViewModel.IsEpure) or nameof(ChromeViewModel.ShowDock) or nameof(ChromeViewModel.ShowMiniBar)) Queue(force: true);
    }

    // ---------- glisser ----------

    private void OnCanvasDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = true;
        _dragging = false;
        _pressAt = e.GetPosition(Canvas);
    }

    private void OnCanvasMove(object sender, MouseEventArgs e)
    {
        if (!_pressed || _dragging) return;
        if (e.LeftButton != MouseButtonState.Pressed && e.MiddleButton != MouseButtonState.Pressed && e.RightButton != MouseButtonState.Pressed) { EndPress(); return; }
        var p = e.GetPosition(Canvas);
        if (Math.Abs(p.X - _pressAt.X) < DragThreshold && Math.Abs(p.Y - _pressAt.Y) < DragThreshold) return;
        _dragging = true;
        UpdateFloating();
    }

    private void EndPress()
    {
        bool was = _dragging;
        _pressed = _dragging = false;
        if (was) Queue(force: true);
    }

    // ---------- éléments flottants ----------

    /// <summary>Une seule mise à jour par rafale de notifications ; sans changement de la sélection, de la caméra, du document ou de l'outil, rien n'est recalculé.</summary>
    private void Queue(bool force)
    {
        if (force) _signature = default;
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; UpdateFloating(); }, DispatcherPriority.Render);
    }

    private void UpdateFloating()
    {
        if (_folio == null) return;
        var folio = _folio;
        var chrome = folio.Owner.Chrome;
        ToolDock.Visibility = chrome.IsEpure && chrome.ShowDock ? Visibility.Visible : Visibility.Collapsed;
        OverlayObjectsText.Text = Text.Get(folio.Owner.ObjectSnapEnabled ? "chrome.overlay.objects.on" : "chrome.overlay.objects.off");
        bool empty = chrome.IsEpure && !folio.Owner.Index.Query(folio.FolioId, new Rect2(-1e7, -1e7, 2e7, 2e7)).Any();
        Map.Visibility = folio.Owner.MiniMapVisible && !empty ? Visibility.Visible : Visibility.Collapsed;
        UpdateMiniBar(chrome);
    }

    private void UpdateMiniBar(ChromeViewModel chrome)
    {
        var folio = _folio!;
        if (!chrome.IsEpure)
        {
            Toolbar.Floating = false;
            Toolbar.Visibility = Visibility.Visible;
            Toolbar.Margin = new Thickness(28, 28, 8, 0);
            _signature = default;
            return;
        }
        Toolbar.Floating = true;
        bool busy = _dragging || folio.IsZoomPreview;
        var cam = folio.Camera;
        var sig = (folio.Selection.Count, cam.Zoom, cam.Origin.X, cam.Origin.Y, Canvas.ActualWidth, Canvas.ActualHeight, folio.Owner.Doc.Revision, folio.Tool.Id, busy);
        if (sig.Equals(_signature)) return;
        _signature = sig;

        bool select = folio.Tool.Id == "select";
        if (!chrome.ShowMiniBar || busy || (select && folio.Selection.Count == 0))
        {
            Toolbar.Visibility = Visibility.Collapsed;
            return;
        }
        Toolbar.MaxWidth = Math.Max(120, Canvas.ActualWidth - 16);
        if (Toolbar.CommandIds.Count == 0) { Toolbar.Visibility = Visibility.Collapsed; return; }
        Toolbar.Visibility = Visibility.Visible;
        if (folio.Selection.Count == 0)
        {
            // outil de dessin sans sélection : ses options (accrochage…) restent atteignables à l'emplacement habituel
            Toolbar.Margin = new Thickness(28, 28, 8, 0);
            return;
        }
        if (SelectionOnScreen() is not { } sel) { Toolbar.Visibility = Visibility.Collapsed; return; }
        Toolbar.Margin = new Thickness(0);   // DesiredSize inclut la marge : mesurer sans elle
        Toolbar.Measure(new Size(Toolbar.MaxWidth, double.PositiveInfinity));
        var (x, y) = FloatingPlacement.AboveSelection(sel.X, sel.Y, sel.Width, sel.Height, Toolbar.DesiredSize.Width, Toolbar.DesiredSize.Height,
            Canvas.ActualWidth, Canvas.ActualHeight);
        Toolbar.Margin = new Thickness(x, y, 0, 0);
    }

    /// <summary>Rectangle écran (pixels indépendants de l'appareil, repère du canevas) qui enveloppe la sélection ; nul si aucune entité n'a de boîte.</summary>
    internal Rect? SelectionOnScreen()
    {
        var folio = _folio!;
        Rect2? union = null;
        foreach (var id in folio.Selection.Ids)
        {
            var b = folio.Owner.Index.BoundsOf(id);
            if (b.IsEmpty) continue;
            union = union is { } u ? Rect2.FromPoints(new Point2(Math.Min(u.X, b.X), Math.Min(u.Y, b.Y)), new Point2(Math.Max(u.Right, b.Right), Math.Max(u.Bottom, b.Bottom))) : b;
        }
        if (union is not { } r) return null;
        double scale = VisualTreeHelper.GetDpi(Canvas).PixelsPerDip;
        var (x1, y1) = folio.Camera.WorldToView(new Point2(r.X, r.Y));
        var (x2, y2) = folio.Camera.WorldToView(new Point2(r.Right, r.Bottom));
        return new Rect(new Point(Math.Min(x1, x2) / scale, Math.Min(y1, y2) / scale), new Point(Math.Max(x1, x2) / scale, Math.Max(y1, y2) / scale));
    }
}
