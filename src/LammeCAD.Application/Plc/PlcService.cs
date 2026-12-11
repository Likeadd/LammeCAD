using LammeCAD.Application.Variants;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Plc;

/// <summary>Automates, cartes et voies d'E/S (F-07) : création depuis un modèle, adresses, liens, table d'E/S, folios. Une opération = UNE transaction.</summary>
public sealed class PlcService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly PotentialService? _potentials;

    public PlcService(ProjectDocument doc, ISymbolCatalog catalog, PotentialService? potentials, PlcTemplateLibrary library)
    {
        _doc = doc; _catalog = catalog; _potentials = potentials; Library = library;
    }

    public PlcTemplateLibrary Library { get; }

    public IEnumerable<PlcDevice> Plcs => _doc.Indexed<PlcDevice>().OrderBy(p => p.Tag, StringComparer.Ordinal).ThenBy(p => p.Id.Value);

    public IReadOnlyList<IoModule> ModulesOf(EntityId plc) =>
        _doc.All<IoModule>().Where(m => m.PlcId == plc).OrderBy(m => m.Rack).ThenBy(m => m.Slot).ThenBy(m => m.Id.Value).ToList();

    public IReadOnlyList<IoPoint> PointsOf(EntityId module) =>
        _doc.All<IoPoint>().Where(p => p.ModuleId == module).OrderBy(p => p.Type).ThenBy(p => p.Channel).ThenBy(p => p.Id.Value).ToList();

    /// <summary>Crée l'automate d'une famille ; <paramref name="format"/> remplace le format d'adressage du modèle.</summary>
    public PlcDevice CreatePlc(string tag, PlcTemplateFile file, PlcAddressFormat? format = null, int inputStart = 0, int outputStart = 0)
    {
        tag = tag?.Trim() ?? "";
        if (tag.Length == 0) throw new ArgumentException("repère d'automate vide", nameof(tag));
        if (_doc.All<PlcDevice>().Any(p => p.Tag.Trim() == tag)) throw new InvalidOperationException($"l'automate « {tag} » existe déjà");
        var plc = file.CreateDevice(EntityId.New(), tag) with { InputStart = inputStart, OutputStart = outputStart };
        if (format != null) plc = plc with { Addressing = format };
        using var tx = _doc.Begin("Nouvel automate");
        tx.Add(plc);
        tx.Commit();
        return plc;
    }

    public void RemovePlc(EntityId plc)
    {
        if (_doc.Get<PlcDevice>(plc) == null) throw new InvalidOperationException("automate introuvable");
        // folios dessinés (configurateur et liste d'E/S) et symboles de voie partent avec l'automate ; un folio qui porte du contenu utilisateur reste
        var rest = _doc.Entities.Where(e => e.Id != plc).ToList();
        var plans = new[] { PlcCardFolios.PlanRemoval(rest, plc), PlcIoFolioGenerator.Plan(rest, plc, BuildTable()) };
        using var tx = _doc.Begin("Supprimer l'automate");
        tx.RemoveCascade(plc);
        foreach (var plan in plans)
        {
            foreach (var id in plan.Removed) if (_doc.Contains(id)) tx.Remove(id);
            foreach (var e in plan.Updated) if (_doc.Contains(e.Id)) tx.Update(e);
        }
        tx.Commit();
    }

    /// <summary>Ajoute une carte (et ses voies) ; emplacement : <paramref name="slot"/> sinon le suivant du châssis (à partir de 1).</summary>
    public IoModule AddModule(EntityId plc, PlcModuleTemplate template, int rack = 0, int? slot = null)
    {
        if (_doc.Get<PlcDevice>(plc) == null) throw new InvalidOperationException("automate introuvable");
        int s = slot ?? _doc.All<IoModule>().Where(m => m.PlcId == plc && m.Rack == rack).Select(m => m.Slot + 1).DefaultIfEmpty(1).Max();
        var (module, points) = template.Instantiate(plc, rack, s);
        using var tx = _doc.Begin("Ajouter une carte d'E/S");
        tx.Add(module);
        foreach (var p in points) tx.Add(p);
        tx.Commit();
        return module;
    }

    public void RemoveModule(EntityId module)
    {
        if (_doc.Get<IoModule>(module) == null) throw new InvalidOperationException("carte introuvable");
        using var tx = _doc.Begin("Supprimer la carte");
        tx.RemoveCascade(module);
        tx.Commit();
    }

    // ---------- adresses ----------

    public IoAddressPlan PlanAddresses() => PlcAddressing.Plan(_doc.Entities.ToList(), _catalog);

    public int Apply(IoAddressPlan plan, string name = "Adressage des E/S")
    {
        if (plan.IsEmpty) return 0;
        using var tx = _doc.Begin(name);
        foreach (var c in plan.Changes)
            if (_doc.Get<IoPoint>(c.Point) is { } p) tx.Update(IoAddressPlan.Apply(p, c));
        tx.Commit();
        return plan.Changes.Count;
    }

    public int AutoAddress() => Apply(PlanAddresses());

    // ---------- édition (plans purs, spec P13 L3-d) ----------

    public PlcEditPlan PlanMoveModule(EntityId module, int rack, int slot) => PlcEditPlans.MoveModule(_doc.Entities.ToList(), module, rack, slot) with { Revision = _doc.Revision };

    /// <summary><paramref name="manualAddress"/> nul ou vide : verrou levé ; sinon adresse verrouillée.</summary>
    public PlcEditPlan PlanEditPoint(EntityId point, string signal, string comment, string? manualAddress) =>
        PlcEditPlans.EditPoint(_doc.Entities.ToList(), point, signal, comment, manualAddress) with { Revision = _doc.Revision };

    public PlcEditPlan PlanAssignPoint(EntityId point, SymbolLink? link, bool force) =>
        PlcEditPlans.AssignPoint(_doc.Entities.ToList(), _catalog, point, link, force) with { Revision = _doc.Revision };

    /// <summary>
    /// Applique le plan en UNE transaction ; retourne le nombre d'entités modifiées (0 = rien à faire, aucun ChangeSet).
    /// Plan refusé : <see cref="InvalidOperationException"/> (message = refus) ; document modifié depuis le calcul : <see cref="StalePlanException"/>.
    /// </summary>
    public int Apply(PlcEditPlan plan, string name)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.IsRefused) throw new InvalidOperationException(string.Join(" ; ", plan.Refusals));
        if (plan.IsEmpty) return 0;
        var stale = plan.Revision is { } rev && rev != _doc.Revision ? plan.Edits.Count : plan.Edits.Count(e => _doc.Get(e.Id) != e.Before);
        if (stale > 0) throw new StalePlanException(stale);
        using var tx = _doc.Begin(name);
        foreach (var e in plan.Edits) tx.Update(e.After);
        tx.Commit();
        return plan.Edits.Count;
    }

    public PlcAddressMap BuildAddressMap() => PlcAddressMap.Build(_doc.Entities.ToList(), _catalog);

    // ---------- liens ----------

    /// <summary>Affecte les symboles (dans l'ordre donné) aux voies (dans l'ordre donné) ; retourne le nombre d'affectations.</summary>
    public int AssignSymbols(IReadOnlyList<EntityId> points, IReadOnlyList<EntityId> symbols)
    {
        int n = Math.Min(points.Count, symbols.Count);
        if (n == 0) return 0;
        for (int i = 0; i < n; i++)
        {
            if (_doc.Get<IoPoint>(points[i]) == null) throw new InvalidOperationException("voie introuvable");
            if (_doc.Get<SymbolInstance>(symbols[i]) == null) throw new InvalidOperationException("symbole introuvable");
        }
        using var tx = _doc.Begin("Affecter les voies aux symboles");
        for (int i = 0; i < n; i++) tx.Update(_doc.Get<IoPoint>(points[i])! with { Symbol = new SymbolLink(symbols[i]) });
        tx.Commit();
        return n;
    }

    // ---------- rapports (à la demande) ----------

    public IReadOnlyList<PlcIssue> Check() => PlcAddressing.Check(_doc.Entities.ToList(), _catalog);

    public IoTable BuildTable()
    {
        var s = ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return IoTable.Build(s.Entities, _catalog, s.Potentials);
    }

    public GeneratedFolioPlan PlanFolios(EntityId plcId, IoTable? table = null, GeneratedFolioOptions? options = null)
    {
        if (_doc.Get<PlcDevice>(plcId) == null) throw new InvalidOperationException("automate introuvable");
        if (table != null || !VariantProjection.Current(_doc).Contains(plcId)) return PlcIoFolioGenerator.Plan(_doc.Entities.ToList(), plcId, table ?? BuildTable(), options);
        var s = ElectricalSnapshot.TakeOutput(_doc, _catalog, _potentials);
        return PlcIoFolioGenerator.Plan(VariantProjection.PlanningEntities(_doc), plcId, IoTable.Build(s.Entities, _catalog, s.Potentials), options);
    }

    /// <summary>Vrai si les folios « liste d'E/S » de l'automate ont déjà été générés.</summary>
    public bool HasIoListFolios(EntityId plcId)
    {
        string layer = PlcIoFolioGenerator.LayerOf(plcId);
        return _doc.All<FolioEntity>().Any(e => e.Layer == layer);
    }

    /// <summary>Génère ou régénère les folios d'E/S ; retourne le nombre d'entités ajoutées, mises à jour ou retirées (0 = déjà à jour).</summary>
    public int GenerateFolios(EntityId plcId, GeneratedFolioOptions? options = null) =>
        FolioPlanApplier.Apply(_doc, PlanFolios(plcId, null, options), "Générer les folios d'E/S");

    /// <summary>Met à jour le folio de configuration et les folios de cartes de tous les automates (UNE transaction) ; retourne le nombre d'entités touchées.</summary>
    public int GenerateCardFolios()
    {
        var entities = _doc.Entities.ToList();
        var plans = Plcs.Select(p => PlcCardFolios.Plan(entities, p.Id)).Where(p => !p.IsEmpty).ToList();
        if (plans.Count == 0) return 0;
        var merged = new GeneratedFolioPlan(plans.SelectMany(p => p.Added).ToValueList(), plans.SelectMany(p => p.Updated).ToValueList(), plans.SelectMany(p => p.Removed).ToValueList());
        return FolioPlanApplier.Apply(_doc, merged, "Folios de cartes automate");
    }
}
