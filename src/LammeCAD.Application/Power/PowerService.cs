using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.SingleLine;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Power;

/// <summary>Une ligne de l'aperçu d'équilibrage : circuit, phases avant et après.</summary>
public sealed record PhaseChangeRow(EntityId Circuit, string BoardTag, string CircuitTag, string Old, string New);

/// <summary>Déséquilibre d'un tableau (%) avant et après l'application du plan.</summary>
public sealed record BoardImbalanceRow(EntityId Board, string BoardTag, double Before, double After);

/// <summary>Aperçu d'un plan d'équilibrage : rien n'est écrit tant que <see cref="PowerService.ApplyPhases"/> n'est pas appelé.</summary>
public sealed record PhasePreview(PhasePlan Plan, IReadOnlyList<PhaseChangeRow> Changes, IReadOnlyList<BoardImbalanceRow> Boards);

/// <summary>Résultat d'une génération d'unifilaire : jamais d'exception pour un format refusé, un message en français.</summary>
public sealed record SingleLineOutcome(bool Success, int Changes, string Message);

/// <summary>
/// Tableaux, circuits, équilibrage et unifilaire (F-10). Chaque opération = UNE transaction (une étape d'annulation) ;
/// les refus sont des <see cref="ArgumentException"/> / <see cref="InvalidOperationException"/> en français (rien n'est écrit).
/// </summary>
public sealed class PowerService
{
    private static readonly Comparer<string> Natural = Comparer<string>.Create(PowerBalance.CompareNatural);
    private readonly ProjectDocument _doc;

    public PowerService(ProjectDocument doc) => _doc = doc;

    public IReadOnlyList<Board> Boards => _doc.Indexed<Board>().OrderBy(b => b.Tag, Natural).ThenBy(b => b.Id.Value).ToList();

    public IReadOnlyList<Circuit> CircuitsOf(EntityId board) => _doc.All<Circuit>().Where(c => c.BoardId == board)
        .OrderBy(c => c.Order).ThenBy(c => c.Tag, Natural).ThenBy(c => c.Id.Value).ToList();

    // ---------- tableaux ----------

    /// <summary>Crée un tableau (repère non vide et unique) ; l'Id du modèle est remplacé par un Id neuf.</summary>
    public Board CreateBoard(Board template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var board = template with { Id = EntityId.New() };
        CheckBoard(board);
        using var tx = _doc.Begin("Nouveau tableau");
        tx.Add(board);
        tx.Commit();
        return board;
    }

