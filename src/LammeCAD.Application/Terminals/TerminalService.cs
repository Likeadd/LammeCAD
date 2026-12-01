using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Terminals;

/// <summary>
/// Borniers et connecteurs (F-06) : création, bornes, numérotation, ponts, liens vers le dessin, liste de raccordement, folio de bornier.
/// Chaque opération = UNE transaction (une étape d'annulation). Les refus sont des <see cref="ArgumentException"/> /
/// <see cref="InvalidOperationException"/> (rien n'est écrit).
/// </summary>
public sealed class TerminalService
{
    public const int MaxTerminalsPerCall = 1000;
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly PotentialService? _potentials;

    public TerminalService(ProjectDocument doc, ISymbolCatalog catalog, PotentialService? potentials = null)
    {
        _doc = doc; _catalog = catalog; _potentials = potentials;
    }

    public IEnumerable<TerminalStrip> Strips => _doc.Indexed<TerminalStrip>().OrderBy(s => s.Tag, StringComparer.Ordinal).ThenBy(s => s.Id.Value);

    public TerminalStrip CreateStrip(string tag, TerminalStripKind kind = TerminalStripKind.TerminalBlock, string firstNumber = "1", string location = "", string description = "")
    {
        tag = tag?.Trim() ?? "";
        if (tag.Length == 0) throw new ArgumentException("repère de bornier vide", nameof(tag));
        if (_doc.All<TerminalStrip>().Any(s => s.Tag.Trim() == tag)) throw new InvalidOperationException($"le bornier « {tag} » existe déjà");
        var strip = new TerminalStrip
        {
            Id = EntityId.New(), Tag = tag, Kind = kind, FirstNumber = firstNumber ?? "1", Location = location ?? "", Description = description ?? "",
        };
        using var tx = _doc.Begin("Nouveau bornier");
        tx.Add(strip);
        tx.Commit();
        return strip;
    }

    /// <summary>Supprime le bornier et ses bornes (les folios générés ne sont pas touchés : régénérer pour les retirer).</summary>
    public void RemoveStrip(EntityId strip)
    {
        if (_doc.Get<TerminalStrip>(strip) == null) throw new InvalidOperationException("bornier introuvable");
        using var tx = _doc.Begin("Supprimer le bornier");
        tx.RemoveCascade(strip);
        tx.Commit();
    }

    public void RemoveTerminals(IEnumerable<EntityId> terminals)
    {
        var ids = terminals.Where(t => _doc.Get<Terminal>(t) != null).Distinct().ToList();
        if (ids.Count == 0) return;
        using var tx = _doc.Begin("Supprimer les bornes");
        foreach (var id in ids) tx.Remove(id);
        tx.Commit();
    }

    /// <summary>Ajoute <paramref name="count"/> bornes en fin de bornier et les numérote (sans toucher aux numéros existants).</summary>
    public IReadOnlyList<Terminal> AddTerminals(EntityId stripId, int count, TerminalKind kind = TerminalKind.Feedthrough, int levels = 1, bool reserved = false)
    {
        if (_doc.Get<TerminalStrip>(stripId) == null) throw new InvalidOperationException("bornier introuvable");
        if (count is < 1 or > MaxTerminalsPerCall) throw new ArgumentException($"nombre de bornes hors [1, {MaxTerminalsPerCall}] : {count}", nameof(count));
        if (levels is < 1 or > 16) throw new ArgumentException($"nombre de niveaux hors [1, 16] : {levels}", nameof(levels));
        int order = _doc.All<Terminal>().Where(t => t.StripId == stripId).Select(t => t.Order).DefaultIfEmpty(0).Max();
        var added = new List<Terminal>();
        using var tx = _doc.Begin("Ajouter des bornes");
        for (int i = 0; i < count; i++)
        {
            var t = new Terminal
            {
                Id = EntityId.New(), StripId = stripId, Order = ++order, Kind = kind, Reserved = reserved,
                Levels = Enumerable.Range(0, levels).Select(_ => new TerminalLevel()).ToValueList(),
            };
            tx.Add(t);
            added.Add(t);
        }
        Apply(TerminalNumbering.Plan(_doc.Entities.ToList(), renumberExisting: false));
        tx.Commit();
        return added.Select(t => _doc.Get<Terminal>(t.Id)!).ToList();
    }

