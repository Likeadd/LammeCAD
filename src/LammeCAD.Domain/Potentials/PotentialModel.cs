using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Potentials;

/// <summary>
/// Nœud du graphe électrique : un fil entier (<see cref="Pin"/> vide) ou une broche de symbole.
/// Ordre total déterministe : GUID de l'entité, puis identifiant de broche (ordinal). <see cref="Pin"/> nul ≡ vide
/// (égalité, hachage et ordre cohérents).
/// </summary>
public readonly record struct NodeRef(EntityId Entity, string Pin = "") : IComparable<NodeRef>
{
    private readonly string? _pin = Pin;

    public string Pin { get => _pin ?? ""; init => _pin = value; }

    public bool IsWire => Pin.Length == 0;

    public bool Equals(NodeRef other) => Entity == other.Entity && string.Equals(Pin, other.Pin, StringComparison.Ordinal);

    public override int GetHashCode() => HashCode.Combine(Entity, StringComparer.Ordinal.GetHashCode(Pin));

    public int CompareTo(NodeRef other)
    {
        int c = Entity.Value.CompareTo(other.Entity.Value);
        return c != 0 ? c : string.CompareOrdinal(Pin, other.Pin);
    }

    public override string ToString() => IsWire ? Entity.ToString() : $"{Entity}:{Pin}";
}

/// <summary>
/// Potentiel calculé (jamais persisté). <see cref="Id"/> = plus petit membre (<see cref="NodeRef"/>) :
/// stable tant que ce membre existe, indépendant de l'ordre d'insertion.
/// </summary>
/// <param name="Id">Plus petit membre.</param>
/// <param name="Members">Fils et broches du potentiel, triés.</param>
/// <param name="Names">Noms portés : noms forts (broches de source, « PE ») et labels de renvoi, triés, distincts.</param>
/// <param name="Number">Numéro de fil verrouillé propagé, nul si aucun ou en conflit.</param>
public sealed record Potential(NodeRef Id, ValueList<NodeRef> Members, ValueList<string> Names, string? Number);

public enum IssueKind
{
    /// <summary>Broche sans extrémité de fil ni broche coïncidente.</summary>
    UnconnectedPin,
    /// <summary>Fil dont le potentiel ne contient aucune broche.</summary>
    FloatingWire,
    /// <summary>Potentiel portant ≥ 2 noms forts distincts (broches de source, PE), ou ≥ 2 labels de renvoi distincts.</summary>
    ShortCircuit,
    /// <summary>Renvoi sans label, ou label sans au moins un OffPageIn et un OffPageOut.</summary>
    OffPageUnmatched,
    /// <summary>Plusieurs numéros verrouillés différents dans un même potentiel.</summary>
    WireNumberConflict,
    /// <summary>Même numéro verrouillé sur plusieurs potentiels.</summary>
    WireNumberDuplicate,
    /// <summary>Clé de symbole absente du catalogue (symbole ignoré).</summary>
    UnknownSymbol,
    /// <summary>Fil non orthogonal / &lt; 2 points / de longueur nulle, ou coordonnée (y compris broche en repère monde) non finie ou hors de ±1e9 mm (entité ignorée).</summary>
    InvalidGeometry,
}

/// <summary>Anomalie détectée. <see cref="Subject"/> : broche, fil, symbole (<c>Pin</c> vide) ou identifiant de potentiel.</summary>
public sealed record Issue(IssueKind Kind, EntityId FolioId, NodeRef Subject, string Detail);

/// <summary>Options du moteur.</summary>
/// <param name="MergeEarth">Fusionne toutes les broches des symboles de rôle Earth en un seul potentiel PE.</param>
/// <param name="Tolerance">Tolérance de connexion (mm, distance de Tchebychev).</param>
public sealed record PotentialOptions(bool MergeEarth = true, double Tolerance = Point2.Tolerance);

/// <summary>Résultat immuable d'un calcul de potentiels (collections en lecture seule, y compris par transtypage).</summary>
public sealed class PotentialResult
{
    public static readonly PotentialResult Empty = new(new(), new(), new(), new());

    /// <summary>Prend possession des collections (l'appelant ne doit plus les modifier).</summary>
    internal PotentialResult(
        List<Potential> potentials, Dictionary<NodeRef, Potential> byNode,
        Dictionary<EntityId, ValueList<Point2>> junctions, List<Issue> issues)
    {
        Potentials = potentials.AsReadOnly();
        ByNode = byNode.AsReadOnly();
        Junctions = junctions.AsReadOnly();
        Issues = issues.AsReadOnly();
    }

    /// <summary>Potentiels triés par <see cref="Potential.Id"/>. Chaque nœud appartient à exactement un potentiel.</summary>
    public IReadOnlyList<Potential> Potentials { get; }

    /// <summary>Table nœud (fil ou broche) → potentiel.</summary>
    public IReadOnlyDictionary<NodeRef, Potential> ByNode { get; }

    /// <summary>Points de jonction à dessiner, par folio (folios sans jonction absents), triés X puis Y.</summary>
    public IReadOnlyDictionary<EntityId, ValueList<Point2>> Junctions { get; }

    /// <summary>Anomalies triées (type, sujet, détail).</summary>
    public IReadOnlyList<Issue> Issues { get; }

    public Potential? OfWire(EntityId wire) => ByNode.GetValueOrDefault(new NodeRef(wire));
    public Potential? OfPin(EntityId symbol, string pin) => ByNode.GetValueOrDefault(new NodeRef(symbol, pin));
    public ValueList<Point2> JunctionsOf(EntityId folio) => Junctions.GetValueOrDefault(folio);
}
