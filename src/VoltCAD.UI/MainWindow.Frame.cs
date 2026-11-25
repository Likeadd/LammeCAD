using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shell;
using VoltCAD.Application.Appearance;
using VoltCAD.Application.Localization;

namespace VoltCAD.UI;

/// <summary>
/// Cadre de la fenêtre principale (ADR-0020, spec 17 § L6-e). Deux cadres : <b>natif</b> (défaut, seul vérifié à l'écran) et <b>personnalisé</b> (opt-in :
/// <see cref="WindowChrome"/> + barre de titre dessinée contenant l'icône, le menu, le titre du projet avec son état modifié et les boutons Réduire / Agrandir-Restaurer / Fermer).
/// Le cadre natif est obligatoire sous contraste élevé (choisi ou Windows). Glisser, double clic, Aero Snap, redimensionnement par les bords, menu système (clic droit, Alt+Espace)
/// restent ceux de Windows : la barre de titre n'est que la zone de légende de <see cref="WindowChrome"/>, hors éléments <c>IsHitTestVisibleInChrome</c> (menu, boutons).
/// </summary>
public partial class MainWindow
{
    private bool _customFrame, _closed;
    private double _menuNaturalWidth;

    /// <summary>Place réservée dans la barre de titre hors menu : icône (34), zone de glisser minimale (140) et trois boutons (3 × 46).</summary>
    private const double TitleBarReserved = 34 + 140 + 3 * 46;

    /// <summary>Cadre personnalisé actif (<see cref="WindowChrome"/> posé, barre de titre visible, menu dans la barre).</summary>
    internal bool CustomFrameActive => _customFrame;

    /// <summary>Décision pure : cadre personnalisé voulu par les jetons (réglage, jamais en contraste élevé choisi) et Windows hors contraste élevé.</summary>
    public static bool UseCustomFrame(InterfaceTokens tokens, bool windowsHighContrast) => tokens.CustomFrame && !windowsHighContrast;

    /// <summary>Marge de compensation en plein écran : une fenêtre agrandie à cadre personnalisé déborde de l'écran de l'épaisseur de redimensionnement.</summary>
    public static Thickness MaximizedInset(WindowState state, Thickness resizeBorder) => state == WindowState.Maximized ? resizeBorder : new Thickness(0);

    private const int SmCxSizeFrame = 32, SmCxPaddedBorder = 92;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    /// <summary>Débordement réel (DIP) d'une fenêtre <see cref="WindowChrome"/> agrandie : SM_CXSIZEFRAME + SM_CXPADDEDBORDER au DPI de la fenêtre (revue L6-d/e, M1).</summary>
    public static double FrameOverflow(double pixelsPerDip)
    {
        uint dpi = (uint)Math.Round(96 * pixelsPerDip);
        return (GetSystemMetricsForDpi(SmCxSizeFrame, dpi) + GetSystemMetricsForDpi(SmCxPaddedBorder, dpi)) / pixelsPerDip;
    }

    /// <summary>Contour de 1 px (jeton Border) du cadre personnalisé, absent en plein écran et en cadre natif.</summary>
    public static Thickness FrameOutline(bool custom, WindowState state) => custom && state != WindowState.Maximized ? new Thickness(1) : new Thickness(0);

    private void InitFrame()
    {
        AutomationProperties.SetName(MinimizeButton, Text.Get("appearance.title.minimize"));
        AutomationProperties.SetName(CloseButton, Text.Get("appearance.title.close"));
        MinimizeButton.ToolTip = Text.Get("appearance.title.minimize");
        CloseButton.ToolTip = Text.Get("appearance.title.close");
        StateChanged += (_, _) => UpdateFrameState();
        TitleBar.SizeChanged += (_, _) => PlaceMenu();
        Closed += (_, _) => _closed = true;
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
        UpdateFrameState();
    }