    // ---------- numérotation ----------

    public TerminalNumberPlan PlanNumbers(bool renumberExisting, IReadOnlySet<EntityId>? strips = null) =>
        TerminalNumbering.Plan(_doc.Entities.ToList(), renumberExisting, strips);

    public int Apply(TerminalNumberPlan plan, string name = "Numérotation des bornes")
    {
        if (plan.IsEmpty) return 0;
        using var tx = _doc.Begin(name);
        foreach (var c in plan.Changes)
            if (_doc.Get<Terminal>(c.Terminal) is { } t) tx.Update(TerminalNumberPlan.Apply(t, c));
        tx.Commit();
        return plan.Changes.Count;
    }

    /// <summary><paramref name="strips"/> non nul : numérote seulement ces borniers (sinon tout le projet).</summary>
    public int AutoNumber(bool renumberExisting, IReadOnlySet<EntityId>? strips = null) => Apply(PlanNumbers(renumberExisting, strips));

    // ---------- ponts, cavaliers, ordre (plans purs, ADR-0017) ----------

    public TerminalEditPlan PlanBridge(IReadOnlyList<EntityId> terminals, int level, string? label = null)
    {
        CheckCount(terminals.Count);
        var s = ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return BridgePlan.Add(s.Entities, terminals, level, label, _catalog, s.Potentials) with { Revision = _doc.Revision };
    }

    public TerminalEditPlan PlanBridgeRemove(EntityId strip, string label) => BridgePlan.Remove(_doc.Entities.ToList(), strip, label) with { Revision = _doc.Revision };

    public TerminalEditPlan PlanJumper(IReadOnlyList<(EntityId Terminal, int Level)> members, string? label = null)
    {
        CheckCount(members.Count);
        var s = ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return JumperPlan.Add(s.Entities, members, label, _catalog, s.Potentials) with { Revision = _doc.Revision };
    }

    public TerminalEditPlan PlanJumperRemove(EntityId strip, string label) => JumperPlan.Remove(_doc.Entities.ToList(), strip, label) with { Revision = _doc.Revision };

    public TerminalEditPlan PlanMove(EntityId strip, IReadOnlyList<EntityId> moved, int targetIndex, bool dropBrokenBridges)
    {
        CheckCount(moved.Count);
        return TerminalOrderPlan.Move(_doc.Entities.ToList(), strip, moved, targetIndex, dropBrokenBridges) with { Revision = _doc.Revision };
    }

    private static void CheckCount(int n)
    {
        if (n > MaxTerminalsPerCall) throw new ArgumentException($"sélection de plus de {MaxTerminalsPerCall} éléments : {n}");
    }

    /// <summary>
    /// Applique le plan en UNE transaction nommée. Plan refusé → <see cref="InvalidOperationException"/> ; plan périmé (le document a changé
    /// depuis le calcul, ou une borne visée a changé) → <see cref="StalePlanException"/> ; dans les deux cas rien n'est écrit. Retourne le nombre de bornes modifiées (0 : aucun ChangeSet).
    /// </summary>
    public int Apply(TerminalEditPlan plan, string name)
    {
        if (plan.IsRefused) throw new InvalidOperationException(string.Join(" ; ", plan.Refusals));
        if (plan.IsEmpty) return 0;
        int stale = plan.Revision is { } rev && rev != _doc.Revision ? plan.Edits.Count : plan.Edits.Count(e => _doc.Get<Terminal>(e.Terminal) != e.Before);
        if (stale > 0) throw new StalePlanException(stale);
        using var tx = _doc.Begin(name);
        foreach (var e in plan.Edits) tx.Update(e.After);
        tx.Commit();
        return plan.Edits.Count;
    }

