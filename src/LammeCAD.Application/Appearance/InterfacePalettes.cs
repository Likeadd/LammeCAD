namespace LammeCAD.Application.Appearance;

/// <summary>
/// Couleurs sémantiques de l'interface d'un thème (spec 18 § 3, ADR-0021). Les 11 clés <c>SystemColors</c> de la coquille en sont dérivées :
/// Menu = MenuBar = Control = <see cref="Surface"/>, Window = <see cref="Window"/> (= champ, <see cref="Field"/>), Menu/Control/WindowText = <see cref="Text"/>,
/// Highlight(+Text), ControlLight = <see cref="SurfaceAlt"/>, GrayText = <see cref="TextMuted"/>. <see cref="Bg"/> est le fond de l'application,
/// <see cref="Border"/> le séparateur décoratif, <see cref="BorderStrong"/> le contour de contrôle (≥ 3:1).
/// </summary>
public sealed record InterfacePalette(RgbColor Surface, RgbColor Window, RgbColor Text, RgbColor Highlight, RgbColor HighlightText, RgbColor SurfaceAlt, RgbColor TextMuted,
    RgbColor Bg, RgbColor Border, RgbColor BorderStrong, RgbColor Success, RgbColor Warning, RgbColor Error, RgbColor ErrorInk)
{
    /// <summary>Fond des champs et des listes : même valeur que <see cref="Window"/>.</summary>
    public RgbColor Field => Window;
}

public static class InterfacePalettes
{
    private static RgbColor C(int rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static InterfacePalette Light { get; } = new(C(0xFFFFFF), C(0xFFFFFF), C(0x1B2430), C(0x1764C0), C(0xFFFFFF), C(0xE9EDF2), C(0x566273),
        Bg: C(0xF3F5F8), Border: C(0xD5DBE3), BorderStrong: C(0x747F90), Success: C(0x1B7A53), Warning: C(0x8A5A00), Error: C(0xC22F3A), ErrorInk: C(0xC22F3A));
    public static InterfacePalette Dark { get; } = new(C(0x202733), C(0x171B23), C(0xEDF2F7), C(0x389BFA), C(0x000000), C(0x273140), C(0xA2AEBD),
        Bg: C(0x171B23), Border: C(0x354153), BorderStrong: C(0x8390A3), Success: C(0x31B982), Warning: C(0xE9AD49), Error: C(0xE45D65), ErrorInk: C(0xEF8087));
    /// <summary>Contraste élevé : palette inchangée ; champ = fond, contours = <c>TextMuted</c>.</summary>
    public static InterfacePalette HighContrast { get; } = new(C(0x000000), C(0x000000), C(0xFFFFFF), C(0x00FFFF), C(0x000000), C(0x1F1F1F), C(0xC0C0C0),
        Bg: C(0x000000), Border: C(0xC0C0C0), BorderStrong: C(0xC0C0C0), Success: C(0x00FF7F), Warning: C(0xFFFF00), Error: C(0xFF6B6B), ErrorInk: C(0xFF8080));
    /// <summary>Noir et blanc : fond et surfaces blancs, texte noir, sélection noire sur blanc ; l'accent personnalisé est ignoré (accent forcé noir) ; signalisation en noir (jamais la couleur seule).</summary>
    public static InterfacePalette Monochrome { get; } = new(C(0xFFFFFF), C(0xFFFFFF), C(0x000000), C(0x000000), C(0xFFFFFF), C(0xF0F0F0), C(0x595959),
        Bg: C(0xFFFFFF), Border: C(0x595959), BorderStrong: C(0x595959), Success: C(0x000000), Warning: C(0x000000), Error: C(0x000000), ErrorInk: C(0x000000));

    public static InterfacePalette For(ThemeMode resolved) => resolved switch
    {
        ThemeMode.Light => Light,
        ThemeMode.Dark => Dark,
        ThemeMode.HighContrast => HighContrast,
        ThemeMode.Monochrome => Monochrome,
        _ => throw new ArgumentOutOfRangeException(nameof(resolved), "thème système non résolu"),
    };

    /// <summary>Vrai si le fond de l'interface est sombre (luminance &lt; 0,5) : sombre et contraste élevé, jamais le noir et blanc.</summary>
    public static bool IsDark(ThemeMode resolved) => For(resolved).Window.RelativeLuminance() < 0.5;
}
