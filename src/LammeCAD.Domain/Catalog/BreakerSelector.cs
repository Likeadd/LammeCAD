using System.Globalization;
using System.Text.RegularExpressions;

namespace LammeCAD.Domain.Articles;

/// <summary>Caractéristiques de choix d'un disjoncteur modulaire : pôles (1P, 1P+N, 2P, 3P, 3P+N, 4P), calibre en A, courbe (B, C, D…).</summary>
public sealed record BreakerSpec(string Poles, double Rating, string Curve);

/// <summary>
/// Choix d'un disjoncteur modulaire dans la base d'articles par fabricant, pôles, calibre et courbe. Les caractéristiques sont lues dans
/// l'article (<c>Pôles</c>, <c>Calibre</c> ou <c>In</c>, <c>Courbe</c>), sinon dans le type commercial (« S203-C16 ») ou la désignation
/// (« 1P+N », « 16A », « courbe C », « C16 »). Un article dont une caractéristique reste illisible n'est jamais proposé : aucune valeur n'est devinée.
/// Les disjoncteurs moteur (plage de réglage) et les interrupteurs différentiels sont exclus.
/// </summary>
public static partial class BreakerSelector
{
    public static readonly IReadOnlyList<string> PoleChoices = new[] { "1P", "1P+N", "2P", "3P", "3P+N", "4P" };
    public static readonly IReadOnlyList<string> CurveChoices = new[] { "B", "C", "D", "K", "Z" };

    /// <summary>Vrai pour un disjoncteur modulaire (famille « Disjoncteur… » hors moteur ; désignation sans « différentiel »).</summary>
    public static bool IsModularBreaker(Article a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var fam = CatalogText.Fold(a.Family);
        if (!fam.Contains("DISJONCTEUR", StringComparison.Ordinal) || fam.Contains("MOTEUR", StringComparison.Ordinal)) return false;
        var des = CatalogText.Fold(a.Designation);
        return !des.Contains("MOTEUR", StringComparison.Ordinal) && !fam.Contains("DIFFERENTIEL", StringComparison.Ordinal);
    }

    /// <summary>Caractéristiques lues de l'article, sinon nul (une valeur manquante ou ambiguë suffit).</summary>
    public static BreakerSpec? Read(Article a)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (!IsModularBreaker(a)) return null;
        string? C(string k) => a.Characteristics.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        string text = a.Designation + " " + (C("Type") ?? "");
        string? poles = NormalizePoles(C("Pôles")) ?? PolesFromText(text);
        double? rating = ParseAmps(C("Calibre")) ?? ParseAmps(C("In")) ?? RatingFromText(text);
        string? curve = NormalizeCurve(C("Courbe")) ?? CurveFromText(text);
        if (poles == null || rating == null || curve == null) return null;
        return new BreakerSpec(poles, rating.Value, curve);
    }

    /// <summary>
    /// Articles correspondant exactement (pôles, calibre, courbe) et, si <paramref name="manufacturer"/> n'est pas vide, de ce fabricant
    /// (comparaison pliée, préfixe admis : « Schneider » trouve « SCHNEIDER ELECTRIC »). Obsolètes exclus ; tri fabricant puis référence.
    /// </summary>
    public static IReadOnlyList<Article> Find(IEnumerable<Article> articles, BreakerSpec wanted, string? manufacturer = null)
    {
        ArgumentNullException.ThrowIfNull(articles);
        ArgumentNullException.ThrowIfNull(wanted);
        var m = CatalogText.Fold(manufacturer);
        return articles
            .Where(a => !a.Obsolete && (m.Length == 0 || CatalogText.Fold(a.Manufacturer).StartsWith(m, StringComparison.Ordinal)))
            .Select(a => (a, s: Read(a)))
            .Where(x => x.s != null && x.s.Poles == wanted.Poles && Math.Abs(x.s.Rating - wanted.Rating) < 1e-9 && x.s.Curve == wanted.Curve)
            .Select(x => x.a)
            .OrderBy(a => a.Manufacturer, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Reference, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Fabricants des disjoncteurs modulaires lisibles, triés.</summary>
    public static IReadOnlyList<string> Manufacturers(IEnumerable<Article> articles) =>
        articles.Where(a => a.Manufacturer.Length > 0 && Read(a) != null).Select(a => a.Manufacturer.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>« 1P+N », « 1 P + N », « 1PN », « 2 pôles »… → forme normalisée ; nul si illisible.</summary>
    public static string? NormalizePoles(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = Regex.Replace(s.ToUpperInvariant(), @"\s|PÔLES?|POLES?|POL", "");
        t = t.Replace("PN", "P+N");
        if (Regex.IsMatch(t, @"^\d$")) t += "P";
        return PoleChoices.Contains(t) ? t : null;
    }

    public static string? NormalizeCurve(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim().ToUpperInvariant().Replace("COURBE", "").Trim();
        return CurveChoices.Contains(t) ? t : null;
    }

    /// <summary>« 16 A », « 16A », « 0,5 A », « 16 » → 16 ; nul si illisible.</summary>
    public static double? ParseAmps(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var m = AmpsRx().Match(s.Trim());
        if (!m.Success) return null;
        return double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 && v <= 6300 ? v : null;
    }

    internal static string? PolesFromText(string text)
    {
        var found = PolesRx().Matches(text.ToUpperInvariant()).Select(x => NormalizePoles(x.Value)).Where(p => p != null).Distinct().ToList();
        if (found.Count == 1) return found[0];
        // « S201 / S203 / S204 » (type commercial) : chiffre des pôles
        var t = TypeRx().Match(text);
        if (t.Success) return t.Groups[1].Value + "P";
        return found.Count == 0 && CatalogText.Fold(text).Contains("PHASE NEUTRE", StringComparison.Ordinal) ? "1P+N" : null;
    }

    internal static double? RatingFromText(string text)
    {
        var amps = RatingRx().Matches(text).Select(x => ParseAmps(x.Groups[1].Value)).Where(v => v != null).Distinct().ToList();
        if (amps.Count == 1) return amps[0];
        var t = TypeRx().Match(text);
        return t.Success ? ParseAmps(t.Groups[3].Value) : null;
    }

    internal static string? CurveFromText(string text)
    {
        var c = CurveRx().Match(text);
        if (c.Success) return NormalizeCurve(c.Groups[1].Value);
        var t = TypeRx().Match(text);
        return t.Success ? NormalizeCurve(t.Groups[2].Value) : null;
    }

    [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)\s*A?$", RegexOptions.CultureInvariant)]
    private static partial Regex AmpsRx();
    [GeneratedRegex(@"\b[1-4]\s*P(?:\s*\+\s*N)?\b", RegexOptions.CultureInvariant)]
    private static partial Regex PolesRx();
    [GeneratedRegex(@"(?<![\w.,])(\d+(?:[.,]\d+)?)\s*A\b", RegexOptions.CultureInvariant)]
    private static partial Regex RatingRx();
    [GeneratedRegex(@"\bcourbe\s+([BCDKZ])\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CurveRx();
    [GeneratedRegex(@"\bS20([1-4])\w*-([BCDKZ])(\d+(?:[.,]\d+)?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex TypeRx();
}
