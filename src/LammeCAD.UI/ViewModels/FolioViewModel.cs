using LammeCAD.Application.Localization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using SkiaSharp;
using LammeCAD.Application;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>État d'un onglet de folio : caméra, sélection, contexte d'outils, outil courant. L'index spatial et l'accrocheur sont partagés par document.</summary>
public sealed class FolioViewModel : ObservableObject, IDisposable
{
    private readonly MainViewModel _owner;
    private readonly SceneRenderer _renderer;
    private bool _zoomPreview;
    private double _panRestX, _panRestY;
    // zoom animé : facteur restant (logarithme), point d'ancrage écran, repos avant le rendu net
    private double _zoomLeft, _zoomAnchorX, _zoomAnchorY;
    private bool _animating;
    private System.Windows.Threading.DispatcherTimer? _zoomRest;
    // historique de vue (Alt+← / Alt+→) : cadrages successifs, le plus récent en fin de liste
    private readonly List<(Point2 Origin, double Zoom)> _viewBack = new(), _viewForward = new();
    internal const int MaxViewHistory = 50;
    private bool _needsFit = true;
    /// <summary>Recadrage automatique tant que l'utilisateur n'a ni zoomé ni déplacé la vue : la feuille reste centrée quand la zone de dessin change de taille (ouverture, panneaux, fenêtre).</summary>
    private bool _autoFit = true, _fitting;
    private double _fitW, _fitH;
    private Rect2? _focus;
    private string _title = "";
    private int _number;
    private string _name = "";
    private string _cursorText = "X —  Y —";
    private string _snapText = Text.Get("folioviewmodel.003");
    private string _toolName = "";

    public FolioViewModel(MainViewModel owner, Folio folio)
    {
        _owner = owner;
        FolioId = folio.Id;
        Refresh(folio);
        Camera = new Camera();
        Selection = new Selection();
        Selection.Attach(owner.Doc);
        Context = new ToolContext(owner.Doc, Selection, owner.Index, owner.Snapper, folio.Id) { PromptText = owner.PromptText, Tagging = owner.Tagging, Layout = owner.LayoutCmds };
        _renderer = new SceneRenderer(owner.Doc, owner.Index);
        RasterCache = NewCache(null);
        Camera.Changed += OnCamera;
        Selection.Changed += OnRedraw;
        Context.Invalidated += Repaint;
        owner.Doc.Changed += OnDocChanged;
        owner.ApplyToolPrefs(Context);
        Tool = new SelectTool(Context);
        _toolName = Tool.Name;
        Context.Zoom = Camera.Zoom;
    }

    public EntityId FolioId { get; }
    public Camera Camera { get; }
    public Selection Selection { get; }
    public ToolContext Context { get; }
    public Tool Tool { get; private set; }
    public MainViewModel Owner => _owner;

    /// <summary>Changement d'outil courant (barre contextuelle).</summary>
    public event Action? ToolChanged;

    /// <summary>Le dernier onglet ouvert n'est pas fermable.</summary>
    public bool CanCloseTab => _owner.OpenFolios.Count > 1;

    internal void RaiseCanCloseTab() => OnPropertyChanged(nameof(CanCloseTab));
    public double ViewWidth { get; private set; }
    public double ViewHeight { get; private set; }

    /// <summary>Cache raster du contenu de ce folio (ADR-0015) : une image au plus, libérée par <see cref="Dispose"/> (fermeture de l'onglet).</summary>
    public FolioRasterCache RasterCache { get; private set; }

    private FolioRasterCache NewCache(ISurfaceProvider? surfaces) => new(_owner.Doc, _renderer, () => _owner.Index.Catalog, surfaces);

    /// <summary>Tient l'image du folio sur la carte graphique (<paramref name="surfaces"/>), ou de nouveau en mémoire (nul). L'ancienne image est libérée.</summary>
    internal void UseSurfaces(ISurfaceProvider? surfaces)
    {
        RasterCache.Dispose();
        RasterCache = NewCache(surfaces);
    }

    /// <summary>Vrai pendant un zoom molette : l'image en cache est affichée mise à l'échelle jusqu'à <see cref="EndZoomPreview"/>.</summary>
    public bool IsZoomPreview => _zoomPreview;

    /// <summary>Dernière image affichée : vrai si elle venait de l'aperçu de zoom (image en cache mise à l'échelle, pas de rendu).</summary>
    public bool LastFrameWasPreview { get; private set; }

