using System.Globalization;

namespace LammeCAD.Domain.Reports;

/// <summary>Conversion <see cref="double"/> → <see cref="decimal"/> au même résultat sur tous les runtimes.</summary>
public static class StableDecimal
{
    /// <summary>
    /// Valeur arrondie à 15 chiffres significatifs (2.468 → 2.468), comme la conversion explicite jusqu’à .NET 10 (au dernier chiffre près). Depuis .NET 11,
    /// <c>(decimal)v</c> rend la valeur binaire exacte (0.0025 → 0.00250000000000000005…), ce qui fausse les arrondis au milieu.
    /// Valeur non finie ou hors bornes → <see cref="OverflowException"/>.
    /// </summary>
    public static decimal From(double v) =>
        double.IsFinite(v)
            ? decimal.Parse(v.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture)
            : throw new OverflowException("Valeur non finie.");
}
