using System.Globalization;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Calc.Tables;

namespace LammeCAD.Domain.Automation;

/// <summary>
/// Section retenue après contrôle de la chute de tension. <see cref="Initial"/> : chute (%) avec la section de départ ; <see cref="Percent"/> : chute (%) avec <see cref="Section"/> ;
/// <see cref="Fits"/> faux : aucune section du tableau ne tient la limite, <see cref="Section"/> reste celle de départ.
/// </summary>
public sealed record CableDropResult(double Section, double Initial, double Percent, double Limit, bool Fits);

/// <summary>
/// Chute de tension des câbles dessinés par les automatismes, du tableau au récepteur. La chute entre l'origine de l'installation et le tableau
/// n'est pas connue ici, donc pas comptée ; la chute au démarrage d'un moteur non plus.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class CableDrop
{
    /// <summary>cos φ retenu pour un moteur en marche.</summary>
    // À VALIDER par un électricien/BE avant usage réel
    public const double MotorPowerFactor = 0.85;

    /// <summary>Limite (%) d'un moteur, d'une prise ou d'un chauffage, et d'un éclairage, sur réseau public (la plus sévère).</summary>
    public const double Limit = StandardValues.DropLimitPublicOther, LightingLimit = StandardValues.DropLimitPublicLighting;

    /// <summary>« 35 », « 35 m », « 12,5 m » → longueur en mètres, de 0 (exclu) à 1 000 km ; nul si vide ou illisible.</summary>
    public static double? ParseLength(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.EndsWith('m')) t = t[..^1].TrimEnd();
        return double.TryParse(t.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && v is > 0 and <= 1e6 ? v : null;
    }

    /// <summary>Tension simple (V) d'un réseau triphasé : 230 V en 400 V.</summary>
    public static double PhaseVoltage(double volts) => Math.Abs(volts - 400) < 1e-9 ? 230 : volts / Math.Sqrt(3);

    /// <summary>
    /// Plus petite section normalisée, à partir de <paramref name="section"/> (mm², déjà suffisante pour le courant), qui tient la limite.
    /// </summary>
    /// <param name="section">Section de départ (mm²).</param>
    /// <param name="length">Longueur simple (m).</param>
    /// <param name="amps">Courant d'emploi (A).</param>
    /// <param name="volts">Tension entre phases (V).</param>
    /// <param name="system">Monophasé (phase et neutre) ou triphasé.</param>
    /// <param name="powerFactor">cos φ.</param>
    /// <param name="limit">Chute admise (%).</param>
    public static CableDropResult Size(double section, double length, double amps, double volts, SupplySystem system, double powerFactor, double limit)
    {
        double Percent(double s) => VoltageDrop.Compute(new VoltageDropInput
        {
            System = system, Conductor = Conductor.Copper, Section = s, Length = length, Current = amps, LimitPercent = limit, PowerFactor = powerFactor, PhaseVoltage = PhaseVoltage(volts),
        }).Value!.Percent;

        double first = Percent(section);
        if (first <= limit) return new CableDropResult(section, first, first, limit, true);
        foreach (var s in StandardValues.Sections.Where(s => s > section))
            if (Percent(s) is var p && p <= limit) return new CableDropResult(s, first, p, limit, true);
        return new CableDropResult(section, first, first, limit, false);
    }

    /// <summary>Câble d'un moteur triphasé. Étoile-triangle : le courant de ligne entier est compté, valeur prudente.</summary>
    public static CableDropResult Motor(double section, double length, double amps, double volts) =>
        Size(section, length, amps, volts, SupplySystem.ThreePhase, MotorPowerFactor, Limit);

    /// <summary>Câble d'un circuit terminal, cos φ = 1.</summary>
    public static CableDropResult Circuit(CircuitUse use, double section, double length, double amps, double volts) =>
        Size(section, length, amps, volts, use == CircuitUse.ThreePhaseSocket ? SupplySystem.ThreePhase : SupplySystem.SinglePhase, 1,
            use == CircuitUse.Lighting ? LightingLimit : Limit);
}
