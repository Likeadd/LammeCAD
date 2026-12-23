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

/// <summary>Récepteur à alimenter : nom, puissance (kW), démarrage, courant de plaque s'il est connu.</summary>
public sealed record Receiver(string Name, double Power, MotorStart Start = MotorStart.Direct, double? NameplateCurrent = null);

/// <summary>Installation à dessiner. <see cref="Supply"/> : alimentation 24 V ; <see cref="EmergencyStop"/> : arrêt d'urgence coupant les commandes.</summary>
public sealed record InstallationRequest(IReadOnlyList<Receiver> Receivers, double Voltage = 400, string Manufacturer = "", bool Supply = true, bool EmergencyStop = true);

/// <summary>Installation dimensionnée, prête à dessiner : un départ par récepteur, dans l'ordre.</summary>
public sealed record InstallationPlan(InstallationRequest Request, IReadOnlyList<MotorFeederDesign> Designs, ProjectRecipe Recipe);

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

    /// <summary>« Pompe 1 ; 4 ; direct » par ligne : nom, puissance en kW, démarrage (facultatif), courant de plaque (facultatif). Erreurs par ligne.</summary>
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
            if (ParseStart(Cell(2)) is not { } start) { errors.Add(new GenerationMessage(n, Text.Format("auto.recv.badstart", Cell(2), Cell(0)))); continue; }
            double? amps = null;
            if (Cell(3).Length > 0 && (amps = BreakerSelector.ParseAmps(Cell(3))) is not > 0) { errors.Add(new GenerationMessage(n, Text.Format("auto.recv.badcurrent", Cell(3), Cell(0)))); continue; }
            list.Add(new Receiver(Cell(0), kw, start, amps));
        }
        if (list.Count > MaxReceivers) errors.Add(new GenerationMessage(0, Text.Format("auto.recv.toomany", list.Count, MaxReceivers)));
        return (list, errors);
    }

    /// <summary>Libellé d'un type de démarrage dans la langue de l'interface.</summary>
    public static string StartLabel(MotorStart s) => Text.Get("auto.start." + s.ToString().ToLowerInvariant());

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
        var designs = request.Receivers.Select(r => selector.Design(new MotorFeederRequest(r.Power, r.Start, request.Voltage, Manufacturer: request.Manufacturer, NameplateCurrent: r.NameplateCurrent))).ToList();
        static RecipeMacro Macro(string name, ValueMap values, int line) => new(name, values, "", ValueList<RecipeFill>.Empty, line);
        var folios = new List<RecipeFolio>();
        var general = new List<RecipeMacro>();
        if (request.Supply) general.Add(Macro(StarterMacros.Supply24V, ValueMap.Empty, 0));
        if (request.EmergencyStop) general.Add(Macro(StarterMacros.EmergencyStop, ValueMap.Empty.With("SORTIE", ProtectedSupply), 0));
        if (general.Count > 0) folios.Add(new RecipeFolio(Text.Get("auto.folio.supply"), Text.Get("auto.folio.supply.title"), "", "", general.ToValueList(), 0));
        // un folio par départ : le schéma reste lisible et un départ se déplace ou se supprime seul
        for (int i = 0; i < designs.Count; i++)
        {
            var name = request.Receivers[i].Name;
            var values = Values(designs[i], name).Aggregate(ValueMap.Empty, (m, kv) => m.With(kv.Key, kv.Value));
            folios.Add(new RecipeFolio(name, Text.Format("auto.folio.feeder.title", name, ReferenceProfiles.Format(designs[i].Request.Power)), "", "",
                ValueList.Of(Macro(MacroOf(designs[i].Request.Start), values, i + 1)), i + 1));
        }
        return new InstallationPlan(request, designs, new ProjectRecipe(ValueMap.Empty, folios.ToValueList()));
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
