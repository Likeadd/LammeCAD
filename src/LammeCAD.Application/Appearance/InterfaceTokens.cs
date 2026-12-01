namespace LammeCAD.Application.Appearance;

/// <summary>
/// Jetons d'interface (ADR-0020, spec 17 § 4) : couleurs sémantiques et métriques effectives, composés par <see cref="AppearanceComposer.Tokens"/>
/// (fonction pure). Convertis en ressources d'application <c>Volt.*</c> par <c>ChromeResources</c> (UI) ; aucune dépendance WPF ici.
/// </summary>
public sealed record InterfaceTokens(
    ThemeMode Mode, bool IsDark,
    RgbColor Bg, RgbColor Surface, RgbColor SurfaceAlt, RgbColor Text, RgbColor TextMuted, RgbColor Border,
    RgbColor Accent, RgbColor OnAccent, RgbColor Hover, RgbColor Pressed, RgbColor Selection, RgbColor SelectionText,
    RgbColor Focus, RgbColor Disabled, RgbColor TitleBar, RgbColor TitleBarText,
    string? FontFamily, double FontSize, double Scale, double IconSize, double IconStroke, double Radius, double Pad, double RowHeight, double FocusThickness,
    RgbColor Highlight, RgbColor HighlightText, RgbColor HoverFill, RgbColor HoverText,
    RgbColor ErrorBg, RgbColor ErrorText, RgbColor WarningBg, RgbColor WarningText,
    RgbColor Field, RgbColor BorderStrong, RgbColor Success, RgbColor Warning, RgbColor Error, RgbColor ErrorInk,
    bool CustomFrame = false, double TitleBarHeight = 32, double IconGrid = 16, bool IconFilled = false)
{
    public const double BaseFontSize = 12, BaseIconSize = 16, BaseTitleBarHeight = 32;

    /// <summary>Taille de base (avant échelle) et plancher du texte secondaire (spec 18 § 3).</summary>
    public const double SecondaryFloor = 11;

    /// <summary>Titre (+2, demi-gras), à l'échelle.</summary>
    public double FontTitle => FontSize + (2 * Scale);
    /// <summary>Titre de section (+1, demi-gras), à l'échelle.</summary>
    public double FontSection => FontSize + Scale;
    /// <summary>Valeurs et chiffres tabulaires : la taille de base.</summary>
    public double FontValue => FontSize;
    /// <summary>Texte secondaire : max(11, base − 1), à l'échelle.</summary>
    public double FontSecondary => Math.Max(SecondaryFloor, (FontSize / Scale) - 1) * Scale;

    /// <summary>Grille d'icônes alignée sur les pixels : 16, 20 ou 24 selon l'échelle (la géométrie reste dessinée sur 16).</summary>
    public static double IconGridFor(double scale) => BaseIconSize * scale < 18 ? 16 : BaseIconSize * scale < 22 ? 20 : 24;

    /// <summary>Accent par défaut de chaque mode ; le contraste élevé et le noir et blanc ignorent l'accent personnalisé (A6, D4).</summary>
    public static RgbColor DefaultAccent(ThemeMode resolved) => resolved switch
    {
        ThemeMode.Dark => new RgbColor(0x38, 0x9B, 0xFA),
        ThemeMode.HighContrast => new RgbColor(0x00, 0xFF, 0xFF),
        ThemeMode.Monochrome => new RgbColor(0, 0, 0),
        _ => new RgbColor(0x17, 0x64, 0xC0),
    };

    /// <summary>Mélange linéaire par canal : <c>amount</c> = 0 donne <paramref name="from"/>, 1 donne <paramref name="to"/>.</summary>
    public static RgbColor Blend(RgbColor from, RgbColor to, double amount)
    {
        static byte Mix(byte a, byte b, double t) => (byte)Math.Clamp(Math.Round(a + ((b - a) * t)), 0, 255);
        return new RgbColor(Mix(from.R, to.R, amount), Mix(from.G, to.G, amount), Mix(from.B, to.B, amount));
    }

    /// <summary>
    /// Les 11 clés <c>SystemColors</c> (noms <c>…BrushKey</c>) dérivées des jetons, pour les fenêtres construites en code :
    /// Menu = MenuBar = Control = <see cref="Surface"/>, Window = <see cref="Field"/>, textes = <see cref="Text"/>, Highlight(+Text) = sélection,
    /// ControlLight = <see cref="SurfaceAlt"/>, GrayText = <see cref="TextMuted"/>.
    /// </summary>
    public IReadOnlyDictionary<string, RgbColor> SystemColors() => new Dictionary<string, RgbColor>
    {
        ["MenuBrushKey"] = Surface, ["MenuBarBrushKey"] = Surface, ["ControlBrushKey"] = Surface,
        ["MenuTextBrushKey"] = Text, ["ControlTextBrushKey"] = Text,
        ["WindowBrushKey"] = Field, ["WindowTextBrushKey"] = Text,
        ["HighlightBrushKey"] = Selection, ["HighlightTextBrushKey"] = SelectionText,
        ["ControlLightBrushKey"] = SurfaceAlt, ["GrayTextBrushKey"] = TextMuted,
    };

    /// <summary>Toutes les couleurs du jeu (jetons + clés système) : sert à reconnaître un pinceau périmé (<c>ThemeAudit</c>).</summary>
    public IReadOnlySet<RgbColor> AllColors() => new HashSet<RgbColor>
    {
        Bg, Surface, SurfaceAlt, Text, TextMuted, Border, Accent, Field, BorderStrong, Success, Warning, Error, ErrorInk, OnAccent, Hover, Pressed, Selection, SelectionText, Focus, Disabled, TitleBar, TitleBarText,
        Highlight, HighlightText, HoverFill, HoverText, ErrorBg, ErrorText, WarningBg, WarningText,
    };

    /// <summary>Contraste minimal d'un fond d'état (surbrillance, survol) contre ses supports (WCAG 1.4.11).</summary>
    public const double StateMinimum = 3;

    /// <summary>Écart de contraste minimal entre le fond de survol et la surbrillance (sélection, appui).</summary>
    public const double HoverDistinction = 1.3;

    /// <summary>Fonds et textes de signalisation (erreur, avertissement) par mode : paires choisies ensemble, texte ≥ 4,5:1 (revue L6-b/c, M3).</summary>
    public static (RgbColor ErrorBg, RgbColor ErrorText, RgbColor WarningBg, RgbColor WarningText) Signals(ThemeMode resolved)
    {
        static RgbColor C(int v) => new((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return resolved switch
        {
            ThemeMode.Dark => (C(0x5C2323), C(0xFFFFFF), C(0x5A4A10), C(0xFFFFFF)),
            ThemeMode.HighContrast => (C(0x400000), C(0xFFFFFF), C(0x404000), C(0xFFFFFF)),
            ThemeMode.Monochrome => (C(0xD0D0D0), C(0x000000), C(0xEDEDED), C(0x000000)),
            _ => (C(0xFFD9D9), C(0x000000), C(0xFFF0C8), C(0x000000)),
        };
    }

    /// <summary>Premier candidat dont le contraste contre chaque support atteint <see cref="StateMinimum"/> (le dernier, <paramref name="last"/>, sert de repli).</summary>
    private static RgbColor FirstVisible(IEnumerable<RgbColor> candidates, RgbColor[] supports, RgbColor last, Func<RgbColor, bool>? also = null) =>
        candidates.FirstOrDefault(c => supports.All(s => Contrast.Ratio(c, s) >= StateMinimum) && (also?.Invoke(c) ?? true), last);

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
        var focusSupports = new[] { p.Surface, p.SurfaceAlt, p.Bg, p.Field };   // le contour de focus se pose sur les trois fonds (revue L6-e : 3:1 contre chacun)
        var focus = hc ? new RgbColor(0xFF, 0xFF, 0x00) : focusSupports.All(s => Contrast.Ratio(accent, s) >= 3) ? accent : p.Text;
        // fonds d'état (revue L6-b/c, M2) : ≥ 3:1 contre Surface, SurfaceAlt et Bg ; la palette A1 (Selection) n'est pas modifiée.
        var supports = new[] { p.Surface, p.SurfaceAlt, p.Bg };
        var highlight = FirstVisible(new[] { selection, p.Highlight, accent }, supports, p.Text);
        var highlightText = Contrast.BestTextOn(highlight);
        var ladder = new[] { 0.15, 0.30, 0.45, 0.60, 0.75 }.Select(t => Blend(p.Bg, highlight, t));
        // survol distinct de la sélection et de l'appui (revue L6-d/e, M4) : écart ≥ 1,3:1 contre Highlight, texte lisible (≥ 4,5:1) ; palier clair vers fond, puis palier vers la surbrillance.
        var towardWindow = new[] { 0.15, 0.25, 0.35, 0.5, 0.65 }.Select(t => Blend(highlight, p.Bg, t));
        var towardText = new[] { 0.15, 0.25, 0.35, 0.5, 0.65 }.Select(t => Blend(highlight, p.Text, t));
        var hoverFill = FirstVisible(towardWindow.Concat(towardText).Concat(ladder), supports, highlight,
            c => Contrast.Ratio(c, highlight) >= HoverDistinction && Contrast.Ratio(Contrast.BestTextOn(c), c) >= 4.5);
        var hoverText = hoverFill == highlight ? highlightText : Contrast.BestTextOn(hoverFill);
        var (errBg, errText, warnBg, warnText) = Signals(resolved);
        var density = hc && i.Density == Density.Compact ? Density.Normal : i.Density;
        var (pad, row) = density switch { Density.Compact => (2.0, 20.0), Density.Comfortable => (6.0, 30.0), _ => (4.0, 24.0) };
        var size = hc ? Math.Max(i.FontSize, BaseFontSize) : i.FontSize;
        var scale = i.Scale;
        return new InterfaceTokens(
            resolved, InterfacePalettes.IsDark(resolved),
            p.Bg, p.Surface, p.SurfaceAlt, p.Text, p.TextMuted, p.Border,
            accent, onAccent, Blend(p.Bg, accent, 0.15), Blend(p.Bg, accent, 0.30), selection, selectionText,
            focus, p.TextMuted, p.Surface, p.Text,
            i.FontFamily, size * scale, scale, BaseIconSize * scale,
            i.Icons switch { IconStyle.Thin => 1.0, IconStyle.Bold => 1.7, _ => 1.3 },
            i.CornerRadius, pad * scale, row * scale, hc ? 2 : 1,
            highlight, highlightText, hoverFill, hoverText, errBg, errText, warnBg, warnText,
            p.Field, p.BorderStrong, p.Success, p.Warning, p.Error, p.ErrorInk,
            CustomFrame: i.WindowFrame == WindowFrameMode.Custom && !hc, TitleBarHeight: Math.Round(BaseTitleBarHeight * scale), IconGrid: IconGridFor(scale), IconFilled: i.Icons == IconStyle.Filled);
    }
}
