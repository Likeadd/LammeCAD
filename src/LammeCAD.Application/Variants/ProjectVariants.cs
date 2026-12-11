using System.Runtime.CompilerServices;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Variants;

/// <summary>Variante d'un projet : identifiant stable et nom unique.</summary>
public sealed record ProjectVariant(string Id, string Name);

/// <summary>
/// Variantes lues dans <see cref="ProjectInfo.Settings"/> (format de fichier inchangé). Un élément sans entrée est présent dans toutes les
/// variantes ; un élément d'un folio absent d'une variante en est absent aussi. Entrée non fiable : lignes invalides ignorées.
/// </summary>
public sealed class VariantTable
{
    public const string ListKey = "variants.list", ActiveKey = "variants.active", MembersKey = "variants.members", ArticlesKey = "variants.articles";
    public const int MaxVariants = 32, MaxNameLength = 80;

    public IReadOnlyList<ProjectVariant> Variants { get; private init; } = Array.Empty<ProjectVariant>();
    public ProjectVariant? Active { get; private init; }
    public IReadOnlyDictionary<EntityId, IReadOnlySet<string>> Members { get; private init; } = new Dictionary<EntityId, IReadOnlySet<string>>();
    /// <summary>Référence d'article propre à une variante, par porteur (composant ou entité).</summary>
    public IReadOnlyDictionary<(string Variant, EntityId Entity), string> Articles { get; private init; } = new Dictionary<(string, EntityId), string>();

    private static readonly VariantTable Empty = new();
    private static readonly ConditionalWeakTable<ProjectInfo, VariantTable> Cache = new();

    /// <summary>Table du projet, lue une seule fois par état des informations (entité immuable) : utilisable à chaque dessin.</summary>
    public static VariantTable Of(ProjectInfo? info) =>
        info == null || !info.Settings.TryGetValue(ListKey, out _) ? Empty : Cache.GetValue(info, Read);

    public static VariantTable Read(ProjectInfo? info)
    {
        string[] Lines(string key) => info != null && info.Settings.TryGetValue(key, out var v) ? v.Split('\n') : Array.Empty<string>();
        var variants = new List<ProjectVariant>();
        foreach (var line in Lines(ListKey))
        {
            var p = line.Split('|', 2);
            if (p.Length != 2 || p[0].Length is 0 or > 16 || p[0].Contains(',') || p[0].Contains(':') || CleanName(p[1]) is not { Length: > 0 } name) continue;
            if (variants.Count < MaxVariants && variants.All(x => x.Id != p[0])) variants.Add(new ProjectVariant(p[0], name));
        }
        var known = variants.Select(v => v.Id).ToHashSet(StringComparer.Ordinal);
        var members = new Dictionary<EntityId, IReadOnlySet<string>>();
        foreach (var line in Lines(MembersKey))
        {
            var p = line.Split(':', 2);
            if (p.Length != 2) continue;
            var set = p[0].Split(',').Where(known.Contains).ToHashSet(StringComparer.Ordinal);
            foreach (var id in p[1].Split(' ')) if (Guid.TryParseExact(id, "N", out var g)) members[new EntityId(g)] = set;
        }
        var articles = new Dictionary<(string, EntityId), string>();
        foreach (var line in Lines(ArticlesKey))
        {
            var p = line.Split('|', 3);
            if (p.Length == 3 && known.Contains(p[0]) && Guid.TryParseExact(p[1], "N", out var g) && p[2].Trim().Length > 0) articles[(p[0], new EntityId(g))] = p[2].Trim();
        }
        var active = Lines(ActiveKey).FirstOrDefault();
        return new VariantTable { Variants = variants, Members = members, Articles = articles, Active = variants.FirstOrDefault(v => v.Id == active) };
    }

    private static readonly string[] OutputLayers = { "gen.end.", "gen.terminal.", "gen.report.", "gen.plc." };

    /// <summary>Contenu écrit par les générateurs de listes : il suit la variante active, il n'est jamais réservé à une variante.</summary>
    public static bool IsGenerated(FolioEntity e) => OutputLayers.Any(p => e.Layer.StartsWith(p, StringComparison.Ordinal));

    /// <summary>Présence de l'élément dans la variante, folio compris.</summary>
    public bool Includes(string variant, Entity e) =>
        (!Members.TryGetValue(e.Id, out var own) || own.Contains(variant))
        && (e is not FolioEntity f || !Members.TryGetValue(f.FolioId, out var folio) || folio.Contains(variant));

