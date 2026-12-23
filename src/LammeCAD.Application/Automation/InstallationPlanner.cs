using LammeCAD.Application.Documents;
using LammeCAD.Application.Generation;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Automation;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Generation;
using LammeCAD.Domain.Potentials;

namespace LammeCAD.Application.Automation;

/// <summary>
/// Récepteur à alimenter : nom, puissance (kW), démarrage, courant de plaque et longueur du câble (m) s'ils sont connus. <see cref="Circuit"/> non nul : ce n'est pas un moteur
/// mais un circuit d'éclairage, de prises ou de chauffage, et <see cref="Start"/> est ignoré.
/// </summary>
public sealed record Receiver(string Name, double Power, MotorStart Start = MotorStart.Direct, double? NameplateCurrent = null, CircuitUse? Circuit = null, double? Length = null);

/// <summary>Installation à dessiner. <see cref="Supply"/> : alimentation 24 V ; <see cref="EmergencyStop"/> : arrêt d'urgence coupant les commandes.</summary>
public sealed record InstallationRequest(IReadOnlyList<Receiver> Receivers, double Voltage = 400, string Manufacturer = "", bool Supply = true, bool EmergencyStop = true);

/// <summary>Installation dimensionnée, prête à dessiner. Une entrée par récepteur, dans l'ordre : <see cref="Designs"/> pour un moteur, <see cref="Circuits"/> pour un circuit (l'autre est nulle).</summary>
public sealed record InstallationPlan(InstallationRequest Request, IReadOnlyList<MotorFeederDesign?> Designs, IReadOnlyList<CircuitDesign?> Circuits, ProjectRecipe Recipe);

/// <summary>Du besoin au schéma : dimensionne chaque départ, puis dessine les folios avec le matériel choisi, en une seule étape d'annulation.</summary>
public sealed class InstallationPlanner
{
    /// <summary>Potentiel des commandes, avant et après l'arrêt d'urgence.</summary>
    public const string ControlSupply = "24V", ProtectedSupply = "24V-AU";

    /// <summary>Nombre maximal de récepteurs dessinés d'un coup.</summary>
    public const int MaxReceivers = 60;

    private readonly ProjectDocument _doc;
    private readonly FolioGenerationService _generation;
    private readonly AutomationService _automation;

    public InstallationPlanner(ProjectDocument doc, FolioGenerationService generation, AutomationService automation)
    {
        _doc = doc; _generation = generation; _automation = automation;
    }

    /// <summary>Macro de départ d'un type de démarrage.</summary>
    public static string MacroOf(MotorStart start) => start switch
    {
        MotorStart.Reversing => StarterMacros.ReversingStarter,
        MotorStart.StarDelta => StarterMacros.StarDeltaStarter,
        MotorStart.Soft => StarterMacros.SoftStarter,
        MotorStart.Drive => StarterMacros.DriveStarter,
        _ => StarterMacros.DirectStarter,
    };

