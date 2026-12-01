using LammeCAD.Domain.Calc.Tables;
using static LammeCAD.Domain.Calc.Fmt;

namespace LammeCAD.Domain.Calc;

/// <param name="K">Coefficient k (A·√s/mm²).</param>
/// <param name="Withstand">k²S² (A²s).</param>
/// <param name="Energy">I²t (A²s) appliquée.</param>
/// <param name="MinimumSection">√(I²t)/k (mm²).</param>
/// <param name="MaximumDuration">(kS/I)² (s) ; nul si l'énergie est donnée directement.</param>
public sealed record ThermalStressValue(double K, double Withstand, double Energy, double MinimumSection, double? MaximumDuration);

/// <summary>Contrainte thermique en court-circuit : k²S² ≥ I²t (IEC 60364-4-43 § 434.5.2, NF C 15-100 § 434.5.2), échauffement adiabatique.</summary>
public static class ThermalStress
{
    /// <summary>Courant de court-circuit I (A, valeur efficace) pendant t (s), domaine 0,1 s ≤ t ≤ 5 s.</summary>
    public static CalcResult<ThermalStressValue> Check(Conductor conductor, Insulation insulation, double section, double current, double duration)
    {
        Guard.Positive(current, nameof(current));
        Guard.Positive(duration, nameof(duration));
        double k = Validate(conductor, insulation, section);
        var n = new Notes();
        if (duration > 5)
        {
            n.NotEvaluable($"t = {N(duration)} s > 5 s : la formule adiabatique n'est plus applicable (IEC 60364-4-43 § 434.5.2).");
            return n.Result<ThermalStressValue>(null);
        }
        if (duration < 0.1)
        {
            n.NotEvaluable($"t = {N(duration, 3)} s < 0,1 s : utiliser l'I²t limité fourni par le constructeur (IEC 60364-4-43 § 434.5.2, note).");
            return n.Result<ThermalStressValue>(null);
        }
        double maxT = Guard.Output(Math.Pow(k * section / current, 2), "tmax");
        if (maxT is < 0.1 or > 5)
            n.Assume($"tmax = {N(maxT, 4)} s hors du domaine [0,1 ; 5] s de la formule adiabatique : valeur indicative ; au-dessous de 0,1 s, utiliser l'I²t limité du constructeur (IEC 60364-4-43 § 434.5.2).");
        return Verdict(n, k, section, current * current * duration, maxT);
    }

    /// <summary>Énergie I²t (A²s) laissée passer par le dispositif (donnée constructeur).</summary>
    public static CalcResult<ThermalStressValue> CheckLetThrough(Conductor conductor, Insulation insulation, double section, double letThroughEnergy)
    {
        Guard.Positive(letThroughEnergy, nameof(letThroughEnergy));
        double k = Validate(conductor, insulation, section);
        return Verdict(new Notes(), k, section, letThroughEnergy, null);
    }

    private static double Validate(Conductor conductor, Insulation insulation, double section)
    {
        Guard.Defined(conductor, nameof(conductor));
        Guard.Defined(insulation, nameof(insulation));
        Guard.Positive(section, nameof(section));
        return ConductorProperties.K(conductor, insulation, section);
    }

    private static CalcResult<ThermalStressValue> Verdict(Notes n, double k, double s, double energy, double? maxT)
    {
        n.Assume($"k = {N(k)} ({ConductorProperties.KSource}) ; conducteurs actifs seulement (k du PE : IEC 60364-5-54, non couvert).");
        double withstand = Guard.Output(k * k * s * s, "k²S²");
        Guard.Output(energy, "I²t");
        if (energy <= withstand) n.Ok($"I²t = {N(energy, 0)} A²s ≤ k²S² = {N(withstand, 0)} A²s (IEC 60364-4-43 § 434.5.2).");
        else n.Fail($"I²t = {N(energy, 0)} A²s > k²S² = {N(withstand, 0)} A²s : section insuffisante, minimum {N(Math.Sqrt(energy) / k)} mm² (IEC 60364-4-43 § 434.5.2).");
        return n.Result(new ThermalStressValue(k, withstand, energy, Math.Sqrt(energy) / k, maxT));
    }
}
