using L10n = LammeCAD.Application.Localization.Text;
using LammeCAD.Application.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Power;
using LammeCAD.Domain;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using ProtectionKind = LammeCAD.Domain.Entities.ProtectionKind;

namespace LammeCAD.UI.ViewModels;

/// <summary>Champ d'un formulaire générique (texte ou liste de choix) : l'écran ne connaît que ce contrat, les tests le pilotent sans fenêtre.</summary>
public sealed class FormField
{
    public FormField(string label, Func<string> get, Action<string> set, IReadOnlyList<string>? choices = null, bool secret = false)
    {
        Label = label; Get = get; Set = set; Choices = choices; Secret = secret;
    }

    public string Label { get; }
    public Func<string> Get { get; }
    public Action<string> Set { get; }
    public IReadOnlyList<string>? Choices { get; }
    /// <summary>Champ masqué (mot de passe) : l'écran affiche des étoiles à la place des caractères.</summary>
    public bool Secret { get; }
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
            throw new ArgumentException(L10n.Format("powervms.090", label, text));
        return v;
    }

    public static double? OptionalNumber(string label, string text) => string.IsNullOrWhiteSpace(text) ? null : Number(label, text);

    public static int Integer(string label, string text)
    {
        var v = Number(label, text);
        if (v != Math.Floor(v) || v is < int.MinValue or > int.MaxValue) throw new ArgumentException(L10n.Format("powervms.089", label, text));
        return (int)v;
    }

    public static T Choice<T>(string label, string text, IReadOnlyList<(string Text, T Value)> map)
    {
        foreach (var (t, v) in map) if (string.Equals(t, (text ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return v;
        throw new ArgumentException(L10n.Format("powervms.088", label, text, string.Join(", ", map.Select(m => m.Text))));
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
                _ => throw new ArgumentException(L10n.Format("powervms.087", part)),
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
        new FormField(L10n.Get("powervms.062"), () => Tag, v => Tag = v), new FormField(L10n.Get("dialogs.001"), () => Location, v => Location = v),
        new FormField(L10n.Get("layoutvms.036"), () => Description, v => Description = v), new FormField(L10n.Get("powervms.086"), () => Source, v => Source = v),
        new FormField(L10n.Get("powervms.085"), () => U, v => U = v), new FormField(L10n.Get("powervms.084"), () => V, v => V = v),
        new FormField(L10n.Get("powervms.083"), () => Phases, v => Phases = v, new[] { "1", "3" }),
        new FormField(L10n.Get("powervms.078"), () => System, v => System = v, Earthing.Select(e => e.Item1).ToList()),
        new FormField(L10n.Get("powervms.082"), () => Ks, v => Ks = v),
        new FormField(L10n.Get("powervms.081"), () => Rated, v => Rated = v),
    };

    public Board Apply(Board @base) => @base with
    {
        Tag = Tag.Trim(), Location = Location, Description = Description, Source = Source,
        Voltage = FormParse.Number(L10n.Get("powervms.080"), U), PhaseVoltage = FormParse.Number(L10n.Get("powervms.079"), V), PhaseCount = FormParse.Integer(L10n.Get("powervms.047"), Phases),
        Earthing = FormParse.Choice(L10n.Get("powervms.078"), System, Earthing), Ks = FormParse.Number("Ks", Ks), RatedCurrent = FormParse.Number(L10n.Get("powervms.077"), Rated),
    };
}

/// <summary>Brouillon de circuit (formulaire).</summary>
public sealed class CircuitDraft
{
    private static IReadOnlyList<(string, LoadKind)> Kinds => new[]
    {
        (L10n.Get("powervms.066"), LoadKind.Other), (L10n.Get("powervms.076"), LoadKind.Motor), (L10n.Get("powervms.075"), LoadKind.Lighting), (L10n.Get("powervms.074"), LoadKind.Socket), (L10n.Get("powervms.073"), LoadKind.Heating),
    };
    private static IReadOnlyList<(string, ProtectionKind)> Protections => new[]
    {
        (L10n.Get("powervms.072"), ProtectionKind.None), (L10n.Get("powervms.064"), ProtectionKind.CircuitBreaker), (L10n.Get("powervms.071"), ProtectionKind.ResidualCurrentBreaker),
        (L10n.Get("powervms.070"), ProtectionKind.MotorCircuitBreaker), (L10n.Get("powervms.069"), ProtectionKind.Fuse), (L10n.Get("powervms.080"), ProtectionKind.SwitchDisconnector),
    };
    private static IReadOnlyList<(string, ConductorMaterial)> Materials => new[] { (L10n.Get("powervms.063"), ConductorMaterial.Copper), (L10n.Get("powervms.068"), ConductorMaterial.Aluminium) };
    private static IReadOnlyList<(string, InsulationKind)> Insulations => new[] { ("PVC", InsulationKind.Pvc), ("PRC", InsulationKind.Xlpe) };
    private static IReadOnlyList<(string, bool)> YesNo => new[] { (L10n.Get("powervms.065"), false), (L10n.Get("powervms.067"), true) };

    public string Tag = "", Designation = "", Kind = L10n.Get("powervms.066"), Power = "0", PowerFactor = "1", Ku = "1", Efficiency = "1", Imposed = "", PhaseCount = "1", Phases = "", Locked = L10n.Get("powervms.065"),
        Protection = L10n.Get("powervms.064"), Rating = "0", Curve = "C", Breaking = "0", Residual = "0", CableRef = "", Section = "0", Length = "0", Method = "", Material = L10n.Get("powervms.063"), Insulation = "PVC";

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
        new FormField(L10n.Get("powervms.062"), () => Tag, v => Tag = v), new FormField(L10n.Get("reportwindows.023"), () => Designation, v => Designation = v),
        new FormField(L10n.Get("powervms.045"), () => Kind, v => Kind = v, Kinds.Select(k => k.Item1).ToList()),
        new FormField(L10n.Get("powervms.061"), () => Power, v => Power = v), new FormField(L10n.Get("powervms.043"), () => PowerFactor, v => PowerFactor = v),
        new FormField(L10n.Get("powervms.060"), () => Ku, v => Ku = v), new FormField(L10n.Get("powervms.059"), () => Efficiency, v => Efficiency = v),
        new FormField(L10n.Get("powervms.058"), () => Imposed, v => Imposed = v),
        new FormField(L10n.Get("powervms.057"), () => PhaseCount, v => PhaseCount = v, new[] { "1", "2", "3" }),
        new FormField(L10n.Get("powervms.056"), () => Phases, v => Phases = v),
        new FormField(L10n.Get("powervms.046"), () => Locked, v => Locked = v, YesNo.Select(y => y.Item1).ToList()),
        new FormField(L10n.Get("powervms.040"), () => Protection, v => Protection = v, Protections.Select(p => p.Item1).ToList()),
        new FormField(L10n.Get("powervms.055"), () => Rating, v => Rating = v), new FormField(L10n.Get("powervms.054"), () => Curve, v => Curve = v),
        new FormField(L10n.Get("powervms.053"), () => Breaking, v => Breaking = v), new FormField(L10n.Get("powervms.052"), () => Residual, v => Residual = v),
        new FormField(L10n.Get("powervms.051"), () => CableRef, v => CableRef = v), new FormField(L10n.Get("powervms.050"), () => Section, v => Section = v),
        new FormField(L10n.Get("powervms.049"), () => Length, v => Length = v), new FormField(L10n.Get("powervms.048"), () => Method, v => Method = v),
        new FormField(L10n.Get("powervms.036"), () => Material, v => Material = v, Materials.Select(m => m.Item1).ToList()),
        new FormField(L10n.Get("powervms.035"), () => Insulation, v => Insulation = v, Insulations.Select(i => i.Item1).ToList()),
    };

    public Circuit Apply(Circuit @base) => @base with
    {
        Tag = Tag.Trim(), Designation = Designation, PhaseCount = FormParse.Integer(L10n.Get("powervms.047"), PhaseCount), Phases = FormParse.Phases(Phases),
        PhasesLocked = FormParse.Choice(L10n.Get("powervms.046"), Locked, YesNo),
        Load = new CircuitLoad
        {
            Kind = FormParse.Choice(L10n.Get("powervms.045"), Kind, Kinds), Power = FormParse.Number(L10n.Get("powervms.044"), Power), PowerFactor = FormParse.Number(L10n.Get("powervms.043"), PowerFactor),
            Ku = FormParse.Number("Ku", Ku), Efficiency = FormParse.Number(L10n.Get("powervms.042"), Efficiency), DesignCurrent = FormParse.OptionalNumber(L10n.Get("powervms.041"), Imposed),
        },
        Protection = new CircuitProtection
        {
            Kind = FormParse.Choice(L10n.Get("powervms.040"), Protection, Protections), Rating = FormParse.Number(L10n.Get("powervms.039"), Rating), Curve = Curve.Trim(),
            BreakingCapacity = FormParse.Number(L10n.Get("powervms.038"), Breaking), ResidualCurrent = FormParse.Number("IΔn", Residual),
        },
        Cable = new CircuitCable
        {
            Reference = CableRef, CrossSection = FormParse.Number(L10n.Get("powervms.037"), Section), Length = FormParse.Number(L10n.Get("layoutvms.015"), Length), InstallationMethod = Method.Trim(),
            Conductor = FormParse.Choice(L10n.Get("powervms.036"), Material, Materials), Insulation = FormParse.Choice(L10n.Get("powervms.035"), Insulation, Insulations),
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
        new FormField(L10n.Get("powervms.034"), () => Ssc, v => Ssc = v),
        new FormField(L10n.Get("powervms.033"), () => EarthResistance, v => EarthResistance = v),
        new FormField(L10n.Get("powervms.032"), () => DropLimit, v => DropLimit = v),
        new FormField(L10n.Get("powervms.031"), () => Ambient, v => Ambient = v),
        new FormField(L10n.Get("powervms.030"), () => Circuits, v => Circuits = v),
    };

    public CalcSettings Apply(CalcSettings @base) => @base with
    {
        NetworkShortCircuitPowerMva = FormParse.OptionalNumber(L10n.Get("powervms.029"), Ssc), EarthResistance = FormParse.OptionalNumber("RA", EarthResistance),
        VoltageDropLimitPercent = FormParse.OptionalNumber(L10n.Get("powervms.028"), DropLimit), AmbientTemperature = FormParse.OptionalNumber(L10n.Get("powervms.027"), Ambient),
        Circuits = string.IsNullOrWhiteSpace(Circuits) ? null : FormParse.Integer(L10n.Get("powervms.026"), Circuits),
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
        PowerIssueKind.MissingBoard => L10n.Get("powervms.025"), PowerIssueKind.InvalidBoard => L10n.Get("powervms.024"), PowerIssueKind.InvalidCircuit => L10n.Get("powervms.023"),
        PowerIssueKind.DuplicateBoardTag => L10n.Get("powervms.022"), PowerIssueKind.DuplicateCircuitTag => L10n.Get("powervms.021"),
        PowerIssueKind.MissingSupplyCircuit => L10n.Get("powervms.020"), PowerIssueKind.SupplyCycle => L10n.Get("powervms.019"),
        PowerIssueKind.MissingLoadRef => L10n.Get("powervms.018"), PowerIssueKind.FeederLoadIgnored => L10n.Get("powervms.017"),
        PowerIssueKind.PhaseMismatch => L10n.Get("powervms.016"), PowerIssueKind.PhaseUnassigned => L10n.Get("powervms.015"), PowerIssueKind.CircuitOverload => L10n.Get("powervms.014"),
        PowerIssueKind.BoardOverload => L10n.Get("powervms.013"), PowerIssueKind.PhaseImbalance => L10n.Get("powervms.012"),
        PowerIssueKind.ProvisionalCurrent => L10n.Get("powervms.011"), PowerIssueKind.SupplyMismatch => L10n.Get("powervms.010"),
        PowerIssueKind.VoltageMismatch => L10n.Get("powervms.009"), _ => k.ToString(),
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

    public string Disclaimer => L10n.Get("x.disclaimer.calc");
    public string IndicativeNote => L10n.Get("x.disclaimer.indicative");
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
            Boards.Add(new BoardBalanceRow(b.Board, tags.GetValueOrDefault(b.Board, ""), FormParse.Num(b.InstalledPower) + L10n.Get("powervms.007"), FormParse.Num(b.UsedPower) + L10n.Get("powervms.007"),
                FormParse.Num(b.DemandPower) + L10n.Get("powervms.007"), FormParse.Num(b.ApparentPower) + L10n.Get("powervms.006"), FormParse.Num(b.DesignCurrent) + " A",
                $"L1 {FormParse.Num(b.Currents.L1)} / L2 {FormParse.Num(b.Currents.L2)} / L3 {FormParse.Num(b.Currents.L3)} A", FormParse.Num(b.Imbalance) + " %",
                provisional.Contains(b.Board) ? L10n.Get("powervms.005") : ""));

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

        Status = _calc == null ? L10n.Get("powervms.003")
            : calc == null ? L10n.Get("powervms.002") : L10n.Format("powervms.001", calc.Count);
        ShowCalc();
    }

    private static string SubjectName(LammeCAD.Application.Documents.ProjectDocument doc, EntityId id) => doc.Get(id) switch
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
