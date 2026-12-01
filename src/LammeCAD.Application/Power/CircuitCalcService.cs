using System.Globalization;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Calc.Tables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using Calc = LammeCAD.Domain.Calc;
using ProtectionKind = LammeCAD.Domain.Entities.ProtectionKind;

namespace LammeCAD.Application.Power;

/// <summary>
/// Données de réseau et d'environnement communes aux calculs. Aucune valeur n'est inventée : une donnée absente rend le calcul
/// correspondant « non évaluable » avec la raison ; seules les valeurs marquées « (défaut) » dans les hypothèses sont supposées.
/// </summary>
public sealed record CalcSettings
{
    /// <summary>Puissance de court-circuit du réseau amont (MVA) ; nul = courts-circuits, sélection, contrainte thermique et défaut TN/IT non évalués.</summary>
    public double? NetworkShortCircuitPowerMva { get; init; }
    /// <summary>Transformateur amont (facultatif).</summary>
    public TransformerData? Transformer { get; init; }
    /// <summary>Résistance de la prise de terre des masses RA (Ω), régime TT ; nul = non évalué.</summary>
    public double? EarthResistance { get; init; }
    /// <summary>Limite de chute de tension (%) ; nul = 3 % éclairage / 5 % autres usages (réseau public, défaut tracé).</summary>
    public double? VoltageDropLimitPercent { get; init; }
    /// <summary>Température ambiante (°C) ; nul = valeur de référence du moteur (défaut tracé).</summary>
    public double? AmbientTemperature { get; init; }
    /// <summary>Nombre de circuits jointifs ; nul = 1 (défaut tracé).</summary>
    public int? Circuits { get; init; }

    /// <summary>Réglages portés par l'entité du document.</summary>
    public static CalcSettings From(NetworkSettings n) => new()
    {
        NetworkShortCircuitPowerMva = n.NetworkShortCircuitPowerMva, Transformer = n.Transformer, EarthResistance = n.EarthResistance,
        VoltageDropLimitPercent = n.VoltageDropLimitPercent, AmbientTemperature = n.AmbientTemperature, Circuits = n.Circuits,
    };

    /// <summary>Entité singleton portant ces réglages.</summary>
    public NetworkSettings ToEntity() => new()
    {
        Id = NetworkSettings.SingletonId, NetworkShortCircuitPowerMva = NetworkShortCircuitPowerMva, Transformer = Transformer, EarthResistance = EarthResistance,
        VoltageDropLimitPercent = VoltageDropLimitPercent, AmbientTemperature = AmbientTemperature, Circuits = Circuits,
    };
}

/// <summary>Lecture et écriture des données de réseau dans le document (une transaction = une étape d'annulation).</summary>
public sealed class NetworkSettingsService
{
    private readonly ProjectDocument _doc;

    public NetworkSettingsService(ProjectDocument doc) => _doc = doc;

    /// <summary>Réglages du document ; tous absents (non évaluable) si le projet n'en porte pas.</summary>
    public CalcSettings Read() => _doc.Get<NetworkSettings>(NetworkSettings.SingletonId) is { } n ? CalcSettings.From(n) : new CalcSettings();

    /// <summary>Valide sans écrire.</summary>
    /// <exception cref="ArgumentException">Message français.</exception>
    public static void Validate(CalcSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.ToEntity().Error() is { } e) throw new ArgumentException($"Données de réseau invalides : {e}");
    }

    /// <summary>Écrit les réglages ; faux si rien ne change (aucune étape d'annulation).</summary>
    public bool Write(CalcSettings settings)
    {
        Validate(settings);
        var existing = _doc.Get<NetworkSettings>(NetworkSettings.SingletonId);
        var entity = settings.ToEntity();
        if (existing == null ? settings == new CalcSettings() : existing == entity) return false;
        using var tx = _doc.Begin("Données de réseau");
        if (existing == null) tx.Add(entity); else tx.Update(entity);
        tx.Commit();
        return true;
    }
}

