using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VoltCAD.Application.Power;
using VoltCAD.Domain;
using VoltCAD.Domain.Calc;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Power;
using ProtectionKind = VoltCAD.Domain.Entities.ProtectionKind;

namespace VoltCAD.UI.ViewModels;

/// <summary>Champ d'un formulaire générique (texte ou liste de choix) : l'écran ne connaît que ce contrat, les tests le pilotent sans fenêtre.</summary>
public sealed class FormField
{
    public FormField(string label, Func<string> get, Action<string> set, IReadOnlyList<string>? choices = null)
    {
        Label = label; Get = get; Set = set; Choices = choices;
    }

    public string Label { get; }
    public Func<string> Get { get; }
    public Action<string> Set { get; }
    public IReadOnlyList<string>? Choices { get; }
    /// <summary>Valeur en cours d'édition (lue/écrite par la fenêtre).</summary>
    public string Text { get; set; } = "";
}

/// <summary>Saisie de nombres à la française (virgule ou point) et d'énumérations libellées ; messages d'erreur en français.</summary>
internal static class FormParse
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static string Num(double v) => v.ToString("0.###", Fr);

    public static double Number(string label, string text)
    {
        var t = (text ?? "").Trim().Replace(',', '.');
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v))
            throw new ArgumentException($"« {label} » : nombre invalide (« {text} »)");
        return v;
    }

    public static double? OptionalNumber(string label, string text) => string.IsNullOrWhiteSpace(text) ? null : Number(label, text);

    public static int Integer(string label, string text)
    {
        var v = Number(label, text);
        if (v != Math.Floor(v) || v is < int.MinValue or > int.MaxValue) throw new ArgumentException($"« {label} » : entier attendu (« {text} »)");
        return (int)v;
    }

    public static T Choice<T>(string label, string text, IReadOnlyList<(string Text, T Value)> map)
    {
        foreach (var (t, v) in map) if (string.Equals(t, (text ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return v;
        throw new ArgumentException($"« {label} » : valeur inconnue (« {text} »), attendu : {string.Join(", ", map.Select(m => m.Text))}");
    }

    public static string TextOf<T>(T value, IReadOnlyList<(string Text, T Value)> map) where T : notnull =>
        map.FirstOrDefault(m => EqualityComparer<T>.Default.Equals(m.Value, value)).Text ?? value.ToString()!;

    public static PhaseSet Phases(string text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t == "?") return PhaseSet.None;
        var set = PhaseSet.None;
        foreach (var part in t.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            set |= part.ToUpperInvariant() switch
            {
                "L1" => PhaseSet.L1, "L2" => PhaseSet.L2, "L3" => PhaseSet.L3,
                _ => throw new ArgumentException($"« Phases affectées » : « {part} » inconnu (attendu L1, L2, L3 séparés par +)"),
            };
        return set;
    }
}

/// <summary>Brouillon de tableau (formulaire). <see cref="Apply"/> lève <see cref="ArgumentException"/> en français si une saisie est invalide.</summary>
public sealed class BoardDraft
{
    private static readonly IReadOnlyList<(string, EarthingSystem)> Earthing = new[]
    {
        ("TT", EarthingSystem.TT), ("TN-C", EarthingSystem.TNC), ("TN-S", EarthingSystem.TNS), ("TN-C-S", EarthingSystem.TNCS), ("IT", EarthingSystem.IT),
    };

    public string Tag = "", Location = "", Description = "", Source = "", U = "400", V = "230", Phases = "3", System = "TT", Ks = "1", Rated = "0";

    public static BoardDraft From(Board? b)
    {
        if (b == null) return new BoardDraft();
        return new BoardDraft
        {
            Tag = b.Tag, Location = b.Location, Description = b.Description, Source = b.Source, U = FormParse.Num(b.Voltage), V = FormParse.Num(b.PhaseVoltage),
            Phases = b.PhaseCount.ToString(CultureInfo.InvariantCulture), System = FormParse.TextOf(b.Earthing, Earthing), Ks = FormParse.Num(b.Ks), Rated = FormParse.Num(b.RatedCurrent),
        };
    }

    public IReadOnlyList<FormField> Fields => new[]
    {
        new FormField("Repère", () => Tag, v => Tag = v), new FormField("Localisation", () => Location, v => Location = v),
        new FormField("Description", () => Description, v => Description = v), new FormField("Source (amont)", () => Source, v => Source = v),
        new FormField("Tension entre phases U (V)", () => U, v => U = v), new FormField("Tension phase-neutre V (V)", () => V, v => V = v),
        new FormField("Nombre de phases (1 ou 3)", () => Phases, v => Phases = v, new[] { "1", "3" }),
        new FormField("Régime de neutre", () => System, v => System = v, Earthing.Select(e => e.Item1).ToList()),
        new FormField("Coefficient de simultanéité Ks", () => Ks, v => Ks = v),
        new FormField("Courant assigné (A, 0 = non contrôlé)", () => Rated, v => Rated = v),
    };

    public Board Apply(Board @base) => @base with
    {
        Tag = Tag.Trim(), Location = Location, Description = Description, Source = Source,
        Voltage = FormParse.Number("Tension U", U), PhaseVoltage = FormParse.Number("Tension V", V), PhaseCount = FormParse.Integer("Nombre de phases", Phases),
        Earthing = FormParse.Choice("Régime de neutre", System, Earthing), Ks = FormParse.Number("Ks", Ks), RatedCurrent = FormParse.Number("Courant assigné", Rated),
    };
}

/// <summary>Brouillon de circuit (formulaire).</summary>
public sealed class CircuitDraft
{
    private static readonly IReadOnlyList<(string, LoadKind)> Kinds = new[]
    {
        ("Autre", LoadKind.Other), ("Moteur", LoadKind.Motor), ("Éclairage", LoadKind.Lighting), ("Prises", LoadKind.Socket), ("Chauffage", LoadKind.Heating),
    };
    private static readonly IReadOnlyList<(string, ProtectionKind)> Protections = new[]
    {
        ("Aucune", ProtectionKind.None), ("Disjoncteur", ProtectionKind.CircuitBreaker), ("Différentiel", ProtectionKind.ResidualCurrentBreaker),
        ("Disjoncteur moteur", ProtectionKind.MotorCircuitBreaker), ("Fusible", ProtectionKind.Fuse), ("Interrupteur-sectionneur", ProtectionKind.SwitchDisconnector),
    };
    private static readonly IReadOnlyList<(string, ConductorMaterial)> Materials = new[] { ("Cuivre", ConductorMaterial.Copper), ("Aluminium", ConductorMaterial.Aluminium) };
    private static readonly IReadOnlyList<(string, InsulationKind)> Insulations = new[] { ("PVC", InsulationKind.Pvc), ("PRC", InsulationKind.Xlpe) };
    private static readonly IReadOnlyList<(string, bool)> YesNo = new[] { ("Non", false), ("Oui", true) };

    public string Tag = "", Designation = "", Kind = "Autre", Power = "0", PowerFactor = "1", Ku = "1", Efficiency = "1", Imposed = "", PhaseCount = "1", Phases = "", Locked = "Non",
        Protection = "Disjoncteur", Rating = "0", Curve = "C", Breaking = "0", Residual = "0", CableRef = "", Section = "0", Length = "0", Method = "", Material = "Cuivre", Insulation = "PVC";

    public static CircuitDraft From(Circuit? c)
    {
        if (c == null) return new CircuitDraft();
        return new CircuitDraft
        {
            Tag = c.Tag, Designation = c.Designation, Kind = FormParse.TextOf(c.Load.Kind, Kinds), Power = FormParse.Num(c.Load.Power), PowerFactor = FormParse.Num(c.Load.PowerFactor),
            Ku = FormParse.Num(c.Load.Ku), Efficiency = FormParse.Num(c.Load.Efficiency), Imposed = c.Load.DesignCurrent is { } d ? FormParse.Num(d) : "",
            PhaseCount = c.PhaseCount.ToString(CultureInfo.InvariantCulture), Phases = c.Phases == PhaseSet.None ? "" : PowerService.PhasesText(c.Phases), Locked = FormParse.TextOf(c.PhasesLocked, YesNo),
            Protection = FormParse.TextOf(c.Protection.Kind, Protections), Rating = FormParse.Num(c.Protection.Rating), Curve = c.Protection.Curve,
            Breaking = FormParse.Num(c.Protection.BreakingCapacity), Residual = FormParse.Num(c.Protection.ResidualCurrent), CableRef = c.Cable.Reference,
            Section = FormParse.Num(c.Cable.CrossSection), Length = FormParse.Num(c.Cable.Length), Method = c.Cable.InstallationMethod,
            Material = FormParse.TextOf(c.Cable.Conductor, Materials), Insulation = FormParse.TextOf(c.Cable.Insulation, Insulations),
        };
    }

    public IReadOnlyList<FormField> Fields => new[]
    {
        new FormField("Repère", () => Tag, v => Tag = v), new FormField("Désignation", () => Designation, v => Designation = v),
        new FormField("Type de charge", () => Kind, v => Kind = v, Kinds.Select(k => k.Item1).ToList()),
        new FormField("Puissance nominale (kW)", () => Power, v => Power = v), new FormField("cos φ", () => PowerFactor, v => PowerFactor = v),
        new FormField("Ku (utilisation)", () => Ku, v => Ku = v), new FormField("Rendement η", () => Efficiency, v => Efficiency = v),
        new FormField("Courant d'emploi imposé (A, vide = calculé)", () => Imposed, v => Imposed = v),
        new FormField("Nombre de phases (1 à 3)", () => PhaseCount, v => PhaseCount = v, new[] { "1", "2", "3" }),
        new FormField("Phases affectées (ex. L1+L2, vide = sans phase)", () => Phases, v => Phases = v),
        new FormField("Phases verrouillées", () => Locked, v => Locked = v, YesNo.Select(y => y.Item1).ToList()),
        new FormField("Protection", () => Protection, v => Protection = v, Protections.Select(p => p.Item1).ToList()),
        new FormField("Calibre (A)", () => Rating, v => Rating = v), new FormField("Courbe (B, C, D, gG…)", () => Curve, v => Curve = v),
        new FormField("Pouvoir de coupure (kA)", () => Breaking, v => Breaking = v), new FormField("Différentiel IΔn (mA, 0 = aucun)", () => Residual, v => Residual = v),
        new FormField("Câble (référence)", () => CableRef, v => CableRef = v), new FormField("Section (mm²)", () => Section, v => Section = v),
        new FormField("Longueur (m)", () => Length, v => Length = v), new FormField("Mode de pose (A1, A2, B1, B2, C, D)", () => Method, v => Method = v),
        new FormField("Âme", () => Material, v => Material = v, Materials.Select(m => m.Item1).ToList()),
        new FormField("Isolant", () => Insulation, v => Insulation = v, Insulations.Select(i => i.Item1).ToList()),
    };

    public Circuit Apply(Circuit @base) => @base with
    {
        Tag = Tag.Trim(), Designation = Designation, PhaseCount = FormParse.Integer("Nombre de phases", PhaseCount), Phases = FormParse.Phases(Phases),
        PhasesLocked = FormParse.Choice("Phases verrouillées", Locked, YesNo),
        Load = new CircuitLoad
        {
            Kind = FormParse.Choice("Type de charge", Kind, Kinds), Power = FormParse.Number("Puissance", Power), PowerFactor = FormParse.Number("cos φ", PowerFactor),
            Ku = FormParse.Number("Ku", Ku), Efficiency = FormParse.Number("Rendement", Efficiency), DesignCurrent = FormParse.OptionalNumber("Courant imposé", Imposed),
        },
        Protection = new CircuitProtection
        {
            Kind = FormParse.Choice("Protection", Protection, Protections), Rating = FormParse.Number("Calibre", Rating), Curve = Curve.Trim(),
            BreakingCapacity = FormParse.Number("Pouvoir de coupure", Breaking), ResidualCurrent = FormParse.Number("IΔn", Residual),
        },
        Cable = new CircuitCable
        {
            Reference = CableRef, CrossSection = FormParse.Number("Section", Section), Length = FormParse.Number("Longueur", Length), InstallationMethod = Method.Trim(),
            Conductor = FormParse.Choice("Âme", Material, Materials), Insulation = FormParse.Choice("Isolant", Insulation, Insulations),
        },
    };
}

/// <summary>Données de réseau pour les calculs (formulaire) ; un champ vide = non renseigné (le calcul concerné est alors non évaluable ou utilise un défaut tracé).</summary>
public sealed class CalcSettingsDraft
{
    public string Ssc = "", EarthResistance = "", DropLimit = "", Ambient = "", Circuits = "";

    public static CalcSettingsDraft From(CalcSettings s) => new()
    {
        Ssc = s.NetworkShortCircuitPowerMva is { } a ? FormParse.Num(a) : "", EarthResistance = s.EarthResistance is { } r ? FormParse.Num(r) : "",
        DropLimit = s.VoltageDropLimitPercent is { } l ? FormParse.Num(l) : "", Ambient = s.AmbientTemperature is { } t ? FormParse.Num(t) : "",
        Circuits = s.Circuits is { } n ? n.ToString(CultureInfo.InvariantCulture) : "",
    };

    public IReadOnlyList<FormField> Fields => new[]
    {
        new FormField("Puissance de court-circuit du réseau (MVA)", () => Ssc, v => Ssc = v),
        new FormField("Résistance de prise de terre RA (Ω, régime TT)", () => EarthResistance, v => EarthResistance = v),
        new FormField("Limite de chute de tension (%, vide = 3 éclairage / 5 autres, défaut)", () => DropLimit, v => DropLimit = v),
        new FormField("Température ambiante (°C, vide = référence, défaut)", () => Ambient, v => Ambient = v),
        new FormField("Circuits jointifs (vide = 1, défaut)", () => Circuits, v => Circuits = v),
    };

    public CalcSettings Apply(CalcSettings @base) => @base with
    {
        NetworkShortCircuitPowerMva = FormParse.OptionalNumber("Puissance de court-circuit", Ssc), EarthResistance = FormParse.OptionalNumber("RA", EarthResistance),
        VoltageDropLimitPercent = FormParse.OptionalNumber("Limite de chute de tension", DropLimit), AmbientTemperature = FormParse.OptionalNumber("Température", Ambient),
        Circuits = string.IsNullOrWhiteSpace(Circuits) ? null : FormParse.Integer("Circuits jointifs", Circuits),
    };
}

// ---------- lignes de la fenêtre ----------

public sealed record BoardBalanceRow(EntityId Board, string Tag, string Installed, string Used, string Demand, string Apparent, string Current, string Phases, string Imbalance, string Note);

public sealed record GridRow(EntityId Circuit, IReadOnlyList<string> Cells);

public sealed record PowerIssueRow(PowerIssueKind Kind, string KindText, string Subject, string Detail, EntityId SubjectId)
{
    public bool IsProvisional => Kind == PowerIssueKind.ProvisionalCurrent;

    public static string Label(PowerIssueKind k) => k switch
    {
        PowerIssueKind.MissingBoard => "Tableau introuvable", PowerIssueKind.InvalidBoard => "Tableau invalide", PowerIssueKind.InvalidCircuit => "Circuit invalide",
        PowerIssueKind.DuplicateBoardTag => "Repère de tableau en double", PowerIssueKind.DuplicateCircuitTag => "Repère de circuit en double",
        PowerIssueKind.MissingSupplyCircuit => "Départ d'alimentation introuvable", PowerIssueKind.SupplyCycle => "Boucle d'alimentation",
        PowerIssueKind.MissingLoadRef => "Charge introuvable", PowerIssueKind.FeederLoadIgnored => "Charge du départ ignorée (aval retenu)",
        PowerIssueKind.PhaseMismatch => "Phases incohérentes", PowerIssueKind.PhaseUnassigned => "Phase non affectée", PowerIssueKind.CircuitOverload => "Circuit surchargé",
        PowerIssueKind.BoardOverload => "Tableau surchargé", PowerIssueKind.PhaseImbalance => "Déséquilibre des phases",
        PowerIssueKind.ProvisionalCurrent => "Courant provisoire (circuits sans phase)", PowerIssueKind.SupplyMismatch => "Alimentation incohérente",
        PowerIssueKind.VoltageMismatch => "Tensions incohérentes", _ => k.ToString(),
    };
}

public sealed record CalcLineRow(string Name, string Verdict, string Value, string Reasons, bool Refused);

/// <summary>Hypothèse d'un calcul ; <see cref="IsDefault"/> = valeur prise par défaut (mise en évidence à l'écran).</summary>
public sealed record AssumptionRow(string Text)
{
    public bool IsDefault => Text.Contains("(défaut)", StringComparison.Ordinal);
}

/// <summary>
/// État de la fenêtre « Tableaux et circuits » : bilan par tableau, grille de circuits, anomalies, calcul du circuit sélectionné.
/// Les résultats de calcul ne sont montrés que s'ils correspondent à la révision courante du document (jamais de résultat périmé).
/// </summary>
public sealed class PowerPanelViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private IReadOnlyList<CircuitCalculation>? _calc;
    private List<Entity>? _calcState;
    private CalcSettings? _calcSettings;
    private EntityId? _board, _circuit;
    private string _status = "";

    public PowerPanelViewModel(MainViewModel main) { _main = main; }

    public string Disclaimer => CalcConstants.CalcDisclaimer;
    public string IndicativeNote => VoltCAD.Infrastructure.Export.PowerExport.IndicativeNote;
    public IReadOnlyList<string> Columns => CircuitTable.Columns;

    public ObservableCollection<BoardBalanceRow> Boards { get; } = new();
    public ObservableCollection<GridRow> Circuits { get; } = new();
    public ObservableCollection<PowerIssueRow> Issues { get; } = new();
    public ObservableCollection<CalcLineRow> CalcLines { get; } = new();
    public ObservableCollection<AssumptionRow> Assumptions { get; } = new();

    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    /// <summary>Vrai si aucun tableau ni circuit, ni les données de réseau, n'a changé depuis le calcul (les folios générés ne l'invalident pas).</summary>
    public bool HasFreshCalc => _calc != null && _calcSettings == _main.CalcSettings && State().SequenceEqual(_calcState!);

    private List<Entity> State() => _main.Doc.Entities.Where(e => e is Board or Circuit).OrderBy(e => e.Id.Value).ToList();
    public IReadOnlyList<CircuitCalculation>? Calculations => HasFreshCalc ? _calc : null;
    public bool ProvisionalCurrent => Issues.Any(i => i.IsProvisional);

    public EntityId? SelectedBoard { get => _board; set { if (SetProperty(ref _board, value)) Refresh(); } }
    public EntityId? SelectedCircuit { get => _circuit; set { if (SetProperty(ref _circuit, value)) ShowCalc(); } }

    public void SetCalculations(IReadOnlyList<CircuitCalculation> calc)
    {
        _calc = calc;
        _calcState = State();
        _calcSettings = _main.CalcSettings;
        Refresh();
        _main.NotifyCalcBanner();
    }

    public void Refresh()
    {
        var doc = _main.Doc;
        var entities = doc.Entities.ToList();
        var report = PowerBalance.Compute(entities);
        var tags = entities.OfType<Board>().ToDictionary(b => b.Id, b => b.Tag);
        var provisional = report.Issues.Where(i => i.Kind == PowerIssueKind.ProvisionalCurrent).Select(i => i.Subject).ToHashSet();
        var calc = Calculations;

        Boards.Clear();
        foreach (var b in report.Boards)
            Boards.Add(new BoardBalanceRow(b.Board, tags.GetValueOrDefault(b.Board, ""), FormParse.Num(b.InstalledPower) + " kW", FormParse.Num(b.UsedPower) + " kW",
                FormParse.Num(b.DemandPower) + " kW", FormParse.Num(b.ApparentPower) + " kVA", FormParse.Num(b.DesignCurrent) + " A",
                $"L1 {FormParse.Num(b.Currents.L1)} / L2 {FormParse.Num(b.Currents.L2)} / L3 {FormParse.Num(b.Currents.L3)} A", FormParse.Num(b.Imbalance) + " %",
                provisional.Contains(b.Board) ? "Ib provisoire : circuits sans phase comptés sur chaque phase (majorant)" : ""));

        var table = CircuitTable.Build(entities, report, calc?.Select(c => c.Summary), _board);
        var verdictColumn = CircuitTable.Columns.ToList().FindIndex(c => c == "Verdict");
        Circuits.Clear();
        foreach (var r in table.Rows)
        {
            var cells = r.Cells().ToList();
            cells[verdictColumn] = calc == null ? "" : CalcText.Verdict(r.Verdict);
            Circuits.Add(new GridRow(r.Circuit, cells));
        }

        Issues.Clear();
        foreach (var i in report.Issues)
            Issues.Add(new PowerIssueRow(i.Kind, PowerIssueRow.Label(i.Kind), SubjectName(doc, i.Subject), i.Detail, i.Subject));

        Status = _calc == null ? "Aucun calcul lancé."
            : calc == null ? "Calcul obsolète (le projet a changé) : relancer le calcul." : $"Calcul à jour : {calc.Count} circuit(s). Résultats indicatifs, à valider.";
        ShowCalc();
    }

    private static string SubjectName(VoltCAD.Application.Documents.ProjectDocument doc, EntityId id) => doc.Get(id) switch
    {
        Board b => b.Tag,
        Circuit c => (doc.Get<Board>(c.BoardId)?.Tag ?? "?") + "/" + c.Tag,
        _ => id.ToString(),
    };

    private void ShowCalc()
    {
        CalcLines.Clear();
        Assumptions.Clear();
        if (_circuit is not { } id || Calculations?.FirstOrDefault(c => c.Circuit == id) is not { } calc) return;
        foreach (var l in calc.Lines)
            CalcLines.Add(new CalcLineRow(l.Name, l.VerdictText, l.Value, string.Join(" ; ", l.Reasons), l.Refused));
        foreach (var a in calc.Summary.Assumptions) Assumptions.Add(new AssumptionRow(a));
    }
}
