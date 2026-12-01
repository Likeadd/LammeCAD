using System.Numerics;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Power;

public enum CalcVerdict { NotComputed, Ok, Warning, Fail }

/// <summary>
/// Résultat du calcul normatif d'un circuit (produit par <c>Domain/Calc</c> ou l'Application, ADR-0009 § 9) :
/// section calculée (mm²), chute de tension (%), verdict, hypothèses. Donnée d'entrée de la table et de l'unifilaire.
/// </summary>
public sealed record CircuitCalcResult(
    EntityId Circuit, double? CrossSection = null, double? VoltageDrop = null, CalcVerdict Verdict = CalcVerdict.NotComputed,
    ValueList<string> Assumptions = default, string Source = "");

/// <summary>Ligne de la table de circuits. Nombres en unités du modèle (mm², m, kW, A, %).</summary>
public sealed record CircuitRow(
    EntityId Circuit, EntityId Board, string BoardTag, string Tag, string Designation, string Protection, string Breaking,
    string Cable, string InstallationMethod, double CrossSection, double Length, double Power, int PhaseCount, string Phases,
    double DesignCurrent, double? VoltageDrop, double? CalculatedSection, CalcVerdict Verdict, string Feeds)
{
    public static string VerdictText(CalcVerdict v) => v switch
    {
        CalcVerdict.Ok => "OK",
        CalcVerdict.Warning => "alerte",
        CalcVerdict.Fail => "critère non satisfait",
        _ => "",
    };

    /// <summary>Cellules dans l'ordre de <see cref="CircuitTable.Columns"/>.</summary>
    public ValueList<string> Cells() => ValueList.Of(
        BoardTag, Tag, Designation, Protection, Breaking, Cable, InstallationMethod, Cables.CableCheck.Mm(CrossSection),
        Cables.CableCheck.Mm(Length), PowerBalance.F(Power), Phases, PowerBalance.F(DesignCurrent),
        VoltageDrop is { } u ? PowerBalance.F(u) : "", CalculatedSection is { } s ? Cables.CableCheck.Mm(s) : "", VerdictText(Verdict), Feeds);
}

/// <summary>Table de circuits neutre (prête pour Excel/PDF) ; source unique des libellés de l'unifilaire.</summary>
public sealed record CircuitTable(ValueList<CircuitRow> Rows)
{
    public static readonly ValueList<string> Columns = ValueList.Of(
        "Tableau", "Circuit", "Désignation", "Protection", "PdC / DR", "Câble", "Pose", "Section (mm²)", "Longueur (m)",
        "Puissance (kW)", "Phases", "Ib (A)", "ΔU (%)", "Section calculée (mm²)", "Verdict", "Alimente");

    /// <summary>
    /// Table de tout le projet, ou du seul tableau <c>board</c>. <c>report</c> : bilan du même instantané (nul = calculé) ;
    /// <c>calc</c> : résultats de calcul, au plus un par circuit (sinon <see cref="ArgumentException"/>).
    /// </summary>
    public static CircuitTable Build(IEnumerable<Entity> entities, PowerReport? report = null, IEnumerable<CircuitCalcResult>? calc = null, EntityId? board = null)
    {
        var model = new PowerModel(entities);
        report ??= model.Run(false, false, new PowerOptions()).Report;
        return new CircuitTable(BuildRows(model, report, CalcIndex(calc), board).ToValueList());
    }

    internal static Dictionary<EntityId, CircuitCalcResult> CalcIndex(IEnumerable<CircuitCalcResult>? calc)
    {
        var d = new Dictionary<EntityId, CircuitCalcResult>();
        foreach (var r in calc ?? Enumerable.Empty<CircuitCalcResult>())
        {
            if (r == null) throw new ArgumentException("résultat de calcul nul", nameof(calc));
            if (!d.TryAdd(r.Circuit, r)) throw new ArgumentException($"deux résultats de calcul pour le circuit {r.Circuit}", nameof(calc));
        }
        return d;
    }

    internal static IEnumerable<CircuitRow> BuildRows(PowerModel model, PowerReport report, Dictionary<EntityId, CircuitCalcResult> calc, EntityId? only)
    {
        foreach (var b in model.Boards)
        {
            if (only is { } o && b.Id != o) continue;
            foreach (var c in model.CircuitsOf(b.Id))
            {
                var p = report.Circuit(c.Id);
                var r = calc.GetValueOrDefault(c.Id);
                yield return new CircuitRow(c.Id, b.Id, b.Tag, c.Tag, c.Designation, ProtectionText(c.Protection), BreakingText(c.Protection),
                    // « Puissance » = Pinst = Pn / η (puissance absorbée ; départ de tableau : Σ aval). À VALIDER par un électricien/BE avant usage réel
                    c.Cable.Reference, c.Cable.InstallationMethod, c.Cable.CrossSection, c.Cable.Length, p?.InstalledPower ?? 0, c.PhaseCount,
                    PhasesText(c with { Phases = PowerModel.EffectivePhases(c, b, c.Phases) }), p?.DesignCurrent ?? 0, r?.VoltageDrop, r?.CrossSection, r?.Verdict ?? CalcVerdict.NotComputed,
                    string.Join(", ", model.FedBy(c.Id).Select(d => d.Tag)));
            }
        }
    }

    public static string ProtectionText(CircuitProtection p)
    {
        var kind = p.Kind switch
        {
            ProtectionKind.CircuitBreaker => "Disj.",
            ProtectionKind.ResidualCurrentBreaker => "DD",
            ProtectionKind.MotorCircuitBreaker => "Disj. mot.",
            ProtectionKind.Fuse => "Fus.",
            ProtectionKind.SwitchDisconnector => "Inter.",
            _ => "",
        };
        if (kind.Length == 0) return "";
        var parts = new List<string> { kind };
        if (p.Curve.Trim().Length > 0) parts.Add(p.Curve.Trim());
        if (p.Rating > 0) parts.Add($"{PowerBalance.F(p.Rating)} A");
        return string.Join(" ", parts);
    }

    public static string BreakingText(CircuitProtection p)
    {
        var parts = new List<string>();
        if (p.BreakingCapacity > 0) parts.Add($"{PowerBalance.F(p.BreakingCapacity)} kA");
        if (p.ResidualCurrent > 0) parts.Add($"{PowerBalance.F(p.ResidualCurrent)} mA");
        return string.Join(" / ", parts);
    }

    public static string PhasesText(Circuit c)
    {
        if (c.PhaseCount == 3) return "Tri";
        if (BitOperations.PopCount((uint)c.Phases) == 0) return "?";
        return string.Join("+", new[] { PhaseSet.L1, PhaseSet.L2, PhaseSet.L3 }.Where(p => c.Phases.HasFlag(p)));
    }
}
