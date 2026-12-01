using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Layout;

/// <summary>
/// Rattachement manuel d'un fil à une goulotte, sans changement de schéma : attribut <see cref="Key"/> de la goulotte (numéros de fil séparés par « ; »,
/// numéro tel qu'affiché sur le schéma, comparaison insensible à la casse). Un fil sans numéro est désigné par son identifiant de liaison
/// (<see cref="KeyOf"/> : « @ » + broches d'extrémité, stable tant que les broches sont reliées), accepté comme un numéro et lisible par les anciens
/// lecteurs (ignoré). Un fil rattaché à au moins une goulotte de sa plaque/porte emprunte
/// <b>uniquement</b> celles-ci ; sinon le chemin orthogonal en L automatique s'applique (<see cref="DuctFill"/>).
/// </summary>
public static class DuctWires
{
    public const string Key = "duct.wires";

    /// <summary>Nombre maximal de fils rattachés à une goulotte, longueur maximale d'un numéro.</summary>
    public const int MaxWires = 500, MaxNumberLength = 64, MaxIdLength = 160;

    /// <summary>
    /// Clé de rattachement d'un fil : son numéro s'il en a un, sinon l'identifiant de liaison « @entité:broche~entité:broche » (extrémités ordonnées,
    /// « ; » et caractères de contrôle des broches remplacés par « _ »).
    /// </summary>
    public static string KeyOf(string? number, Potentials.NodeRef a, Potentials.NodeRef b)
    {
        var n = number?.Trim() ?? "";
        if (n.Length > 0) return n;
        static string Part(Potentials.NodeRef r) => r.Entity + ":" + new string(r.Pin.Select(c => c == ';' || char.IsControl(c) ? '_' : c).ToArray());
        var (x, y) = a.CompareTo(b) <= 0 ? (a, b) : (b, a);
        var key = "@" + Part(x) + "~" + Part(y);
        if (key.Length <= MaxIdLength) return key;
        // broches très longues : clé tronquée + empreinte de la clé complète (stable), sinon le rattachement serait refusé (> MaxIdLength)
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..16];
        return key[..(MaxIdLength - 17)] + "#" + hash;
    }

    /// <summary>Vrai si la clé est un identifiant de liaison (fil sans numéro).</summary>
    public static bool IsId(string key) => key.StartsWith('@');

    /// <summary>Numéro utilisable : non vide, au plus <see cref="MaxNumberLength"/> caractères, sans « ; » ni caractère de contrôle.</summary>
    public static string? NumberError(string? number)
    {
        var n = number?.Trim() ?? "";
        if (n.Length == 0) return "numéro de fil vide";
        if (n.Length > (IsId(n) ? MaxIdLength : MaxNumberLength)) return $"numéro de fil trop long (au plus {(IsId(n) ? MaxIdLength : MaxNumberLength)} caractères)";
        if (n.Any(c => c == ';' || char.IsControl(c))) return "numéro de fil : « ; » et caractères de contrôle interdits";
        return null;
    }

    /// <summary>Numéros rattachés à la goulotte (attribut) ; entrées illisibles ignorées, sans doublon.</summary>
    public static IReadOnlyList<string> Attached(LayoutItem duct)
    {
        ArgumentNullException.ThrowIfNull(duct);
        var result = new List<string>();
        if (duct.Kind != LayoutItemKind.Duct || !duct.Attributes.TryGetValue(Key, out var raw) || string.IsNullOrWhiteSpace(raw)) return result;
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (NumberError(part) == null && result.Count < MaxWires && !result.Contains(part, StringComparer.OrdinalIgnoreCase)) result.Add(part);
        return result;
    }

    /// <summary>Attributs portant exactement <paramref name="numbers"/> (triés, sans doublon) ; aucun numéro : l'attribut est retiré.</summary>
    public static ValueMap WithAttached(ValueMap attributes, IEnumerable<string> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        var list = new List<string>();
        foreach (var raw in numbers)
        {
            if (NumberError(raw) is { } err) throw new ArgumentException(err);
            var n = raw.Trim();
            if (!list.Contains(n, StringComparer.OrdinalIgnoreCase)) list.Add(n);
        }
        if (list.Count > MaxWires) throw new ArgumentException($"une goulotte ne reçoit pas plus de {MaxWires} fils");
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list.Count == 0 ? attributes.Without(Key) : attributes.With(Key, string.Join(';', list));
    }
}

/// <summary>
/// Goulottes valides d'une implantation (emprise connue, armoire valide) par (armoire, face, plaque/porte) et chemin d'un fil entre deux éléments :
/// rattachement manuel (<see cref="DuctWires"/>) sinon chemin orthogonal en L (<see cref="DuctFill.Cross"/>). Partagé par le taux de remplissage
/// et l'estimation des longueurs. Fonction pure.
/// </summary>
public sealed class DuctIndex
{
    private readonly Dictionary<(EntityId, LayoutFace, int), List<(LayoutItem Item, Rect2 Rect)>> _ducts = new();
    private readonly Dictionary<string, HashSet<EntityId>> _manual = new(StringComparer.OrdinalIgnoreCase);

    private DuctIndex() { }

    public static DuctIndex Build(LayoutContext layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var index = new DuctIndex();
        foreach (var d in layout.Items.Where(i => i.Kind == LayoutItemKind.Duct && i.Error() == null && layout.Entities.GetValueOrDefault(i.EnclosureId) is Enclosure { } e && e.Error() == null))
        {
            var size = LayoutSizes.Resolve(d, layout);
            if (!size.IsKnown) continue;
            var key = (d.EnclosureId, d.Face, d.Sheet);
            if (!index._ducts.TryGetValue(key, out var l)) index._ducts[key] = l = new List<(LayoutItem, Rect2)>();
            l.Add((d, LayoutSizes.Footprint(d, size)));
            foreach (var n in DuctWires.Attached(d))
            {
                if (!index._manual.TryGetValue(n, out var set)) index._manual[n] = set = new HashSet<EntityId>();
                set.Add(d.Id);
            }
        }
        return index;
    }

    /// <summary>Toutes les goulottes valides.</summary>
    public IEnumerable<LayoutItem> All => _ducts.Values.SelectMany(l => l.Select(x => x.Item));

    /// <summary>Goulottes traversées par un fil entre deux centres d'emprise de la même plaque/porte, par Id ; <paramref name="manual"/> : rattachement manuel retenu.</summary>
    public IReadOnlyList<(LayoutItem Item, Rect2 Rect)> Route(LayoutItem from, Point2 a, Point2 b, string? wireNumber, out bool manual)
    {
        manual = false;
        if (!_ducts.TryGetValue((from.EnclosureId, from.Face, from.Sheet), out var candidates)) return Array.Empty<(LayoutItem, Rect2)>();
        var number = wireNumber?.Trim() ?? "";
        if (number.Length > 0 && _manual.TryGetValue(number, out var ids))
        {
            var chosen = candidates.Where(c => ids.Contains(c.Item.Id)).OrderBy(c => c.Item.Id.Value).ToList();
            if (chosen.Count > 0) { manual = true; return chosen; }
        }
        var hit = DuctFill.Cross(a, b, candidates).ToHashSet();
        return candidates.Where(c => hit.Contains(c.Item.Id)).OrderBy(c => c.Item.Id.Value).ToList();
    }
}
