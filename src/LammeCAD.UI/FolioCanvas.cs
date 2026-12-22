using System.Windows;
using System.Windows.Automation;
using LammeCAD.Application.Localization;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SkiaSharp.Views.Desktop;
using LammeCAD.Application.Commands;
using SkiaSharp.Views.WPF;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Hôte de rendu d'un folio : peint via le cache raster du folio (<c>FolioRasterCache</c>, ADR-0015) et traduit la souris en <c>PointerInfo</c> / navigation.</summary>
public sealed class FolioCanvas : SKElement
{
    private FolioViewModel? _vm;
    private double _scale = 1;
    private bool _panning;
    private System.Windows.Point _last;

    public FolioCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        AllowDrop = true;
        Cursor = Cursors.Cross;
        DataContextChanged += (_, e) => Bind(e.NewValue as FolioViewModel);
        Loaded += (_, _) => Bind(DataContext as FolioViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    private void Bind(FolioViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm != null) { _vm.Redraw -= Repaint; _vm.Owner.CanvasMenuRequested -= OnMenuKey; _vm.StopZoomAnimation(); _vm.EndZoomPreview(); }
        _vm = vm;
        if (_vm != null) _vm.Redraw += Repaint;
        if (vm != null) { vm.Owner.CanvasMenuRequested -= OnMenuKey; vm.Owner.CanvasMenuRequested += OnMenuKey; }
        UpdateAutomationName();
        InvalidateVisual();
    }

    /// <summary>Maj+F10 : seul le canevas du folio actif ouvre le menu, au centre de la vue.</summary>
    private void OnMenuKey()
    {
        if (_vm == null || !ReferenceEquals(_vm.Owner.ActiveFolio, _vm) || !IsVisible) return;
        if (_vm.Tool is not LammeCAD.Application.Tools.SelectTool)
        {
            var m = BuildMenu(_vm.Owner, _vm.Owner.ContextCommands(_vm, null));
            if (m.Items.Count > 0) { m.PlacementTarget = this; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Center; m.IsOpen = true; }
            return;
        }
        OpenContextMenu(new System.Windows.Point(ActualWidth / 2, ActualHeight / 2));
    }

    private void Repaint() { UpdateAutomationName(); InvalidateVisual(); }

    /// <summary>Nom d'automatisation : folio affiché et nombre d'éléments sélectionnés (lecteurs d'écran).</summary>
    private void UpdateAutomationName() =>
        AutomationProperties.SetName(this, _vm == null ? "" : AutomationName(_vm.Name, _vm.Selection.Count));

    internal static string AutomationName(string folioName, int selected) => Text.Format("a11y.canvas", folioName, selected);

    // ---------- glisser-déposer d'un symbole (spec 18 § 7) ----------

    /// <summary>Survol d'un glisser : nul si les données ne sont pas un symbole (le dépôt reste à la fenêtre), sinon l'effet accepté.</summary>
    internal DragDropEffects? SymbolOver(IDataObject data, System.Windows.Point position, ModifierKeys modifiers)
    {
        bool symbol = data.GetDataPresent(DragFormats.SymbolKey), macro = !symbol && data.GetDataPresent(DragFormats.MacroName);
        if (!symbol && !macro) return null;
        if (_vm == null) return DragDropEffects.None;
        if (!_vm.IsDraggingSymbol && !(symbol ? _vm.BeginSymbolDrag(data.GetData(DragFormats.SymbolKey) as string) : _vm.BeginMacroDrag(data.GetData(DragFormats.MacroName) as string)))
            return DragDropEffects.None;
        _vm.DragSymbol(_vm.Camera.ViewToWorld(position.X * _scale, position.Y * _scale), modifiers);
        return DragDropEffects.Copy;
    }

    internal void SymbolLeave() => _vm?.CancelSymbolDrag();

    private void HandleDrag(DragEventArgs e)
    {
        if (SymbolOver(e.Data, e.GetPosition(this), Keyboard.Modifiers) is not { } effects) return;
        e.Effects = effects;
        e.Handled = true;
    }

    protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); HandleDrag(e); }
    protected override void OnDragOver(DragEventArgs e) { base.OnDragOver(e); HandleDrag(e); }
    protected override void OnDragLeave(DragEventArgs e) { base.OnDragLeave(e); SymbolLeave(); }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        HandleDrag(e);
        if (!e.Handled || e.Effects == DragDropEffects.None || _vm == null) return;
        var p = e.GetPosition(this);
        _vm.Owner.ActiveFolio = _vm;
        if (_vm.DropSymbol(_vm.Camera.ViewToWorld(p.X * _scale, p.Y * _scale), Keyboard.Modifiers)) Focus();
    }

    /// <summary>Couche placée sous le canevas et dessinée par la carte graphique ; nulle : le canevas se dessine lui-même (ADR-0024).</summary>
    internal GpuCanvasLayer? GpuLayer
    {
        get => _gpu;
        set { _gpu = value; InvalidateVisual(); }
    }
    private GpuCanvasLayer? _gpu;

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (_gpu == null) { base.OnRender(drawingContext); return; }
        // Le canevas reste transparent, mais reçoit toujours la souris ; le dessin est sous lui.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new System.Windows.Rect(RenderSize));
        _gpu.Refresh();
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        PaintTo(e.Surface.Canvas, e.Info.Width, e.Info.Height);
    }

    /// <summary>Dessin du folio, commun au rendu en mémoire et à la carte graphique (tailles en pixels de l'écran).</summary>
    internal void PaintTo(SkiaSharp.SKCanvas canvas, int widthPx, int heightPx)
    {
        if (_vm == null) { canvas.Clear(SkiaSharp.SKColors.Gray); return; }
        _scale = ActualWidth > 0 ? widthPx / ActualWidth : 1;
        _vm.DeviceScale = _scale;
        _vm.Render(canvas, widthPx, heightPx, _vm.Owner.CanvasTheme(_vm.Owner.Options.Theme));
    }

    private (double X, double Y) Px(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        return (p.X * _scale, p.Y * _scale);
    }

    private LammeCAD.Domain.Geometry.Point2 World(MouseEventArgs e)
    {
        var (x, y) = Px(e);
        return _vm!.Camera.ViewToWorld(x, y);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_vm == null) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            _vm.PanByPixels(e.Delta * _scale, 0);   // Maj + molette : défilement horizontal
        else
        {
            var (x, y) = Px(e);
            _vm.ZoomSmoothAt(x, y, Math.Pow(1.2, e.Delta / 120.0));   // zoom animé autour du curseur
        }
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_vm == null) return;
        Focus();
        if (e.ChangedButton == MouseButton.Middle && e.ClickCount == 2) { _vm.ZoomExtents(); e.Handled = true; return; }   // double clic molette : zoom étendu
        if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space)))
        {
            _panning = true; _last = e.GetPosition(this); Cursor = Cursors.SizeAll; CaptureMouse();
            _vm.PushView();   // début d'un déplacement : Alt+← y revient
        }
        else if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2 && Keyboard.Modifiers == ModifierKeys.None && _vm.Tool is LammeCAD.Application.Tools.SelectTool)
        {
            // double-clic : propriétés de l'objet visé ; ouverture différée pour que le relâchement du bouton arrive avant la fenêtre
            var (vm, at) = (_vm, World(e));
            Dispatcher.BeginInvoke(() => vm.Owner.OpenPropertiesAt(vm, at), System.Windows.Threading.DispatcherPriority.Input);
        }
        else if (e.ChangedButton == MouseButton.Left)
        {
            CaptureMouse();
            _vm.PointerDown(World(e), Keyboard.Modifiers);
        }
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_vm == null) return;
        if (_panning)
        {
            var p = e.GetPosition(this);
            _vm.PanByPixels((p.X - _last.X) * _scale, (p.Y - _last.Y) * _scale);   // pixels entiers : décalage du cache
            _last = p;
        }
        else _vm.PointerMove(World(e), Keyboard.Modifiers);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_vm == null) return;
        if (_panning && e.ChangedButton is MouseButton.Middle or MouseButton.Left)
        {
            _panning = false; Cursor = Cursors.Cross; ReleaseMouseCapture();
        }
        else if (e.ChangedButton == MouseButton.Left)
        {
            ReleaseMouseCapture();
            _vm.PointerUp(World(e), Keyboard.Modifiers);
        }
        else if (e.ChangedButton == MouseButton.Right)
        {
            if (_vm.Tool is LammeCAD.Application.Tools.SelectTool) OpenContextMenu(e.GetPosition(this));
            else _vm.ExitTool();   // outil en cours : le clic droit le quitte (habitude CAO)
        }
        e.Handled = true;
    }

    // ---------- menu du clic droit (selon l'objet visé) ----------

    /// <summary>Ouvre le menu contextuel au point donné (pixels logiques du canevas) : l'objet visé est sélectionné s'il ne l'était pas.</summary>
    internal ContextMenu? OpenContextMenu(System.Windows.Point at)
    {
        if (_vm == null) return null;
        var vm = _vm;
        var world = vm.Camera.ViewToWorld(at.X * _scale, at.Y * _scale);
        var hit = vm.Owner.Index.HitTest(vm.FolioId, world, vm.Context.PickToleranceMm);
        if (hit is { } id) { if (!vm.Selection.Contains(id)) vm.Selection.Set(new[] { id }); }
        else vm.Selection.Clear();
        vm.RaiseRedraw();
        var menu = BuildMenu(vm.Owner, vm.Owner.ContextCommands(vm, hit));
        if (menu.Items.Count == 0) return null;
        menu.PlacementTarget = this;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.RelativePoint;
        menu.HorizontalOffset = at.X; menu.VerticalOffset = at.Y;
        menu.Closed += (_, _) => Focus();
        menu.IsOpen = true;
        return menu;
    }

    internal static ContextMenu BuildMenu(MainViewModel owner, IReadOnlyList<string> ids)
    {
        var menu = new ContextMenu();
        foreach (var id in ids)
        {
            if (id == "-") { menu.Items.Add(new Separator()); continue; }
            if (id == MainViewModel.RecentSymbolsMarker)
            {
                var sub = new MenuItem { Header = Text.Get("ctxmenu.recent.symbols") };
                foreach (var (cmd, name) in owner.RecentSymbolEntries()) sub.Items.Add(Item(owner, cmd, name));
                sub.IsEnabled = sub.Items.Count > 0;
                menu.Items.Add(sub);
                continue;
            }
            menu.Items.Add(Item(owner, id, null));
        }
        return menu;
    }

    private static MenuItem Item(MainViewModel owner, string id, string? header)
    {
        var item = new MenuItem
        {
            Header = header ?? owner.Registry.Title(id),
            InputGestureText = owner.Registry.ShortcutOf(id) ?? "",
            IsEnabled = owner.Registry.CanExecute(id),
            Tag = id,
        };
        if (System.Windows.Application.Current?.TryFindResource("Icon." + id) is System.Windows.Media.Geometry g)
        {
            var path = new System.Windows.Shapes.Path { Data = g, Width = 16, Height = 16, StrokeThickness = 1.3, Stretch = System.Windows.Media.Stretch.Uniform };
            path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Volt.Text");
            item.Icon = path;
        }
        item.Click += (_, _) => owner.Guard(() => owner.Registry.Execute(id));
        return item;
    }
}
