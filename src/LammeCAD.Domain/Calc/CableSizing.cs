using LammeCAD.Domain.Calc.Tables;
using static LammeCAD.Domain.Calc.Fmt;

namespace LammeCAD.Domain.Calc;

/// <summary>Entrée du dimensionnement d'un circuit. Températures en °C ; nulles = température de référence (air 30 °C, sol 20 °C).
/// Toute valeur prise par défaut est tracée dans <see cref="CalcResult{T}.Assumptions"/> (invariant I4).</summary>
public sealed record CableSizingInput
{
    /// <summary>Courant d'emploi Ib (A).</summary>
    public required double DesignCurrent { get; init; }
    /// <summary>Calibre imposé In (A) ; nul = plus petit calibre normalisé ≥ Ib.</summary>
    public double? RatedCurrent { get; init; }
    public ProtectionKind Protection { get; init; } = ProtectionKind.CircuitBreaker60898;
    public Conductor Conductor { get; init; } = Conductor.Copper;
    public Insulation Insulation { get; init; } = Insulation.Pvc;
    public InstallationMethod Method { get; init; } = InstallationMethod.B1;
    public LoadedConductors Loaded { get; init; } = LoadedConductors.Three;
    /// <summary>Air ambiant (méthodes A1 à C) ou sol (méthode D), °C, dans [−50 ; 100].</summary>
    public double? AmbientTemperature { get; init; }
    /// <summary>Résistivité thermique du sol (K·m/W), méthode D seulement ; nulle = 2,5.</summary>
    public double? SoilResistivity { get; init; }
    public GroupingArrangement Grouping { get; init; } = GroupingArrangement.Bunched;
    /// <summary>Nombre de circuits ou câbles multiconducteurs groupés (y compris celui-ci) ; nul = 1 (circuit isolé, hypothèse tracée).</summary>
    public int? Circuits { get; init; }
    /// <summary>Section minimale (mm²) ; nulle = tableau 52.2 (Cu 1,5 ; Al 16).</summary>
    public double? MinimumSection { get; init; }
}

/// <summary>Iz = Itab × f ; f = facteur température × facteur sol × facteur groupement.</summary>
public sealed record CableSizingValue(double Section, double RatedCurrent, double TabulatedCurrent, double CorrectionFactor, double Iz, double I2);

/// <summary>Règle IEC 60364-4-43 § 433.1 / NF C 15-100 § 433.1 : Ib ≤ In ≤ Iz et I2 ≤ 1,45 Iz.</summary>
public static class CableSizing
{
    /// <summary>Bornes de vraisemblance de la température ambiante (°C).</summary>
    public const double MinTemperature = -50, MaxTemperature = 100;

    /// <summary>Vérifie une section donnée (courant admissible corrigé et conditions de protection contre les surcharges).</summary>
    public static CalcResult<CableSizingValue> Check(CableSizingInput input, double section)
    {
        Validate(input);
        Guard.Positive(section, nameof(section));
        var n = new Notes();
        var core = Prepare(input, n);
        if (core is not { } c) return n.Result<CableSizingValue>(null);
        return Evaluate(input, c.In, c.F, section, n);
    }

    /// <summary>Plus petite section normalisée (≥ section minimale) satisfaisant les conditions.</summary>
    public static CalcResult<CableSizingValue> Size(CableSizingInput input)
    {
        Validate(input);
        var n = new Notes();
        var core = Prepare(input, n);
        if (core is not { } c) return n.Result<CableSizingValue>(null);
        double min = input.MinimumSection ?? StandardValues.MinimumSection(input.Conductor);
        foreach (var s in StandardValues.Sections)
        {
            if (s < min) continue;
            var itab = CurrentCarryingCapacity.Get(input.Conductor, input.Insulation, input.Method, input.Loaded, s);
            if (itab is null) continue;
            double iz = itab.Value * c.F;
            var dev = Device(input, c.In);
            if (c.In <= iz && TripCharacteristics.I2(dev) <= 1.45 * iz) return Evaluate(input, c.In, c.F, s, n);
        }
        n.Fail($"Aucune section normalisée ≤ 300 mm² ne satisfait In ≤ Iz et I2 ≤ 1,45 Iz (In = {N(c.In)} A, f = {N(c.F, 3)}) : conducteurs en parallèle non traités par ce module.");
        return n.Result<CableSizingValue>(null);
    }