    /// <summary>Demande de repaint adressée au contrôle de rendu.</summary>
    public event Action? Redraw;

    public string Title { get => _title; private set => SetProperty(ref _title, value); }
    public int Number { get => _number; private set => SetProperty(ref _number, value); }
    public string Name => _name;
    public string CursorText { get => _cursorText; private set => SetProperty(ref _cursorText, value); }
    public string SnapText { get => _snapText; private set => SetProperty(ref _snapText, value); }
    public string ToolName { get => _toolName; private set => SetProperty(ref _toolName, value); }

    public void Refresh(Folio f)
    {
        _name = f.Name;
        Number = f.Number;
        Title = $"{LammeCAD.Domain.Dossier.FolioNumbering.Of(_owner.Doc.Info).Label(f)} - {f.Name}";
        OnPropertyChanged(nameof(Name));
    }

    public void Dispose()
    {
        Camera.Changed -= OnCamera;
        Selection.Changed -= OnRedraw;
        Context.Invalidated -= Repaint;
        _owner.Doc.Changed -= OnDocChanged;
        StopZoomAnimation();
        _zoomRest?.Stop();
        Tool.Cancel();
        DropHeldTool();
        RasterCache.Dispose();
    }

    // ---------- outils ----------

    public void SetTool(Tool tool)
    {
        Tool.Cancel();
        DropHeldTool();
        Show(tool);
    }

    private void Show(Tool tool)
    {
        Tool = tool;
        ToolName = tool.Name;
        SnapText = Text.Get("folioviewmodel.003");
        ToolChanged?.Invoke();
        RaiseRedraw();
    }

    // ---------- glisser-déposer d'un symbole ----------

    private Tool? _dragTool;
    /// <summary>Outil mis de côté, intact, pendant le survol d'un glisser.</summary>
    private Tool? _heldTool;

    private void DropHeldTool()
    {
        _heldTool?.Cancel();
        _heldTool = null;
    }

    /// <summary>Entrée d'un glisser sur le canevas : outil d'insertion existant. Faux : clé inconnue ou document en cours d'écriture.</summary>
    public bool BeginSymbolDrag(string? key)
    {
        if (key == null || _owner.Catalog.Find(key) == null || _owner.Doc.InTransaction) return false;
        BeginDrag(new InsertSymbolTool(Context, key));
        return true;
    }

