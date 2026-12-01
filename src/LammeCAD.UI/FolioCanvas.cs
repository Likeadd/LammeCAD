using System.Windows;
using System.Windows.Automation;
using LammeCAD.Application.Localization;
using System.Windows.Input;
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
    private readonly System.Windows.Threading.DispatcherTimer _wheelRest = new() { Interval = TimeSpan.FromMilliseconds(200) };

    public FolioCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        AllowDrop = true;
        Cursor = Cursors.Cross;
        DataContextChanged += (_, e) => Bind(e.NewValue as FolioViewModel);
        Loaded += (_, _) => Bind(DataContext as FolioViewModel);
        Unloaded += (_, _) => Bind(null);
        _wheelRest.Tick += (_, _) => { _wheelRest.Stop(); _vm?.EndZoomPreview(); };   // zoom au repos : rendu complet
    }

    private void Bind(FolioViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        _wheelRest.Stop();
        if (_vm != null) { _vm.Redraw -= Repaint; _vm.EndZoomPreview(); }
        _vm = vm;
        if (_vm != null) _vm.Redraw += Repaint;
        UpdateAutomationName();
        InvalidateVisual();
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

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        if (_vm == null) { e.Surface.Canvas.Clear(SkiaSharp.SKColors.Gray); return; }
        _scale = ActualWidth > 0 ? e.Info.Width / ActualWidth : 1;
        _vm.DeviceScale = _scale;
        _vm.Render(e.Surface.Canvas, e.Info.Width, e.Info.Height, _vm.Owner.CanvasTheme(_vm.Owner.Options.Theme));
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
        var (x, y) = Px(e);
        _vm.ZoomPreviewAt(x, y, Math.Pow(1.15, e.Delta / 120.0));
        _wheelRest.Stop(); _wheelRest.Start();
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_vm == null) return;
        Focus();
        if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space)))
        {
            _panning = true; _last = e.GetPosition(this); Cursor = Cursors.SizeAll; CaptureMouse();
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
        else if (e.ChangedButton == MouseButton.Right) _vm.ExitTool();
        e.Handled = true;
    }
}