    public static string CleanName(string? name)
    {
        var s = new string((name ?? "").Select(c => char.IsControl(c) || c == '|' ? ' ' : c).ToArray()).Trim();
        return s.Length > MaxNameLength ? s[..MaxNameLength].TrimEnd() : s;
    }
}

/// <summary>Modifie les variantes du projet ; chaque opération est une étape d'annulation.</summary>
public sealed class VariantService
{
    private readonly ProjectDocument _doc;
    public VariantService(ProjectDocument doc) => _doc = doc ?? throw new ArgumentNullException(nameof(doc));

    public VariantTable Table => VariantTable.Of(_doc.Info);

    /// <summary>Crée une variante ; <paramref name="copyOf"/> : même contenu qu'une variante existante.</summary>
    public ProjectVariant Create(string name, string? copyOf = null)
    {
        var t = Table;
        if (t.Variants.Count >= VariantTable.MaxVariants) throw new InvalidOperationException($"plus de {VariantTable.MaxVariants} variantes");
        int n = 1;
        while (t.Variants.Any(v => v.Id == "v" + n)) n++;
        var created = new ProjectVariant("v" + n, Unique(t, name, null));
        var members = t.Members.ToDictionary(m => m.Key, m => copyOf != null && m.Value.Contains(copyOf) ? m.Value.Append(created.Id).ToHashSet(StringComparer.Ordinal) : m.Value);
        var articles = t.Articles.ToDictionary(a => a.Key, a => a.Value);
        foreach (var a in t.Articles.Where(a => a.Key.Variant == copyOf)) articles[(created.Id, a.Key.Entity)] = a.Value;
        Write("Nouvelle variante", t.Variants.Append(created), t.Active?.Id, members, articles);
        return created;
    }

    public void Rename(string id, string name)
    {
        var t = Table;
        var clean = Unique(t, name, id);
        Write("Renommer la variante", t.Variants.Select(v => v.Id == id ? v with { Name = clean } : v), t.Active?.Id, t.Members, t.Articles);
    }

    /// <summary>Supprime la variante, pas les éléments : ceux qui n'étaient que dans celle-ci ne sont plus dans aucune.</summary>
    public void Delete(string id)
    {
        var t = Table;
        Write("Supprimer la variante", t.Variants.Where(v => v.Id != id), t.Active?.Id == id ? null : t.Active?.Id,
            t.Members.ToDictionary(m => m.Key, m => (IReadOnlySet<string>)m.Value.Where(v => v != id).ToHashSet(StringComparer.Ordinal)),
            t.Articles.Where(a => a.Key.Variant != id).ToDictionary(a => a.Key, a => a.Value));
    }

    /// <summary>Choisit la variante affichée et exportée ; nul = tout le projet.</summary>
    public void Activate(string? id)
    {
        var t = Table;
        if (id != null && t.Variants.All(v => v.Id != id)) throw new InvalidOperationException("variante inconnue");
        Write("Choisir la variante", t.Variants, id, t.Members, t.Articles);
    }

    /// <summary>Folios de listes générées et leur contenu : ils suivent la variante active, leur présence ne se règle pas.</summary>
    public bool CanAssign(EntityId id) => _doc.Get(id) switch
    {
        Folio f => !_doc.EntitiesOf(f.Id).Any(VariantTable.IsGenerated),
        FolioEntity e => !VariantTable.IsGenerated(e),
        Component or TerminalStrip or Terminal or Cable or PlcDevice or Enclosure or LayoutItem or Board or Circuit => true,
        _ => false,
    };

    /// <summary>Un équipement dessiné est présent par ses symboles (sinon ils resteraient sur le folio sans repère).</summary>
    public IEnumerable<EntityId> Expand(EntityId id) =>
        _doc.Get(id) is Component && _doc.SymbolsOf(id).Select(s => s.Id).ToList() is { Count: > 0 } symbols ? symbols : new[] { id };

