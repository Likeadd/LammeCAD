using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Terminals;

/// <summary>
/// Connecteurs (F-06, spec 14 L3-b [CRITIQUE]) : création, genre, appariement, affectation de broche, liste de connexions.
/// Chaque opération = UNE transaction (une étape d'annulation). Les refus sont des <see cref="ArgumentException"/> /
/// <see cref="InvalidOperationException"/> (rien n'est écrit). L'appariement écrit toujours les DEUX connecteurs dans la même transaction
/// (<c>A.MateId = B ⇔ B.MateId = A</c>) ; la suppression d'un connecteur (<see cref="TerminalService.RemoveStrip"/>) laisse un
/// <c>MateId</c> pendant chez l'autre, signalé <see cref="ConnectorIssueKind.MateMissing"/> (ADR-0006 § 2, ADR-0017 § 6).
/// </summary>
public sealed class ConnectorService
{
    public const int MaxPins = TerminalService.MaxTerminalsPerCall;
    public const int MaxText = 256;
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly PotentialService? _potentials;
    private readonly TerminalService _terminals;

    public ConnectorService(ProjectDocument doc, ISymbolCatalog catalog, PotentialService? potentials = null)
    {
        _doc = doc; _catalog = catalog; _potentials = potentials;
        _terminals = new TerminalService(doc, catalog, potentials);
    }

    public IEnumerable<TerminalStrip> Connectors =>
        _doc.Indexed<TerminalStrip>().Where(s => s.Kind == TerminalStripKind.Connector).OrderBy(s => s.Tag, StringComparer.Ordinal).ThenBy(s => s.Id.Value);

    private static string CheckText(string? text, string what, bool allowEmpty = false)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0 && !allowEmpty) throw new ArgumentException($"{what} vide");
        if (text.Length > MaxText || text.Any(char.IsControl)) throw new ArgumentException($"{what} invalide : {MaxText} caractères au plus, sans caractère de contrôle");
        return text;
    }

    /// <summary>
    /// Crée un connecteur et ses broches en UNE transaction « Nouveau connecteur ». Le repère doit être unique parmi tous les borniers ;
    /// les broches sont nommées depuis <paramref name="firstPin"/> (incrémenté) et verrouillées (la numérotation automatique ne les renomme pas).
    /// </summary>
    public TerminalStrip Create(string tag, ConnectorGender gender, int pins, string firstPin = "1")
    {
        tag = CheckText(tag, "repère de connecteur");
        firstPin = CheckText(firstPin, "première broche");
        if (!Enum.IsDefined(gender)) throw new ArgumentException($"genre invalide : {(int)gender}", nameof(gender));
        if (pins is < 1 or > MaxPins) throw new ArgumentException($"nombre de broches hors [1, {MaxPins}] : {pins}", nameof(pins));
        if (_doc.All<TerminalStrip>().Any(s => s.Tag.Trim() == tag)) throw new InvalidOperationException($"le bornier « {tag} » existe déjà");
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = tag, Kind = TerminalStripKind.Connector, Gender = gender, FirstNumber = firstPin };
        using var tx = _doc.Begin("Nouveau connecteur");
        tx.Add(strip);
        for (int i = 0; i < pins; i++)
            tx.Add(new Terminal
            {
                Id = EntityId.New(), StripId = strip.Id, Order = i + 1, Number = TerminalNumbering.Increment(firstPin, i), NumberLocked = true,
            });
        tx.Commit();
        return strip;
    }

    /// <summary>Change le genre (une valeur identique n'écrit rien). Connecteur seulement ; un genre identique à celui du partenaire reste permis et est signalé par le contrôle.</summary>
    public void SetGender(EntityId connector, ConnectorGender gender)
    {
        if (!Enum.IsDefined(gender)) throw new ArgumentException($"genre invalide : {(int)gender}", nameof(gender));
        var c = _doc.Get<TerminalStrip>(connector);
        if (c is not { Kind: TerminalStripKind.Connector }) throw new InvalidOperationException("connecteur introuvable");
        if (c.Gender == gender) return;
        using var tx = _doc.Begin("Genre du connecteur");
        tx.Update(c with { Gender = gender });
        tx.Commit();
    }

    public StripEditPlan PlanMate(EntityId a, EntityId b) => ConnectorMating.Mate(_doc.Entities.ToList(), a, b) with { Revision = _doc.Revision };

    public StripEditPlan PlanUnmate(EntityId a) => ConnectorMating.Unmate(_doc.Entities.ToList(), a) with { Revision = _doc.Revision };

    /// <summary>
    /// Applique le plan en UNE transaction nommée (tous les connecteurs modifiés ensemble : la symétrie n'est jamais rompue entre deux étapes
    /// d'annulation). Plan refusé : <see cref="InvalidOperationException"/> ; périmé (le document a changé depuis le calcul, ou un connecteur visé a changé) :
    /// <see cref="StalePlanException"/> ; rien n'est écrit dans ces cas. Retourne le nombre de connecteurs modifiés (0 : aucun ChangeSet).
    /// </summary>
    public int Apply(StripEditPlan plan, string name)
    {
        if (plan.IsRefused) throw new InvalidOperationException(string.Join(" ; ", plan.Refusals));
        if (plan.IsEmpty) return 0;
        int stale = plan.Revision is { } rev && rev != _doc.Revision ? plan.Edits.Count : plan.Edits.Count(e => _doc.Get<TerminalStrip>(e.Strip) != e.Before);
        if (stale > 0) throw new StalePlanException(stale);
        using var tx = _doc.Begin(name);
        foreach (var e in plan.Edits) tx.Update(e.After);
        tx.Commit();
        return plan.Edits.Count;
    }

    /// <summary>Lie le niveau 1 d'une broche de connecteur à un symbole du dessin (<c>null</c> : retire le lien). UNE transaction.</summary>
    public void AssignPin(EntityId pin, SymbolLink? link)
    {
        var t = _doc.Get<Terminal>(pin) ?? throw new InvalidOperationException("broche introuvable");
        if (_doc.Get<TerminalStrip>(t.StripId) is not { Kind: TerminalStripKind.Connector }) throw new InvalidOperationException("la borne n'appartient pas à un connecteur");
        if (link != null && _doc.Get<SymbolInstance>(link.Symbol) == null) throw new InvalidOperationException("symbole introuvable");
        if (t.Levels[0].Symbol == link) return;
        using var tx = _doc.Begin("Affecter la broche du connecteur");
        _terminals.Link(pin, 1, link);
        tx.Commit();
    }

    public ConnectorConnectionList BuildConnections()
    {
        var s = ElectricalSnapshot.TakeOutput(_doc, _catalog, _potentials);
        return ConnectorConnectionList.Build(s.Entities, ConnectionLists.Build(s.Entities, _catalog, s.Potentials));
    }

    public IReadOnlyList<ConnectorIssue> Check() => ConnectorMating.Check(_doc.Entities.ToList());
}
