using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Tagging;

/// <summary>Aspect IEC 81346 parcouru par l'arbre.</summary>
public enum AspectKind { Function, Location }

/// <summary>Nœud de l'arbre d'aspects : segment, chemin complet (segments joints par « . »), sous-nœuds et équipements portant exactement ce chemin.</summary>
public sealed record AspectNode(string Name, string Path, ValueList<AspectNode> Children, ValueList<EntityId> Devices)
{
    /// <summary>Nombre d'équipements de ce nœud et de ses descendants.</summary>
    public int Total => Devices.Count + Children.Sum(c => c.Total);

    /// <summary>Nœuds en profondeur (pré-ordre) avec leur profondeur (0 = racine).</summary>
    public IEnumerable<(AspectNode Node, int Depth)> Walk(int depth = 0)
    {
        yield return (this, depth);
        foreach (var c in Children)
            foreach (var x in c.Walk(depth + 1)) yield return x;
    }
}

/// <summary>
/// Vue par aspect (V6) : équipements rangés selon leur fonction ou leur localisation effective, découpée en niveaux sur « . »
/// (« LIGNE1.POMPE2 » = niveau LIGNE1 puis POMPE2). Fonction pure ; segments triés en ordre naturel ordinal.
/// </summary>
public static class AspectTree
{
    /// <summary>Profondeur maximale lue (segments suivants rattachés au dernier niveau).</summary>
    public const int MaxDepth = 16;

    /// <summary>Racine (nom vide) ; les équipements sans valeur pour l'aspect sont rattachés à la racine.</summary>
    public static AspectNode Build(DeviceModel model, TagSettings settings, AspectKind kind)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(settings);
        var root = new Builder("", "");
        foreach (var d in model.Devices.OrderBy(d => d.Tag, StringComparer.Ordinal).ThenBy(d => d.Id.Value))
        {
            var value = kind == AspectKind.Function ? TagEngine.EffectiveFunction(d, settings) : TagEngine.EffectiveLocation(d, settings, model).Value;
            var node = root;
            foreach (var seg in Segments(value)) node = node.Child(seg);
            node.Devices.Add(d.Id);
        }
        return root.Freeze();
    }

    /// <summary>Segments non vides d'une valeur d'aspect, au plus <see cref="MaxDepth"/> (le reste joint au dernier).</summary>
    public static IReadOnlyList<string> Segments(string? value)
    {
        var parts = (value ?? "").Split('.', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= MaxDepth) return parts;
        return parts.Take(MaxDepth - 1).Append(string.Join(".", parts.Skip(MaxDepth - 1))).ToArray();
    }

    /// <summary>Chemins de tous les nœuds non racine (valeurs proposées par le sélecteur d'aspect), en pré-ordre.</summary>
    public static IReadOnlyList<(string Path, int Depth)> Paths(AspectNode root) =>
        root.Walk().Where(x => x.Depth > 0).Select(x => (x.Node.Path, x.Depth - 1)).ToList();

    private sealed class Builder(string name, string path)
    {
        private readonly SortedDictionary<string, Builder> _children = new(StringComparer.Ordinal);
        public List<EntityId> Devices { get; } = new();

        public Builder Child(string seg)
        {
            if (!_children.TryGetValue(seg, out var c)) _children[seg] = c = new Builder(seg, path.Length == 0 ? seg : path + "." + seg);
            return c;
        }

        public AspectNode Freeze() => new(name, path, _children.Values.Select(c => c.Freeze()).ToValueList(), Devices.ToValueList());
    }
}