/// <summary>Un calcul d'un circuit : valeur lisible, verdict du moteur, raisons et hypothèses.</summary>
public sealed record CalcLine(string Name, Verdict Verdict, string Value, ValueList<string> Reasons, ValueList<string> Assumptions, bool Refused = false)
{
    public string VerdictText => CalcText.Verdict(Verdict);
}

/// <summary>Tous les calculs d'un circuit. <see cref="Summary"/> est la donnée d'entrée de la table de circuits et de l'unifilaire.</summary>
public sealed record CircuitCalculation(EntityId Circuit, string BoardTag, string Tag, IReadOnlyList<CalcLine> Lines, CircuitCalcResult Summary,
    bool ProvisionalCurrent, string Disclaimer)
{
    public bool HasRefusedInput => Lines.Any(l => l.Refused);
}

/// <summary>Libellés (indicatifs : aucun verdict ne vaut conformité à la norme).</summary>
public static class CalcText
{
    public const string Source = "LammeCAD Calc : indicatif, à valider par une personne compétente";
    public const string ProvisionalNote = "Courant provisoire : des circuits sans phase affectée sont comptés sur chaque phase (majorant).";

    public static string Verdict(Verdict v) => v switch
    {
        Calc.Verdict.Compliant => "Critères satisfaits (indicatif)",
        Calc.Verdict.NonCompliant => "Critère non satisfait",
        _ => "Non évaluable",
    };

    public static string Verdict(CalcVerdict v) => v switch
    {
        CalcVerdict.Ok => "Critères satisfaits (indicatif)",
        CalcVerdict.Warning => "À vérifier",
        CalcVerdict.Fail => "Critère non satisfait",
        _ => "Non calculé",
    };
}

