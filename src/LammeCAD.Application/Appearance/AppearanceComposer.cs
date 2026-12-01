using System.Text.Json;
using System.Text.Json.Serialization;

namespace LammeCAD.Application.Appearance;

/// <summary>Fonction pure (réglages, mode effectif) → palette du folio ; même entrée, même sortie.</summary>
public static class AppearanceComposer
{
    /// <summary>
    /// Palette effective brute : base (« suivre l'interface » ou palette prédéfinie) puis surcharges par rôle, sans filet.
    /// Contraste élevé prioritaire (A6) : « suivre » en mode effectif HighContrast donne la palette pure, surcharges ignorées.
    /// Sert au contrôle explicite A5 (saisie, thèmes) ; le rendu utilise <see cref="FolioSafe"/>.
    /// </summary>
    public static FolioPalette Folio(AppearanceSettings settings, ThemeMode resolved) => Base(settings, resolved, out _);

    /// <summary>
    /// Palette effective avec filet A5 (revue L6-a, M1) : une surcharge d'encre, de fil ou de papier qui rend le dessin invisible
    /// (&lt; 1,5:1) pour ce mode est ignorée. Déterministe (A9) ; couvre bascule de mode, mode système et ui.json.
    /// </summary>
    public static FolioPalette FolioSafe(AppearanceSettings settings, ThemeMode resolved)
    {
        var p = Base(settings, resolved, out var basePalette);
        if (Visible(p.Ink, p.Paper) && Visible(p.Wire, p.Paper)) return p;
        // 1. surcharges d'encre et de fil illisibles sur le papier effectif : retour à la base pour ce rôle.
        var ink = Visible(p.Ink, p.Paper) ? p.Ink : basePalette.Ink;
        var wire = Visible(p.Wire, p.Paper) ? p.Wire : basePalette.Wire;
        if (Visible(ink, p.Paper) && Visible(wire, p.Paper)) return p with { Ink = ink, Wire = wire };
        // 2. le papier surchargé cache même l'encre et le fil de la base : papier de la base, puis même contrôle.
        var paper = basePalette.Paper;
        ink = Visible(p.Ink, paper) ? p.Ink : basePalette.Ink;
        wire = Visible(p.Wire, paper) ? p.Wire : basePalette.Wire;
        return p with { Paper = paper, Ink = ink, Wire = wire };
    }

    private static FolioPalette Base(AppearanceSettings settings, ThemeMode resolved, out FolioPalette basePalette)
    {
        if (resolved == ThemeMode.System) throw new ArgumentOutOfRangeException(nameof(resolved), "thème système non résolu");
        var f = settings.Folio ?? new FolioAppearance();
        if (resolved == ThemeMode.HighContrast && f.Source == FolioSource.FollowInterface) return basePalette = FolioPresets.HighContrast;
        basePalette = (f.Source == FolioSource.Preset ? FolioPresets.Find(f.PresetId) : null) ?? FolioPresets.ForMode(resolved);
        return ApplyOverrides(basePalette, f.Overrides);
    }

    private static bool Visible(RgbColor fg, RgbColor paper) => Contrast.Ratio(fg, paper) >= FolioContrast.RefusalBelow;

    /// <summary>Jetons d'interface effectifs (fonction pure, A9) pour un thème effectif (jamais <see cref="ThemeMode.System"/>).</summary>
    public static InterfaceTokens Tokens(AppearanceSettings settings, ThemeMode resolved) => InterfaceTokens.Compose(settings, resolved);

    public static FolioPalette ApplyOverrides(FolioPalette p, FolioOverrides? o) => o == null ? p : new FolioPalette(
        o.Background ?? p.Background, o.Paper ?? p.Paper, o.Ink ?? p.Ink, o.Wire ?? p.Wire,
        o.Grid ?? p.Grid, o.Accent ?? p.Accent, o.Pin ?? p.Pin, o.Muted ?? p.Muted);
}

public sealed record ContrastIssue(string Pair, double Ratio, double Minimum);
public sealed record ContrastReport(IReadOnlyList<ContrastIssue> Refusals, IReadOnlyList<ContrastIssue> Warnings);

/// <summary>A5 : une couleur personnalisée rendant le dessin invisible (&lt; 1,5:1) est refusée ; sous le seuil de lisibilité, elle est acceptée avec avertissement.</summary>
public static class FolioContrast
{
    public const double RefusalBelow = 1.5;

    /// <summary>
    /// Modes où les réglages s'appliquent (A5 multi-mode, source unique pour la saisie et les thèmes) : « suivre l'interface » couvre
    /// clair, sombre et noir et blanc plus le mode actif (contraste élevé compris) ; palette prédéfinie : le mode actif seul.
    /// <paramref name="active"/> = <see cref="ThemeMode.System"/> (thème importé) : clair et sombre tiennent lieu de mode actif.
    /// </summary>
    public static IReadOnlyList<ThemeMode> ModesToCheck(AppearanceSettings settings, ThemeMode active)
    {
        var actives = active == ThemeMode.System ? new[] { ThemeMode.Light, ThemeMode.Dark } : new[] { active };
        var all = (settings.Folio ?? new FolioAppearance()).Source == FolioSource.FollowInterface
            ? actives.Concat(new[] { ThemeMode.Light, ThemeMode.Dark, ThemeMode.Monochrome })
            : actives;
        return all.Distinct().ToArray();
    }

