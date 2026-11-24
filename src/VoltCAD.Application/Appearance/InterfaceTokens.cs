namespace VoltCAD.Application.Appearance;

/// <summary>
/// Jetons d'interface (ADR-0020, spec 17 § 4) : couleurs sémantiques et métriques effectives, composés par <see cref="AppearanceComposer.Tokens"/>
/// (fonction pure). Convertis en ressources d'application <c>Volt.*</c> par <c>ChromeResources</c> (UI) ; aucune dépendance WPF ici.
/// </summary>
public sealed record InterfaceTokens(
    ThemeMode Mode, bool IsDark,
    RgbColor Bg, RgbColor Surface, RgbColor SurfaceAlt, RgbColor Text, RgbColor TextMuted, RgbColor Border,
    RgbColor Accent, RgbColor OnAccent, RgbColor Hover, RgbColor Pressed, RgbColor Selection, RgbColor SelectionText,
    RgbColor Focus, RgbColor Disabled, RgbColor TitleBar, RgbColor TitleBarText,
    string? FontFamily, double FontSize, double Scale, double IconSize, double IconStroke, double Radius, double Pad, double RowHeight, double FocusThickness)
{
    public const double BaseFontSize = 12, BaseIconSize = 16;

    /// <summary>Accent par défaut de chaque mode ; le contraste élevé et le noir et blanc ignorent l'accent personnalisé (A6, D4).</summary>
    public static RgbColor DefaultAccent(ThemeMode resolved) => resolved switch
    {
        ThemeMode.Dark => new RgbColor(0x37, 0x94, 0xFF),
        ThemeMode.HighContrast => new RgbColor(0x00, 0xFF, 0xFF),
        ThemeMode.Monochrome => new RgbColor(0, 0, 0),
        _ => new RgbColor(0x00, 0x63, 0xB1),
    };

    /// <summary>Mélange linéaire par canal : <c>amount</c> = 0 donne <paramref name="from"/>, 1 donne <paramref name="to"/>.</summary>
    public static RgbColor Blend(RgbColor from, RgbColor to, double amount)
    {
        static byte Mix(byte a, byte b, double t) => (byte)Math.Clamp(Math.Round(a + ((b - a) * t)), 0, 255);
        return new RgbColor(Mix(from.R, to.R, amount), Mix(from.G, to.G, amount), Mix(from.B, to.B, amount));
    }

    /// <summary>
    /// Les 11 clés <c>SystemColors</c> (noms <c>…BrushKey</c>) dérivées des jetons, pour les fenêtres construites en code :
    /// Menu = MenuBar = Control = <see cref="Surface"/>, Window = <see cref="Bg"/>, textes = <see cref="Text"/>, Highlight(+Text) = sélection,
    /// ControlLight = <see cref="SurfaceAlt"/>, GrayText = <see cref="TextMuted"/>.
    /// </summary>
    public IReadOnlyDictionary<string, RgbColor> SystemColors() => new Dictionary<string, RgbColor>
    {
        ["MenuBrushKey"] = Surface, ["MenuBarBrushKey"] = Surface, ["ControlBrushKey"] = Surface,
        ["MenuTextBrushKey"] = Text, ["ControlTextBrushKey"] = Text,
        ["WindowBrushKey"] = Bg, ["WindowTextBrushKey"] = Text,
        ["HighlightBrushKey"] = Selection, ["HighlightTextBrushKey"] = SelectionText,
        ["ControlLightBrushKey"] = SurfaceAlt, ["GrayTextBrushKey"] = TextMuted,
    };

    /// <summary>Toutes les couleurs du jeu (jetons + clés système) : sert à reconnaître un pinceau périmé (<c>ThemeAudit</c>).</summary>
    public IReadOnlySet<RgbColor> AllColors() => new HashSet<RgbColor>
    {
        Bg, Surface, SurfaceAlt, Text, TextMuted, Border, Accent, OnAccent, Hover, Pressed, Selection, SelectionText, Focus, Disabled, TitleBar, TitleBarText,
    };

    /// <summary>Composition pure (réglages bornés, thème effectif). Contraste élevé : accent, police réduite et densité compacte ignorés (A6).</summary>
    public static InterfaceTokens Compose(AppearanceSettings settings, ThemeMode resolved)
    {
        if (resolved == ThemeMode.System) throw new ArgumentOutOfRangeException(nameof(resolved), "thème système non résolu");
        var i = (settings.Interface ?? new InterfaceAppearance()).Validated();
        var p = InterfacePalettes.For(resolved);
        bool hc = resolved == ThemeMode.HighContrast, mono = resolved == ThemeMode.Monochrome;
        bool customAccent = i.Accent != null && !hc && !mono;
        var accent = customAccent ? i.Accent!.Value : DefaultAccent(resolved);
        var onAccent = Contrast.BestTextOn(accent);
        var selection = customAccent ? accent : p.Highlight;
        var selectionText = customAccent ? onAccent : p.HighlightText;
        var focus = hc ? new RgbColor(0xFF, 0xFF, 0x00) : Contrast.Ratio(accent, p.Window) >= 3 ? accent : p.Text;
        var density = hc && i.Density == Density.Compact ? Density.Normal : i.Density;
        var (pad, row) = density switch { Density.Compact => (2.0, 20.0), Density.Comfortable => (6.0, 30.0), _ => (4.0, 24.0) };
        var size = hc ? Math.Max(i.FontSize, BaseFontSize) : i.FontSize;
        var scale = i.Scale;
        return new InterfaceTokens(
            resolved, InterfacePalettes.IsDark(resolved),
            p.Window, p.Surface, p.SurfaceAlt, p.Text, p.TextMuted, p.TextMuted,
            accent, onAccent, Blend(p.Window, accent, 0.15), Blend(p.Window, accent, 0.30), selection, selectionText,
            focus, p.TextMuted, p.Surface, p.Text,
            i.FontFamily, size * scale, scale, BaseIconSize * scale,
            i.Icons switch { IconStyle.Thin => 1.0, IconStyle.Bold => 1.7, _ => 1.3 },
            i.CornerRadius, pad * scale, row * scale, hc ? 2 : 1);
    }
}