    /// <summary>Entrée d'un glisser de macro (spec 20 § 6) : outil de pose de la macro, valeurs par défaut des variables. Faux : macro introuvable ou document en cours d'écriture.</summary>
    public bool BeginMacroDrag(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || _owner.Doc.InTransaction || _owner.CreateMacroTool(this, name) is not { } tool) return false;
        BeginDrag(tool);
        return true;
    }

    private void BeginDrag(Tool tool)
    {
        if (IsDraggingSymbol) Tool.Cancel();
        else _heldTool = Tool;
        Show(tool);
        _dragTool = Tool;
    }

    public bool IsDraggingSymbol => _dragTool != null && ReferenceEquals(Tool, _dragTool);

    /// <summary>Survol : même accrochage que l'outil d'insertion.</summary>
    public void DragSymbol(Point2 w, ModifierKeys m)
    {
        if (IsDraggingSymbol) PointerMove(w, m);
    }

    /// <summary>Dépôt : un clic de l'outil (une seule étape d'annulation), puis retour à la sélection.</summary>
    public bool DropSymbol(Point2 w, ModifierKeys m)
    {
        if (!IsDraggingSymbol) return false;
        PointerDown(w, m);
        PointerUp(w, m);
        _dragTool = null;
        _owner.ReturnToSelect(this);
        return true;
    }

    /// <summary>Sortie du canevas : outil du glisser annulé, outil précédent repris dans l'état où il était.</summary>
    public void CancelSymbolDrag()
    {
        bool dragging = IsDraggingSymbol;
        _dragTool = null;
        if (!dragging || _heldTool is not { } held) return;
        _heldTool = null;
        Tool.Cancel();
        Show(held);
    }

    /// <summary>Échap / clic droit : annule l'action en cours puis revient à l'outil de sélection.</summary>
    public void ExitTool()
    {
        _owner.ClearTrace();                       // Échap efface aussi le tracé de potentiel (état de vue, wire.trace)
        Tool.KeyDown(ToolKey.Escape);
        if (Tool is SelectTool) Selection.Clear();
        else _owner.ReturnToSelect(this);
        RaiseRedraw();
    }

    public void SendKey(ToolKey key)
    {
        if (key == ToolKey.Escape) { ExitTool(); return; }
        Tool.KeyDown(key);
        RaiseRedraw();
    }

    private PointerInfo Info(Point2 w, ModifierKeys m)
    {
        _owner.Snapper.ObjectTolerance = 8 / Camera.Zoom;
        bool shift = m.HasFlag(ModifierKeys.Shift) || (_owner.OrthoMode && Tool is LineTool or PolylineTool);   // mode ortho : Maj permanent pour Ligne et Polyligne
        return new PointerInfo(w, shift, m.HasFlag(ModifierKeys.Control), m.HasFlag(ModifierKeys.Alt));
    }

    public void PointerDown(Point2 w, ModifierKeys m)
    {
        Tool.PointerDown(Info(w, m));
        if (Tool is LayoutPlaceTool { Completed: true } or PasteTool { Completed: true } or InsertSymbolTool { Completed: true }) _owner.ReturnToSelect(this);   // un objet existant n'est placé qu'une fois ; un collage = un clic
        RaiseRedraw();
    }
    public void PointerUp(Point2 w, ModifierKeys m) { Tool.PointerUp(Info(w, m)); RaiseRedraw(); }

    public void PointerMove(Point2 w, ModifierKeys m)
    {
        Tool.PointerMove(Info(w, m));
        CursorText = LammeCAD.Application.Units.LengthDisplay.Cursor(w.X, w.Y, _owner.DisplayUnit);
        SnapText = Text.Get("folioviewmodel.002") + (Tool.CurrentSnap?.Kind switch
        {
            SnapKind.Grid => Text.Get("x.snap.grid"), SnapKind.Endpoint => Text.Get("folioviewmodel.001"), SnapKind.Midpoint => Text.Get("x.snap.mid"),
            SnapKind.Center => Text.Get("x.snap.center"), SnapKind.Pin => Text.Get("x.snap.pin"), _ => "—",
        });
        RaiseRedraw();
    }

    // ---------- vue ----------

    /// <summary>Zoom molette : la caméra change, l'image en cache est affichée mise à l'échelle (provisoire) jusqu'à <see cref="EndZoomPreview"/>.</summary>
    public void ZoomPreviewAt(double viewX, double viewY, double factor)
    {
        _zoomPreview = true;
        Camera.ZoomAt(viewX, viewY, factor);
    }

    /// <summary>Fin du zoom molette (repos) : rendu complet.</summary>
    public void EndZoomPreview()
    {
        if (!_zoomPreview) return;
        _zoomPreview = false;
        Repaint();
    }

    /// <summary>
    /// Pan en pixels physiques : seule la partie entière est appliquée, le reste est reporté au pan suivant, pour que le cache décale
    /// l'image au lieu de tout rendre (ADR-0015, conséquences).
    /// </summary>
    public void PanByPixels(double dx, double dy)
    {
        StopZoomAnimation();
        _zoomRest?.Stop();
        EndZoomPreview();
        _panRestX += dx; _panRestY += dy;
        double ix = Math.Truncate(_panRestX), iy = Math.Truncate(_panRestY);
        _panRestX -= ix; _panRestY -= iy;
        if (ix != 0 || iy != 0) Camera.PanByPixels(ix, iy);
    }

    public void ZoomBy(double factor) => Camera.ZoomAt(ViewWidth / 2, ViewHeight / 2, factor);

    /// <summary>Pixels physiques par millimètre à 100 % : 1 mm du folio = 1 mm à l'écran (96 ppp × mise à l'échelle Windows).</summary>
    public double PixelsPerMmAt100 => 96 / 25.4 * _deviceScale;

    /// <summary>Zoom en pourcentage de l'échelle réelle.</summary>
    public double ZoomPercent => Camera.Zoom / PixelsPerMmAt100 * 100;

    /// <summary>Durée du repos, après la fin d'un zoom animé, avant le rendu net.</summary>
    internal static readonly TimeSpan ZoomRestDelay = TimeSpan.FromMilliseconds(110);

    /// <summary>
    /// Zoom animé autour d'un point de la vue (molette, boutons) : les demandes successives s'additionnent et la caméra rejoint la cible en quelques images
    /// (aperçu mis à l'échelle depuis le cache), puis rendu net au repos.
    /// </summary>
    public void ZoomSmoothAt(double viewX, double viewY, double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0) return;
        if (!_animating && _zoomRest?.IsEnabled != true) PushView();   // début d'un geste de zoom : une seule entrée d'historique
        _zoomAnchorX = viewX; _zoomAnchorY = viewY;
        _zoomLeft += Math.Log(factor);
        _zoomRest?.Stop();
        if (_animating) return;
        _animating = true;
        System.Windows.Media.CompositionTarget.Rendering += OnZoomFrame;
        OnZoomFrame(this, EventArgs.Empty);   // première image tout de suite : aucune latence perçue
    }

    /// <summary>Applique d'un coup le reste du zoom animé en cours (rendu net au repos inchangé).</summary>
    public void FinishZoomAnimation()
    {
        if (!_animating) return;
        double left = _zoomLeft;
        StopZoomAnimation();
        if (left != 0) ZoomPreviewAt(_zoomAnchorX, _zoomAnchorY, Math.Exp(left));
        (_zoomRest ??= CreateZoomRest()).Start();
    }

    /// <summary>Zoom animé centré sur la vue (boutons, raccourcis).</summary>
    public void ZoomSmooth(double factor) => ZoomSmoothAt(ViewWidth / 2, ViewHeight / 2, factor);

    /// <summary>Zoom animé jusqu'à un pourcentage de l'échelle réelle, centré sur la vue.</summary>
    public void ZoomToPercent(double percent)
    {
        if (!double.IsFinite(percent) || percent <= 0) return;
        double target = Math.Clamp(percent / 100 * PixelsPerMmAt100, Camera.MinZoom, Camera.MaxZoom);
        _zoomLeft = 0;
        ZoomSmooth(target / Camera.Zoom);
    }

    /// <summary>Largeur de page : la largeur de la feuille occupe la vue, le haut de la feuille reste visible.</summary>
    public void ZoomPageWidth()
    {
        if (_owner.Doc.Get<Folio>(FolioId) is not { } f || ViewWidth <= 0) return;
        StopZoomAnimation();
        PushView();
        double w = Math.Max(ViewWidth - (RightInset * _deviceScale), ViewWidth / 2);
        double zoom = Math.Max(w - (2 * FitMargin), 1) / f.Width;
        _autoFit = false;
        Camera.SetView(new Point2(-((w / zoom) - f.Width) / 2, -FitMargin / zoom), zoom);
    }

    private void OnZoomFrame(object? sender, EventArgs e)
    {
        // 35 % du reste par image : ~8 images pour un cran de molette, arrêt net sous 0,2 %
        double step = Math.Abs(_zoomLeft) < 0.002 ? _zoomLeft : _zoomLeft * 0.35;
        _zoomLeft -= step;
        double before = Camera.Zoom;
        ZoomPreviewAt(_zoomAnchorX, _zoomAnchorY, Math.Exp(step));
        if (Camera.Zoom == before) _zoomLeft = 0;   // butée min/max atteinte
        if (_zoomLeft != 0) return;
        StopZoomAnimation();
        _zoomRest ??= CreateZoomRest();
        _zoomRest.Start();
    }

    private System.Windows.Threading.DispatcherTimer CreateZoomRest()
    {
        var t = new System.Windows.Threading.DispatcherTimer { Interval = ZoomRestDelay };
        t.Tick += (_, _) => { t.Stop(); EndZoomPreview(); };
        return t;
    }

    // ---------- historique de vue ----------

    /// <summary>Vrai s'il existe un cadrage précédent (Alt+←).</summary>
    public bool CanViewBack => _viewBack.Count > 0;

    /// <summary>Vrai s'il existe un cadrage suivant (Alt+→).</summary>
    public bool CanViewForward => _viewForward.Count > 0;

    /// <summary>Mémorise le cadrage courant avant un changement de vue (zoom, cadrage, début d'un déplacement) ; vide l'historique « suivant ».</summary>
    public void PushView()
    {
        var v = (Camera.Origin, Camera.Zoom);
        if (_viewBack.Count > 0 && SameView(_viewBack[^1], v)) return;
        _viewBack.Add(v);
        if (_viewBack.Count > MaxViewHistory) _viewBack.RemoveAt(0);
        _viewForward.Clear();
    }

    /// <summary>Revient au cadrage précédent. Faux s'il n'y en a pas.</summary>
    public bool ViewBack() => Travel(_viewBack, _viewForward);

    /// <summary>Repart vers le cadrage suivant. Faux s'il n'y en a pas.</summary>
    public bool ViewForward() => Travel(_viewForward, _viewBack);

    private bool Travel(List<(Point2 Origin, double Zoom)> from, List<(Point2 Origin, double Zoom)> to)
    {
        StopZoomAnimation();
        _zoomRest?.Stop();
        var current = (Camera.Origin, Camera.Zoom);
        while (from.Count > 0 && SameView(from[^1], current)) from.RemoveAt(from.Count - 1);   // entrée identique à la vue actuelle : sautée
        if (from.Count == 0) return false;
        var target = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(current);
        Camera.SetView(target.Origin, target.Zoom);
        EndZoomPreview();
        return true;
    }

    private static bool SameView((Point2 Origin, double Zoom) a, (Point2 Origin, double Zoom) b) =>
        Math.Abs(a.Zoom - b.Zoom) <= 1e-6 * b.Zoom && Math.Abs(a.Origin.X - b.Origin.X) * b.Zoom < 0.5 && Math.Abs(a.Origin.Y - b.Origin.Y) * b.Zoom < 0.5;

    /// <summary>Centre la vue sur un point du folio sans changer le zoom (mini-carte).</summary>
    public void CenterOn(Point2 world)
    {
        StopZoomAnimation();
        Camera.SetView(new Point2(world.X - (ViewWidth / 2 / Camera.Zoom), world.Y - (ViewHeight / 2 / Camera.Zoom)), Camera.Zoom);
    }

    /// <summary>Arrête le zoom animé en cours (la caméra reste où elle est).</summary>
    public void StopZoomAnimation()
    {
        _zoomLeft = 0;
        if (!_animating) return;
        _animating = false;
        System.Windows.Media.CompositionTarget.Rendering -= OnZoomFrame;
    }

    /// <summary>Zoom étendu : cadre toute la feuille.</summary>
    public void ZoomExtents()
    {
        if (_owner.Doc.Get<Folio>(FolioId) is not { } f) return;
        StopZoomAnimation();
        if (!_autoFit) PushView();   // recadrage automatique (taille de la vue) : pas d'historique
        _fitting = true;
        try
        {
            double top = Math.Min(TopInset * _deviceScale, ViewHeight / 4);
            Camera.Fit(new Rect2(0, 0, f.Width, f.Height), Math.Max(ViewWidth - (RightInset * _deviceScale), ViewWidth / 2), Math.Max(ViewHeight - (BottomInset * _deviceScale) - top, ViewHeight / 2), FitMargin);
            // barre contextuelle en haut à gauche : la feuille commence sous elle
            if (top > 0) Camera.SetView(new Point2(Camera.Origin.X, Camera.Origin.Y - (top / Camera.Zoom)), Camera.Zoom);
        }
        finally { _fitting = false; }
        _autoFit = true; _fitW = ViewWidth; _fitH = ViewHeight;
    }

    /// <summary>Cadre une entité (navigation depuis le panneau Résultats). Différé au prochain rendu si la vue n'a pas encore de taille.</summary>
    public void ZoomToEntity(EntityId id) => ZoomToBounds(_owner.Index.BoundsOf(id));

    /// <summary>Cadre un rectangle (navigation « Aller à »).</summary>
    public void ZoomToBounds(Rect2 b)
    {
        if (b.IsEmpty) return;
        _focus = b.Inflate(Math.Max(15, Math.Max(b.Width, b.Height)));
        if (ViewWidth > 0 && ViewHeight > 0) ApplyFocus();
    }

    private void ApplyFocus()
    {
        StopZoomAnimation();
        if (_focus != null && ViewWidth > 0) PushView();
        if (_focus is { } r) { _autoFit = false; Camera.Fit(r, ViewWidth, ViewHeight, FitMargin); }
        _focus = null;
        _needsFit = false;
    }

    /// <remarks><c>display</c> : palette d'affichage à l'écran (fond autour du papier) ; nulle : palette de folio telle quelle (images, exports).</remarks>
    /// <summary>Pixels physiques par pixel logique de la vue (mise à l'échelle Windows), fixé par le canevas avant chaque rendu.</summary>
    public double DeviceScale
    {
        get => _deviceScale;
        set
        {
            double v = double.IsFinite(value) ? Math.Clamp(value, 1, 4) : 1;
            if (Math.Abs(v - _deviceScale) < 1e-9) return;
            _deviceScale = v;
            if (_autoFit) _fitW = -1;   // changement d'écran : recadrer au prochain rendu si la vue n'a pas été déplacée
        }
    }
    private double _deviceScale = 1;

    /// <summary>
    /// Hauteur (pixels logiques) occupée en bas du canevas par le dock d'outils et la surimpression d'état : le cadrage de la feuille la laisse libre, pour que
    /// le dock ne masque jamais le cartouche.
    /// </summary>
    public double BottomInset
    {
        get => _bottomInset;
        set
        {
            double v = double.IsFinite(value) ? Math.Max(0, value) : 0;
            if (Math.Abs(v - _bottomInset) < 0.5) return;
            _bottomInset = v;
            if (_autoFit) { _fitW = -1; Redraw?.Invoke(); }
        }
    }
    private double _bottomInset;

    /// <summary>Hauteur (pixels logiques) occupée en haut du canevas par la barre contextuelle flottante : le cadrage de la feuille la laisse libre.</summary>
    public double TopInset
    {
        get => _topInset;
        set
        {
            double v = double.IsFinite(value) ? Math.Max(0, value) : 0;
            if (Math.Abs(v - _topInset) < 0.5) return;
            _topInset = v;
            if (_autoFit) { _fitW = -1; Redraw?.Invoke(); }
        }
    }
    private double _topInset;

    /// <summary>Largeur (pixels logiques) occupée à droite du canevas par le panneau Propriétés ancré : le cadrage de la feuille la laisse libre.</summary>
    public double RightInset
    {
        get => _rightInset;
        set
        {
            double v = double.IsFinite(value) ? Math.Max(0, value) : 0;
            if (Math.Abs(v - _rightInset) < 0.5) return;
            _rightInset = v;
            if (_autoFit) { _fitW = -1; Redraw?.Invoke(); }
        }
    }
    private double _rightInset;

    /// <summary>Marge autour de la feuille cadrée (24 pixels logiques, règles comprises quand elles sont affichées).</summary>
    private double FitMargin => (24 + (_owner.Options.ShowRulers ? SceneRenderer.RulerSize : 0)) * _deviceScale;

    public void Render(SKCanvas canvas, int w, int h, Theme? display = null)
    {
        ViewWidth = w; ViewHeight = h;
        if (_focus != null && w > 0 && h > 0) ApplyFocus();
        if (_needsFit && w > 0 && h > 0) { _needsFit = false; ZoomExtents(); }
        else if (_autoFit && w > 0 && h > 0 && (w != _fitW || h != _fitH)) ZoomExtents();
        var opt = _owner.Options;
        opt.DeviceScale = _deviceScale;
        var palette = opt.Theme;
        opt.Theme = display ?? palette;   // palette rétablie après le dessin
        try { Paint(canvas, w, h, opt); }
        finally { opt.Theme = palette; }
    }

    private void Paint(SKCanvas canvas, int w, int h, RenderOptions opt)
    {
        LastFrameWasPreview = false;
        if (w <= 0 || h <= 0) { _renderer.Render(canvas, w, h, FolioId, Camera, opt, Selection, Tool); return; }   // vue vide : pas de règles
        if (_zoomPreview && RasterCache.PreviewTransform(FolioId, w, h, Camera, opt) is { } m)
        {
            canvas.Clear(opt.Theme.Background);
            canvas.Save();
            canvas.Concat(ref m);
            RasterCache.DrawCached(canvas, FolioId);
            canvas.Restore();
            LastFrameWasPreview = true;
        }
        else
        {
            RasterCache.DrawContent(canvas, FolioId, w, h, Camera, opt);
        }
        _renderer.RenderOverlay(canvas, FolioId, Camera, opt, Selection, Tool);
        _renderer.RenderRulers(canvas, w, h, FolioId, Camera, opt);
    }

    private void OnCamera(object? s, EventArgs e) { if (!_fitting) _autoFit = false; Context.Zoom = Camera.Zoom; Repaint(); }
    private void OnRedraw(object? s, EventArgs e) => Repaint();
    private void OnDocChanged(object? s, LammeCAD.Application.Documents.DocumentChangedEventArgs e) => Repaint();   // la révision invalide l'image

    /// <summary>
    /// Demande externe (options, catalogue, résultats recalculés…) : l'image en cache est libérée par prudence, car un changement hors clé
    /// du cache (catalogue modifié en place, catalogue d'articles) ne serait pas détecté (ADR-0015).
    /// </summary>
    public void RaiseRedraw()
    {
        RasterCache.Release(FolioId);
        Repaint();
    }

    /// <summary>Calque d'interaction seul changé (pastilles d'anomalies…) : repaint sans libérer l'image du contenu en cache.</summary>
    public void RepaintOverlay() => Repaint();

    private void Repaint() => Redraw?.Invoke();
}