    /// <summary>Refus A5 sur tous les modes de <see cref="ModesToCheck"/> ; la paire d'un mode autre que <paramref name="active"/> est suffixée du mode.</summary>
    public static IReadOnlyList<ContrastIssue> RefusalsAcrossModes(AppearanceSettings settings, ThemeMode active, Func<ContrastIssue, bool>? touched = null)
    {
        var refusals = new List<ContrastIssue>();
        foreach (var mode in ModesToCheck(settings, active))
            foreach (var issue in Evaluate(AppearanceComposer.Folio(settings, mode)).Refusals.Where(i => touched?.Invoke(i) ?? true))
                refusals.Add(mode == active ? issue : issue with { Pair = $"{issue.Pair} ({mode})" });
        return refusals;
    }

    public static ContrastReport Evaluate(FolioPalette p)
    {
        var refusals = new List<ContrastIssue>(); var warnings = new List<ContrastIssue>();
        void Check(string pair, RgbColor fg, double threshold, bool refusable)
        {
            var r = Contrast.Ratio(fg, p.Paper);
            if (refusable && r < RefusalBelow) refusals.Add(new ContrastIssue(pair, r, RefusalBelow));
            else if (r < threshold) warnings.Add(new ContrastIssue(pair, r, threshold));
        }
        Check("ink/paper", p.Ink, 4.5, true);
        Check("wire/paper", p.Wire, 3, true);
        Check("pin/paper", p.Pin, 3, false);
        Check("grid/paper", p.Grid, 3, false);
        Check("accent/paper", p.Accent, 3, false);
        Check("muted/paper", p.Muted, 3, false);
        return new ContrastReport(refusals, warnings);
    }
}

/// <summary>Lecture/écriture JSON de <see cref="AppearanceSettings"/> (couleurs « #RRGGBB », énumérations en chaîne, valeurs nulles omises).</summary>
public static class AppearanceJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false), new RgbColorConverter() },
    };

    public static string Serialize(AppearanceSettings s) => JsonSerializer.Serialize(s, Options);

    /// <summary>Lit un objet d'apparence ; seul un objet racine illisible donne faux et les valeurs par défaut (jamais d'exception). Le résultat n'est pas borné : appeler <see cref="AppearanceSettings.Validated"/>.</summary>
    public static bool TryRead(JsonElement element, out AppearanceSettings settings) => TryRead(element, new InterfaceAppearance().Mode, out settings);

    /// <summary>
    /// Lecture tolérante champ par champ (revue L6-a, m1) : un champ absent, mal typé ou illisible retombe au défaut de ce champ seulement
    /// (<paramref name="fallbackMode"/> pour le mode d'interface). Énumérations strictes (m3) : nom exact, ni entier, ni liste, ni autre casse.
    /// </summary>
    public static bool TryRead(JsonElement element, ThemeMode fallbackMode, out AppearanceSettings settings)
    {
        settings = AppearanceSettings.Default;
        if (element.ValueKind != JsonValueKind.Object) return false;
        try
        {
            var di = new InterfaceAppearance(fallbackMode);
            var i = Obj(element, "Interface");
            var iface = i == null ? di : new InterfaceAppearance(
                Enum(i.Value, "Mode", di.Mode), Color(i.Value, "Accent"), Str(i.Value, "FontFamily"),
                Num(i.Value, "FontSize", di.FontSize), Enum(i.Value, "Density", di.Density), Num(i.Value, "Scale", di.Scale),
                Num(i.Value, "CornerRadius", di.CornerRadius), Enum(i.Value, "Icons", di.Icons), Enum(i.Value, "WindowFrame", di.WindowFrame));
            var df = new FolioAppearance();
            var f = Obj(element, "Folio");
            var folio = f == null ? df : new FolioAppearance(Enum(f.Value, "Source", df.Source), Str(f.Value, "PresetId"), ReadOverrides(Obj(f.Value, "Overrides")));
            settings = new AppearanceSettings(iface, folio);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException or OverflowException) { }
        settings = AppearanceSettings.Default;
        return false;
    }

    private static JsonElement? Obj(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    private static string? Str(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double Num(JsonElement parent, string name, double fallback) =>
        parent.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : fallback;

    private static RgbColor? Color(JsonElement parent, string name) =>
        Str(parent, name) is { } s && RgbColor.TryParse(s, out var c) ? c : null;

    private static T Enum<T>(JsonElement parent, string name, T fallback) where T : struct, System.Enum =>
        Str(parent, name) is { } s && System.Enum.GetNames<T>().Contains(s, StringComparer.Ordinal) ? System.Enum.Parse<T>(s) : fallback;

    private static FolioOverrides? ReadOverrides(JsonElement? o) => o == null ? null : new FolioOverrides(
        Color(o.Value, "Background"), Color(o.Value, "Paper"), Color(o.Value, "Ink"), Color(o.Value, "Wire"),
        Color(o.Value, "Grid"), Color(o.Value, "Accent"), Color(o.Value, "Pin"), Color(o.Value, "Muted"));

    private sealed class RgbColorConverter : JsonConverter<RgbColor>
    {
        public override RgbColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && RgbColor.TryParse(reader.GetString(), out var c) ? c : throw new JsonException("couleur attendue : #RRGGBB");

        public override void Write(Utf8JsonWriter writer, RgbColor value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }
}
