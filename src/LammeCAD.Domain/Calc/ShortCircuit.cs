using LammeCAD.Domain.Calc.Tables;
using static LammeCAD.Domain.Calc.Fmt;

namespace LammeCAD.Domain.Calc;

/// <summary>Transformateur HTA/BT : puissance assignée (kVA), tension de court-circuit ukr (%), pertes dues à la charge Pkr (W).</summary>
public sealed record TransformerData(double RatedPowerKva, double ShortCircuitVoltagePercent, double LoadLossesW);

/// <summary>Tronçon de câble. <see cref="ReturnSection"/> : section du conducteur de retour (neutre ou PE) pour la boucle de défaut ;
/// nul = pas de retour (l'Icc min est alors biphasé). <see cref="Parallel"/> conducteurs identiques par phase.</summary>
public sealed record CableSegment(Conductor Conductor, double PhaseSection, double Length, double? ReturnSection = null, int Parallel = 1,
    double Reactance = ConductorProperties.DefaultReactance);

public sealed record ShortCircuitInput
{
    /// <summary>Puissance de court-circuit du réseau amont (MVA).</summary>
    public required double NetworkShortCircuitPowerMva { get; init; }
    public TransformerData? Transformer { get; init; }
    public ValueList<CableSegment> Cables { get; init; } = ValueList<CableSegment>.Empty;
    /// <summary>Tension composée Un (V).</summary>
    public double NominalVoltage { get; init; } = 400;
    /// <summary>Facteur de tension cmax (IEC 60909-0 tableau 1), borné à [0,8 ; 1,2]. Défaut 1,10 (tolérance +10 %, majore Ik3max) ;
    /// 1,05 pour un réseau à +6 %. Voir <see cref="StandardValues.VoltageFactorSource"/>.</summary>
    public double CMax { get; init; } = StandardValues.DefaultCMax;
    /// <summary>Facteur de tension cmin, borné à [0,8 ; 1,2] et ≤ CMax. Défaut 0,95.</summary>
    public double CMin { get; init; } = StandardValues.DefaultCMin;
    /// <summary>Pouvoir de coupure du dispositif placé au point de calcul, en **kA** (≤ 300 kA) ; nul = valeurs seules (non évaluable).</summary>
    public double? BreakingCapacityKa { get; init; }
}

/// <summary>Courants en A, impédances en mΩ. <see cref="Ik1Min"/> nul si un tronçon n'a pas de conducteur de retour.
/// <see cref="IkMin"/> = min(Ik2Min, Ik1Min) : vrai minimum, à comparer au seuil de déclenchement instantané.</summary>
public sealed record ShortCircuitValue(double Ik3Max, double Ik2Min, double? Ik1Min, double IkMin, double RMax, double XMax, double RMin, double XMin);

/// <summary>Résultat de la méthode conventionnelle : courant de défaut minimal (A) en bout de circuit.</summary>
public sealed record ConventionalFaultValue(double FaultCurrent, double LoopResistance, double Resistivity);

/// <summary>Méthode des impédances simplifiée (IEC 60909-0 / guide UTE C 15-105) et méthode conventionnelle (UTE C 15-105, NF C 15-100 § 533.3).</summary>
public static class ShortCircuit
{
    /// <summary>Borne de vraisemblance du pouvoir de coupure en kA (au-delà : probable confusion A/kA).</summary>
    public const double MaxBreakingCapacityKa = 300;