    /// <summary>Présence d'éléments ou de folios ; <paramref name="variants"/> nul = toutes les variantes, présentes et à venir. Rend le nombre d'éléments réglés.</summary>
    public int Assign(IEnumerable<EntityId> ids, IEnumerable<string>? variants)
    {
        var t = Table;
        var wanted = ids.Where(CanAssign).SelectMany(Expand).Distinct().ToList();
        var members = t.Members.ToDictionary(m => m.Key, m => m.Value);
        var set = variants?.Where(v => t.Variants.Any(x => x.Id == v)).ToHashSet(StringComparer.Ordinal);
        foreach (var id in wanted) if (set == null) members.Remove(id); else members[id] = set;
        Write("Présence dans les variantes", t.Variants, t.Active?.Id, members, t.Articles);
        return wanted.Count;
    }

    /// <summary>Matériel propre à une variante ; vide = le même que dans le projet.</summary>
    public void SetArticle(string variant, EntityId entity, string? reference) => SetArticle(variant, new[] { entity }, reference);

    public void SetArticle(string variant, IReadOnlyList<EntityId> entities, string? reference)
    {
        var t = Table;
        if (t.Variants.All(v => v.Id != variant)) throw new InvalidOperationException("variante inconnue");
        if (entities.Any(id => _doc.Get(id) is not { } e || !ProjectArticleRefs.CanHold(e))) throw new InvalidOperationException("cet élément ne porte pas d'article");
        var articles = t.Articles.ToDictionary(a => a.Key, a => a.Value);
        foreach (var entity in entities)
            if (string.IsNullOrWhiteSpace(reference)) articles.Remove((variant, entity)); else articles[(variant, entity)] = reference.Trim();
        Write("Matériel de la variante", t.Variants, t.Active?.Id, t.Members, articles);
    }

    private static string Unique(VariantTable t, string name, string? self)
    {
        var clean = VariantTable.CleanName(name);
        if (clean.Length == 0) throw new ArgumentException("nom de variante vide");
        if (t.Variants.Any(v => v.Id != self && string.Equals(v.Name, clean, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"variante déjà présente : {clean}");
        return clean;
    }

    private void Write(string action, IEnumerable<ProjectVariant> variants, string? active, IReadOnlyDictionary<EntityId, IReadOnlySet<string>> members,
        IReadOnlyDictionary<(string Variant, EntityId Entity), string> articles)
    {
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var list = variants.ToList();
        var s = info.Settings;
        void Set(string key, IEnumerable<string> lines) { var v = string.Join("\n", lines); s = v.Length == 0 ? s.Without(key) : s.With(key, v); }
        Set(VariantTable.ListKey, list.Select(v => v.Id + "|" + v.Name));
        Set(VariantTable.ActiveKey, active == null ? [] : [active]);
        // éléments supprimés depuis : leurs entrées sont oubliées ici
        Set(VariantTable.MembersKey, list.Count == 0 ? [] : members.Where(m => _doc.Contains(m.Key)).GroupBy(m => string.Join(",", m.Value.Order(StringComparer.Ordinal)))
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + ":" + string.Join(" ", g.Select(m => m.Key.ToString()).Order(StringComparer.Ordinal))));
        Set(VariantTable.ArticlesKey, articles.Where(a => _doc.Contains(a.Key.Entity)).Select(a => $"{a.Key.Variant}|{a.Key.Entity}|{new string(a.Value.Where(c => !char.IsControl(c)).ToArray())}").Order(StringComparer.Ordinal));
        if (s.Equals(info.Settings)) return;
        using var tx = _doc.Begin(action);
        tx.Update(info with { Settings = s });
        tx.Commit();
    }
}

/// <summary>Projet réduit à une variante, comme si le reste avait été supprimé ; le document d'origine n'est jamais modifié.</summary>
public static class VariantProjection
{
    /// <summary>Variable de cartouche portant le nom de la variante.</summary>
    public const string TitleVariable = TitleBlocks.VariablePrefix + "VARIANTE";

    private sealed class Memo
    {
        public int Revision = -1;
        public ProjectDocument? View;
        public ISymbolCatalog? Catalog;
        public PotentialResult? Potentials;
    }

    private static readonly ConditionalWeakTable<ProjectDocument, Memo> Views = new();

