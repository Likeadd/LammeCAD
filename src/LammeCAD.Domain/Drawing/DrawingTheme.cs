using System.Globalization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Drawing;

/// <summary>
/// Couleurs d'habillage d'un folio (cadre et cartouche), personnalisables par projet. Les couleurs valant <see cref="DrawPlacement.InkColor"/> ou
/// <see cref="DrawPlacement.MutedColor"/> restent sémantiques (le moteur de rendu les adapte à son thème). <see cref="FrameBand"/> = 0 : pas de remplissage.
/// </summary>
public sealed record DrawingTheme(
    string Id, uint Accent, uint OnAccent, uint Tint, uint Ink, uint Label, uint Border, uint Grid, uint Frame, uint FrameText, uint FrameBand);

/// <summary>Palettes intégrées et lecture du thème du projet (réglages <c>theme.*</c> de <see cref="ProjectInfo.Settings"/>).</summary>
public static class DrawingThemes
{
    public const string PresetKey = "theme.preset";
    public const string KeyPrefix = "theme.";

    /// <summary>Couleurs modifiables une à une : clé de réglage (<c>theme.accent</c>…) et libellé.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> ColorKeys = new[]
    {
        ("theme.accent", "Couleur d'accent"), ("theme.onAccent", "Texte sur l'accent"), ("theme.tint", "Fond teinté"),
        ("theme.ink", "Texte du cartouche"), ("theme.label", "Libellés"), ("theme.border", "Bordure du cartouche"),
        ("theme.grid", "Séparateurs du cartouche"), ("theme.frame", "Traits du cadre"), ("theme.frameText", "Repères du cadre"),
        ("theme.frameBand", "Fond de la bande de colonnes"),
    };

    private const uint Ink = DrawPlacement.InkColor, Muted = DrawPlacement.MutedColor, White = 0xFFFFFFFF;

    private static DrawingTheme P(string id, uint accent, uint tint, uint grid = 0xFFC9CFCC) =>
        new(id, accent, White, tint, Ink, Muted, Ink, grid, Ink, Muted, 0);

    /// <summary>Noir et blanc : rendu d'origine (aucune couleur ajoutée).</summary>
    public static DrawingTheme Classic { get; } = new("classique", Ink, White, 0, Ink, Muted, Ink, Ink, Ink, Ink, 0);

    /// <summary>Vert (style B) : thème par défaut.</summary>
    public static DrawingTheme Green { get; } = P("vert", 0xFF0F6E56, 0xFFE1F5EE);

    /// <summary>Palettes proposées (identifiant = valeur de <see cref="PresetKey"/>).</summary>
    public static IReadOnlyList<DrawingTheme> Presets { get; } = new[]
    {
        Green,
        P("bleu", 0xFF1F5FBF, 0xFFE3EDFB),
        P("marine", 0xFF16325C, 0xFFE4E9F2),
        P("turquoise", 0xFF0E8A8A, 0xFFDDF4F3),
        P("violet", 0xFF6A3FB5, 0xFFEEE7FA),
        P("framboise", 0xFFB8326A, 0xFFFBE6EF),
        P("rouge", 0xFFC0392B, 0xFFFBE7E4),
        P("orange", 0xFFD9730D, 0xFFFDEEDC),
        P("ambre", 0xFFB7950B, 0xFFFBF4D6) with { OnAccent = 0xFF1A1A1A },
        P("ardoise", 0xFF3F4B57, 0xFFE8EBEE),
        Classic,
    };

    public static DrawingTheme? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : Presets.FirstOrDefault(p => p.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Palette écrite dans les projets NEUFS et les modèles (style B).</summary>
    public static DrawingTheme Default => Green;

    /// <summary>
    /// Thème du projet : palette <c>theme.preset</c> (absente ou inconnue → <see cref="Classic"/>, pour qu'un projet existant se dessine à l'identique),
    /// puis couleurs <c>theme.*</c> valides (« #RRGGBB » ou « aucune »).
    /// </summary>
    public static DrawingTheme Of(ProjectInfo? info)
    {
        if (info == null) return Classic;
        var s = info.Settings;
        var t = Find(s.TryGetValue(PresetKey, out var p) ? p : null) ?? Classic;
        uint C(string key, uint fallback) => s.TryGetValue(key, out var v) && ParseColor(v) is { } c ? c : fallback;
        return t with
        {
            Accent = C("theme.accent", t.Accent), OnAccent = C("theme.onAccent", t.OnAccent), Tint = C("theme.tint", t.Tint),
            Ink = C("theme.ink", t.Ink), Label = C("theme.label", t.Label), Border = C("theme.border", t.Border), Grid = C("theme.grid", t.Grid),
            Frame = C("theme.frame", t.Frame), FrameText = C("theme.frameText", t.FrameText), FrameBand = C("theme.frameBand", t.FrameBand),
        };
    }

    /// <summary>
    /// Vrai si le projet a choisi une palette (<c>theme.preset</c> connue) : ses folios générés (page de garde, liste des folios, nomenclature,
    /// listes) prennent la mise en page « minimale » ; un projet existant sans palette garde la mise en page d'origine.
    /// </summary>
    public static bool IsStyled(ProjectInfo? info) => info != null && info.Settings.TryGetValue(PresetKey, out var p) && Find(p) != null;

    /// <summary>Couleur d'un réglage selon sa clé (<see cref="ColorKeys"/>).</summary>
    public static uint Get(DrawingTheme t, string key) => key switch
    {
        "theme.accent" => t.Accent, "theme.onAccent" => t.OnAccent, "theme.tint" => t.Tint, "theme.ink" => t.Ink, "theme.label" => t.Label,
        "theme.border" => t.Border, "theme.grid" => t.Grid, "theme.frame" => t.Frame, "theme.frameText" => t.FrameText, "theme.frameBand" => t.FrameBand,
        _ => throw new ArgumentException($"couleur de thème inconnue : {key}", nameof(key)),
    };

    /// <summary>« #RRGGBB » (ou « RRGGBB ») → ARGB opaque ; « aucune » / « none » / « transparent » → 0 ; sinon nul (valeur refusée).</summary>
    public static uint? ParseColor(string? s)
    {
        if (s == null) return null;
        var v = s.Trim();
        if (v.Equals("aucune", StringComparison.OrdinalIgnoreCase) || v.Equals("none", StringComparison.OrdinalIgnoreCase) || v.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return 0;
        if (v.StartsWith('#')) v = v[1..];
        if (v.Length != 6 || !uint.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return null;
        return 0xFF000000 | rgb;
    }

    /// <summary>ARGB → « #RRGGBB » (0 → « aucune »).</summary>
    public static string FormatColor(uint c) => c == 0 ? "aucune" : "#" + (c & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
}
