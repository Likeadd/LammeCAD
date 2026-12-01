namespace LammeCAD.Domain.Calc.Tables;

/// <summary>
/// Facteurs de correction du courant admissible : température ambiante (air, sol), résistivité thermique du sol, groupement.
/// Règle de lecture (conservatrice, spec § 3.2) : entre deux lignes tabulées on prend la ligne de facteur le plus faible
/// (température ou résistivité immédiatement supérieure) ; aucune interpolation.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class CorrectionFactors
{
    public const string AmbientAirSource = "IEC 60364-5-52:2009 tableau B.52.14 (air ambiant ≠ 30 °C). Confiance : élevée.";
    public const string GroundSource = "IEC 60364-5-52:2009 tableau B.52.15 (sol ≠ 20 °C). Confiance : moyenne.";
    public const string SoilResistivitySource = "IEC 60364-5-52:2009 tableau B.52.16 (résistivité ≠ 2,5 K·m/W, câbles en conduits enterrés). Confiance : faible.";
    public const string GroupingSource = "IEC 60364-5-52:2009 tableau B.52.17, lignes 1 (jointifs, enfermés ou noyés) et 2 (simple couche sur paroi, méthode C). Confiance : élevée.";

    public const double ReferenceAirTemperature = 30;
    public const double ReferenceGroundTemperature = 20;
    public const double ReferenceSoilResistivity = 2.5;

    // (θ °C, PVC, PRC) ; NaN = au-delà de la température admissible de l'isolant.
    // À VALIDER par un électricien/BE avant usage réel
    private static readonly (double T, double Pvc, double Xlpe)[] Air =
    {
        (10, 1.22, 1.15), (15, 1.17, 1.12), (20, 1.12, 1.08), (25, 1.06, 1.04), (30, 1.00, 1.00), (35, 0.94, 0.96), (40, 0.87, 0.91),
        (45, 0.79, 0.87), (50, 0.71, 0.82), (55, 0.61, 0.76), (60, 0.50, 0.71), (65, double.NaN, 0.65), (70, double.NaN, 0.58),
        (75, double.NaN, 0.50), (80, double.NaN, 0.41),
    };

    // À VALIDER par un électricien/BE avant usage réel
    private static readonly (double T, double Pvc, double Xlpe)[] Ground =
    {
        (10, 1.10, 1.07), (15, 1.05, 1.04), (20, 1.00, 1.00), (25, 0.95, 0.96), (30, 0.89, 0.93), (35, 0.84, 0.89), (40, 0.77, 0.85),
        (45, 0.71, 0.80), (50, 0.63, 0.76), (55, 0.55, 0.71), (60, 0.45, 0.65), (65, double.NaN, 0.60), (70, double.NaN, 0.53),
        (75, double.NaN, 0.46), (80, double.NaN, 0.38),
    };

    // (K·m/W, facteur) — câbles en conduits enterrés.
    // À VALIDER par un électricien/BE avant usage réel
    private static readonly (double Rho, double F)[] Soil = { (0.5, 1.28), (0.7, 1.20), (1.0, 1.18), (1.5, 1.10), (2.0, 1.05), (2.5, 1.00), (3.0, 0.96) };

    // Nombre de circuits 1..9, 12, 16, 20.
    // À VALIDER par un électricien/BE avant usage réel
    private static readonly int[] GroupCounts = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 12, 16, 20 };
    private static readonly double[] Bunched = { 1.00, 0.80, 0.70, 0.65, 0.60, 0.57, 0.54, 0.52, 0.50, 0.45, 0.41, 0.38 };
    private static readonly double[] SingleLayer = { 1.00, 0.85, 0.79, 0.75, 0.73, 0.72, 0.72, 0.71, 0.70 }; // au-delà de 9 : pas de réduction supplémentaire

    /// <summary>Facteur air ambiant ; nul si θ dépasse la dernière ligne de l'isolant. θ &lt; 10 °C : facteur de 10 °C (conservateur).</summary>
    public static double? AmbientAir(Insulation insulation, double temperature) => Lookup(Air, insulation, temperature);

    /// <summary>Facteur température du sol ; mêmes règles que <see cref="AmbientAir"/>.</summary>
    public static double? GroundTemperature(Insulation insulation, double temperature) => Lookup(Ground, insulation, temperature);

    /// <summary>Facteur de résistivité thermique du sol ; nul au-delà de 3 K·m/W. &lt; 0,5 : facteur de 0,5.</summary>
    public static double? SoilResistivity(double resistivity)
    {
        foreach (var (rho, f) in Soil) if (resistivity <= rho) return f;
        return null;
    }

    /// <summary>Facteur de groupement ; nul si le nombre de circuits dépasse la table (20 pour la ligne 1).
    /// Nombre non tabulé (10, 11, 13…) : ligne immédiatement supérieure (conservateur).</summary>
    public static double? Grouping(GroupingArrangement arrangement, int circuits)
    {
        if (circuits < 1) return null;
        var row = arrangement == GroupingArrangement.Bunched ? Bunched : SingleLayer;
        if (arrangement == GroupingArrangement.SingleLayerOnWall && circuits > 9) return row[^1];
        for (int i = 0; i < row.Length; i++) if (circuits <= GroupCounts[i]) return row[i];
        return null;
    }

    private static double? Lookup((double T, double Pvc, double Xlpe)[] table, Insulation insulation, double temperature)
    {
        foreach (var r in table)
        {
            if (temperature > r.T) continue;
            var f = insulation == Insulation.Pvc ? r.Pvc : r.Xlpe;
            return double.IsNaN(f) ? null : f;
        }
        return null;
    }
}