    private static CalcResult<CableSizingValue> Evaluate(CableSizingInput input, double inA, double f, double section, Notes n)
    {
        var itab = CurrentCarryingCapacity.Get(input.Conductor, input.Insulation, input.Method, input.Loaded, section);
        if (itab is null)
        {
            n.NotEvaluable($"Section {N(section)} mm² non tabulée pour {input.Conductor}/{input.Insulation}/{input.Method}/{(int)input.Loaded} conducteurs chargés ({CurrentCarryingCapacity.Source}).");
            return n.Result<CableSizingValue>(null);
        }
        double iz = itab.Value * f;
        double i2 = TripCharacteristics.I2(Device(input, inA));
        double min = input.MinimumSection ?? StandardValues.MinimumSection(input.Conductor);
        if (section < min) n.Fail($"Section {N(section)} mm² inférieure à la section minimale {N(min)} mm² ({StandardValues.MinimumSectionSource}).");
        if (inA <= iz) n.Ok($"In = {N(inA)} A ≤ Iz = {N(iz)} A (IEC 60364-4-43 § 433.1).");
        else n.Fail($"In = {N(inA)} A > Iz = {N(iz)} A : condition In ≤ Iz non respectée (IEC 60364-4-43 § 433.1).");
        if (i2 <= 1.45 * iz) n.Ok($"I2 = {N(i2)} A ≤ 1,45·Iz = {N(1.45 * iz)} A (IEC 60364-4-43 § 433.1).");
        else n.Fail($"I2 = {N(i2)} A > 1,45·Iz = {N(1.45 * iz)} A : condition I2 ≤ 1,45 Iz non respectée (IEC 60364-4-43 § 433.1).");
        return n.Result(new CableSizingValue(section, inA, itab.Value, f, iz, i2));
    }

    private static ProtectiveDevice Device(CableSizingInput input, double inA) => new(input.Protection, inA);

