using LammeCAD.Domain.Calc.Tables;
using static LammeCAD.Domain.Calc.Fmt;

namespace LammeCAD.Domain.Calc;

public sealed record VoltageDropInput
{
    public required SupplySystem System { get; init; }
    public required Conductor Conductor { get; init; }
    /// <summary>Section de phase (mm²).</summary>
    public required double Section { get; init; }
    /// <summary>Longueur simple du circuit (m).</summary>
    public required double Length { get; init; }
    /// <summary>Courant d'emploi Ib (A).</summary>
    public required double Current { get; init; }
    /// <summary>Limite admissible (%), cf. <see cref="StandardValues.DropLimitPublicLighting"/> etc.</summary>
    public required double LimitPercent { get; init; }
    /// <summary>cos φ ∈ ]0 ; 1]. Obligatoire : un défaut à 1 annulerait le terme réactif et sous-estimerait la chute
    /// des fortes sections (revue P7, M2).</summary>
    public required double PowerFactor { get; init; }
    /// <summary>Tension simple U0 (V) ; la chute en % est rapportée à U0 (NF C 15-100 annexe G).</summary>
    public double PhaseVoltage { get; init; } = 230;
    /// <summary>Réactance linéique λ (Ω/m).</summary>
    public double Reactance { get; init; } = ConductorProperties.DefaultReactance;
    /// <summary>Résistivité ρ (Ω·mm²/m) ; nulle = ρ1 = 1,25 ρ0.</summary>
    public double? Resistivity { get; init; }
    /// <summary>Chute déjà cumulée en amont (%), ajoutée avant comparaison à la limite.</summary>
    public double UpstreamPercent { get; init; }
}

/// <param name="Volts">u = b (ρ L/S cos φ + λ L sin φ) Ib, tension simple (V).</param>
/// <param name="Percent">100 u / U0 pour ce tronçon.</param>
/// <param name="TotalPercent">Percent + chute amont.</param>
/// <param name="Resistivity">ρ utilisée (Ω·mm²/m).</param>
public sealed record VoltageDropValue(double Volts, double Percent, double TotalPercent, double Resistivity);

/// <summary>NF C 15-100 § 525 et annexe G ; guide UTE C 15-105 § C.</summary>
public static class VoltageDrop
{
    public static CalcResult<VoltageDropValue> Compute(VoltageDropInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Guard.Defined(input.System, nameof(input.System));
        Guard.Defined(input.Conductor, nameof(input.Conductor));
        Guard.Positive(input.Section, nameof(input.Section));
        Guard.NonNegative(input.Length, nameof(input.Length));
        Guard.NonNegative(input.Current, nameof(input.Current));
        Guard.Positive(input.LimitPercent, nameof(input.LimitPercent));
        Guard.Positive(input.PhaseVoltage, nameof(input.PhaseVoltage));
        Guard.NonNegative(input.Reactance, nameof(input.Reactance));
        Guard.Positive(input.Resistivity, nameof(input.Resistivity));
        Guard.NonNegative(input.UpstreamPercent, nameof(input.UpstreamPercent));
        if (!(Guard.Finite(input.PowerFactor, nameof(input.PowerFactor)) is > 0 and <= 1))
            throw new ArgumentOutOfRangeException(nameof(input), input.PowerFactor, "PowerFactor (cos φ) doit être dans ]0 ; 1].");

        var n = new Notes();
        double rho = input.Resistivity ?? ConductorProperties.RhoHot(input.Conductor);
        n.Assume($"ρ = {N(rho, 5)} Ω·mm²/m ({(input.Resistivity is null ? "ρ1 = 1,25 ρ0 par défaut, guide UTE C 15-105" : "valeur imposée")}), λ = {N(input.Reactance * 1000, 3)} mΩ/m, " +
            $"cos φ = {N(input.PowerFactor, 3)}, U0 = {N(input.PhaseVoltage)} V, chute amont {N(input.UpstreamPercent)} %.");
        n.Assume(input.System == SupplySystem.SinglePhase ? "Monophasé : b = 2 (aller et retour)." : "Triphasé équilibré : b = 1, chute rapportée à la tension simple U0.");
        double b = input.System == SupplySystem.SinglePhase ? 2 : 1;
        double sin = Math.Sqrt(1 - (input.PowerFactor * input.PowerFactor));
        double u = Guard.Output(b * ((rho * input.Length / input.Section * input.PowerFactor) + (input.Reactance * input.Length * sin)) * input.Current, "Chute de tension");
        double pct = Guard.Output(100 * u / input.PhaseVoltage, "Chute de tension (%)");
        double total = Guard.Output(pct + input.UpstreamPercent, "Chute de tension totale (%)");
        if (total <= input.LimitPercent) n.Ok($"Chute de tension {N(total)} % ≤ {N(input.LimitPercent)} % (NF C 15-100 § 525).");
        else n.Fail($"Chute de tension {N(total)} % > {N(input.LimitPercent)} % admis (NF C 15-100 § 525).");
        return n.Result(new VoltageDropValue(u, pct, total, rho));
    }
}
