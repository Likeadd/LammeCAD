namespace LammeCAD.Application.Appearance;

/// <summary>
/// Palettes prédéfinies du folio (ids ASCII stables ; libellés <c>appearance.preset.&lt;id&gt;</c>). Les valeurs de light/dark/high-contrast
/// dupliquent <c>AppThemes.*</c> de l'UI en <see cref="RgbColor"/> (égalité vérifiée par test : le moteur de rendu n'est pas modifié).
/// </summary>
public static class FolioPresets
{
    private static RgbColor C(int rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static FolioPalette Light { get; } = new(C(0xE6E6E6), C(0xFFFFFF), C(0x000000), C(0x1F2FBF), C(0x7A8692), C(0x0078D7), C(0xE61E1E), C(0x666666));
    public static FolioPalette Dark { get; } = new(C(0x1A1A1A), C(0x0B0B0B), C(0xE8E8E8), C(0x5A86FF), C(0x4A5F99), C(0xFFB000), C(0xFF5252), C(0x999999));
    public static FolioPalette HighContrast { get; } = new(C(0x000000), C(0x000000), C(0xFFFFFF), C(0xFFFF00), C(0x808080), C(0x00FFFF), C(0xFF8080), C(0xC0C0C0));
    public static FolioPalette MonoBlackOnWhite { get; } = new(C(0xE6E6E6), C(0xFFFFFF), C(0x000000), C(0x000000), C(0x8C8C8C), C(0x6E6E6E), C(0x000000), C(0x595959));
    public static FolioPalette MonoWhiteOnBlack { get; } = new(C(0x1A1A1A), C(0x000000), C(0xFFFFFF), C(0xFFFFFF), C(0x6E6E6E), C(0xA0A0A0), C(0xFFFFFF), C(0xBDBDBD));

    public static IReadOnlyList<(string Id, FolioPalette Palette)> All { get; } = new (string, FolioPalette)[]
    {
        ("light", Light), ("dark", Dark), ("high-contrast", HighContrast), ("mono-black-on-white", MonoBlackOnWhite), ("mono-white-on-black", MonoWhiteOnBlack),
    };

    public static FolioPalette? Find(string? id) => id == null ? null : All.FirstOrDefault(p => p.Id == id).Palette;

    /// <summary>Palette de « suivre l'interface » pour un mode effectif (le mode système doit avoir été résolu).</summary>
    public static FolioPalette ForMode(ThemeMode resolved) => resolved switch
    {
        ThemeMode.Light => Light,
        ThemeMode.Dark => Dark,
        ThemeMode.HighContrast => HighContrast,
        ThemeMode.Monochrome => MonoBlackOnWhite,
        _ => throw new ArgumentOutOfRangeException(nameof(resolved), "thème système non résolu"),
    };
}
