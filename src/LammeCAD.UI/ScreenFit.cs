using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace LammeCAD.UI;

/// <summary>
/// Adapte chaque fenêtre à l'écran qui l'affiche : jamais plus grande que la zone de travail (barre des tâches exclue), jamais en partie hors de l'écran.
/// Une fenêtre dimensionnée par son contenu et trop haute pour l'écran défile au lieu d'être coupée.
/// </summary>
internal static class ScreenFit
{
    private static bool _registered;

    /// <summary>Applique l'adaptation à toutes les fenêtres de l'application, à leur chargement (une seule inscription par processus).</summary>
    internal static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is Window w && WorkArea(w) is { } area) Fit(w, area);
        }));
    }

    /// <summary>Ramène la fenêtre dans <paramref name="area"/> (unités indépendantes du périphérique). Fenêtre agrandie ou réduite : inchangée.</summary>
    internal static void Fit(Window w, Rect area)
    {
        if (w.WindowState != WindowState.Normal || area.Width <= 0 || area.Height <= 0) return;
        w.MinWidth = Math.Min(w.MinWidth, area.Width);
        w.MinHeight = Math.Min(w.MinHeight, area.Height);
        double width = w.ActualWidth > 0 ? w.ActualWidth : w.Width, height = w.ActualHeight > 0 ? w.ActualHeight : w.Height;
        if (width > area.Width)
        {
            w.SizeToContent &= ~SizeToContent.Width;
            w.Width = width = area.Width;
        }
        if (height > area.Height)
        {
            bool sized = (w.SizeToContent & SizeToContent.Height) != 0;
            w.SizeToContent &= ~SizeToContent.Height;
            w.Height = height = area.Height;
            // le contenu dimensionnait la fenêtre : sans défilement, le bas (souvent les boutons) serait coupé
            if (sized && w.Content is UIElement content and not ScrollViewer)
            {
                w.Content = null;
                w.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = content, Focusable = false };
            }
        }
        if (double.IsNaN(w.Left) || double.IsNaN(w.Top)) return;
        w.Left = Math.Max(area.Left, Math.Min(w.Left, area.Right - width));
        w.Top = Math.Max(area.Top, Math.Min(w.Top, area.Bottom - height));
    }

    /// <summary>Zone de travail de l'écran de la fenêtre, en unités indépendantes du périphérique ; nul sans handle.</summary>
    internal static Rect? WorkArea(Window w)
    {
        var handle = new WindowInteropHelper(w).Handle;
        if (handle == IntPtr.Zero) return null;
        var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return SystemParameters.WorkArea;
        var px = new Rect(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        var toDip = PresentationSource.FromVisual(w)?.CompositionTarget?.TransformFromDevice;
        return toDip is { } m ? Rect.Transform(px, m) : px;
    }

    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor; public NativeRect Work; public uint Flags; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
