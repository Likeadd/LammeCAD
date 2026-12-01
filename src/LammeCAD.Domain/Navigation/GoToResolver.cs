using System.Globalization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Navigation;

/// <summary>Nature de la cible (ordre = priorité d'affichage des résultats).</summary>
public enum NavigationKind { Folio, Device, Terminal, TerminalStrip, Wire, Cable, IoPoint, OffPage, Signal }

/// <summary>Cible : folio à ouvrir, entité à sélectionner (nulle : folio entier), zone à cadrer (nulle : folio entier).</summary>
public sealed record NavigationTarget(EntityId FolioId, EntityId? Entity, Rect2? Bounds, NavigationKind Kind, string Label);

/// <summary>
/// « Aller à » (F-20) : index construit une fois par instantané, résolution en O(1) par clé pliée (casse et accents ignorés).
/// Seules les cibles dessinées sur un folio existant sont rendues ; le contenu généré (<see cref="GeneratedContent"/>) n'est pas
/// indexé (les folios générés restent atteignables par leur numéro). Immuable : lecture concurrente sûre. <see cref="Version"/> :
/// jeton fourni par l'appelant (p. ex. numéro de ChangeSet) pour vérifier que l'index correspond au document courant.
/// </summary>
public sealed class GoToResolver
{
    public const int MaxResults = 50, MaxInput = 200;

    private readonly Dictionary<EntityId, Folio> _folios;
    private readonly Dictionary<string, List<NavigationTarget>> _index = new(StringComparer.Ordinal);
    private readonly List<string> _keys;
    private readonly Dictionary<EntityId, string> _labels = new();

    /// <summary>Jeton de version de l'instantané indexé (fourni à la construction, non interprété).</summary>
    public long Version { get; }

    public GoToResolver(IEnumerable<Entity> entities, ISymbolCatalog symbols, PotentialResult? potentials = null, long version = 0)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        Version = version;
        var all = Snapshot.Index(entities).Values.Where(e => !GeneratedContent.IsGenerated(e)).ToDictionary(e => e.Id);
        _folios = all.Values.OfType<Folio>().ToDictionary(f => f.Id);

        void Add(string? key, NavigationKind kind, Entity? e, string label)
        {
            if (string.IsNullOrWhiteSpace(key) || e is not FolioEntity fe || !_folios.ContainsKey(fe.FolioId)) return;
            var k = CatalogText.Fold(key);
            if (!_index.TryGetValue(k, out var l)) _index[k] = l = new List<NavigationTarget>();
            l.Add(new NavigationTarget(fe.FolioId, fe.Id, EntityGeometry.Bounds(fe, symbols), kind, label));
        }
        SymbolInstance? Sym(SymbolLink? link) => link == null ? null : all.GetValueOrDefault(link.Symbol) as SymbolInstance;

        var numbering = Dossier.FolioNumbering.Of(all.Values.OfType<ProjectInfo>().MinBy(p => p.Id.Value));
        foreach (var f in _folios.Values)
        {
            // numéro affiché (préfixe, indice, libre) et numéro d'ordre : les deux saisies mènent au folio
            var shown = numbering.Label(f);
            _labels[f.Id] = shown;
            var order = f.Number.ToString(CultureInfo.InvariantCulture);
            foreach (var key in new[] { shown, order }.Distinct())
            {
                var k = CatalogText.Fold(key);
                if (!_index.TryGetValue(k, out var l)) _index[k] = l = new List<NavigationTarget>();
                l.Add(new NavigationTarget(f.Id, null, null, NavigationKind.Folio, $"Folio {shown} {f.Title}".TrimEnd()));
            }
        }
        // ancre de l'équipement ; si son folio est absent, premier membre dessiné sur un folio existant
        foreach (var d in DeviceModel.Build(all.Values, symbols).Devices.Where(d => d.Tag.Length > 0))
            Add(d.Tag, NavigationKind.Device, _folios.ContainsKey(d.Anchor.Symbol.FolioId) ? d.Anchor.Symbol
                : d.Members.Select(m => m.Symbol).FirstOrDefault(s => _folios.ContainsKey(s.FolioId)), d.Tag);
        foreach (var (strip, terms) in TerminalNumbering.Strips(all))
        {
            SymbolInstance? first = null;
            foreach (var t in terms)
                for (int i = 0; i < t.Levels.Count; i++)
                    if (Sym(t.Levels[i]?.Symbol) is { } s)
                    {
                        first ??= s;
                        var des = TerminalNumbering.Designation(strip, t, i + 1);
                        Add(des, NavigationKind.Terminal, s, des);
                        if (i == 0 && t.Levels.Count > 1) Add($"{strip.Tag.Trim()}:{t.Number.Trim()}", NavigationKind.Terminal, s, des);
                    }
            Add(strip.Tag, NavigationKind.TerminalStrip, first, strip.Tag.Trim());
        }
        foreach (var w in all.Values.OfType<Wire>()) Add(w.Number, NavigationKind.Wire, w, w.Number?.Trim() ?? "");
        foreach (var g in all.Values.OfType<CableCore>().Where(k => k.Wire != null).GroupBy(k => k.CableId))
            if (all.GetValueOrDefault(g.Key) is Cable c)
                Add(c.Tag, NavigationKind.Cable, g.OrderBy(k => k.Index).ThenBy(k => k.Id.Value).Select(k => all.GetValueOrDefault(k.Wire!.Value)).FirstOrDefault(e => e is Wire), c.Tag.Trim());
        foreach (var p in all.Values.OfType<IoPoint>()) Add(p.Address, NavigationKind.IoPoint, Sym(p.Symbol), p.Address.Trim());
        foreach (var s in all.Values.OfType<SymbolInstance>())
            if (symbols.Find(s.SymbolKey)?.Role is SymbolRole.OffPageIn or SymbolRole.OffPageOut
                && s.Attributes.TryGetValue(PotentialEngine.LabelAttribute, out var label))
                Add(label, NavigationKind.OffPage, s, label.Trim());
        if (potentials != null)
            foreach (var p in potentials.Potentials)
            {
                var anchor = p.Members.Select(m => all.GetValueOrDefault(m.Entity)).FirstOrDefault(e => e is FolioEntity fe && _folios.ContainsKey(fe.FolioId));
                foreach (var n in p.Names) Add(n, NavigationKind.Signal, anchor, n);
            }

