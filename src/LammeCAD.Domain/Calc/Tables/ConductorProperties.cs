namespace LammeCAD.Domain.Calc.Tables;

/// <summary>
/// Résistivités, réactance linéique, coefficients k de contrainte thermique, majoration de résistance de la méthode conventionnelle.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class ConductorProperties
{
    public const string ResistivitySource =
        "Guide UTE C 15-105 (résistivités conventionnelles ρ0 à 20 °C : cuivre 0,01851, aluminium 0,02941 Ω·mm²/m ; ρ1 = 1,25 ρ0 en service). " +
        "NF C 15-100 annexe G (chute de tension) donne ρ1 arrondi à 0,0225 / 0,036 Ω·mm²/m (écart ≈ 3 %, surcharge possible par l'appelant). Confiance : moyenne.";
    public const string ReactanceSource = "Guide UTE C 15-105 : λ = 0,08 mΩ/m (câbles multiconducteurs ou unipolaires en trèfle). Confiance : moyenne.";
    public const string KSource = "IEC 60364-4-43:2008 tableau 43A (k : Cu PVC 115 (≤ 300 mm²) / 103 (> 300 mm²), Cu PRC 143, Al PVC 76 / 68, Al PRC 94). Confiance : élevée.";
    public const string LargeSectionCorrectionSource = "Méthode conventionnelle (guide UTE C 15-105 ; Schneider Electric Installation Guide, chapitre F) : résistance majorée de 15 % (150 mm²), 20 % (185 mm²), 25 % (240 mm²) pour tenir compte de la réactance. Confiance : moyenne.";

    // À VALIDER par un électricien/BE avant usage réel
    public const double CopperRho20 = 0.01851, AluminiumRho20 = 0.02941;
    public const double HotFactor = 1.25;

    /// <summary>Réactance linéique par défaut (Ω/m) = 0,08 mΩ/m.</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public const double DefaultReactance = 0.08e-3;

    /// <summary>ρ0 (20 °C), Ω·mm²/m.</summary>
    public static double Rho20(Conductor c) => c == Conductor.Copper ? CopperRho20 : AluminiumRho20;

    /// <summary>ρ1 = 1,25 ρ0 (service normal), Ω·mm²/m.</summary>
    public static double RhoHot(Conductor c) => HotFactor * Rho20(c);

    /// <summary>Coefficient k (A·√s/mm²) du conducteur actif.</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public static double K(Conductor c, Insulation i, double section) => (c, i) switch
    {
        (Conductor.Copper, Insulation.Pvc) => section <= 300 ? 115 : 103,
        (Conductor.Copper, Insulation.Xlpe) => 143,
        (Conductor.Aluminium, Insulation.Pvc) => section <= 300 ? 76 : 68,
        (Conductor.Aluminium, Insulation.Xlpe) => 94,
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };

    /// <summary>Majoration de résistance de la méthode conventionnelle selon la section de phase ; nul au-delà de 240 mm² (non tabulé).</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public static double? LargeSectionCorrection(double phaseSection) => phaseSection switch
    {
        < 150 => 1.0,
        < 185 => 1.15,
        < 240 => 1.20,
        <= 240 => 1.25,
        _ => null,
    };
}

/// <summary>
/// Caractéristiques de déclenchement : courant conventionnel de déclenchement/fusion I2 et bandes de déclenchement instantané.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class TripCharacteristics
{
    public const string Source =
        "I2 : IEC 60898-1 (1,45 In), IEC 60947-2 (1,30 Ir), IEC 60269-1 gG (2,1 In si In ≤ 4 A ; 1,9 In si 4 < In < 16 A ; 1,6 In si In ≥ 16 A). " +
        "Déclenchement instantané : IEC 60898-1 tableau 7 (B : 3-5 In ; C : 5-10 In ; D : 10-20 In), appliqué aussi aux disjoncteurs IEC 60947-2 par hypothèse. Confiance : élevée (60898-1, 60269) ; hypothèse pour 60947-2.";

    /// <summary>Courant conventionnel de déclenchement (disjoncteur) ou de fusion (fusible), A.</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public static double I2(ProtectiveDevice d) => d.Kind switch
    {
        ProtectionKind.CircuitBreaker60898 => 1.45 * d.Rating,
        ProtectionKind.CircuitBreaker60947 => 1.30 * d.Rating,
        ProtectionKind.FuseGG => (d.Rating <= 4 ? 2.1 : d.Rating < 16 ? 1.9 : 1.6) * d.Rating,
        _ => throw new ArgumentOutOfRangeException(nameof(d)),
    };

    /// <summary>Borne basse de la bande de déclenchement instantané (A) : en dessous, le disjoncteur ne déclenche jamais instantanément.</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public static double InstantaneousMin(TripCurve curve, double rating) => rating * curve switch { TripCurve.B => 3, TripCurve.C => 5, _ => 10 };

    /// <summary>Borne haute (A) : au-dessus, déclenchement instantané garanti. C'est le courant Ia des longueurs maximales protégées.</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public static double InstantaneousMax(TripCurve curve, double rating) => rating * curve switch { TripCurve.B => 5, TripCurve.C => 10, _ => 20 };
}
