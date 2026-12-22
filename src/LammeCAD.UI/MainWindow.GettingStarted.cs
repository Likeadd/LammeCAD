using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using LammeCAD.UI.Panels;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Mise en route dans la fenêtre principale : panneau de droite et cadre autour d'une zone de l'écran.</summary>
public partial class MainWindow
{
    private GettingStartedPanel? _gettingStarted;
    private ZoneAdorner? _zone;
    private Border? _gettingStartedHost;

    internal GettingStartedPanel? GettingStartedContent => _gettingStarted;
    internal bool IsZoneFramed => _zone != null;

    private void OnGettingStartedChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GettingStartedViewModel.IsOpen)) return;
        bool open = _vm.GettingStarted.IsOpen;
        if (open == (_gettingStarted != null)) return;
        if (open) GettingStartedHost().Child = _gettingStarted = new GettingStartedPanel(_vm.GettingStarted) { ShowZone = FrameZone };
        else
        {
            _gettingStarted!.Release();
            GettingStartedHost().Child = _gettingStarted = null;
        }
        GettingStartedHost().Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Colonne à droite de la zone de dessin, ajoutée à la première ouverture : le panneau pousse le canevas, il ne le recouvre pas.</summary>
    private Border GettingStartedHost()
    {
        if (_gettingStartedHost != null) return _gettingStartedHost;
        Body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _gettingStartedHost = new Border { Margin = new Thickness(0, 0, 8, 8) };
        Grid.SetColumn(_gettingStartedHost, Body.ColumnDefinitions.Count - 1);
        Body.Children.Add(_gettingStartedHost);
        return _gettingStartedHost;
    }

    /// <summary>Entoure une zone (nulle : retire le cadre) ; faux si elle n'est pas affichée dans l'habillage ou les réglages actuels.</summary>
    internal bool FrameZone(string? zone)
    {
        if (_zone != null)
        {
            AdornerLayer.GetAdornerLayer(FrameRoot)?.Remove(_zone);
            _zone = null;
        }
        if (zone == null) return true;
        if (ZoneElement(zone) is not { IsVisible: true, ActualWidth: > 0 } target || AdornerLayer.GetAdornerLayer(FrameRoot) is not { } layer) return false;
        layer.Add(_zone = new ZoneAdorner(FrameRoot, target));
        return true;
    }

    private FrameworkElement? ZoneElement(string zone)
    {
        bool epure = _vm.Chrome.IsEpure;
        FolioHost? Folio() => Descendants(Dock).OfType<FolioHost>().FirstOrDefault(h => h.IsVisible);
        return zone switch
        {
            "canvas" => DockFrame,
            "dock" => epure ? Folio()?.ToolDock : TopBar.DomainRow,
            "rail" => Rail,
            "card" => epure ? Folio()?.Card : Inspector,
            "folios" => ViewBar,
            "search" => epure ? TopBar.EpureSearch : TopBar.SearchButton,
            "menu" => epure ? Rail.Actions : TopBar.MainMenu,
            _ => null,
        };
    }

    /// <summary>Cadre d'accent autour d'un élément ; il ne reçoit aucun clic et suit la mise en page.</summary>
    private sealed class ZoneAdorner : Adorner
    {
        private readonly FrameworkElement _target;

        public ZoneAdorner(UIElement root, FrameworkElement target) : base(root)
        {
            _target = target;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (!_target.IsVisible || !_target.IsDescendantOf(AdornedElement)) return;
            var box = _target.TransformToAncestor(AdornedElement).TransformBounds(new Rect(_target.RenderSize));
            box.Inflate(3, 3);
            box.Intersect(new Rect(1.5, 1.5, Math.Max(0, AdornedElement.RenderSize.Width - 3), Math.Max(0, AdornedElement.RenderSize.Height - 3)));
            if (box.IsEmpty) return;
            var accent = (Brush)FindResource("Volt.Accent");
            dc.DrawRoundedRectangle(null, new Pen(accent, 3), box, 10, 10);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            InvalidateVisual();   // la zone a pu bouger : panneau ouvert, fenêtre redimensionnée
            return base.ArrangeOverride(finalSize);
        }
    }
}