    /// <summary>
    /// Ce que lisent les rapports, l'impression, les exports et la vérification : le document lui-même sans variante active, sinon le projet réduit
    /// à la variante active (gardé pour la révision courante ; recalculé à chaque appel pendant une transaction).
    /// </summary>
    public static ProjectDocument Current(ProjectDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (VariantTable.Of(doc.Info).Active is not { } active) return doc;
        if (doc.InTransaction) return Build(doc, active.Id);
        var memo = Views.GetOrCreateValue(doc);
        if (memo.View == null || memo.Revision != doc.Revision)
        {
            memo.View = Build(doc, active.Id); memo.Revision = doc.Revision; memo.Potentials = null;
        }
        return memo.View;
    }

    /// <summary>Potentiels de <see cref="Current"/>, variante active seulement ; nul sans variante active (le service de potentiels fait foi).</summary>
    public static PotentialResult? Potentials(ProjectDocument doc, ISymbolCatalog catalog)
    {
        var view = Current(doc);
        if (ReferenceEquals(view, doc)) return null;
        var memo = Views.GetOrCreateValue(doc);
        if (!ReferenceEquals(memo.View, view)) return new PotentialEngine(catalog).Compute(view.Entities.OfType<FolioEntity>());
        if (memo.Potentials == null || !ReferenceEquals(memo.Catalog, catalog))
        {
            memo.Potentials = new PotentialEngine(catalog).Compute(view.Entities.OfType<FolioEntity>()); memo.Catalog = catalog;
        }
        return memo.Potentials;
    }

    /// <summary>Entités de la variante plus les folios qui en sont absents (sans leur contenu) : un générateur de folios n'y reprend jamais un numéro.</summary>
    public static List<Entity> PlanningEntities(ProjectDocument doc)
    {
        var view = Current(doc);
        var list = view.Entities.ToList();
        if (!ReferenceEquals(view, doc)) list.AddRange(doc.Folios.Where(f => !view.Contains(f.Id)));
        return list;
    }

    public static ProjectDocument Build(ProjectDocument doc, string variant)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var table = VariantTable.Of(doc.Info);
        var chosen = table.Variants.FirstOrDefault(v => v.Id == variant) ?? throw new InvalidOperationException("variante inconnue");
        var view = new ProjectDocument();
        foreach (var e in doc.Entities) view.SetRaw(e.Id, e);   // contenu déjà validé
        using (var tx = view.Begin("Variante"))
        {
            void Drop(IEnumerable<Entity> entities) { foreach (var e in entities.OrderBy(e => e is Folio).ToList()) if (view.Contains(e.Id)) tx.RemoveCascade(e.Id); }
            var generated = doc.Entities.OfType<FolioEntity>().Where(VariantTable.IsGenerated).Select(e => e.FolioId).ToHashSet();
            Drop(doc.Entities.Where(e => !table.Includes(variant, e) && !(e is Folio f ? generated.Contains(f.Id) : e is FolioEntity fe && generated.Contains(fe.FolioId))));
            // un équipement dont tous les symboles ont disparu n'existe pas dans la variante, ni sa place dans l'armoire, ni son départ
            Drop(doc.All<Component>().Where(c => doc.SymbolsOf(c.Id).Any() && !view.SymbolsOf(c.Id).Any()));
            bool Gone(EntityId? id) => id is { } x && doc.Contains(x) && !view.Contains(x);
            Drop(doc.All<Terminal>().Where(t => t.Levels.Any(l => l.Symbol != null) && t.Levels.All(l => l.Symbol == null || Gone(l.Symbol.Symbol))));
            Drop(doc.All<LayoutItem>().Where(i => Gone(i.Target)));
            Drop(doc.All<Circuit>().Where(c => Gone(c.LoadRef)));
            Drop(doc.All<Cable>().Where(c => doc.All<CableCore>().Where(k => k.CableId == c.Id && k.Wire != null).ToList() is { Count: > 0 } cores && cores.All(k => Gone(k.Wire))));
            foreach (var a in table.Articles.Where(a => a.Key.Variant == variant))
                if (view.Get(a.Key.Entity) is { } e && ProjectArticleRefs.Write(e, a.Value) is { } changed) tx.Update(changed);
            var info = view.Info!;
            var s = info.Settings.Without(VariantTable.ListKey).Without(VariantTable.ActiveKey).Without(VariantTable.MembersKey).Without(VariantTable.ArticlesKey);
            tx.Update(info with { Settings = s.With(TitleVariable, chosen.Name) });
            tx.Commit();
        }
        view.ClearHistory();
        view.MarkSaved();
        return view;
    }
}
