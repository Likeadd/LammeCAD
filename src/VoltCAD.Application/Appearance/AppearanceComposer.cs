using System.Text.Json;
using System.Text.Json.Serialization;

namespace VoltCAD.Application.Appearance;

/// <summary>Fonction pure (réglages, mode effectif) → palette du folio ; même entrée, même sortie.</summary>
public static class AppearanceComposer
{
    /// <summary>
    /// Palette effective : base (« suivre l'interface » ou palette prédéfinie) puis surcharges par rôle.
    /// Contraste élevé prioritaire (A6) : « suivre » en mode effectif HighContrast donne la palette pure, surcharges ignorées.
    /// </summary>
    public static FolioPalette Folio(AppearanceSettings settings, ThemeMode resolved)
    {
        if (resolved == ThemeMode.System) throw new ArgumentOutOfRangeException(nameof(resolved), "thème système non résolu");
        var f = settings.Folio ?? new FolioAppearance();
        if (resolved == ThemeMode.HighContrast && f.Source == FolioSource.FollowInterface) return FolioPresets.HighContrast;
        var basePalette = (f.Source == FolioSource.Preset ? FolioPresets.Find(f.PresetId) : null) ?? FolioPresets.ForMode(resolved);
        return ApplyOverrides(basePalette, f.Overrides);
    }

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
        return new ContrastReport(refusals, warnings);
    }
}

/// <summary>Lecture/écriture JSON de <see cref="AppearanceSettings"/> (couleurs « #RRGGBB », énumérations en chaîne, valeurs nulles omises).</summary>
public static class AppearanceJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new RgbColorConverter() },
    };

    public static string Serialize(AppearanceSettings s) => JsonSerializer.Serialize(s, Options);

    /// <summary>Lit un objet d'apparence ; illisible : faux et valeurs par défaut (jamais d'exception). Le résultat n'est pas borné : appeler <see cref="AppearanceSettings.Validated"/>.</summary>
    public static bool TryRead(JsonElement element, out AppearanceSettings settings)
    {
        try
        {
            var r = element.Deserialize<AppearanceSettings>(Options);
            if (r != null)
            {
                settings = new AppearanceSettings(r.Interface ?? new InterfaceAppearance(), r.Folio ?? new FolioAppearance());
                return true;
            }
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or FormatException or ArgumentException or OverflowException) { }
        settings = AppearanceSettings.Default;
        return false;
    }

    private sealed class RgbColorConverter : JsonConverter<RgbColor>
    {
        public override RgbColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && RgbColor.TryParse(reader.GetString(), out var c) ? c : throw new JsonException("couleur attendue : #RRGGBB");

        public override void Write(Utf8JsonWriter writer, RgbColor value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }
}
