using LammeCAD.Domain.Calc.Tables;
using static LammeCAD.Domain.Calc.Fmt;

namespace LammeCAD.Domain.Calc;

public sealed record BreakerSelectionInput
{
    /// <summary>Courant d'emploi Ib (A).</summary>
    public required double DesignCurrent { get; init; }
    /// <summary>Icc maximal au point d'installation, en **A** (pas en kA) : doit être ≥ Ib et ≤ 300 000 A.</summary>
    public required double MaxShortCircuitCurrent { get; init; }
    public ProtectionKind Kind { get; init; } = ProtectionKind.CircuitBreaker60898;
    public TripCurve Curve { get; init; } = TripCurve.C;
    /// <summary>Icc minimal en bout de circuit (A) ; nul = non vérifié.</summary>
    public double? MinShortCircuitCurrent { get; init; }
    /// <summary>Courant admissible corrigé Iz du câble (A) ; nul = non vérifié.</summary>
    public double? Iz { get; init; }
}

/// <param name="Device">Dispositif retenu (calibre normalisé).</param>
/// <param name="I2">Courant conventionnel de déclenchement/fusion (A).</param>
/// <param name="InstantaneousMin">Seuil instantané bas (A) ; nul pour un fusible.</param>
/// <param name="InstantaneousMax">Seuil instantané haut (A) ; nul pour un fusible.</param>
/// <param name="RequiredBreakingCapacity">Pouvoir de coupure requis = Icc max (A).</param>
/// <param name="StandardBreakingCapacity">Plus petit pouvoir de coupure normalisé ≥ Icc max (A) ; nul hors IEC 60898-1.</param>
public sealed record BreakerSelectionValue(ProtectiveDevice Device, double I2, double? InstantaneousMin, double? InstantaneousMax,
    double RequiredBreakingCapacity, double? StandardBreakingCapacity);

/// <summary>Choix du calibre normalisé (In ≥ Ib), de la courbe et du pouvoir de coupure (≥ Icc max, IEC 60364-4-43 § 434.5.1).</summary>
public static class BreakerSelection
{
    public static CalcResult<BreakerSelectionValue> Select(BreakerSelectionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Guard.Positive(input.DesignCurrent, nameof(input.DesignCurrent));
        Guard.Range(input.MaxShortCircuitCurrent, input.DesignCurrent, ShortCircuit.MaxBreakingCapacityKa * 1000,
            nameof(input.MaxShortCircuitCurrent) + " (A, borné par Ib et 300 kA : vérifier l'unité)");
        Guard.Defined(input.Kind, nameof(input.Kind));
        Guard.Defined(input.Curve, nameof(input.Curve));
        Guard.Positive(input.MinShortCircuitCurrent, nameof(input.MinShortCircuitCurrent));
        Guard.Positive(input.Iz, nameof(input.Iz));
        if (input.MinShortCircuitCurrent > input.MaxShortCircuitCurrent)
            throw new ArgumentException("Icc min ne peut pas dépasser Icc max.", nameof(input));

        var n = new Notes();
        var ratings = StandardValues.Ratings(input.Kind);
        var pick = ratings.Where(r => r >= input.DesignCurrent).Select(r => (double?)r).FirstOrDefault();
        if (pick is not { } inA)
        {
            n.NotEvaluable($"Ib = {N(input.DesignCurrent)} A dépasse le plus grand calibre tabulé ({N(ratings[^1])} A) pour {input.Kind}.");
            return n.Result<BreakerSelectionValue>(null);
        }
        n.Ok($"Calibre normalisé In = {N(inA)} A ≥ Ib = {N(input.DesignCurrent)} A (IEC 60364-4-43 § 433.1).");
        bool fuse = input.Kind == ProtectionKind.FuseGG;
        var dev = new ProtectiveDevice(input.Kind, inA, input.Curve);
        double i2 = TripCharacteristics.I2(dev);
        double? imMin = fuse ? null : TripCharacteristics.InstantaneousMin(input.Curve, inA);
        double? imMax = fuse ? null : TripCharacteristics.InstantaneousMax(input.Curve, inA);
        if (input.Kind == ProtectionKind.CircuitBreaker60947) n.Assume("Disjoncteur IEC 60947-2 : seuil magnétique assimilé à la courbe choisie ; " + StandardValues.IndustrialBreakerRatingsSource);
        n.Assume("Pas de filiation (association amont/aval) : le dispositif doit couper seul l'Icc max.");

        if (input.Iz is { } iz)
        {
            if (inA <= iz) n.Ok($"In = {N(inA)} A ≤ Iz = {N(iz)} A.");
            else n.Fail($"In = {N(inA)} A > Iz = {N(iz)} A (IEC 60364-4-43 § 433.1).");
            if (i2 <= 1.45 * iz) n.Ok($"I2 = {N(i2)} A ≤ 1,45·Iz = {N(1.45 * iz)} A.");
            else n.Fail($"I2 = {N(i2)} A > 1,45·Iz = {N(1.45 * iz)} A (IEC 60364-4-43 § 433.1).");
        }

        if (input.MinShortCircuitCurrent is { } ikMin)
        {
            if (imMax is { } hi)
            {
                if (ikMin >= hi) n.Ok($"Icc min = {N(ikMin)} A ≥ seuil instantané haut {N(hi)} A (courbe {input.Curve}) : déclenchement instantané assuré.");
                else n.Fail($"Icc min = {N(ikMin)} A < seuil instantané haut {N(hi)} A (courbe {input.Curve}) : déclenchement instantané non garanti ; réduire la longueur, augmenter la section ou choisir une courbe plus basse.");
            }
            else n.Assume("Fusible gG : Icc min à comparer à la caractéristique temps-courant du fabricant (non vérifié).");
        }

        double required = input.MaxShortCircuitCurrent;
        double? standard = null;
        switch (input.Kind)
        {
            case ProtectionKind.CircuitBreaker60898:
                standard = StandardValues.BreakingCapacities60898.Where(c => c >= required).Select(c => (double?)c).FirstOrDefault();
                if (standard is { } icn) n.Ok($"Pouvoir de coupure normalisé Icn = {N(icn / 1000)} kA ≥ Icc max = {N(required / 1000)} kA ({StandardValues.BreakingCapacitySource}).");
                else n.Fail($"Icc max = {N(required / 1000)} kA > 25 kA : hors IEC 60898-1, disjoncteur IEC 60947-2 ou filiation nécessaire.");
                break;
            case ProtectionKind.CircuitBreaker60947:
                n.Ok($"Pouvoir de coupure Icu à choisir ≥ {N(required / 1000)} kA (catalogue constructeur).");
                break;
            default:
                n.Assume(StandardValues.FuseBreakingCapacitySource);
                if (required <= StandardValues.FuseGGBreakingCapacity) n.Ok($"Icc max = {N(required / 1000)} kA ≤ 50 kA (pouvoir de coupure gG supposé).");
                else n.Fail($"Icc max = {N(required / 1000)} kA > 50 kA : vérifier le pouvoir de coupure du fusible.");
                break;
        }
        return n.Result(new BreakerSelectionValue(dev, i2, imMin, imMax, required, standard));
    }
}