    public void UpdateBoard(Board board)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (_doc.Get<Board>(board.Id) == null) throw new InvalidOperationException("tableau introuvable");
        CheckBoard(board);
        using var tx = _doc.Begin("Modifier le tableau");
        tx.Update(board);
        tx.Commit();
    }

    /// <summary>
    /// Supprime le tableau, ses circuits ET ses pages d'unifilaire générées, dans la même transaction (revue P7 m10) :
    /// sans cela les pages resteraient orphelines. Les folios utilisateur ne sont jamais touchés.
    /// </summary>
    public void RemoveBoard(EntityId board)
    {
        if (_doc.Get<Board>(board) == null) throw new InvalidOperationException("tableau introuvable");
        using var tx = _doc.Begin("Supprimer le tableau");
        tx.RemoveCascade(board);
        var plan = SingleLineGenerator.Plan(_doc.Entities.ToList(), board);
        ApplyPlan(tx, plan);
        tx.Commit();
    }

    private void CheckBoard(Board b)
    {
        if (string.IsNullOrWhiteSpace(b.Tag)) throw new ArgumentException("repère de tableau vide");
        if (_doc.All<Board>().Any(o => o.Id != b.Id && o.Tag.Trim() == b.Tag.Trim())) throw new InvalidOperationException($"le tableau « {b.Tag.Trim()} » existe déjà");
        if (b.Error() is { } err) throw new ArgumentException("tableau invalide : " + err);
    }

    // ---------- circuits ----------

    /// <summary>Crée un circuit ; <c>Order</c> à 0 = en fin de tableau.</summary>
    public Circuit CreateCircuit(Circuit template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (_doc.Get<Board>(template.BoardId) == null) throw new InvalidOperationException("tableau introuvable");
        var order = template.Order != 0 ? template.Order : _doc.All<Circuit>().Where(c => c.BoardId == template.BoardId).Select(c => c.Order).DefaultIfEmpty(0).Max() + 1;
        var circuit = template with { Id = EntityId.New(), Order = order };
        CheckCircuit(circuit);
        using var tx = _doc.Begin("Nouveau circuit");
        tx.Add(circuit);
        tx.Commit();
        return circuit;
    }

    public void UpdateCircuit(Circuit circuit)
    {
        ArgumentNullException.ThrowIfNull(circuit);
        if (_doc.Get<Circuit>(circuit.Id) == null) throw new InvalidOperationException("circuit introuvable");
        CheckCircuit(circuit);
        using var tx = _doc.Begin("Modifier le circuit");
        tx.Update(circuit);
        tx.Commit();
    }

    public void RemoveCircuit(EntityId circuit)
    {
        if (_doc.Get<Circuit>(circuit) == null) throw new InvalidOperationException("circuit introuvable");
        using var tx = _doc.Begin("Supprimer le circuit");
        tx.Remove(circuit);
        tx.Commit();
    }

    private void CheckCircuit(Circuit c)
    {
        if (string.IsNullOrWhiteSpace(c.Tag)) throw new ArgumentException("repère de circuit vide");
        if (_doc.All<Circuit>().Any(o => o.Id != c.Id && o.BoardId == c.BoardId && o.Tag.Trim() == c.Tag.Trim())) throw new InvalidOperationException($"le circuit « {c.Tag.Trim()} » existe déjà dans ce tableau");
        if (c.Error() is { } err) throw new ArgumentException("circuit invalide : " + err);
    }

    // ---------- bilan et table ----------

    public PowerReport Report(PowerOptions? options = null) => PowerBalance.Compute(_doc.Entities.ToList(), options);

    public CircuitTable Table(EntityId? board = null, IEnumerable<CircuitCalcResult>? calc = null) =>
        CircuitTable.Build(_doc.Entities.ToList(), null, calc, board);

    // ---------- équilibrage ----------

    public PhasePlan PlanPhases(bool rebalanceAssigned = true) => PhaseBalancer.Plan(_doc.Entities.ToList(), rebalanceAssigned);

    /// <summary>Aperçu (rien n'est écrit) : circuits modifiés et déséquilibre de chaque tableau avant/après.</summary>
    public PhasePreview Preview(PhasePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var before = _doc.Entities.ToList();
        var after = plan.ApplyTo(before).ToList();
        var rb = PowerBalance.Compute(before);
        var ra = PowerBalance.Compute(after);
        var rows = plan.Changes.Select(c => (Change: c, Circuit: _doc.Get<Circuit>(c.Circuit))).Where(x => x.Circuit != null)
            .Select(x => new PhaseChangeRow(x.Change.Circuit, _doc.Get<Board>(x.Circuit!.BoardId)?.Tag ?? "", x.Circuit.Tag, PhasesText(x.Change.Old), PhasesText(x.Change.New)))
            .OrderBy(r => r.BoardTag, Natural).ThenBy(r => r.CircuitTag, Natural).ToList();
        var boards = ra.Boards.Select(a => new BoardImbalanceRow(a.Board, _doc.Get<Board>(a.Board)?.Tag ?? "", rb.Board(a.Board)?.Imbalance ?? 0, a.Imbalance)).ToList();
        return new PhasePreview(plan, rows, boards);
    }

    /// <summary>Applique le plan en UNE transaction ; retourne le nombre de circuits modifiés (0 = rien à faire, aucune étape d'annulation).</summary>
    public int ApplyPhases(PhasePlan plan, string name = "Équilibrer les phases")
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.IsEmpty) return 0;
        int n = 0;
        using var tx = _doc.Begin(name);
        foreach (var c in plan.Changes)
            if (_doc.Get<Circuit>(c.Circuit) is { } circuit)
            {
                tx.Update(PhasePlan.Apply(circuit, c));
                n++;
            }
        if (n == 0) return 0; // transaction non validée : annulée par Dispose
        tx.Commit();
        return n;
    }

    public static string PhasesText(PhaseSet p) => p == PhaseSet.None ? "?" : string.Join("+", new[] { PhaseSet.L1, PhaseSet.L2, PhaseSet.L3 }.Where(x => p.HasFlag(x)));

    // ---------- unifilaire ----------

    /// <summary>
    /// Génère ou régénère l'unifilaire d'un tableau en UNE transaction ; idempotent (0 changement si déjà à jour, aucune étape d'annulation).
    /// Un format trop petit ou un résultat de calcul invalide est rendu comme message, pas comme exception.
    /// </summary>
    public SingleLineOutcome GenerateSingleLine(EntityId board, SingleLineOptions? options = null, IEnumerable<CircuitCalcResult>? calc = null)
    {
        if (_doc.Get<Board>(board) == null) return new SingleLineOutcome(false, 0, "Tableau introuvable.");
        GeneratedFolioPlan plan;
        try
        {
            plan = SingleLineGenerator.Plan(_doc.Entities.ToList(), board, options, calc);
        }
        catch (ArgumentException ex)
        {
            return new SingleLineOutcome(false, 0, $"Unifilaire non généré : {ex.Message} (hauteur minimale {SingleLineOptions.MinHeight} mm : l'A4 paysage est trop petit).");
        }
        if (plan.IsEmpty) return new SingleLineOutcome(true, 0, "Unifilaire déjà à jour.");
        using var tx = _doc.Begin("Générer l'unifilaire");
        int n = ApplyPlan(tx, plan);
        tx.Commit();
        return new SingleLineOutcome(true, n, $"Unifilaire généré : {n} changement(s). Les retouches manuelles d'objets générés sont perdues à la régénération.");
    }

    // ---------- synoptique ----------

    /// <summary>
    /// Génère ou régénère le synoptique multi-tableaux (primitives sur <c>gen.syn</c>) en UNE transaction ; idempotent (0 changement si déjà
    /// à jour, aucune étape d'annulation). Format refusé : message, pas d'exception ; le plan est recalculé à chaque appel (pas de plan périmé).
    /// </summary>
    public SingleLineOutcome GenerateSynoptic(SynopticOptions? options = null)
    {
        GeneratedFolioPlan plan;
        try
        {
            plan = SynopticGenerator.Plan(_doc.Entities.ToList(), options);
        }
        catch (SynopticLimitException ex)
        {
            return new SingleLineOutcome(false, 0, $"Synoptique non généré : {ex.Message}.");
        }
        catch (ArgumentException ex)
        {
            return new SingleLineOutcome(false, 0, $"Synoptique non généré : {ex.Message} (format minimal {SynopticOptions.MinWidth} × {SynopticOptions.MinHeight} mm).");
        }
        if (plan.IsEmpty) return new SingleLineOutcome(true, 0, "Synoptique déjà à jour.");
        using var tx = _doc.Begin("Générer le synoptique");
        int n = ApplyPlan(tx, plan);
        if (n == 0) return new SingleLineOutcome(true, 0, "Synoptique déjà à jour.");
        tx.Commit();
        return new SingleLineOutcome(true, n, $"Synoptique généré : {n} changement(s). Calculs d'aide à la conception, à valider par une personne compétente.");
    }

    /// <summary>Ordre Removed, Added, Updated ; un folio qui porte encore du contenu (utilisateur) n'est jamais supprimé.</summary>
    private int ApplyPlan(Transaction tx, GeneratedFolioPlan plan)
    {
        int n = 0;
        foreach (var id in plan.Removed)
        {
            if (!_doc.Contains(id)) continue;
            if (_doc.Get(id) is Folio && _doc.EntitiesOf(id).Any()) continue; // contenu restant (utilisateur) : le folio est conservé
            tx.Remove(id);
            n++;
        }
        foreach (var e in plan.Added) { tx.Add(e); n++; }
        foreach (var e in plan.Updated) { tx.Update(e); n++; }
        return n;
    }
}