    public static CalcResult<ShortCircuitValue> Impedance(ShortCircuitInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Guard.Positive(input.NetworkShortCircuitPowerMva, nameof(input.NetworkShortCircuitPowerMva));
        Guard.Positive(input.NominalVoltage, nameof(input.NominalVoltage));
        Guard.Range(input.CMax, 0.8, 1.2, nameof(input.CMax));
        Guard.Range(input.CMin, 0.8, 1.2, nameof(input.CMin));
        if (input.CMin > input.CMax) throw new ArgumentOutOfRangeException(nameof(input), "CMin doit être ≤ CMax.");
        if (input.BreakingCapacityKa is { } bc) Guard.Range(bc, double.Epsilon, MaxBreakingCapacityKa, nameof(input.BreakingCapacityKa) + " (kA)");
        double un = input.NominalVoltage, un2 = un * un;

        var n = new Notes();
        n.Assume($"Un = {N(un)} V ; cmax = {N(input.CMax)}, cmin = {N(input.CMin)} ({StandardValues.VoltageFactorSource})");
        n.Assume("Impédances amont calculées sous Un (sans facteur c ni facteur de correction KT du transformateur) ; c appliqué à la seule source de tension.");
        n.Assume("Réseau amont : RQ = 0,1 XQ, XQ = 0,995 ZQ (IEC 60909-0 § 6.2). Boucle monophasée : impédance de source = impédance directe (transformateur Dyn, Z0 ≈ Z1).");
        n.Assume("Icc max : conducteurs à 20 °C (ρ0) ; Icc min : conducteurs à ρ1 = 1,25 ρ0 ; λ des tronçons ; contribution des moteurs négligée.");

        double zq = un2 / (input.NetworkShortCircuitPowerMva * 1e6);
        double xs = 0.995 * zq, rs = 0.1 * xs;
        if (input.Transformer is { } t)
        {
            Guard.Positive(t.RatedPowerKva, nameof(t.RatedPowerKva));
            Guard.Positive(t.ShortCircuitVoltagePercent, nameof(t.ShortCircuitVoltagePercent));
            Guard.NonNegative(t.LoadLossesW, nameof(t.LoadLossesW));
            double sn = t.RatedPowerKva * 1e3;
            double zt = t.ShortCircuitVoltagePercent / 100 * un2 / sn;
            double rt = t.LoadLossesW * un2 / (sn * sn);
            if (rt > zt) throw new ArgumentException("Transformateur incohérent : RT = Pkr·Un²/Sn² dépasse ZT = ukr·Un²/Sn.", nameof(input));
            rs += rt;
            xs += Math.Sqrt((zt * zt) - (rt * rt));
        }

        double rMax = rs, xMax = xs, rMin = rs, xMin = xs, rLoop = rs, xLoop = xs;
        bool hasReturn = true;
        foreach (var c in input.Cables)
        {
            ArgumentNullException.ThrowIfNull(c, nameof(input.Cables));
            Guard.Defined(c.Conductor, nameof(c.Conductor));
            Guard.Positive(c.PhaseSection, nameof(c.PhaseSection));
            Guard.NonNegative(c.Length, nameof(c.Length));
            Guard.Positive(c.ReturnSection, nameof(c.ReturnSection));
            Guard.NonNegative(c.Reactance, nameof(c.Reactance));
            if (c.Parallel < 1) throw new ArgumentOutOfRangeException(nameof(input), c.Parallel, "Parallel doit être ≥ 1.");
            double x = c.Reactance * c.Length / c.Parallel;
            double r0 = ConductorProperties.Rho20(c.Conductor) * c.Length / (c.PhaseSection * c.Parallel);
            double r1 = ConductorProperties.RhoHot(c.Conductor) * c.Length / (c.PhaseSection * c.Parallel);
            rMax += r0; xMax += x; rMin += r1; xMin += x; rLoop += r1; xLoop += x;
            if (c.ReturnSection is { } sr)
            {
                rLoop += ConductorProperties.RhoHot(c.Conductor) * c.Length / (sr * c.Parallel);
                xLoop += x;
            }
            else hasReturn = false;
        }

        double ik3 = Guard.Output(input.CMax * un / (Math.Sqrt(3) * Math.Sqrt((rMax * rMax) + (xMax * xMax))), "Ik3max");
        double ik2 = Guard.Output(input.CMin * un / (2 * Math.Sqrt((rMin * rMin) + (xMin * xMin))), "Ik2min");
        double? ik1 = hasReturn ? Guard.Output(input.CMin * un / Math.Sqrt(3) / Math.Sqrt((rLoop * rLoop) + (xLoop * xLoop)), "Ik1min") : null;
        if (!hasReturn) n.Assume("Un tronçon sans conducteur de retour : Icc min = Icc biphasé.");
        // Ik1 peut dépasser Ik2 près de la source (retour de faible impédance) : IkMin est le minimum des deux (revue P7, M1).
        var v = new ShortCircuitValue(ik3, ik2, ik1, Math.Min(ik2, ik1 ?? double.PositiveInfinity), rMax * 1e3, xMax * 1e3, rMin * 1e3, xMin * 1e3);

        if (input.BreakingCapacityKa is not { } icu)
            return n.Informational(v, $"Icc max = {N(ik3 / 1000)} kA, Icc min = {N(v.IkMin / 1000)} kA ; aucun pouvoir de coupure fourni : valeurs seules.");
        if (icu * 1000 >= ik3) n.Ok($"Pouvoir de coupure {N(icu)} kA ≥ Icc max {N(ik3 / 1000)} kA (IEC 60364-4-43 § 434.5.1).");
        else n.Fail($"Pouvoir de coupure {N(icu)} kA < Icc max {N(ik3 / 1000)} kA (IEC 60364-4-43 § 434.5.1).");
        return n.Result(v);
    }

