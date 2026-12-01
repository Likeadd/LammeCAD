using LammeCAD.Domain.Calc.Tables;
using static LammeCAD.Domain.Calc.Fmt;

namespace LammeCAD.Domain.Calc;

public enum SelectivityLevel { Total, Partial, None }

/// <param name="Level">Niveau de sélectivité (indicatif).</param>
/// <param name="RatingRatio">In amont / In aval.</param>
/// <param name="Limit">Courant limite de sélectivité (A) si partielle ; nul sinon.</param>
public sealed record SelectivityValue(SelectivityLevel Level, double? Limit, double RatingRatio);

/// <summary>Sélectivité ampèremétrique simplifiée, INDICATIVE : seules les tables de sélectivité des constructeurs font foi.
/// Disjoncteurs : In amont / In aval ≥ 1,6 (zone surcharge) et bande instantanée amont au-dessus de celle de l'aval ;
/// totale si Icc max aval &lt; seuil instantané bas amont, sinon partielle jusqu'à ce seuil.
/// Fusibles gG : rapport des calibres ≥ 1,6 (IEC 60269-1/-2, sélectivité des gG à ce rapport), seulement si l'aval est ≥ 16 A.
/// Couples mixtes et petits gG : non évaluables.</summary>
public static class Selectivity
{
    public const string MinimumRatioSource =
        "Règle d'usage : rapport des calibres ≥ 1,6 (gG : IEC 60269-1/-2 pour In ≥ 16 A ; disjoncteurs : zone de surcharge). Pas de valeur normative chiffrée pour les disjoncteurs. Confiance : moyenne.";

    // À VALIDER par un électricien/BE avant usage réel
    public const double MinimumRatio = 1.6;

    /// <summary>Calibre aval en deçà duquel le rapport 1,6 des gG n'est pas retenu (courbes constructeur).</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public const double MinimumFuseRatingForRatio = 16;

    public static CalcResult<SelectivityValue> Check(ProtectiveDevice upstream, ProtectiveDevice downstream, double downstreamMaxShortCircuitCurrent)
    {
        Guard.Device(upstream, nameof(upstream));
        Guard.Device(downstream, nameof(downstream));
        Guard.Positive(downstreamMaxShortCircuitCurrent, nameof(downstreamMaxShortCircuitCurrent));
        var n = new Notes();
        n.Assume("Règle simplifiée indicative (rapport des calibres et des seuils instantanés) ; les tables de sélectivité du constructeur font foi.");
        bool upFuse = upstream.Kind == ProtectionKind.FuseGG, downFuse = downstream.Kind == ProtectionKind.FuseGG;
        if (upFuse != downFuse)
        {
            n.NotEvaluable("Couple fusible/disjoncteur : comparer les courbes temps-courant du constructeur.");
            return n.Result<SelectivityValue>(null);
        }
        if (downFuse && downstream.Rating < MinimumFuseRatingForRatio)
        {
            n.NotEvaluable($"Fusible gG aval de {N(downstream.Rating)} A < {N(MinimumFuseRatingForRatio)} A : le rapport {N(MinimumRatio)} n'est usuel qu'au-delà ; comparer les courbes constructeur.");
            return n.Result<SelectivityValue>(null);
        }
        double ratio = upstream.Rating / downstream.Rating;
        if (ratio < MinimumRatio)
        {
            n.Fail($"Rapport des calibres {N(ratio)} < {N(MinimumRatio)} : pas de sélectivité (indicatif).");
            return n.Result(new SelectivityValue(SelectivityLevel.None, null, ratio));
        }
        n.Ok($"Rapport des calibres {N(ratio)} ≥ {N(MinimumRatio)}.");
        if (upFuse)
        {
            n.Ok("Fusibles gG de rapport ≥ 1,6 : sélectivité totale (indicatif).");
            return n.Result(new SelectivityValue(SelectivityLevel.Total, null, ratio));
        }
        double upLow = TripCharacteristics.InstantaneousMin(upstream.Curve, upstream.Rating);
        double downHigh = TripCharacteristics.InstantaneousMax(downstream.Curve, downstream.Rating);
        // L'amont ne déclenche jamais instantanément sous son seuil bas : ce test précède celui des bandes (revue P7, m6).
        if (downstreamMaxShortCircuitCurrent < upLow)
        {
            n.Ok($"Icc max aval {N(downstreamMaxShortCircuitCurrent)} A < seuil instantané bas amont {N(upLow)} A : sélectivité totale (indicatif).");
            return n.Result(new SelectivityValue(SelectivityLevel.Total, null, ratio));
        }
        if (upLow <= downHigh)
        {
            n.Fail($"Seuil instantané bas amont {N(upLow)} A ≤ seuil instantané haut aval {N(downHigh)} A : pas de sélectivité en court-circuit (indicatif).");
            return n.Result(new SelectivityValue(SelectivityLevel.None, null, ratio));
        }
        n.Fail($"Sélectivité partielle jusqu'à {N(upLow)} A (Icc max aval {N(downstreamMaxShortCircuitCurrent)} A) (indicatif).");
        return n.Result(new SelectivityValue(SelectivityLevel.Partial, upLow, ratio));
    }
}