/// <summary>
/// Lance les moteurs <c>Domain/Calc</c> pour chaque circuit valide et convertit en <see cref="CircuitCalcResult"/>. Lecture seule
/// (aucune écriture dans le document). Toute exception de validation d'un moteur devient une ligne « entrée refusée » en français :
/// jamais de plantage.
/// </summary>
public sealed class CircuitCalcService
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private readonly ProjectDocument _doc;

    public CircuitCalcService(ProjectDocument doc) => _doc = doc;

    /// <summary>Calcule tous les circuits valides (ou ceux d'un tableau), dans l'ordre canonique du bilan.</summary>
    public IReadOnlyList<CircuitCalculation> Calculate(CalcSettings? settings = null, EntityId? board = null)
    {
        settings ??= new NetworkSettingsService(_doc).Read();
        var entities = _doc.Entities.ToList();
        var report = PowerBalance.Compute(entities);
        var result = new List<CircuitCalculation>();
        foreach (var cp in report.Circuits)
        {
            if (board != null && cp.Board != board) continue;
            if (_doc.Get<Circuit>(cp.Circuit) is not { } circuit || _doc.Get<Board>(cp.Board) is not { } b) continue;
            result.Add(CalculateCircuit(b, circuit, cp, report, settings));
        }
        return result;
    }

    /// <summary>Résultats prêts pour <see cref="CircuitTable"/> / <c>SingleLineGenerator</c> : un seul par circuit.</summary>
    public IReadOnlyList<CircuitCalcResult> Results(CalcSettings? settings = null, EntityId? board = null) =>
        Calculate(settings, board).Select(c => c.Summary).ToList();

    private CircuitCalculation CalculateCircuit(Board b, Circuit c, CircuitPower cp, PowerReport report, CalcSettings s)
    {
        var lines = new List<CalcLine>();
        double ib = cp.DesignCurrent;
        double section = c.Cable.CrossSection;
        var conductor = c.Cable.Conductor == ConductorMaterial.Aluminium ? Conductor.Aluminium : Conductor.Copper;
        var insulation = c.Cable.Insulation == InsulationKind.Xlpe ? Insulation.Xlpe : Insulation.Pvc;
        bool provisional = report.Issues.Any(i => i.Kind == PowerIssueKind.ProvisionalCurrent && (i.Subject == b.Id || i.Subject == c.Id));
        var device = DeviceOf(c.Protection, out var deviceReason);
        double? sized = null, drop = null;

        if (ib <= 0)
        {
            const string r = "courant d'emploi Ib nul : rien à calculer";
            lines.AddRange(new[] { NotRun("Dimensionnement du câble", r), NotRun("Chute de tension", r), NotRun("Court-circuit et pouvoir de coupure", r) });
        }
        else
        {
            // 1. Dimensionnement (installé puis calculé)
            if (device == null) lines.Add(NotRun("Dimensionnement du câble", deviceReason!));
            else if (!TryMethod(c.Cable.InstallationMethod, out var method, out var mReason)) lines.Add(NotRun("Dimensionnement du câble", mReason));
            else
            {
                var input = SizingInput(c, ib, device, conductor, insulation, method, s);
                lines.Add(section > 0
                    ? Run("Dimensionnement du câble", () => CableSizing.Check(input, section),
                        v => $"section installée {N(v.Section)} mm², Iz {N(v.Iz)} A pour In {N(v.RatedCurrent)} A")
                    : NotRun("Dimensionnement du câble", "section du câble non renseignée"));
                // Section calculée : pour le calibre installé s'il couvre Ib, sinon pour le calibre normalisé ≥ Ib (jamais une section calculée pour un calibre trop faible)
                bool ratingCovers = c.Protection.Rating >= ib;
                var forIb = ratingCovers ? input : input with { RatedCurrent = null };
                var sizeLine = Run("Section calculée", () => CableSizing.Size(forIb), v => $"{N(v.Section)} mm² (Iz {N(v.Iz)} A pour In {N(v.RatedCurrent)} A)");
                lines.Add(ratingCovers || sizeLine.Value.Length == 0 ? sizeLine
                    : sizeLine with { Assumptions = sizeLine.Assumptions.Append("Calibre installé inférieur à Ib : section calculée pour le calibre normalisé ≥ Ib").ToValueList() });
                try { sized = CableSizing.Size(forIb).Value?.Section; }
                catch (ArgumentException) { sized = null; }
            }

            // 2. Chute de tension
            if (section <= 0) lines.Add(NotRun("Chute de tension", "section du câble non renseignée"));
            else
            {
                double limit = s.VoltageDropLimitPercent ?? (c.Load.Kind == LoadKind.Lighting ? StandardValues.DropLimitPublicLighting : StandardValues.DropLimitPublicOther);
                var vin = new VoltageDropInput
                {
                    System = c.PhaseCount == 3 ? SupplySystem.ThreePhase : SupplySystem.SinglePhase, Conductor = conductor, Section = section, Length = c.Cable.Length,
                    Current = ib, LimitPercent = limit, PowerFactor = c.Load.PowerFactor, PhaseVoltage = c.PhaseCount == 2 ? b.Voltage : b.PhaseVoltage,
                };
                var line = Run("Chute de tension", () => VoltageDrop.Compute(vin), v => $"{N(v.TotalPercent)} % ({N(v.Volts)} V), limite {N(limit)} %");
                var extra = new List<string>();
                if (s.VoltageDropLimitPercent == null) extra.Add($"Limite {N(limit)} % (défaut : alimentation par réseau public, {(c.Load.Kind == LoadKind.Lighting ? "éclairage" : "autres usages")}) à valider");
                if (c.PhaseCount == 2) extra.Add("Circuit biphasé calculé comme monophasé sous la tension entre phases (hypothèse)");
                lines.Add(line with { Assumptions = line.Assumptions.Concat(extra).ToValueList() });
                try { drop = VoltageDrop.Compute(vin).Value?.TotalPercent; }
                catch (ArgumentException) { drop = null; }
            }

            // 3. Court-circuit, protection, contrainte thermique, contacts indirects, sélectivité
            if (s.NetworkShortCircuitPowerMva is not { } ssc)
            {
                const string r = "puissance de court-circuit du réseau (MVA) non renseignée";
                lines.AddRange(new[] { NotRun("Court-circuit et pouvoir de coupure", r), NotRun("Choix du dispositif de protection", r), NotRun("Contrainte thermique", r),
                    EarthFault(b, c, section, conductor, device, s, null) });
            }
            else
            {
                AddShortCircuitLines(lines, b, c, ib, section, conductor, insulation, device, deviceReason, s, ssc);
            }
        }

        var assumptions = lines.SelectMany(l => l.Assumptions).Concat(provisional ? new[] { CalcText.ProvisionalNote } : Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToValueList();
        var summary = new CircuitCalcResult(c.Id, sized, drop, Combine(lines), assumptions, CalcText.Source);
        return new CircuitCalculation(c.Id, b.Tag, c.Tag, lines, summary, provisional, CalcConstants.CalcDisclaimer);
    }

    private void AddShortCircuitLines(List<CalcLine> lines, Board b, Circuit c, double ib, double section, Conductor conductor, Insulation insulation,
        ProtectiveDevice? device, string? deviceReason, CalcSettings s, double ssc)
    {
        double? bc = c.Protection.BreakingCapacity > 0 ? c.Protection.BreakingCapacity : null;
        var atBoard = new ShortCircuitInput { NetworkShortCircuitPowerMva = ssc, Transformer = s.Transformer, NominalVoltage = b.Voltage, BreakingCapacityKa = bc };
        double? ik3 = null, ikMin = null;
        CalcLine scLine;
        try
        {
            var r = ShortCircuit.Impedance(atBoard);
            ik3 = r.Value?.Ik3Max;
            var asm = r.Assumptions.Concat(new[] { "Icc max prise à la source (liaison source-tableau négligée : majorant)" }).ToList();
            var reasons = r.Reasons.ToList();
            if (section > 0)
            {
                var end = ShortCircuit.Impedance(atBoard with
                {
                    BreakingCapacityKa = null,
                    Cables = ValueList.Of(new CableSegment(conductor, section, c.Cable.Length, section)),
                });
                ikMin = end.Value?.IkMin;
                asm.Add("Icc min en bout de câble ; conducteur de retour supposé de même section que la phase (défaut)");
                asm.AddRange(end.Assumptions);
            }
            else asm.Add("Section du câble non renseignée : Icc min en bout de câble non calculé");
            scLine = new CalcLine("Court-circuit et pouvoir de coupure", r.Verdict,
                r.Value is { } v ? $"Ik3max {N(v.Ik3Max)} A" + (ikMin is { } m ? $", Ikmin {N(m)} A" : "") : "", reasons.ToValueList(), asm.Distinct(StringComparer.Ordinal).ToValueList());
        }
        catch (ArgumentException ex) { scLine = Refused("Court-circuit et pouvoir de coupure", ex.Message); }
        lines.Add(scLine);

        // Choix du dispositif
        if (device == null) lines.Add(NotRun("Choix du dispositif de protection", deviceReason!));
        else if (ik3 is not { } imax) lines.Add(NotRun("Choix du dispositif de protection", "Icc max indisponible"));
        else
        {
            double? iz = null;
            if (section > 0 && TryMethod(c.Cable.InstallationMethod, out var method, out _))
            {
                try { iz = CableSizing.Check(SizingInput(c, ib, device, conductor, insulation, method, s), section).Value?.Iz; }
                catch (ArgumentException) { iz = null; }
            }
            var sel = new BreakerSelectionInput { DesignCurrent = ib, MaxShortCircuitCurrent = imax, Kind = device.Kind, Curve = device.Curve, MinShortCircuitCurrent = ikMin, Iz = iz };
            lines.Add(Run("Choix du dispositif de protection", () => BreakerSelection.Select(sel),
                v => $"calibre normalisé {N(v.Device.Rating)} A (installé {(c.Protection.Rating > 0 ? N(c.Protection.Rating) + " A" : "non renseigné")}), pouvoir de coupure requis {N(v.RequiredBreakingCapacity / 1000)} kA"));
        }

        // Contrainte thermique : durée 0,1 s = borne haute du déclenchement instantané (hypothèse), disjoncteurs seulement
        if (section <= 0) lines.Add(NotRun("Contrainte thermique", "section du câble non renseignée"));
        else if (ik3 is not { } i3) lines.Add(NotRun("Contrainte thermique", "Icc max indisponible"));
        else if (device is not { Kind: Calc.ProtectionKind.CircuitBreaker60898 or Calc.ProtectionKind.CircuitBreaker60947 })
            lines.Add(NotRun("Contrainte thermique", "énergie traversante (I²t) du fusible ou absence de dispositif : valeur constructeur requise"));
        else
        {
            var line = Run("Contrainte thermique", () => ThermalStress.Check(conductor, insulation, section, i3, 0.1), v => $"k²S² {N(v.Withstand)} A²s pour I²t {N(v.Energy)} A²s");
            lines.Add(line with { Assumptions = line.Assumptions.Append("Durée 0,1 s = borne haute du déclenchement instantané d'un disjoncteur, Icc max à la source (majorant) ; l'I²t constructeur fait foi").ToValueList() });
        }

        lines.Add(EarthFault(b, c, section, conductor, device, s, ik3));

        // Sélectivité avec le circuit amont (tableau alimenté par un départ)
        if (b.SupplyCircuit is { } up && _doc.Get<Circuit>(up) is { } upCircuit)
        {
            var upDev = DeviceOf(upCircuit.Protection, out var upReason);
            if (upDev == null || device == null || ik3 is not { } iMax || c.Protection.Rating <= 0 || upCircuit.Protection.Rating <= 0)
                lines.Add(NotRun("Sélectivité avec l'amont (indicatif)", upDev == null ? "amont : " + upReason : device == null ? deviceReason! : ik3 == null ? "Icc max indisponible" : "calibre amont ou aval non renseigné"));
            else lines.Add(Run("Sélectivité avec l'amont (indicatif)", () => Selectivity.Check(upDev, device, iMax),
                v => $"{v.Level}{(v.Limit is { } l ? $" jusqu'à {N(l)} A" : "")}, rapport des calibres {N(v.RatingRatio)}"));
        }
    }

    private static CableSizingInput SizingInput(Circuit c, double ib, ProtectiveDevice device, Conductor conductor, Insulation insulation, Calc.InstallationMethod method, CalcSettings s) => new()
    {
        DesignCurrent = ib, RatedCurrent = c.Protection.Rating > 0 ? c.Protection.Rating : null, Protection = device.Kind, Conductor = conductor,
        Insulation = insulation, Method = method, Loaded = c.PhaseCount == 3 ? LoadedConductors.Three : LoadedConductors.Two,
        AmbientTemperature = s.AmbientTemperature, Circuits = s.Circuits,
    };

    private CalcLine EarthFault(Board b, Circuit c, double section, Conductor conductor, ProtectiveDevice? device, CalcSettings s, double? ik3)
    {
        const string Name = "Protection contre les contacts indirects";
        if (b.Earthing == EarthingSystem.TT)
        {
            if (s.EarthResistance is not { } ra) return NotRun(Name, "régime TT : résistance de prise de terre RA non renseignée");
            if (c.Protection.ResidualCurrent <= 0) return NotRun(Name, "régime TT : dispositif différentiel (IΔn) non renseigné");
            return Run(Name, () => EarthFaultProtection.Tt(ra, c.Protection.ResidualCurrent / 1000, 50, b.PhaseVoltage), v => $"RA max {N(v.MaxEarthResistance)} Ω pour IΔn {N(c.Protection.ResidualCurrent)} mA");
        }
        if (ik3 == null) return NotRun(Name, "puissance de court-circuit du réseau (MVA) non renseignée");
        if (section <= 0) return NotRun(Name, "section du câble non renseignée");
        if (device is not { Kind: Calc.ProtectionKind.CircuitBreaker60898 or Calc.ProtectionKind.CircuitBreaker60947 } || c.Protection.Rating <= 0)
            return NotRun(Name, "courant de déclenchement Ia : disjoncteur à calibre renseigné requis (fusible : courbe constructeur)");
        double ia = TripCharacteristics.InstantaneousMax(device.Curve, c.Protection.Rating);
        Func<CalcResult<EarthFaultValue>> run = b.Earthing == EarthingSystem.IT
            ? () => EarthFaultProtection.It(conductor, section, section, c.Cable.Length, ia, false, null, b.PhaseVoltage)
            : () => EarthFaultProtection.Tn(conductor, section, section, c.Cable.Length, ia, b.PhaseVoltage);
        var line = Run(Name, run, v => $"longueur max {N(v.MaxLength)} m pour Ia {N(ia)} A, longueur installée {N(c.Cable.Length)} m");
        return line with { Assumptions = line.Assumptions.Append("Conducteur de protection supposé de même section que la phase (défaut)" + (b.Earthing == EarthingSystem.IT ? " ; neutre non distribué (défaut)" : "")).ToValueList() };
    }

    // ---------- conversions ----------

    private static ProtectiveDevice? DeviceOf(CircuitProtection p, out string? reason)
    {
        reason = null;
        if (p.Kind is ProtectionKind.None or ProtectionKind.SwitchDisconnector)
        {
            reason = "pas de dispositif de protection contre les surcharges et courts-circuits";
            return null;
        }
        var kind = p.Kind switch
        {
            ProtectionKind.MotorCircuitBreaker => Calc.ProtectionKind.CircuitBreaker60947,
            ProtectionKind.Fuse => Calc.ProtectionKind.FuseGG,
            _ => Calc.ProtectionKind.CircuitBreaker60898,
        };
        var curve = Enum.TryParse<TripCurve>((p.Curve ?? "").Trim().ToUpperInvariant(), out var cv) && Enum.IsDefined(cv) ? cv : TripCurve.C;
        // Un calibre nul est toléré par CableSizing (calibre choisi) ; Selectivity et TN exigent un calibre : vérifié par l'appelant.
        return new ProtectiveDevice(kind, p.Rating > 0 ? p.Rating : 1, curve);
    }

    private static bool TryMethod(string text, out Calc.InstallationMethod method, out string reason)
    {
        method = default;
        var t = (text ?? "").Trim().ToUpperInvariant();
        if (t.Length == 0) { reason = "méthode de pose non renseignée"; return false; }
        if (Enum.GetNames<Calc.InstallationMethod>().Contains(t, StringComparer.Ordinal)) { method = Enum.Parse<Calc.InstallationMethod>(t); reason = ""; return true; }
        reason = $"méthode de pose « {t} » hors périmètre (A1, A2, B1, B2, C, D seulement)";
        return false;
    }

    private static CalcVerdict Combine(IReadOnlyList<CalcLine> lines)
    {
        if (lines.Count == 0) return CalcVerdict.NotComputed;
        if (lines.Any(l => l.Verdict == Verdict.NonCompliant)) return CalcVerdict.Fail;
        if (lines.Any(l => l.Verdict == Verdict.NotEvaluable)) return lines.Any(l => l.Verdict == Verdict.Compliant) ? CalcVerdict.Warning : CalcVerdict.NotComputed;
        return CalcVerdict.Ok;
    }

    private static CalcLine Run<T>(string name, Func<CalcResult<T>> f, Func<T, string> text) where T : class
    {
        try
        {
            var r = f();
            return new CalcLine(name, r.Verdict, r.Value is { } v ? text(v) : "", r.Reasons, r.Assumptions);
        }
        catch (ArgumentException ex) { return Refused(name, ex.Message); }
    }

    private static CalcLine Refused(string name, string message) =>
        new(name, Verdict.NotEvaluable, "", ValueList.Of("Entrée refusée par le calcul : " + message), ValueList<string>.Empty, true);

    private static CalcLine NotRun(string name, string reason) =>
        new(name, Verdict.NotEvaluable, "", ValueList.Of("Non évalué : " + reason), ValueList<string>.Empty);

    private static string N(double v) => v.ToString("0.##", Fr);
}
