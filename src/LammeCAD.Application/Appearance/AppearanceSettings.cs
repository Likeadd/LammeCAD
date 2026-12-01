namespace LammeCAD.Application.Appearance;

public enum FolioSource { FollowInterface, Preset }
public enum Density { Compact, Normal, Comfortable }
/// <summary>Style des icônes : épaisseur de trait (1,0 / 1,3 / 1,7) ; <c>Filled</c> = trait de 1,3 et aplat translucide des surfaces fermées.</summary>
public enum IconStyle { Thin, Regular, Bold, Filled }
/// <summary>
/// Cadre de la fenêtre principale (ADR-0020, L6-e) : <c>Native</c> = cadre Windows (défaut, seul cadre vérifié à l'écran) ; <c>Custom</c> = barre de titre
/// dessinée par l'application. Toujours natif en contraste élevé (choisi ou Windows). Hors fichier de thème : réglage de poste, pas d'apparence partageable.
/// </summary>
public enum WindowFrameMode { Native, Custom }
/// <summary>Rôles de couleur du folio (ids de la commande <c>appearance.folio.color</c> en minuscules).</summary>
public enum FolioRole { Background, Paper, Ink, Wire, Grid, Accent, Pin, Muted }

public sealed record FolioPalette(RgbColor Background, RgbColor Paper, RgbColor Ink, RgbColor Wire, RgbColor Grid, RgbColor Accent, RgbColor Pin, RgbColor Muted)
{
    public RgbColor Get(FolioRole role) => role switch
    {
        FolioRole.Background => Background, FolioRole.Paper => Paper, FolioRole.Ink => Ink, FolioRole.Wire => Wire,
        FolioRole.Grid => Grid, FolioRole.Accent => Accent, FolioRole.Pin => Pin, FolioRole.Muted => Muted,
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };
}

public sealed record FolioOverrides(RgbColor? Background = null, RgbColor? Paper = null, RgbColor? Ink = null, RgbColor? Wire = null,
                                    RgbColor? Grid = null, RgbColor? Accent = null, RgbColor? Pin = null, RgbColor? Muted = null)
{
    public bool IsEmpty => Background == null && Paper == null && Ink == null && Wire == null && Grid == null && Accent == null && Pin == null && Muted == null;

    /// <summary>Copie avec le rôle remplacé (<c>null</c> = retour à la valeur de la palette).</summary>
    public FolioOverrides With(FolioRole role, RgbColor? color) => role switch
    {
        FolioRole.Background => this with { Background = color }, FolioRole.Paper => this with { Paper = color },
        FolioRole.Ink => this with { Ink = color }, FolioRole.Wire => this with { Wire = color },
        FolioRole.Grid => this with { Grid = color }, FolioRole.Accent => this with { Accent = color },
        FolioRole.Pin => this with { Pin = color }, FolioRole.Muted => this with { Muted = color },
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };
}

public sealed record FolioAppearance(FolioSource Source = FolioSource.FollowInterface, string? PresetId = null, FolioOverrides? Overrides = null)
{
    /// <summary>Source inconnue ou palette inconnue : « suivre l'interface » ; jeu de surcharges vide : absent.</summary>
    public FolioAppearance Validated()
    {
        var overrides = Overrides is { IsEmpty: false } ? Overrides : null;
        if (Source == FolioSource.Preset && FolioPresets.Find(PresetId) != null) return new FolioAppearance(FolioSource.Preset, PresetId, overrides);
        return new FolioAppearance(FolioSource.FollowInterface, null, overrides);
    }
}

public sealed record InterfaceAppearance(ThemeMode Mode = ThemeMode.Light, RgbColor? Accent = null, string? FontFamily = null,
    double FontSize = 13, Density Density = Density.Normal, double Scale = 1.0, double CornerRadius = 4, IconStyle Icons = IconStyle.Regular,
    WindowFrameMode WindowFrame = WindowFrameMode.Native)
{
    public const double DefaultFontSize = 13, DefaultScale = 1.0, DefaultCornerRadius = 4;

    /// <summary>Toute valeur hors bornes (ou hors pas) revient au défaut ; jamais d'exception.</summary>
    public InterfaceAppearance Validated() => new(
        Enum.IsDefined(Mode) ? Mode : ThemeMode.Light,
        Accent,
        ValidFont(FontFamily) ? FontFamily : null,
        OnStep(FontSize, 10, 18, 0.5) ? FontSize : DefaultFontSize,
        Enum.IsDefined(Density) ? Density : Density.Normal,
        OnStep(Scale, 0.8, 2.0, 0.05) ? Scale : DefaultScale,
        double.IsFinite(CornerRadius) && CornerRadius is >= 0 and <= 8 ? CornerRadius : DefaultCornerRadius,
        Enum.IsDefined(Icons) ? Icons : IconStyle.Regular,
        Enum.IsDefined(WindowFrame) ? WindowFrame : WindowFrameMode.Native);

    private static bool OnStep(double v, double min, double max, double step) =>
        double.IsFinite(v) && v >= min - 1e-9 && v <= max + 1e-9 && Math.Abs(((v - min) / step) - Math.Round((v - min) / step)) < 1e-6;

    /// <summary>1 à 64 caractères, sans contrôle ni « / \ : # , % » (jamais interprété comme chemin, emplacement ou liste de familles).</summary>
    private static bool ValidFont(string? f) =>
        f is { Length: >= 1 and <= 64 } && f.All(c => !char.IsControl(c) && c is not ('/' or '\\' or ':' or '#' or ',' or '%'));
}

public sealed record AppearanceSettings(InterfaceAppearance Interface, FolioAppearance Folio)
{
    public const int Version = 1;

    public static AppearanceSettings Default { get; } = new(new InterfaceAppearance(), new FolioAppearance());

    public AppearanceSettings Validated() => new((Interface ?? new InterfaceAppearance()).Validated(), (Folio ?? new FolioAppearance()).Validated());
}
