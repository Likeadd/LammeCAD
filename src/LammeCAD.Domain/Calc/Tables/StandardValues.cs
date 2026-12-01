namespace LammeCAD.Domain.Calc.Tables;

/// <summary>
/// Valeurs normalisées : sections, calibres, pouvoirs de coupure, limites de chute de tension.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class StandardValues
{
    public const string SectionsSource = "IEC 60228 (sections nominales des âmes), limitée à 300 mm² (étendue des tables de courant admissible). Confiance : élevée.";
    public const string MinimumSectionSource = "IEC 60364-5-52:2009 tableau 52.2 (sections minimales : cuivre 1,5 mm² circuits de puissance ; aluminium 16 mm²). Confiance : moyenne (valeur aluminium à vérifier).";
    public const string BreakerRatingsSource = "IEC 60898-1 § 5.3.2 (valeurs préférentielles 6 à 125 A). Confiance : élevée.";
    public const string IndustrialBreakerRatingsSource = "Série usuelle (R10) des disjoncteurs IEC 60947-2 : valeurs de marché, NON normatives (IEC 60947-2 ne fixe pas de liste). Confiance : faible.";
    public const string FuseRatingsSource = "IEC 60269-1 § 5.6.1 (courants assignés des fusibles). Confiance : moyenne.";
    public const string BreakingCapacitySource = "IEC 60898-1 § 5.3.4 (pouvoirs de coupure assignés normalisés 1 500 à 25 000 A). Confiance : moyenne.";
    public const string FuseBreakingCapacitySource = "IEC 60269-2 (fusibles gG pour personnes habilitées : pouvoir de coupure ≥ 50 kA). Confiance : moyenne.";
    public const string VoltageFactorSource =
        "IEC 60909-0 tableau 1, réseaux BT : cmax = 1,05 (tolérance de tension +6 %) ou 1,10 (tolérance +10 %) ; cmin = 0,95 " +
        "(0,90 possible pour une tolérance de 10 % selon l'édition 2016, non vérifié). Défaut retenu cmax = 1,10 : le plus défavorable pour le " +
        "pouvoir de coupure (réseau 230/400 V ±10 %). Le guide UTE C 15-105 utilise 1,05 : valeur à confirmer par le BE. Confiance : moyenne.";
    public const string VoltageDropLimitsSource = "NF C 15-100 § 525 (tableau des chutes de tension maximales : 3 %/5 % alimentation par réseau BT public, 6 %/8 % par poste privé). Numéro de tableau selon l'édition. Confiance : élevée sur les valeurs.";

    // À VALIDER par un électricien/BE avant usage réel
    public static readonly ValueList<double> Sections = CurrentCarryingCapacity.Sections;

    // À VALIDER par un électricien/BE avant usage réel
    public const double MinimumSectionCopper = 1.5;
    // À VALIDER par un électricien/BE avant usage réel (10 ou 16 mm² selon l'édition du tableau 52.2)
    public const double MinimumSectionAluminium = 16;

    /// <summary>Facteurs de tension par défaut de <see cref="ShortCircuitInput"/> (cf. <see cref="VoltageFactorSource"/>).</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public const double DefaultCMax = 1.10, DefaultCMin = 0.95;

    // À VALIDER par un électricien/BE avant usage réel
    public static readonly ValueList<double> BreakerRatings60898 = ValueList.Of<double>(6, 8, 10, 13, 16, 20, 25, 32, 40, 50, 63, 80, 100, 125);

    // À VALIDER par un électricien/BE avant usage réel
    public static readonly ValueList<double> BreakerRatings60947 = ValueList.Of<double>(16, 20, 25, 32, 40, 50, 63, 80, 100, 125, 160, 200, 250, 320, 400, 500, 630);

    // À VALIDER par un électricien/BE avant usage réel
    public static readonly ValueList<double> FuseRatingsGG = ValueList.Of<double>(2, 4, 6, 8, 10, 12, 16, 20, 25, 32, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630);

    /// <summary>Pouvoirs de coupure assignés normalisés IEC 60898-1 (A).</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public static readonly ValueList<double> BreakingCapacities60898 = ValueList.Of<double>(1500, 3000, 4500, 6000, 10000, 15000, 20000, 25000);

    // À VALIDER par un électricien/BE avant usage réel
    public const double FuseGGBreakingCapacity = 50000;

    /// <summary>Limites NF C 15-100 § 525 (%) — à passer explicitement à <see cref="VoltageDropInput.LimitPercent"/>.</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public const double DropLimitPublicLighting = 3, DropLimitPublicOther = 5, DropLimitPrivateLighting = 6, DropLimitPrivateOther = 8;

    public static ValueList<double> Ratings(ProtectionKind kind) => kind switch
    {
        ProtectionKind.CircuitBreaker60898 => BreakerRatings60898,
        ProtectionKind.CircuitBreaker60947 => BreakerRatings60947,
        ProtectionKind.FuseGG => FuseRatingsGG,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static double MinimumSection(Conductor c) => c == Conductor.Copper ? MinimumSectionCopper : MinimumSectionAluminium;
}