    /// <summary>Calibre et facteur de correction ; nul si hors domaine (raison déjà notée).</summary>
    private static (double In, double F)? Prepare(CableSizingInput input, Notes n)
    {
        n.Assume("Courants admissibles d'IEC 60364-5-52 annexe B ; neutre non chargé, taux d'harmoniques de rang 3 ≤ 15 % (§ 523.6 non appliqué).");
        n.Assume("Circuits groupés supposés de même nature et chargés de façon comparable (conditions du tableau B.52.17).");
        n.Assume("Facteurs non tabulés : ligne immédiatement plus défavorable, sans interpolation.");
        bool buried = input.Method == InstallationMethod.D;
        int circuits = input.Circuits ?? 1;
        double theta = input.AmbientTemperature ?? (buried ? CorrectionFactors.ReferenceGroundTemperature : CorrectionFactors.ReferenceAirTemperature);
        static string Dflt(bool isDefault) => isDefault ? " (défaut)" : "";
        n.Assume($"Conditions : {input.Conductor}, {input.Insulation}, méthode {input.Method}, {(int)input.Loaded} conducteurs chargés, {input.Protection} ; " +
            $"θ {(buried ? "sol" : "air")} = {N(theta)} °C{Dflt(input.AmbientTemperature is null)} ; " +
            $"{circuits} circuit(s) groupé(s){Dflt(input.Circuits is null)}{(circuits > 1 ? $", disposition {input.Grouping}" : "")}" +
            (buried ? $" ; résistivité thermique du sol {N(input.SoilResistivity ?? CorrectionFactors.ReferenceSoilResistivity)} K·m/W{Dflt(input.SoilResistivity is null)}" : "") +
            $" ; section minimale {N(input.MinimumSection ?? StandardValues.MinimumSection(input.Conductor))} mm²{(input.MinimumSection is null ? " (tableau 52.2)" : "")}.");
        var ratings = StandardValues.Ratings(input.Protection);
        if (input.Protection == ProtectionKind.CircuitBreaker60947) n.Assume(StandardValues.IndustrialBreakerRatingsSource);

        // Calibre.
        double inA;
        if (input.RatedCurrent is { } imposed)
        {
            inA = imposed;
            if (inA < input.DesignCurrent) n.Fail($"In = {N(inA)} A < Ib = {N(input.DesignCurrent)} A : condition Ib ≤ In non respectée (IEC 60364-4-43 § 433.1).");
            else n.Ok($"Ib = {N(input.DesignCurrent)} A ≤ In = {N(inA)} A (IEC 60364-4-43 § 433.1).");
            if (!ratings.Contains(inA))
                n.Assume($"Calibre imposé In = {N(inA)} A hors de la série normalisée tabulée pour {input.Protection} ({N(ratings[0])} à {N(ratings[^1])} A) : vérifier l'existence du dispositif.");
        }
        else
        {
            var pick = ratings.Where(r => r >= input.DesignCurrent).Select(r => (double?)r).FirstOrDefault();
            if (pick is null)
            {
                n.NotEvaluable($"Ib = {N(input.DesignCurrent)} A dépasse le plus grand calibre tabulé ({N(ratings[^1])} A) pour {input.Protection}.");
                return null;
            }
            inA = pick.Value;
            n.Ok($"Calibre normalisé retenu In = {N(inA)} A ≥ Ib = {N(input.DesignCurrent)} A.");
        }

        // Facteurs.
        var ft = buried ? CorrectionFactors.GroundTemperature(input.Insulation, theta) : CorrectionFactors.AmbientAir(input.Insulation, theta);
        if (ft is null)
        {
            n.NotEvaluable($"Température {N(theta)} °C hors du tableau {(buried ? "B.52.15" : "B.52.14")} pour l'isolant {input.Insulation}.");
            return null;
        }
        double f = ft.Value;
        if (buried)
        {
            n.Assume("Méthode D : valeurs de l'ancienne colonne D (câbles en conduits enterrés), confiance faible.");
            var fs = CorrectionFactors.SoilResistivity(input.SoilResistivity ?? CorrectionFactors.ReferenceSoilResistivity);
            if (fs is null)
            {
                n.NotEvaluable($"Résistivité thermique du sol {N(input.SoilResistivity!.Value)} K·m/W hors du tableau B.52.16 (≤ 3 K·m/W).");
                return null;
            }
            f *= fs.Value;
            if (circuits > 1)
            {
                n.NotEvaluable("Groupement de circuits enterrés (tableaux B.52.18/B.52.19) non couvert par ce module.");
                return null;
            }
        }
        else
        {
            if (input.Grouping == GroupingArrangement.SingleLayerOnWall && input.Method != InstallationMethod.C)
            {
                n.NotEvaluable("La ligne 2 du tableau B.52.17 (simple couche sur paroi) ne s'applique qu'à la méthode C.");
                return null;
            }
            var fg = CorrectionFactors.Grouping(input.Grouping, circuits);
            if (fg is null)
            {
                n.NotEvaluable($"{circuits} circuits groupés : hors du tableau B.52.17 (≤ 20).");
                return null;
            }
            f *= fg.Value;
        }
        return (inA, f);
    }

    private static void Validate(CableSizingInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Guard.Positive(input.DesignCurrent, nameof(input.DesignCurrent));
        Guard.Positive(input.RatedCurrent, nameof(input.RatedCurrent));
        Guard.Defined(input.Protection, nameof(input.Protection));
        Guard.Defined(input.Conductor, nameof(input.Conductor));
        Guard.Defined(input.Insulation, nameof(input.Insulation));
        Guard.Defined(input.Method, nameof(input.Method));
        Guard.Defined(input.Loaded, nameof(input.Loaded));
        Guard.Defined(input.Grouping, nameof(input.Grouping));
        if (input.AmbientTemperature is { } t) Guard.Range(t, MinTemperature, MaxTemperature, nameof(input.AmbientTemperature));
        Guard.Positive(input.SoilResistivity, nameof(input.SoilResistivity));
        Guard.Positive(input.MinimumSection, nameof(input.MinimumSection));
        if (input.Circuits < 1) throw new ArgumentOutOfRangeException(nameof(input), input.Circuits, "Circuits doit être ≥ 1.");
    }
}