    /// <summary>Méthode conventionnelle : Id = 0,8 U0 / (ρ L (1/Sph + 1/Sret)) / majoration grosse section.
    /// Hypothèse : la tension au départ du circuit vaut 80 % de U0 pendant le défaut.</summary>
    public static CalcResult<ConventionalFaultValue> Conventional(Conductor conductor, double phaseSection, double returnSection, double length,
        double phaseVoltage = 230, double? resistivity = null)
    {
        Guard.Defined(conductor, nameof(conductor));
        Guard.Positive(phaseSection, nameof(phaseSection));
        Guard.Positive(returnSection, nameof(returnSection));
        Guard.Positive(length, nameof(length));
        Guard.Positive(phaseVoltage, nameof(phaseVoltage));
        Guard.Positive(resistivity, nameof(resistivity));
        var n = new Notes();
        n.Assume($"U0 = {N(phaseVoltage)} V.");
        var r = Loop(conductor, phaseSection, returnSection, length, resistivity, n);
        if (r is not { } loop) return n.Result<ConventionalFaultValue>(null);
        double id = Guard.Output(0.8 * phaseVoltage / loop.R, "Id");
        return n.Informational(new ConventionalFaultValue(id, loop.R, loop.Rho), $"Courant de défaut minimal conventionnel {N(id)} A (méthode conventionnelle, guide UTE C 15-105).");
    }

    /// <summary>Résistance de boucle (Ω) majorée, partagée avec <see cref="EarthFaultProtection"/>.</summary>
    internal static (double R, double Rho)? Loop(Conductor conductor, double phaseSection, double returnSection, double length, double? resistivity, Notes n)
    {
        double rho = resistivity ?? ConductorProperties.RhoHot(conductor);
        n.Assume($"Méthode conventionnelle : 0,8 U0 au départ du circuit, ρ = {N(rho, 5)} Ω·mm²/m ({(resistivity is null ? "ρ1 = 1,25 ρ0 par défaut" : "valeur imposée")}), réactance négligée sous 150 mm² (majoration au-delà).");
        var k = ConductorProperties.LargeSectionCorrection(phaseSection);
        if (k is null)
        {
            n.NotEvaluable($"Section de phase {N(phaseSection)} mm² > 240 mm² : majoration de réactance non tabulée ({ConductorProperties.LargeSectionCorrectionSource}).");
            return null;
        }
        return (k.Value * rho * length * ((1 / phaseSection) + (1 / returnSection)), rho);
    }
}