    /// <summary>Variables de la macro pour un départ dimensionné ; une référence non trouvée reste vide plutôt que fausse.</summary>
    public static IReadOnlyDictionary<string, string> Values(MotorFeederDesign design, string name)
    {
        ArgumentNullException.ThrowIfNull(design);
        var d = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DEPART"] = name,
            ["PUISSANCE"] = ReferenceProfiles.Format(design.Request.Power),
            ["ART_Q"] = design.Breaker?.Article.Reference ?? "",
            ["ART_KM"] = design.Contactor?.Article.Reference ?? "",
            ["ART_VF"] = design.Drive?.Article.Reference ?? "",
        };
        if (design.Section is { } s) d["SECTION"] = ReferenceProfiles.Format(s);
        return d;
    }

    /// <summary>Variables du schéma d'un circuit terminal ; <paramref name="phase"/> : 1 à 3, ignorée en triphasé.</summary>
    public static IReadOnlyDictionary<string, string> Values(CircuitDesign design, string name, int phase)
    {
        ArgumentNullException.ThrowIfNull(design);
        var d = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DEPART"] = name,
            ["PUISSANCE"] = ReferenceProfiles.Format(design.Request.Power),
            ["ART_Q"] = design.Protection?.Article.Reference ?? "",
        };
        if (design.Residual is { } r) d["ART_ID"] = r.Article.Reference;
        if (!design.ThreePhase) d["PHASE"] = "L" + phase.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (design.Section is { } s) d["SECTION"] = ReferenceProfiles.Format(s);
        return d;
    }

    /// <summary>« Pompe 1 ; 4 ; direct » par ligne : nom, puissance en kW, démarrage ou usage (facultatif), courant de plaque et longueur en m (facultatifs). Erreurs par ligne.</summary>
    public static (IReadOnlyList<Receiver> Receivers, IReadOnlyList<GenerationMessage> Errors) ParseReceivers(string? text)
    {
        var list = new List<Receiver>();
        var errors = new List<GenerationMessage>();
        int n = 0;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            n++;
            if (raw.Trim().Length == 0) continue;
            var cells = raw.Split(raw.Contains(';', StringComparison.Ordinal) ? ';' : '\t').Select(c => c.Trim()).ToList();
            string Cell(int i) => i < cells.Count ? cells[i] : "";
            if (Cell(0).Length == 0) { errors.Add(new GenerationMessage(n, Text.Get("auto.recv.noname"))); continue; }
            if (ReferenceProfiles.ParsePower(Cell(1)) is not { } kw) { errors.Add(new GenerationMessage(n, Text.Format("auto.recv.nopower", Cell(0)))); continue; }
            var use = ParseUse(Cell(2));
            var start = use == null ? ParseStart(Cell(2)) : MotorStart.Direct;
            if (start == null) { errors.Add(new GenerationMessage(n, Text.Format("auto.recv.badstart", Cell(2), Cell(0)))); continue; }
            double? amps = null;
            if (Cell(3).Length > 0 && (amps = BreakerSelector.ParseAmps(Cell(3))) is not > 0) { errors.Add(new GenerationMessage(n, Text.Format("auto.recv.badcurrent", Cell(3), Cell(0)))); continue; }
            double? length = null;
            if (Cell(4).Length > 0 && (length = CableDrop.ParseLength(Cell(4))) == null) { errors.Add(new GenerationMessage(n, Text.Format("auto.recv.badlength", Cell(4), Cell(0)))); continue; }
            list.Add(new Receiver(Cell(0), kw, start.Value, amps, use, length));
        }
        if (list.Count > MaxReceivers) errors.Add(new GenerationMessage(0, Text.Format("auto.recv.toomany", list.Count, MaxReceivers)));
        return (list, errors);
    }

    /// <summary>Libellé d'un type de démarrage dans la langue de l'interface.</summary>
    public static string StartLabel(MotorStart s) => Text.Get("auto.start." + s.ToString().ToLowerInvariant());

    /// <summary>Libellé d'un usage de circuit dans la langue de l'interface.</summary>
    public static string UseLabel(CircuitUse u) => Text.Get("auto.use." + u.ToString().ToLowerInvariant());

    /// <summary>Usage écrit en clair (langue de l'interface ou français, casse et accents ignorés) ; nul si ce n'est pas un circuit terminal.</summary>
    public static CircuitUse? ParseUse(string text)
    {
        var t = FolioGenerationService.Fold(text).Replace("-", "", StringComparison.Ordinal);
        foreach (var u in Enum.GetValues<CircuitUse>())
            if (FolioGenerationService.Fold(UseLabel(u)).Replace("-", "", StringComparison.Ordinal) == t) return u;
        return t switch
        {
            "eclairage" or "lumiere" or "luminaire" => CircuitUse.Lighting,
            "prise" or "prises" or "pc" or "prisesdecourant" => CircuitUse.Sockets,
            "chauffage" or "convecteur" or "chauffeeau" => CircuitUse.Heating,
            "prisetriphasee" or "prisetri" or "prise3p+n+t" => CircuitUse.ThreePhaseSocket,
            _ => null,
        };
    }

    /// <summary>Type de démarrage écrit en clair (langue de l'interface ou français, casse et accents ignorés) ; vide = direct ; nul si inconnu.</summary>
    public static MotorStart? ParseStart(string text)
    {
        var t = FolioGenerationService.Fold(text).Replace("-", "", StringComparison.Ordinal);
        if (t.Length == 0) return MotorStart.Direct;
        foreach (var s in Enum.GetValues<MotorStart>())
            if (FolioGenerationService.Fold(StartLabel(s)).Replace("-", "", StringComparison.Ordinal) == t) return s;
        return t switch
        {
            "direct" or "dol" => MotorStart.Direct,
            "inverseur" or "deuxsens" or "2sens" => MotorStart.Reversing,
            "etoiletriangle" or "yd" => MotorStart.StarDelta,
            "progressif" or "demarreur" or "demarreurprogressif" => MotorStart.Soft,
            "variateur" or "vfd" or "vf" => MotorStart.Drive,
            _ => null,
        };
    }

    public InstallationPlan Plan(InstallationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var selector = _automation.Selector;
        var designs = request.Receivers.Select(r => r.Circuit != null ? null : selector.Design(new MotorFeederRequest(r.Power, r.Start, request.Voltage, Manufacturer: request.Manufacturer, NameplateCurrent: r.NameplateCurrent, Length: r.Length))).ToList();
        var circuits = request.Receivers.Select(r => r.Circuit is { } use ? selector.Circuits.Design(new CircuitRequest(use, r.Power, request.Voltage, request.Manufacturer, r.NameplateCurrent, r.Length)) : null).ToList();
        static ValueMap Map(IReadOnlyDictionary<string, string> values) => values.Aggregate(ValueMap.Empty, (m, kv) => m.With(kv.Key, kv.Value));
        static RecipeMacro Macro(string name, ValueMap values, int line) => new(name, values, "", ValueList<RecipeFill>.Empty, line);
        var folios = new List<RecipeFolio>();
        var general = new List<RecipeMacro>();
        bool motors = designs.Any(d => d != null);   // le 24 V n'alimente que les commandes de moteurs
        if (request.Supply && motors) general.Add(Macro(StarterMacros.Supply24V, ValueMap.Empty, 0));
        if (request.EmergencyStop && motors) general.Add(Macro(StarterMacros.EmergencyStop, ValueMap.Empty.With("SORTIE", ProtectedSupply), 0));
        if (general.Count > 0) folios.Add(new RecipeFolio(Text.Get("auto.folio.supply"), Text.Get("auto.folio.supply.title"), "", "", general.ToValueList(), 0));
        // un folio par départ : le schéma reste lisible et un départ se déplace ou se supprime seul
        for (int i = 0; i < designs.Count; i++)
        {
            if (designs[i] is not { } design) continue;
            var name = request.Receivers[i].Name;
            folios.Add(new RecipeFolio(name, Text.Format("auto.folio.feeder.title", name, ReferenceProfiles.Format(design.Request.Power)), "", "",
                ValueList.Of(Macro(MacroOf(design.Request.Start), Map(Values(design, name)), i + 1)), i + 1));
        }
        // circuits terminaux côte à côte, répartis sur les trois phases ; la suite passe seule au folio suivant
        var terminal = Enumerable.Range(0, circuits.Count).Where(i => circuits[i] != null).ToList();
        if (terminal.Count > 0)
        {
            var phases = CircuitSelector.Balance(terminal.Select(i => circuits[i]!).ToList());
            var macros = terminal.Select((i, n) => Macro(StarterMacros.CircuitName(circuits[i]!.Request.Use, circuits[i]!.Residual != null),
                Map(Values(circuits[i]!, request.Receivers[i].Name, phases[n])), i + 1));
            folios.Add(new RecipeFolio(Text.Get("auto.folio.circuits"), Text.Get("auto.folio.circuits.title"), "", "", macros.ToValueList(), terminal[0] + 1));
        }
        return new InstallationPlan(request, designs, circuits, new ProjectRecipe(ValueMap.Empty, folios.ToValueList()));
    }

    /// <summary>Dessine l'installation. Si un départ est refusé, rien n'est conservé : un schéma incomplet passerait inaperçu.</summary>
    public GenerationResult Generate(InstallationPlan plan, bool autoNumberWires = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (_doc.InTransaction) return new GenerationResult(false, Array.Empty<string>(), Array.Empty<GenerationRowResult>(), Array.Empty<GenerationMessage>());
        using var tx = _doc.Begin(Text.Get("auto.tx.installation"));
        var result = _generation.ApplyRecipeNested(plan.Recipe, autoNumberWires);
        if (!result.Applied || result.Errors > 0) { tx.Rollback(); return result with { Applied = false }; }
        foreach (var row in result.Rows)
        {
            if (row.Line > 0 && plan.Request.EmergencyStop) Protect(tx, row.Pasted);
            _automation.FinishFeeder(row.Pasted, row.Line > 0 ? plan.Designs[row.Line - 1] : null);
            if (row.Line > 0 && plan.Circuits[row.Line - 1] is { } circuit) _automation.FinishCircuit(row.Pasted, circuit);
        }
        tx.Commit();
        return result;
    }

    /// <summary>Commande d'un départ alimentée en aval de l'arrêt d'urgence : son renvoi 24V devient 24V-AU.</summary>
    private void Protect(Transaction tx, IEnumerable<EntityId> pasted)
    {
        foreach (var id in pasted)
            if (_doc.Get<SymbolInstance>(id) is { } s && s.Attributes.TryGetValue(PotentialEngine.LabelAttribute, out var label) && label == ControlSupply)
                tx.Update(s with { Tag = ProtectedSupply, Attributes = s.Attributes.With(PotentialEngine.LabelAttribute, ProtectedSupply) });
    }
}
