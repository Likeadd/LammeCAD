namespace LammeCAD.Domain.Geometry;

/// <summary>
/// Quadtree « lâche » indexant des rectangles par clé. Insertion / retrait / déplacement en O(profondeur),
/// requêtes par zone ou par point. Un élément reste dans le plus petit nœud qui le contient entièrement.
/// </summary>
public sealed class QuadTree<TKey> where TKey : notnull
{
    private sealed class Node
    {
        public readonly Rect2 Bounds;
        public readonly int Depth;
        public readonly Node? Parent;
        public readonly List<(TKey Key, Rect2 Rect)> Items = new();
        public Node?[]? Children;
        public Node(Rect2 b, int depth, Node? parent) { Bounds = b; Depth = depth; Parent = parent; }
    }

    private readonly int _maxDepth;
    private readonly int _capacity;
    private readonly Node _root;
    private readonly Dictionary<TKey, (Node Node, Rect2 Rect)> _where = new();

    public QuadTree(Rect2 bounds, int maxDepth = 8, int capacity = 8)
    {
        if (bounds.IsEmpty) throw new ArgumentException("bornes vides", nameof(bounds));
        _maxDepth = maxDepth;
        _capacity = capacity;
        _root = new Node(bounds, 0, null);
    }

    public int Count => _where.Count;
    public bool Contains(TKey key) => _where.ContainsKey(key);

    public void Clear()
    {
        _root.Items.Clear();
        _root.Children = null;
        _where.Clear();
    }

    public void Insert(TKey key, Rect2 rect)
    {
        if (_where.ContainsKey(key)) Remove(key);
        var node = Descend(_root, rect);
        node.Items.Add((key, rect));
        _where[key] = (node, rect);
        if (node.Items.Count > _capacity && node.Depth < _maxDepth) Split(node);
    }

    public bool Remove(TKey key)
    {
        if (!_where.Remove(key, out var loc)) return false;
        loc.Node.Items.RemoveAll(i => EqualityComparer<TKey>.Default.Equals(i.Key, key));
        return true;
    }

    public void Update(TKey key, Rect2 rect) => Insert(key, rect);

    public Rect2? RectOf(TKey key) => _where.TryGetValue(key, out var l) ? l.Rect : null;

    /// <summary>Éléments dont le rectangle rencontre <paramref name="area"/>.</summary>
    public IEnumerable<TKey> Query(Rect2 area)
    {
        var result = new List<TKey>();
        if (!area.IsEmpty) Collect(_root, area, result);
        return result;
    }

    /// <summary>
    /// Éléments dont le rectangle rencontre au moins une des zones, chacun une fois, dans l'ordre de parcours de <see cref="Query(Rect2)"/> :
    /// pour deux éléments renvoyés par les deux requêtes, l'ordre relatif est le même (tri stable des appelants par ZOrder puis rang).
    /// </summary>
    public IEnumerable<TKey> Query(IReadOnlyList<Rect2> areas)
    {
        var result = new List<TKey>();
        if (areas.Any(a => !a.IsEmpty)) CollectAny(_root, areas, result);
        return result;
    }

    private static bool AnyIntersects(Rect2 r, IReadOnlyList<Rect2> areas)
    {
        for (int k = 0; k < areas.Count; k++) if (r.Intersects(areas[k])) return true;
        return false;
    }

    private void CollectAny(Node n, IReadOnlyList<Rect2> areas, List<TKey> result)
    {
        foreach (var (key, rect) in n.Items)
            if (AnyIntersects(rect, areas)) result.Add(key);
        if (n.Children == null) return;
        foreach (var c in n.Children)
            if (c != null && AnyIntersects(c.Bounds, areas)) CollectAny(c, areas, result);
    }

    public IEnumerable<TKey> Query(Point2 p, double tolerance) =>
        Query(new Rect2(p.X - tolerance, p.Y - tolerance, 2 * tolerance, 2 * tolerance));

    private void Collect(Node n, Rect2 area, List<TKey> result)
    {
        foreach (var (key, rect) in n.Items)
            if (rect.Intersects(area)) result.Add(key);
        if (n.Children == null) return;
        foreach (var c in n.Children)
            if (c != null && c.Bounds.Intersects(area)) Collect(c, area, result);
    }

    private Node Descend(Node n, Rect2 rect)
    {
        while (n.Depth < _maxDepth)
        {
            var child = ChildFor(n, rect, create: n.Children != null);
            if (child == null) break;
            n = child;
        }
        return n;
    }

    private Node? ChildFor(Node n, Rect2 rect, bool create)
    {
        if (rect.IsEmpty) return null;
        double mx = n.Bounds.X + (n.Bounds.Width / 2), my = n.Bounds.Y + (n.Bounds.Height / 2);
        int qx, qy;
        if (rect.Right <= mx) qx = 0; else if (rect.X >= mx) qx = 1; else return null;
        if (rect.Bottom <= my) qy = 0; else if (rect.Y >= my) qy = 1; else return null;
        if (!n.Bounds.Contains(rect)) return null;
        if (n.Children == null)
        {
            if (!create) return null;
            n.Children = new Node?[4];
        }
        int idx = (qy * 2) + qx;
        return n.Children[idx] ??= new Node(
            new Rect2(n.Bounds.X + (qx * n.Bounds.Width / 2), n.Bounds.Y + (qy * n.Bounds.Height / 2), n.Bounds.Width / 2, n.Bounds.Height / 2),
            n.Depth + 1, n);
    }

    private void Split(Node n)
    {
        n.Children ??= new Node?[4];
        var keep = new List<(TKey Key, Rect2 Rect)>();
        foreach (var it in n.Items)
        {
            var c = ChildFor(n, it.Rect, create: true);
            if (c == null) { keep.Add(it); continue; }
            c.Items.Add(it);
            _where[it.Key] = (c, it.Rect);
        }
        n.Items.Clear();
        n.Items.AddRange(keep);
    }
}
