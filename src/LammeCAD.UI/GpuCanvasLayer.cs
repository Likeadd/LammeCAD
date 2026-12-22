using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using LammeCAD.Application.Localization;
using LammeCAD.Rendering;
using OpenTK.Graphics.OpenGL;
using OpenTK.Wpf;
using SkiaSharp;

namespace LammeCAD.UI;

/// <summary>
/// Couche dessinée par la carte graphique (ADR-0024) : Skia sur le tampon OpenGL de <see cref="GLWpfControl"/>, que WPF affiche sans recopie.
/// Placée sous le canevas, elle ne reçoit ni souris ni clavier. Une panne pendant le dessin est signalée une fois ; l'appelant retire alors la couche.
/// </summary>
internal sealed class GpuCanvasLayer : Decorator, ISurfaceProvider, IDisposable
{
    private const uint GlRgba8 = 0x8058;

    private readonly GLWpfControl _control = new() { Focusable = false };
    private readonly Action<SKCanvas, int, int> _paint;
    private readonly Action<string> _failed;
    private GRGlInterface? _interface;
    private GRContext? _skia;
    private GRBackendRenderTarget? _target;
    private SKSurface? _screen;
    private (int Framebuffer, int Width, int Height) _bound;
    private bool _broken, _disposed;

    private GpuCanvasLayer(Action<SKCanvas, int, int> paint, Action<string> failed)
    {
        _paint = paint;
        _failed = failed;
        IsHitTestVisible = false;
        Child = _control;
    }

    /// <summary>Couche prête à être posée, ou nul avec le motif (pas d'accélération matérielle, pilote inadapté).</summary>
    public static GpuCanvasLayer? TryCreate(Action<SKCanvas, int, int> paint, Action<string> failed, out string reason)
    {
        reason = "";
        if (RenderCapability.Tier >> 16 == 0 || System.Windows.Media.RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly) { reason = Text.Get("gpu.none"); return null; }
        var layer = new GpuCanvasLayer(paint, failed);
        try
        {
            layer._control.Start(new GLWpfControlSettings { RenderContinuously = false });
            layer._interface = GRGlInterface.Create() ?? throw new PlatformNotSupportedException("OpenGL");
            layer._skia = GRContext.CreateGl(layer._interface) ?? throw new PlatformNotSupportedException("Skia");
            layer._control.Render += layer.OnRender;
            return layer;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)   // pilote : types d'exception non documentés
        {
            layer.Dispose();
            reason = Text.Format("gpu.unavailable", ex.Message);
            return null;
        }
    }

    /// <summary>Demande une nouvelle image.</summary>
    public void Refresh() => _control.InvalidateVisual();

    private void OnRender(TimeSpan elapsed)
    {
        if (_broken || _skia == null) return;
        try
        {
            int w = _control.FrameBufferWidth, h = _control.FrameBufferHeight;
            if (w <= 0 || h <= 0) return;
            _skia.ResetContext();   // le contrôle a changé l'état OpenGL depuis l'image précédente
            Bind(w, h);
            _paint(_screen!.Canvas, w, h);
            _screen.Canvas.Flush();
            _skia.Flush();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _broken = true;   // jamais d'exception ici : le contrôle tient un verrou graphique ; la couche est retirée après l'image
            Dispatcher.BeginInvoke(() => _failed(Text.Format("gpu.unavailable", ex.Message)));
        }
    }

    private void Bind(int width, int height)
    {
        var now = (_control.Framebuffer, width, height);
        if (_screen != null && _bound == now) return;
        if (GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != FramebufferErrorCode.FramebufferComplete) throw new PlatformNotSupportedException("framebuffer");
        ReleaseScreen();
        _target = new GRBackendRenderTarget(width, height, 0, 8, new GRGlFramebufferInfo((uint)now.Framebuffer, GlRgba8));
        _screen = SKSurface.Create(_skia, _target, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888) ?? throw new PlatformNotSupportedException("surface");
        _bound = now;
    }

    private void ReleaseScreen()
    {
        _screen?.Dispose();
        _target?.Dispose();
        _screen = null;
        _target = null;
    }

    public SKSurface CreateSurface(int widthPx, int heightPx) =>
        SKSurface.Create(_skia, false, new SKImageInfo(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Premul)) ?? throw new PlatformNotSupportedException("texture");

    public void ReleaseSurface(SKSurface surface)
    {
        if (!_disposed) _control.Context?.MakeCurrent();
        surface.Dispose();
    }

    /// <summary>Libère la couche ; les surfaces du cache doivent l'avoir été avant (<c>FolioViewModel.UseSurfaces(null)</c>).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _control.Render -= OnRender;
        _control.Context?.MakeCurrent();
        ReleaseScreen();
        _skia?.Dispose();
        _interface?.Dispose();
        _disposed = true;
        if (_control.Context != null) _control.Dispose();
    }
}
