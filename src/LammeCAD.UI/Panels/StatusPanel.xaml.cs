using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>Bas de fenêtre : barre d'état. Reçoit le ViewModel par <c>DataContext</c> ; la position du pointeur est lue sur les canevas de folio.</summary>
public partial class StatusPanel : UserControl
{
    private static event Action<FolioViewModel, Point2>? CursorMoved;

    static StatusPanel() =>
        EventManager.RegisterClassHandler(typeof(FolioCanvas), MouseMoveEvent, new MouseEventHandler(OnCanvasMouseMove), handledEventsToo: true);

    public StatusPanel()
    {
        InitializeComponent();
        Loaded += (_, _) => { CursorMoved -= OnCursorMoved; CursorMoved += OnCursorMoved; };
        Unloaded += (_, _) => CursorMoved -= OnCursorMoved;
        // message bref (« Grille : activée, pas 5 mm ») : visible 2,5 s après chaque bascule rapide
        var hide = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        hide.Tick += (_, _) => { hide.Stop(); StatusNotice.Visibility = Visibility.Collapsed; };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old) old.PropertyChanged -= OnMainChanged;
            if (e.NewValue is MainViewModel vm) vm.PropertyChanged += OnMainChanged;
        };
        void OnMainChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(MainViewModel.QuickNotice)) return;
            StatusNotice.Visibility = Visibility.Visible;
            hide.Stop(); hide.Start();
        }
    }

    /// <summary>Point du folio sous une position du canevas (unités indépendantes) à la densité donnée : même conversion que le canevas.</summary>
    internal static Point2 WorldAt(FolioViewModel folio, Point position, double pixelsPerDip) =>
        folio.Camera.ViewToWorld(position.X * pixelsPerDip, position.Y * pixelsPerDip);

    private static void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is FolioCanvas { DataContext: FolioViewModel folio } canvas)
            CursorMoved?.Invoke(folio, WorldAt(folio, e.GetPosition(canvas), VisualTreeHelper.GetDpi(canvas).PixelsPerDip));
    }

    private void Variant_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) VariantMenu.Open(VariantStatus, vm);
    }

    private void OnCursorMoved(FolioViewModel folio, Point2 world)
    {
        if (DataContext is MainViewModel vm) vm.StatusBarState.SetCursor(folio, world);
    }
}

/// <summary>Éléments à la suite avec retour à la ligne ; le dernier occupe la place restante de sa ligne (au moins <see cref="LastMinWidth"/>).</summary>
public sealed class StatusFlow : Panel
{
    private const double LastMinWidth = 140;

    protected override Size MeasureOverride(Size availableSize) => Flow(availableSize.Width, measure: true, arrange: false);

    protected override Size ArrangeOverride(Size finalSize)
    {
        Flow(finalSize.Width, measure: false, arrange: true);
        return finalSize;
    }

    private Size Flow(double width, bool measure, bool arrange)
    {
        double x = 0, y = 0, line = 0, widest = 0;
        var row = new List<(UIElement Child, double X, double Width)>();
        void Flush()
        {
            if (arrange) foreach (var (child, left, w) in row) child.Arrange(new Rect(left, y, w, line));
            row.Clear();
            widest = Math.Max(widest, x);
            y += line;
            x = 0;
            line = 0;
        }
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            bool last = i == InternalChildren.Count - 1;
            if (measure) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var w = child.DesiredSize.Width;
            if (last && !double.IsInfinity(width))
            {
                var room = width - x;
                if (room < Math.Min(LastMinWidth, w) && x > 0) { Flush(); room = width; }
                w = Math.Max(0, room);
                if (measure) child.Measure(new Size(w, double.PositiveInfinity));
            }
            else if (x > 0 && x + w > width) Flush();
            row.Add((child, x, w));
            x += last ? Math.Min(w, child.DesiredSize.Width) : w;
            line = Math.Max(line, child.DesiredSize.Height);
        }
        Flush();
        return new Size(double.IsInfinity(width) ? widest : Math.Min(width, widest), y);
    }
}
