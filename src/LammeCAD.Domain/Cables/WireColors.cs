namespace LammeCAD.Domain.Cables;

/// <summary>
/// Couleurs de fil (<see cref="Entities.Wire.Color"/>, spec P12 § 6) : codes IEC 60757, forme canonique en majuscules, « » = non renseignée.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class WireColors
{
    public const string Source = "IEC 60757:1983 (codes de couleurs) ; IEC 60445:2021 § 6.2 (vert-jaune réservé au conducteur de protection)";

    /// <summary>Vert-jaune : réservé au conducteur de protection.</summary>
    public const string Protective = "GNYE";

    // À VALIDER par un électricien/BE avant usage réel
    public static IReadOnlyList<string> Codes { get; } = new[] { "BK", "BN", "RD", "OG", "YE", "GN", "BU", "VT", "GY", "WH", "PK", "TQ", Protective };

    /// <summary>Longueur maximale d'une saisie (au-delà : refus sans analyse).</summary>
    public const int MaxInput = 16;

    /// <summary>Forme canonique d'une saisie (casse et séparateurs « / - _ + espace » ignorés, « YEGN » ≡ « GNYE ») ; « » si blanche ; nul si inconnue.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        if (input.Length > MaxInput) return null;
        var c = new string(input.Where(ch => ch is not (' ' or '/' or '-' or '_' or '+')).ToArray()).ToUpperInvariant();
        if (c == "YEGN") c = Protective;
        return Codes.Contains(c, StringComparer.Ordinal) ? c : null;
    }

    /// <summary>Valeur admise dans le modèle : « » ou un code canonique de <see cref="Codes"/>.</summary>
    public static bool IsCanonical(string? color) => color != null && (color.Length == 0 || Codes.Contains(color, StringComparer.Ordinal));
}