    public TerminalStripReport BuildStripReport(EntityId strip)
    {
        var s = ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return TerminalStripReport.Build(s.Entities, strip, ConnectionLists.Build(s.Entities, _catalog, s.Potentials));
    }

    public IReadOnlyList<TerminalIssue> CheckCoherence()
    {
        var s = ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return TerminalCoherence.Run(s.Entities, _catalog, s.Potentials);
    }

    // ---------- ponts et liens ----------

    /// <summary>Relie les bornes (au moins deux) par un pont de ce label sur ce niveau (1-based) ; label vide = retire le pont.</summary>
    public void SetBridge(IReadOnlyCollection<EntityId> terminals, string label, int level = 1)
    {
        label = label?.Trim() ?? "";
        var list = terminals.Distinct().Select(id => _doc.Get<Terminal>(id) ?? throw new InvalidOperationException("borne introuvable")).ToList();
        if (list.Count == 0) throw new ArgumentException("aucune borne", nameof(terminals));
        if (label.Length > 0 && list.Count < 2) throw new ArgumentException("un pont relie au moins deux bornes", nameof(terminals));
        if (list.Any(t => level < 1 || level > t.Levels.Count)) throw new ArgumentException($"niveau {level} absent d'une des bornes", nameof(level));
        using var tx = _doc.Begin(label.Length == 0 ? "Retirer le pont" : "Ponter les bornes");
        foreach (var t in list)
            tx.Update(t with { Levels = t.Levels.SetItem(level - 1, t.Levels[level - 1] with { Bridge = label }) });
        tx.Commit();
    }

    /// <summary>Lie un niveau (1-based) de borne à un symbole du dessin (<c>null</c> : retire le lien).</summary>
    public void Link(EntityId terminal, int level, SymbolLink? link)
    {
        var t = _doc.Get<Terminal>(terminal) ?? throw new InvalidOperationException("borne introuvable");
        if (level < 1 || level > t.Levels.Count) throw new ArgumentException($"niveau {level} absent de la borne", nameof(level));
        using var tx = _doc.Begin("Lier la borne au symbole");
        tx.Update(t with { Levels = t.Levels.SetItem(level - 1, t.Levels[level - 1] with { Symbol = link }) });
        tx.Commit();
    }

    /// <summary>Lie le niveau 1 des bornes (dans l'ordre donné) aux symboles (dans l'ordre donné) ; retourne le nombre de liens posés.</summary>
    public int LinkSymbols(IReadOnlyList<EntityId> terminals, IReadOnlyList<EntityId> symbols)
    {
        int n = Math.Min(terminals.Count, symbols.Count);
        if (n == 0) return 0;
        using var tx = _doc.Begin("Lier les bornes aux symboles");
        for (int i = 0; i < n; i++)
        {
            if (_doc.Get<SymbolInstance>(symbols[i]) == null) throw new InvalidOperationException("symbole introuvable");
            Link(terminals[i], 1, new SymbolLink(symbols[i]));
        }
        tx.Commit();
        return n;
    }

    // ---------- rapports (à la demande) ----------

    public IReadOnlyList<TerminalIssue> Check() => TerminalNumbering.Check(_doc.Entities.ToList());

    public ConnectionReport BuildReport()
    {
        var s = ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return ConnectionLists.Build(s.Entities, _catalog, s.Potentials);
    }

    public GeneratedFolioPlan PlanFolios(EntityId stripId, ConnectionReport? report = null, GeneratedFolioOptions? options = null)
    {
        if (_doc.Get<TerminalStrip>(stripId) == null) throw new InvalidOperationException("bornier introuvable");
        return TerminalStripFolioGenerator.Plan(_doc.Entities.ToList(), stripId, report ?? BuildReport(), options);
    }

    /// <summary>Génère ou régénère le folio de bornier ; retourne le nombre d'entités ajoutées, mises à jour ou retirées (0 = déjà à jour).</summary>
    public int GenerateFolios(EntityId stripId, GeneratedFolioOptions? options = null) =>
        FolioPlanApplier.Apply(_doc, PlanFolios(stripId, null, options), "Générer le folio de bornier");
}