    private void OnSystemParameterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) Dispatcher.BeginInvoke(() => { if (!_closed) ApplyFrame(); });
    }

    private void ReleaseFrame() => SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;

    /// <summary>Aligne le cadre sur les jetons et sur le contraste élevé de Windows (appelé à chaque bascule d'apparence).</summary>
    internal void ApplyFrame()
    {
        var tokens = _vm.Tokens;
        bool custom = UseCustomFrame(tokens, SystemParameters.HighContrast);
        var dock = (DockPanel)FrameRoot.Child;
        if (custom)
        {
            var chrome = WindowChrome.GetWindowChrome(this);
            if (chrome == null)
            {
                chrome = new WindowChrome
                {
                    GlassFrameThickness = new Thickness(0), ResizeBorderThickness = new Thickness(FrameOverflow(Dpi)),
                    CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false, CaptionHeight = tokens.TitleBarHeight,
                };
                WindowChrome.SetWindowChrome(this, chrome);
            }
            if (!_customFrame)
            {
                TitleBar.Visibility = Visibility.Visible;
                _customFrame = true;
            }
        }
        else if (_customFrame)
        {
            WindowChrome.SetWindowChrome(this, null);
            if (TitleMenuHost.Content == MainMenu)
            {
                TitleMenuHost.Content = null;
                dock.Children.Insert(dock.Children.IndexOf(TitleBar) + 1, MainMenu);
            }
            TitleBar.Visibility = Visibility.Collapsed;
            _customFrame = false;
        }
        UpdateFrameState();
        Dispatcher.BeginInvoke(PlaceMenu, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private double Dpi => System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip;

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateFrameState();
    }

    /// <summary>
    /// Menu intégré à la barre de titre seulement s'il tient avec l'icône, une zone de glisser minimale et les trois boutons ; sinon il reste sous la barre de titre
    /// (où il revient à la ligne, comme dans le cadre natif) : boutons et zone de glisser toujours visibles (revue L6-d/e, B1).
    /// </summary>
    private void PlaceMenu()
    {
        if (!_customFrame || _closed) return;
        double natural = MainMenu.Items.OfType<UIElement>().Sum(i => i.DesiredSize.Width);
        if (natural > 0) _menuNaturalWidth = natural + 12;
        if (_menuNaturalWidth <= 0 || TitleBar.ActualWidth <= 0) return;
        bool inBar = TitleMenuHost.Content == MainMenu;
        bool fits = _menuNaturalWidth + TitleBarReserved <= TitleBar.ActualWidth;
        var dock = (DockPanel)FrameRoot.Child;
        if (fits && !inBar)
        {
            dock.Children.Remove(MainMenu);
            TitleMenuHost.Content = MainMenu;
        }
        else if (!fits && inBar)
        {
            TitleMenuHost.Content = null;
            dock.Children.Insert(dock.Children.IndexOf(TitleBar) + 1, MainMenu);
        }
    }

    private void UpdateFrameState()
    {
        var overflow = new Thickness(FrameOverflow(Dpi));
        var inset = _customFrame ? MaximizedInset(WindowState, overflow) : new Thickness(0);
        FrameRoot.Margin = inset;
        FrameRoot.BorderThickness = FrameOutline(_customFrame, WindowState);
        if (WindowChrome.GetWindowChrome(this) is { } chrome)
        {
            chrome.CaptionHeight = _vm.Tokens.TitleBarHeight + inset.Top;
            chrome.ResizeBorderThickness = overflow;
        }
        bool maximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.SetResourceReference(System.Windows.Shapes.Path.DataProperty, maximized ? "Icon.window.restore" : "Icon.window.maximize");
        var maximizeName = Text.Get(maximized ? "appearance.title.restore" : "appearance.title.maximize");
        AutomationProperties.SetName(MaximizeButton, maximizeName);
        MaximizeButton.ToolTip = maximizeName;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Agrandir/Restaurer (bouton de la barre de titre) : bascule entre plein écran et taille normale.</summary>
    internal void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
