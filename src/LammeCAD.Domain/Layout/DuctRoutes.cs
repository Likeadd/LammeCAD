using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Layout;

/// <summary>
/// Rattachement manuel d'un fil à une goulotte, sans changement de schéma : attribut <see cref="Key"/> de la goulotte (numéros de fil séparés par « ; »,
/// numéro tel qu'affiché sur le schéma, comparaison insensible à la casse). Un fil sans numéro est désigné par son identifiant de liaison
/// (<see cref="KeyOf"/> : « @ » + broches d'extrémité, stable tant que les broches sont reliées), accepté comme un numéro et lisible par les anciens
/// lecteurs (ignoré). Un fil rattaché à au moins une goulotte de sa plaque/porte emprunte
/// <b>uniquement</b> celles-ci ; sinon le routage automatique dans le réseau des goulottes s'applique (<see cref="DuctNetwork"/>).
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

    /// <summary>
    /// Goulottes à réécrire quand des fils changent de numéro (renumérotation, saisie, suppression) : le rattachement suit le fil, il ne passe
    /// jamais à un autre fil qui reprendrait l'ancien numéro. Un ancien numéro encore porté par un fil qui l'avait déjà reste tel quel ; sinon il
    /// devient le nouveau numéro de ses fils s'il est unique, et il est retiré si ses fils ont pris plusieurs numéros, plus aucun, ou un numéro
    /// inutilisable. <paramref name="changes"/> : tous les fils ajoutés, modifiés ou supprimés (numéro avant, numéro après ; nul = absent).
    /// Fonction pure ; liste vide si rien ne change.
    /// </summary>
    public static IReadOnlyList<LayoutItem> FollowRenumbering(IReadOnlyList<(EntityId Wire, string? Before, string? After)> changes, IEnumerable<Wire> wiresAfter,
        IEnumerable<LayoutItem> ducts)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(wiresAfter);
        ArgumentNullException.ThrowIfNull(ducts);
        var cmp = StringComparer.OrdinalIgnoreCase;
        static string Norm(string? s) => s?.Trim() ?? "";
        var moved = changes.Where(c => Norm(c.Before).Length > 0 && !cmp.Equals(Norm(c.Before), Norm(c.After))).ToList();
        if (moved.Count == 0) return Array.Empty<LayoutItem>();
        var attached = ducts.Where(d => d.Kind == LayoutItemKind.Duct).Select(d => (Duct: d, Numbers: Attached(d))).Where(x => x.Numbers.Count > 0).ToList();
        if (attached.Count == 0) return Array.Empty<LayoutItem>();
        var olds = moved.Select(c => Norm(c.Before)).ToHashSet(cmp);
        var beforeOf = new Dictionary<EntityId, string>();
        foreach (var c in changes) beforeOf[c.Wire] = Norm(c.Before);
        // ancien numéro toujours porté par un fil qui l'avait déjà (non modifié, ou modifié sans changer de numéro) : le rattachement reste
        var persistent = new HashSet<string>(cmp);
        foreach (var w in wiresAfter)
        {
            var n = Norm(w.Number);
            if (n.Length > 0 && olds.Contains(n) && (!beforeOf.TryGetValue(w.Id, out var was) || cmp.Equals(was, n))) persistent.Add(n);
        }
        var map = new Dictionary<string, string?>(cmp);
        foreach (var o in olds.Where(o => !persistent.Contains(o)))
        {
            var targets = moved.Where(c => cmp.Equals(Norm(c.Before), o)).Select(c => Norm(c.After)).Where(n => n.Length > 0).Distinct(cmp).ToList();
            map[o] = targets.Count == 1 && NumberError(targets[0]) == null ? targets[0] : null;
        }
        var result = new List<LayoutItem>();
        foreach (var (duct, numbers) in attached)
        {
            if (!numbers.Any(map.ContainsKey)) continue;
            var next = numbers.Select(n => map.TryGetValue(n, out var m) ? m : n).OfType<string>().Distinct(cmp).ToList();
            result.Add(duct with { Attributes = WithAttached(duct.Attributes, next) });
        }
        return result;
    }
}

/// <summary>
/// Goulottes valides d'une implantation (emprise connue, armoire valide) par (armoire, face, plaque/porte) et chemin d'un fil entre deux éléments :
/// rattachement manuel (<see cref="DuctWires"/>) sinon plus court chemin dans le réseau (<see cref="DuctNetwork"/>). Source unique du taux de
/// remplissage, des longueurs de fils et de l'affichage du routage. Fonction pure.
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
        if (Path(from, a, b, wireNumber, out manual) is not { } path) return Array.Empty<(LayoutItem, Rect2)>();
        var byId = _ducts[(from.EnclosureId, from.Face, from.Sheet)].ToDictionary(c => c.Item.Id);
        return path.Ducts.Select(id => byId[id]).ToList();
    }

    /// <summary>Vrai si la plaque/porte de <paramref name="from"/> porte au moins une goulotte valide.</summary>
    public bool HasDucts(LayoutItem from) => _ducts.ContainsKey((from.EnclosureId, from.Face, from.Sheet));

    /// <summary>
    /// Tracé d'un fil entre deux centres d'emprise de la même plaque/porte : plus court chemin dans le réseau des goulottes (<see cref="DuctNetwork"/>).
    /// Fil rattaché à la main : réseau réduit à ses goulottes ; si elles ne sont pas reliées entre elles, elles sont parcourues l'une après l'autre
    /// (entrée au point le plus proche, sortie au point le plus proche de B). Nul : aucune goulotte, ou réseau non relié entre les deux extrémités.
    /// </summary>
    public DuctPath? Path(LayoutItem from, Point2 a, Point2 b, string? wireNumber, out bool manual)
    {
        manual = false;
        if (!_ducts.TryGetValue((from.EnclosureId, from.Face, from.Sheet), out var candidates)) return null;
        var number = wireNumber?.Trim() ?? "";
        if (number.Length > 0 && _manual.TryGetValue(number, out var ids))
        {
            var chosen = candidates.Where(c => ids.Contains(c.Item.Id)).OrderBy(c => c.Item.Id.Value).ToList();
            if (chosen.Count > 0)
            {
                manual = true;
                return DuctNetwork.Route(chosen, a, b) ?? Chain(chosen, a, b);
            }
        }
        return DuctNetwork.Route(candidates, a, b);
    }

    /// <summary>Goulottes parcourues l'une après l'autre, de la plus proche de A à la plus éloignée, en distances de Manhattan.</summary>
    private static DuctPath Chain(List<(LayoutItem Item, Rect2 Rect)> ducts, Point2 a, Point2 b)
    {
        var pts = new List<Point2> { a };
        var cur = a;
        foreach (var d in ducts.OrderBy(d => Manhattan(a, Clamp(a, d.Rect))).ThenBy(d => d.Item.Id.Value))
        {
            pts.Add(Clamp(cur, d.Rect));
            pts.Add(cur = Clamp(b, d.Rect));
        }
        pts.Add(b);
        double length = 0;
        for (int k = 1; k < pts.Count; k++) length += Manhattan(pts[k - 1], pts[k]);
        return new DuctPath(pts.ToValueList(), length, ducts.OrderBy(d => Manhattan(a, Clamp(a, d.Rect))).ThenBy(d => d.Item.Id.Value).Select(d => d.Item.Id).ToValueList());
    }

    private static double Manhattan(Point2 p, Point2 q) => Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y);
    private static Point2 Clamp(Point2 p, Rect2 r) => new(Math.Clamp(p.X, r.X, r.Right), Math.Clamp(p.Y, r.Y, r.Bottom));
}
