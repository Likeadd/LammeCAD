using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;
using SkiaSharp;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Mini-carte du folio (bas droite du canevas) : vignette de la feuille et cadre de la zone visible. Clic ou glisser : centre la vue sur ce point, sans
/// changer le zoom. La vignette est recalculée au plus une fois par rafale de modifications du document ; le cadre suit la caméra en continu.
/// </summary>
public sealed class MiniMap : Border
{
    /// <summary>Largeur de la vignette en pixels logiques.</summary>
    internal const double ThumbWidth = 180;

    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly Rectangle _view = new() { StrokeThickness = 1.5, IsHitTestVisible = false };
    private readonly Canvas _layer = new() { ClipToBounds = true };
    private readonly System.Windows.Threading.DispatcherTimer _thumbTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private FolioViewModel? _folio;
    private long _thumbRevision = -1;
    private bool _dragging;

    public MiniMap()
    {
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(4);
        Cursor = Cursors.Hand;
        SetResourceReference(BackgroundProperty, "Volt.Surface");
        SetResourceReference(BorderBrushProperty, "Volt.Border");
        _view.SetResourceReference(Shape.StrokeProperty, "Volt.Accent");
        _view.Fill = new SolidColorBrush(Color.FromArgb(0x22, 0x3B, 0x82, 0xF6));
        _layer.Children.Add(_image);
        _layer.Children.Add(_view);
        Child = _layer;
        ToolTip = Text.Get("minimap.tip");
        System.Windows.Automation.AutomationProperties.SetName(this, Text.Get("minimap.name"));
        _thumbTimer.Tick += (_, _) => { _thumbTimer.Stop(); RenderThumb(); };
        Unloaded += (_, _) => _thumbTimer.Stop();
    }

    /// <summary>Folio suivi (nul : rien).</summary>
    public FolioViewModel? Folio
    {
        get => _folio;
        set
        {
            if (ReferenceEquals(_folio, value)) return;
            if (_folio != null) { _folio.Camera.Changed -= OnCamera; _folio.Owner.Doc.Changed -= OnDoc; }
            _folio = value;
            _thumbRevision = -1;
            if (_folio != null) { _folio.Camera.Changed += OnCamera; _folio.Owner.Doc.Changed += OnDoc; }
            RenderThumb();
        }
    }

    private void OnDoc(object? sender, EventArgs e) { if (IsVisible) { _thumbTimer.Stop(); _thumbTimer.Start(); } }
    private void OnCamera(object? sender, EventArgs e) => UpdateFrame();

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsVisibleProperty && IsVisible && _folio != null && _thumbRevision != _folio.Owner.Doc.Revision) RenderThumb();
    }

    /// <summary>Taille de la feuille, en mm (nulle si le folio a disparu).</summary>
    private (double W, double H)? Sheet() => _folio?.Owner.Doc.Get<Folio>(_folio.FolioId) is { } f ? (f.Width, f.Height) : null;

    private void RenderThumb()
    {
        if (_folio == null || Sheet() is not { } sheet || !IsVisible) { if (_folio == null) _image.Source = null; return; }
        double h = ThumbWidth * sheet.H / sheet.W;
        _layer.Width = ThumbWidth; _layer.Height = h;
        _image.Width = ThumbWidth; _image.Height = h;
        double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        int pw = (int)Math.Ceiling(ThumbWidth * scale), ph = (int)Math.Ceiling(h * scale);
        try
        {
            var cam = new Camera();
            cam.Fit(new Rect2(0, 0, sheet.W, sheet.H), pw, ph, 0);
            var png = new SceneRenderer(_folio.Owner.Doc, _folio.Owner.Index).RenderPng(_folio.FolioId, pw, ph, cam,
                new LammeCAD.Rendering.RenderOptions { Theme = Theme.Light with { Background = SKColors.White }, ShowGrid = false, ShowUnconnectedPins = false });
            var bmp = new BitmapImage();
            using (var ms = new System.IO.MemoryStream(png))
            {
                bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = ms; bmp.EndInit();
            }
            bmp.Freeze();
            _image.Source = bmp;
            _thumbRevision = _folio.Owner.Doc.Revision;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _image.Source = null;   // vignette seulement : une erreur de rendu ne doit jamais gêner le dessin
        }
        UpdateFrame();
    }

    /// <summary>Cadre de la zone visible, ramené à la vignette.</summary>
    private void UpdateFrame()
    {
        if (_folio == null || Sheet() is not { } sheet || _folio.ViewWidth <= 0) { _view.Visibility = Visibility.Collapsed; Opacity = 1; IsHitTestVisible = true; return; }
        double k = ThumbWidth / sheet.W;
        var v = _folio.Camera.VisibleWorld(_folio.ViewWidth, _folio.ViewHeight);
        double x = Math.Max(0, v.X * k), y = Math.Max(0, v.Y * k);
        double r = Math.Min(ThumbWidth, v.Right * k), b = Math.Min(ThumbWidth * sheet.H / sheet.W, v.Bottom * k);
        bool whole = v.X <= 0 && v.Y <= 0 && v.Right >= sheet.W && v.Bottom >= sheet.H;
        _view.Visibility = whole || r <= x || b <= y ? Visibility.Collapsed : Visibility.Visible;
        // feuille entière à l'écran : la vignette n'apporte rien et masquerait le cartouche
        Opacity = whole ? 0 : 1;
        IsHitTestVisible = !whole;
        Canvas.SetLeft(_view, x); Canvas.SetTop(_view, y);
        _view.Width = Math.Max(2, r - x); _view.Height = Math.Max(2, b - y);
    }

    // ---------- navigation ----------

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_folio == null) return;
        _folio.PushView();
        _dragging = true;
        CaptureMouse();
        MoveTo(e.GetPosition(_layer));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging) MoveTo(e.GetPosition(_layer));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    private void MoveTo(Point p)
    {
        if (_folio == null || Sheet() is not { } sheet) return;
        double k = sheet.W / ThumbWidth;
        _folio.CenterOn(new Point2(Math.Clamp(p.X, 0, ThumbWidth) * k, Math.Clamp(p.Y * k, 0, sheet.H)));
    }
}