        foreach (var l in _index.Values) l.Sort(Compare);
        _keys = _index.Keys.Order(StringComparer.Ordinal).ToList();
    }

    private int Compare(NavigationTarget a, NavigationTarget b)
    {
        int c = a.Kind.CompareTo(b.Kind);
        if (c == 0) c = (_folios.GetValueOrDefault(a.FolioId)?.Number ?? 0).CompareTo(_folios.GetValueOrDefault(b.FolioId)?.Number ?? 0);
        if (c == 0) c = a.FolioId.Value.CompareTo(b.FolioId.Value);
        if (c == 0) c = (a.Bounds?.Y ?? 0).CompareTo(b.Bounds?.Y ?? 0);
        if (c == 0) c = (a.Bounds?.X ?? 0).CompareTo(b.Bounds?.X ?? 0);
        return c != 0 ? c : (a.Entity?.Value ?? Guid.Empty).CompareTo(b.Entity?.Value ?? Guid.Empty);
    }

    /// <summary>
    /// Résout un texte : « /N » ou « /N.C » (emplacement de renvoi : folio N, colonne C cadrée) ; sinon correspondance exacte pliée
    /// (n° de folio, repère, désignation de borne « X1:5 » / « X1:5.2 », bornier, n° de fil, câble, adresse d'E/S, label de renvoi,
    /// nom de signal) ; à défaut, clés commençant par le texte. Au plus <see cref="MaxResults"/> cibles, triées (nature, folio, Y, X, Id).
    /// Texte blanc ou &gt; <see cref="MaxInput"/> caractères : aucune cible.
    /// </summary>
    public IReadOnlyList<NavigationTarget> Resolve(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0 || t.Length > MaxInput) return Array.Empty<NavigationTarget>();
        if (t[0] == '/' && Location(t[1..]) is { } loc) return loc;
        var k = CatalogText.Fold(t);
        if (_index.TryGetValue(k, out var exact)) return exact.Take(MaxResults).ToList().AsReadOnly();
        int i = _keys.BinarySearch(k, StringComparer.Ordinal);
        if (i < 0) i = ~i;
        // toutes les correspondances, puis tri annoncé, puis coupe : ce sont bien les MaxResults premières de l'ordre
        var res = new List<NavigationTarget>();
        for (; i < _keys.Count && _keys[i].StartsWith(k, StringComparison.Ordinal); i++) res.AddRange(_index[_keys[i]]);
        res.Sort(Compare);
        return res.Take(MaxResults).ToList().AsReadOnly();
    }

    private IReadOnlyList<NavigationTarget>? Location(string s)
    {
        // « /N », « /N.C » (numéro d'ordre) ; « /A-03 » ou « /A-03.5 » (numéro affiché, qui peut contenir des points : dernière coupure)
        var result = new List<NavigationTarget>();
        bool numeric = false;
        var parts = s.Split('.');
        if (parts.Length <= 2 && int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            int? col = null;
            bool ok = true;
            if (parts.Length == 2)
            {
                ok = int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var c);
                col = ok ? c : null;
            }
            if (ok)
            {
                numeric = true;
                result.AddRange(_folios.Values.Where(f => f.Number == number).OrderBy(f => f.Id.Value).Select(f => Target(f, col)));
            }
        }
        var wholeKey = CatalogText.Fold(s);
        int dot = s.LastIndexOf('.');
        int? lastCol = dot > 0 && int.TryParse(s[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var lc) ? lc : null;
        var headKey = lastCol != null ? CatalogText.Fold(s[..dot]) : null;
        foreach (var f in _folios.Values.OrderBy(f => f.Id.Value))
        {
            var shown = CatalogText.Fold(_labels.GetValueOrDefault(f.Id, ""));
            if (shown.Length == 0 || result.Any(t => t.FolioId == f.Id)) continue;
            if (shown == wholeKey) result.Add(Target(f, null));
            else if (headKey != null && shown == headKey) result.Add(Target(f, lastCol));
        }
        if (result.Count == 0 && !numeric) return null;
        return result.Take(MaxResults).ToList().AsReadOnly();
    }

    private NavigationTarget Target(Folio f, int? col)
    {
        var frame = FolioFrame.Of(f);
        Rect2? r = col is { } c && c >= 1 && c <= frame.Columns ? new Rect2(frame.ColumnX(c), frame.Inner.Y, frame.ColumnWidth, frame.Inner.Height) : null;
        var shown = _labels.GetValueOrDefault(f.Id, f.Number.ToString(CultureInfo.InvariantCulture));
        return new NavigationTarget(f.Id, null, r, NavigationKind.Folio, $"/{shown}{(r != null ? "." + col!.Value.ToString(CultureInfo.InvariantCulture) : "")}");
    }
}
