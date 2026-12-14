using System.Globalization;

namespace LammeCAD.Application.Units;

/// <summary>Unité d'affichage des longueurs : le modèle reste en millimètres, seul le texte affiché change.</summary>
public enum LengthUnit { Millimetre, Inch }

/// <summary>
/// Formatage des longueurs du modèle (mm) dans l'unité choisie : coordonnées du curseur, dimensions et longueurs de l'inspecteur.
/// Les documents produits (folios, cotes, listes, exports) restent en millimètres : ils font foi.
/// </summary>
public static class LengthDisplay
{
    public const double MillimetresPerInch = 25.4;

    public static string Id(LengthUnit u) => u == LengthUnit.Inch ? "in" : "mm";

    /// <summary>« mm » ou « in » (casse ignorée) ; autre valeur : nul.</summary>
    public static LengthUnit? Parse(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        "mm" => LengthUnit.Millimetre,
        "in" or "inch" or "\"" => LengthUnit.Inch,
        _ => null,
    };

    public static double From(double mm, LengthUnit u) => u == LengthUnit.Inch ? mm / MillimetresPerInch : mm;

    /// <summary>Nombre seul : 3 décimales au plus en mm, 4 en pouces (1/10 000 in ≈ 2,5 µm), culture invariante (comme l'existant).</summary>
    public static string Number(double mm, LengthUnit u) =>
        From(mm, u).ToString(u == LengthUnit.Inch ? "0.####" : "0.###", CultureInfo.InvariantCulture);

    /// <summary>Nombre suivi de l'unité : « 12.5 mm », « 0.4921 in ».</summary>
    public static string Format(double mm, LengthUnit u) => Number(mm, u) + " " + Id(u);

    /// <summary>Coordonnées du curseur : 1 décimale en mm, 3 en pouces.</summary>
    public static string Cursor(double xMm, double yMm, LengthUnit u)
    {
        var f = u == LengthUnit.Inch ? "0.000" : "0.0";
        return string.Create(CultureInfo.InvariantCulture, $"X {From(xMm, u).ToString(f, CultureInfo.InvariantCulture)}  Y {From(yMm, u).ToString(f, CultureInfo.InvariantCulture)} {Id(u)}");
    }
}
