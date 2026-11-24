namespace VoltCAD.Application.Appearance;

/// <summary>
/// Couleurs sémantiques de l'interface d'un thème. Les 11 clés <c>SystemColors</c> de la coquille en sont dérivées :
/// Menu = MenuBar = Control = <see cref="Surface"/>, Window = <see cref="Window"/>, Menu/Control/WindowText = <see cref="Text"/>,
/// Highlight(+Text), ControlLight = <see cref="SurfaceAlt"/>, GrayText = <see cref="TextMuted"/>.
/// </summary>
public sealed record InterfacePalette(RgbColor Surface, RgbColor Window, RgbColor Text, RgbColor Highlight, RgbColor HighlightText, RgbColor SurfaceAlt, RgbColor TextMuted);

public static class InterfacePalettes
{
    private static RgbColor C(int rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static InterfacePalette Light { get; } = new(C(0xF0F0F0), C(0xFFFFFF), C(0x000000), C(0x0063B1), C(0xFFFFFF), C(0xE5E5E5), C(0x666666));
    public static InterfacePalette Dark { get; } = new(C(0x2D2D30), C(0x252526), C(0xF1F1F1), C(0x3E3E42), C(0xFFFFFF), C(0x3E3E42), C(0xADADAD));
    public static InterfacePalette HighContrast { get; } = new(C(0x000000), C(0x000000), C(0xFFFFFF), C(0x00FFFF), C(0x000000), C(0x1F1F1F), C(0xC0C0C0));
    /// <summary>Noir et blanc : fond et surfaces blancs, texte noir, sélection noire sur blanc ; l'accent personnalisé est ignoré (accent forcé noir).</summary>
    public static InterfacePalette Monochrome { get; } = new(C(0xFFFFFF), C(0xFFFFFF), C(0x000000), C(0x000000), C(0xFFFFFF), C(0xF0F0F0), C(0x595959));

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
