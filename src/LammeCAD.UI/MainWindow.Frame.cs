using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;

namespace LammeCAD.UI;

/// <summary>
/// Cadre de la fenêtre principale (ADR-0020, spec 17 § L6-e). Deux cadres : <b>natif</b> (défaut, seul vérifié à l'écran) et <b>personnalisé</b> (opt-in :
/// <see cref="WindowChrome"/> + barre de titre dessinée contenant l'icône, le titre du projet avec son état modifié et les boutons Réduire / Agrandir-Restaurer / Fermer).
/// Le cadre natif est obligatoire sous contraste élevé (choisi ou Windows). Glisser, double clic, Aero Snap, redimensionnement par les bords, menu système (clic droit, Alt+Espace)
/// restent ceux de Windows : la barre de titre n'est que la zone de légende de <see cref="WindowChrome"/>, hors éléments <c>IsHitTestVisibleInChrome</c> (boutons). Les menus sont le bouton « Menus » de la barre supérieure
/// (spec 18 § 4), ouvert au clavier par Alt seul ou F10.
/// </summary>
public partial class MainWindow
{
    private bool _customFrame, _closed, _altAlone;

    /// <summary>Cadre personnalisé actif (<see cref="WindowChrome"/> posé, barre de titre visible).</summary>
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
        PreviewKeyDown += (_, e) => MenuKeyDown(e);
        PreviewKeyUp += (_, e) => MenuKeyUp(e);
        PreviewMouseDown += (_, _) => _altAlone = false;
        Deactivated += (_, _) => _altAlone = false;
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
            TitleBar.Visibility = Visibility.Collapsed;
            _customFrame = false;
        }
        UpdateFrameState();
    }

    private double Dpi => System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip;

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateFrameState();
    }

    // ---------- touches de menu ----------

    /// <summary>F10 sans modificateur ouvre les menus (un raccourci du registre sur F10 a déjà marqué l'événement et l'emporte).</summary>
    internal static bool IsMenuKey(Key key, Key systemKey, ModifierKeys modifiers) => key == Key.System && systemKey == Key.F10 && modifiers == ModifierKeys.None;

    private void MenuKeyDown(KeyEventArgs e)
    {
        // Alt seul : aucune autre touche entre l'appui et le relâchement (Alt+Espace, Alt+Entrée), ni Ctrl (AltGr)
        _altAlone = e.Key == Key.System && e.SystemKey is Key.LeftAlt or Key.RightAlt && Keyboard.Modifiers == ModifierKeys.Alt;
        if (!IsMenuKey(e.Key, e.SystemKey, Keyboard.Modifiers)) return;
        TopBar.OpenMenus();
        e.Handled = true;
    }

    private void MenuKeyUp(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (!_altAlone || key is not (Key.LeftAlt or Key.RightAlt)) return;
        _altAlone = false;
        TopBar.OpenMenus();
        e.Handled = true;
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
    private (WindowStyle Style, WindowState State, ResizeMode Resize)? _beforeFullScreen;

    internal bool IsFullScreen => _beforeFullScreen != null;

    /// <summary>Plein écran (F11) : la fenêtre couvre aussi la barre des tâches ; F11 rend l'état précédent.</summary>
    internal void ToggleFullScreen()
    {
        if (_beforeFullScreen is { } before)
        {
            _beforeFullScreen = null;
            (WindowStyle, ResizeMode) = (before.Style, before.Resize);
            WindowState = before.State;
        }
        else
        {
            _beforeFullScreen = (WindowStyle, WindowState, ResizeMode);
            WindowState = WindowState.Normal;   // une fenêtre déjà agrandie ne recouvrirait pas la barre des tâches
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        ApplyFrame();
    }

    internal void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
