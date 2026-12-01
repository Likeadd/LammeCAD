using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Navigation;

public enum BulkEditRejection
{
    /// <summary>Entité absente de l'instantané.</summary>
    Missing,
    /// <summary>Le champ n'existe pas pour ce type d'entité.</summary>
    NotEditable,
    /// <summary>Repère verrouillé (<c>tagLocked</c>).</summary>
    Locked,
    /// <summary>Valeur refusée (longueur, caractère de contrôle, référence d'article mal formée).</summary>
    InvalidValue,
    /// <summary>Même repère non blanc demandé pour plusieurs objets.</summary>
    AmbiguousTag,
}

/// <summary>Changement d'un champ ; <see cref="Old"/> = état attendu (contrôlé à l'application).</summary>
public sealed record BulkEditChange(EntityId Entity, string Field, string Old, string New);

/// <summary>Ligne refusée (<see cref="Entity"/> : Id de la ligne demandée, jamais celui d'une cible redirigée).</summary>
public sealed record BulkEditRejected(EntityId Entity, BulkEditRejection Reason, string Detail);
/// <summary>Avertissement attribué à la ligne demandée (<c>Row</c>).</summary>
public sealed record BulkEditRowWarning(EntityId Row, string Text);

/// <summary>
/// Plan d'édition en masse (aucune écriture) : <see cref="Changes"/> triés par Id, <see cref="Rejected"/> (par Id),
/// <see cref="Warnings"/> (repère déjà utilisé, article inconnu…) n'empêchant pas l'application. L'Application l'applique dans une
/// transaction. Chaque changement porte l'état attendu : plan confronté à un état plus récent = périmé (<see cref="Stale"/>),
/// refusé par <see cref="Apply"/>/<see cref="ApplyTo"/> (<see cref="InvalidOperationException"/>).
/// </summary>
public sealed record BulkEditPlan(string Field, ValueList<BulkEditChange> Changes, ValueList<BulkEditRejected> Rejected, ValueList<string> Warnings)
{
    /// <summary>Avertissements par ligne demandée (<see cref="BulkEdit.PlanCells"/> ; vide pour <see cref="BulkEdit.Plan"/> sans avertissement).</summary>
    public ValueList<BulkEditRowWarning> RowWarnings { get; init; }

    public bool IsEmpty => Changes.Count == 0;

    /// <summary>Changements dont l'entité a disparu ou dont la valeur courante diffère de <see cref="BulkEditChange.Old"/>.</summary>
    public IReadOnlyList<BulkEditChange> Stale(IEnumerable<Entity> entities)
    {
        var all = Snapshot.Index(entities);
        return Changes.Where(c => !(all.GetValueOrDefault(c.Entity) is { } e && IsCurrent(e, c))).ToList().AsReadOnly();
    }

    public bool IsStale(IEnumerable<Entity> entities) => Stale(entities).Count > 0;

    private static bool IsCurrent(Entity e, BulkEditChange c) => string.Equals(BulkEdit.Read(e, c.Field), c.Old, StringComparison.Ordinal);

    /// <summary>Entité modifiée ; champ absent du type → <see cref="ArgumentException"/> ; valeur courante ≠ <c>Old</c> → <see cref="InvalidOperationException"/>.</summary>
    public static Entity Apply(Entity e, BulkEditChange c)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(c);
        if (BulkEdit.Read(e, c.Field) is not { } current) throw new ArgumentException($"champ {c.Field} non éditable sur {e.GetType().Name}");
        if (!string.Equals(current, c.Old, StringComparison.Ordinal)) throw new InvalidOperationException($"plan périmé : {e.Id}.{c.Field} vaut « {current} », attendu « {c.Old} »");
        return BulkEdit.Write(e, c.Field, c.New)!;
    }

    /// <summary>Document après application ; plan périmé → <see cref="InvalidOperationException"/>, rien n'est appliqué.</summary>
    public IReadOnlyList<Entity> ApplyTo(IEnumerable<Entity> entities)
    {
        var list = entities.ToList();
        if (Stale(list) is { Count: > 0 } stale) throw new InvalidOperationException($"plan périmé : {stale.Count} changement(s) ne correspondent plus au document");
        var byId = Changes.ToDictionary(c => c.Entity);
        return list.Select(e => byId.TryGetValue(e.Id, out var c) ? Apply(e, c) : e).ToList().AsReadOnly();
    }
}

/// <summary>Édition en masse depuis l'explorateur de données (F-20). Fonction pure.</summary>
public static class BulkEdit
{
    public const string Tag = "tag", Description = "description", Article = "article", Signal = "signal", Comment = "comment",
        Location = "location", AttributePrefix = "attr.";

    /// <summary>Champs de « Rechercher et remplacer » (spec P12 § 5.3), hors <see cref="Fields"/> : jamais proposés à l'édition en masse.</summary>
    public const string TextContent = "text", WireNumber = "wire.number", FolioTitle = "folio.title";
    public const int MaxValue = 1000;

    /// <summary>Champs éditables (plus <c>attr.&lt;nom&gt;</c>, nom non blanc de 1 à 64 caractères sans contrôle, hors <see cref="ReservedAttributes"/>).</summary>
    public static IReadOnlyList<string> Fields { get; } = new[] { Tag, Description, Article, Signal, Comment, Location };

    /// <summary>
    /// Attributs non éditables par <c>attr.*</c> (casse ignorée) : le verrou de repère (<c>tagLocked</c>, jamais effaçable en masse)
    /// et la référence d'article (champ <see cref="Article"/>, qui sait où elle est portée).
    /// </summary>
    public static IReadOnlyList<string> ReservedAttributes { get; } = new[] { TagEngine.LockedAttribute, ProjectArticleRefs.Attribute };

    /// <summary>
    /// Planifie <paramref name="field"/> = <paramref name="value"/> (rognée) pour les lignes <paramref name="rows"/> (entités principales).
    /// Chaque ligne est résolue en <b>objet</b> : symbole d'un équipement à composant → le composant (repère, article, description,
    /// localisation, que les rapports lisent d'abord sur le composant) ; symbole d'un équipement sans composant regroupé par repère,
    /// champ repère → <b>tous</b> les membres (un changement par membre, un seul objet pour l'ambiguïté). Repère : verrou de
    /// l'équipement (<c>Device.Locked</c> : composant ou l'un des symboles) → <see cref="BulkEditRejection.Locked"/> ; même repère non
    /// blanc pour ≥ 2 objets → tous <see cref="BulkEditRejection.AmbiguousTag"/> ; repère déjà porté par un autre équipement (ou une
    /// autre entité de même type) → avertissement. Contenu de folio généré → <see cref="BulkEditRejection.NotEditable"/>.
    /// Valeur blanche : attribut/référence retiré. Champ inconnu ou réservé → <see cref="ArgumentException"/>.
    /// </summary>
    /// <param name="entities">Tout le document.</param>
    /// <param name="rows">Entités principales des lignes sélectionnées (dédupliquées).</param>
    /// <param name="field">Champ (<see cref="IsField"/>).</param>
    /// <param name="value">Valeur (rognée ; &gt; <see cref="MaxValue"/> caractères, contrôle ou référence mal formée : tout refusé).</param>
    /// <param name="articles">Catalogue pour les avertissements d'article (facultatif).</param>
    /// <param name="symbols">Catalogue de symboles (rôles des équipements) ; nul : tout symbole est traité comme un équipement.</param>
    public static BulkEditPlan Plan(IEnumerable<Entity> entities, IEnumerable<EntityId> rows, string field, string value, IArticleCatalog? articles = null,
        ISymbolCatalog? symbols = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(value);
        if (!IsField(field)) throw new ArgumentException($"champ non éditable : {field}", nameof(field));
        var ids = rows.Distinct().ToList();
        return PlanCells(entities, ids.Select(i => (i, field, value)), articles, symbols) with { Field = field };
    }

    /// <summary>
    /// Planifie plusieurs cellules <c>(ligne, champ, valeur)</c> d'un coup (import de listes, ADR-0012 § 5) avec les <b>mêmes règles</b> que
    /// <see cref="Plan"/> (qui en est un cas particulier : un champ, une valeur) : les cellules sont regroupées par (champ, valeur rognée) et chaque
    /// groupe est planifié comme une édition en masse. Deux valeurs différentes demandées pour le même champ du même objet : les lignes concernées
    /// sont refusées (<see cref="BulkEditRejection.AmbiguousTag"/>). <see cref="BulkEditPlan.Field"/> vaut « » ; <see cref="BulkEditPlan.RowWarnings"/>
    /// attribue chaque avertissement aux lignes demandées.
    /// </summary>
    public static BulkEditPlan PlanCells(IEnumerable<Entity> entities, IEnumerable<(EntityId Row, string Field, string Value)> cells, IArticleCatalog? articles = null,
        ISymbolCatalog? symbols = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(cells);
        var list = cells.ToList();
        foreach (var c in list)
        {
            ArgumentNullException.ThrowIfNull(c.Field);
            ArgumentNullException.ThrowIfNull(c.Value);
            if (!IsField(c.Field)) throw new ArgumentException($"champ non éditable : {c.Field}", nameof(cells));
        }
        var ctx = new Context(Snapshot.Index(entities), symbols);
        var rejected = new List<BulkEditRejected>();
        var warnings = new SortedSet<string>(StringComparer.Ordinal);
        var rowWarnings = new List<BulkEditRowWarning>();
        var planned = new List<(BulkEditChange Change, List<EntityId> Rows)>();
        foreach (var g in list.GroupBy(c => (c.Field, Value: c.Value.Trim()))
                     .OrderBy(g => g.Key.Field, StringComparer.Ordinal).ThenBy(g => g.Key.Value, StringComparer.Ordinal))
            PlanGroup(ctx, g.Key.Field, g.Key.Value, g.Select(c => c.Row).Distinct().OrderBy(i => i.Value).ToList(), articles, planned, rejected, warnings, rowWarnings);

        // deux valeurs différentes pour le même (objet, champ) : refus de toutes les lignes concernées
        var conflicts = planned.GroupBy(p => (p.Change.Entity, p.Change.Field)).Where(g => g.Select(p => p.Change.New).Distinct(StringComparer.Ordinal).Count() > 1).ToList();
        if (conflicts.Count > 0)
        {
            var bad = conflicts.SelectMany(g => g).ToList();
            foreach (var r in bad.SelectMany(p => p.Rows).Distinct())
                rejected.Add(new BulkEditRejected(r, BulkEditRejection.AmbiguousTag, "deux valeurs demandées pour le même objet"));
            planned.RemoveAll(p => bad.Contains(p));
        }
        var changes = planned.Select(p => p.Change).DistinctBy(c => (c.Entity, c.Field)).OrderBy(c => c.Entity.Value).ThenBy(c => c.Field, StringComparer.Ordinal).ToValueList();
        return new BulkEditPlan("", changes, rejected.OrderBy(r => r.Entity.Value).ThenBy(r => r.Reason).ThenBy(r => r.Detail, StringComparer.Ordinal).ToValueList(), warnings.ToValueList())
        {
            RowWarnings = rowWarnings.Distinct().OrderBy(w => w.Row.Value).ThenBy(w => w.Text, StringComparer.Ordinal).ToValueList(),
        };
    }

    /// <summary>Instantané indexé et équipements (construits une seule fois, au premier besoin).</summary>
    private sealed class Context
    {
        private readonly ISymbolCatalog? _symbols;
        private DeviceModel? _model;
        private Dictionary<EntityId, Device>? _deviceOfComponent;
        private Dictionary<string, List<EntityId>>? _devicesByTag, _unusedByTag;
        private Dictionary<(Type, string), List<EntityId>>? _otherByTag;

        public Context(Dictionary<EntityId, Entity> all, ISymbolCatalog? symbols) { All = all; _symbols = symbols; }

        public Dictionary<EntityId, Entity> All { get; }

        public DeviceModel Model => _model ??= DeviceModel.Build(All.Values.Where(e => !GeneratedContent.IsGenerated(e)), _symbols ?? new InMemorySymbolCatalog());
        public Dictionary<EntityId, Device> DeviceOfComponent => _deviceOfComponent ??= Model.Devices.Where(d => d.Component != null).ToDictionary(d => d.Component!.Id);

        public bool DeviceTagUsed(string tag, EntityId key)
        {
            _devicesByTag ??= Model.Devices.GroupBy(d => d.Tag, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Select(d => d.Id).ToList(), StringComparer.Ordinal);
            _unusedByTag ??= Model.UnusedComponents.GroupBy(c => c.Tag.Trim(), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Select(c => c.Id).ToList(), StringComparer.Ordinal);
            return (_devicesByTag.TryGetValue(tag, out var a) && a.Any(i => i != key)) || (_unusedByTag.TryGetValue(tag, out var b) && b.Any(i => i != key));
        }

        public bool OtherTagUsed(Entity t, string tag)
        {
            _otherByTag ??= All.Values.Select(e => (E: e, Tag: Read(e, Tag))).Where(x => x.Tag != null)
                .GroupBy(x => (x.E.GetType(), x.Tag!.Trim())).ToDictionary(g => g.Key, g => g.Select(x => x.E.Id).ToList());
            return _otherByTag.TryGetValue((t.GetType(), tag), out var l) && l.Any(i => i != t.Id);
        }
    }

    private static void PlanGroup(Context ctx, string field, string v, List<EntityId> ids, IArticleCatalog? articles, List<(BulkEditChange, List<EntityId>)> planned,
        List<BulkEditRejected> rejected, SortedSet<string> warnings, List<BulkEditRowWarning> rowWarnings)
    {
        var all = ctx.All;
        string? invalid = v.Length > MaxValue ? $"valeur > {MaxValue} caractères" : CatalogText.HasControl(v) ? "caractère de contrôle" : null;
        if (invalid == null && field == Article && ArticleRefText.Parse(v).Errors is { Count: > 0 } errs) invalid = string.Join(" ; ", errs);
        if (invalid != null)
        {
            rejected.AddRange(ids.Select(i => new BulkEditRejected(i, BulkEditRejection.InvalidValue, invalid)));
            return;
        }

        bool toComponent = field is Tag or Article or Description or Location;

        // objet → (entités écrites, lignes demandées)
        var objects = new Dictionary<EntityId, (List<Entity> Targets, List<EntityId> Rows, Device? Device)>();
        foreach (var id in ids)
        {
            if (all.GetValueOrDefault(id) is not { } e) { rejected.Add(new(id, BulkEditRejection.Missing, id.ToString())); continue; }
            if (GeneratedContent.IsGenerated(e)) { rejected.Add(new(id, BulkEditRejection.NotEditable, "contenu de folio généré")); continue; }
            var dev = e switch { SymbolInstance s => ctx.Model.DeviceOf(s.Id), Component c => ctx.DeviceOfComponent.GetValueOrDefault(c.Id), _ => null };
            List<Entity> targets;
            EntityId key;
            if (toComponent && e is SymbolInstance && (dev?.Component ?? (e is SymbolInstance { ComponentId: { } cid } ? all.GetValueOrDefault(cid) as Component : null)) is { } comp)
                (targets, key) = (new List<Entity> { comp }, comp.Id);
            else if (field == Tag && e is SymbolInstance && dev is { Component: null, Tag.Length: > 0 })
                (targets, key) = (dev.Members.Select(m => (Entity)m.Symbol).ToList(), dev.Id);
            else (targets, key) = (new List<Entity> { e }, e.Id);

            if (Read(targets[0], field) == null) { rejected.Add(new(id, BulkEditRejection.NotEditable, $"{targets[0].GetType().Name}.{field}")); continue; }
            if (field == Tag && (dev?.Locked ?? targets.Any(Locked))) { rejected.Add(new(id, BulkEditRejection.Locked, Read(targets[0], field)!)); continue; }
            if (objects.TryGetValue(key, out var o)) o.Rows.Add(id);
            else objects[key] = (targets, new List<EntityId> { id }, dev);
        }
        if (field == Tag && v.Length > 0 && objects.Count > 1)
        {
            rejected.AddRange(objects.Values.SelectMany(o => o.Rows).Select(id => new BulkEditRejected(id, BulkEditRejection.AmbiguousTag, v)));
            objects.Clear();
        }
        if (field == Tag && v.Length > 0 && objects.Count == 1)
        {
            var (key, (targets, rows, _)) = objects.Single();
            var t = targets[0];
            bool used = t is Component or SymbolInstance ? ctx.DeviceTagUsed(v, key) : ctx.OtherTagUsed(t, v);
            if (used)
            {
                warnings.Add($"repère déjà utilisé : {v}");
                rowWarnings.AddRange(rows.Select(r => new BulkEditRowWarning(r, $"repère déjà utilisé : {v}")));
            }
        }
        if (field == Article && articles != null)
            foreach (var x in ArticleRefText.Parse(v).Entries)
            {
                string? w = articles.Find(x.Reference) is not { } a ? $"article inconnu du catalogue : {x.Reference}" : a.Obsolete ? $"article obsolète : {a.Reference}" : null;
                if (w == null) continue;
                warnings.Add(w);
                rowWarnings.AddRange(objects.Values.SelectMany(o => o.Rows).Select(r => new BulkEditRowWarning(r, w)));
            }

        foreach (var o in objects.Values)
            foreach (var e in o.Targets)
            {
                var change = new BulkEditChange(e.Id, field, Read(e, field)!, v);
                if (!string.Equals(change.Old, change.New, StringComparison.Ordinal)) planned.Add((change, o.Rows));
            }
    }

    public static bool IsField(string field) =>
        Fields.Contains(field, StringComparer.Ordinal)
        || (ReportFields.IsAttributeField(field) && !ReservedAttributes.Contains(field[AttributePrefix.Length..].Trim(), StringComparer.OrdinalIgnoreCase));

    private static bool Locked(Entity e)
    {
        var a = e switch { Component c => c.Attributes, SymbolInstance s => s.Attributes, _ => ValueMap.Empty };
        return a.TryGetValue(TagEngine.LockedAttribute, out var v) && (string.Equals(v.Trim(), "true", StringComparison.OrdinalIgnoreCase) || v.Trim() == "1");
    }

    private static ValueMap? Attrs(Entity e) => e switch
    {
        Component c => c.Attributes, SymbolInstance s => s.Attributes, TerminalStrip s => s.Attributes, Terminal t => t.Attributes,
        Cable c => c.Attributes, PlcDevice p => p.Attributes, _ => null,
    };

    private static string AttrOf(ValueMap a, string key) => a.TryGetValue(key, out var v) ? v : "";

    /// <summary>Valeur courante du champ (« » si absente), nul si le champ n'existe pas pour ce type.</summary>
    public static string? Read(Entity e, string field)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (field.StartsWith(AttributePrefix, StringComparison.Ordinal)) return Attrs(e) is { } a ? AttrOf(a, field[AttributePrefix.Length..]) : null;
        return (field, e) switch
        {
            (Tag, Component c) => c.Tag,
            (Tag, SymbolInstance s) => s.Tag,
            (Tag, TerminalStrip s) => s.Tag,
            (Tag, Cable c) => c.Tag,
            (Tag, PlcDevice p) => p.Tag,
            (Tag, IoModule m) => m.Tag,
            (Description, Component c) => AttrOf(c.Attributes, Description),
            (Description, SymbolInstance s) => AttrOf(s.Attributes, Description),
            (Description, Cable c) => AttrOf(c.Attributes, Description),
            (Description, PlcDevice p) => AttrOf(p.Attributes, Description),
            (Description, TerminalStrip s) => s.Description,
            (Description, IoModule m) => m.Designation,
            (Article, _) when ProjectArticleRefs.CanHold(e) => ProjectArticleRefs.Read(e) ?? "",
            (Signal, IoPoint p) => p.Signal,
            (Comment, IoPoint p) => p.Comment,
            (Location, TerminalStrip s) => s.Location,
            (Location, Component c) => AttrOf(c.Attributes, TagEngine.LocationAttribute),
            (Location, SymbolInstance s) => AttrOf(s.Attributes, TagEngine.LocationAttribute),
            (TextContent, TextItem t) => t.Text,
            (WireNumber, Wire w) => w.Number ?? "",
            (FolioTitle, Folio f) => f.Title,
            _ => null,
        };
    }

    /// <summary>Entité modifiée, nul si le champ n'existe pas pour ce type. Attribut à valeur blanche : retiré.</summary>
    internal static Entity? Write(Entity e, string field, string v)
    {
        ValueMap Set(ValueMap a, string key) => v.Length == 0 ? a.Without(key) : a.With(key, v);
        if (field.StartsWith(AttributePrefix, StringComparison.Ordinal))
        {
            var key = field[AttributePrefix.Length..];
            return e switch
            {
                Component c => c with { Attributes = Set(c.Attributes, key) },
                SymbolInstance s => s with { Attributes = Set(s.Attributes, key) },
                TerminalStrip s => s with { Attributes = Set(s.Attributes, key) },
                Terminal t => t with { Attributes = Set(t.Attributes, key) },
                Cable c => c with { Attributes = Set(c.Attributes, key) },
                PlcDevice p => p with { Attributes = Set(p.Attributes, key) },
                _ => null,
            };
        }
        return (field, e) switch
        {
            (Tag, Component c) => c with { Tag = v },
            (Tag, SymbolInstance s) => s with { Tag = v },
            (Tag, TerminalStrip s) => s with { Tag = v },
            (Tag, Cable c) => c with { Tag = v },
            (Tag, PlcDevice p) => p with { Tag = v },
            (Tag, IoModule m) => m with { Tag = v },
            (Description, Component c) => c with { Attributes = Set(c.Attributes, Description) },
            (Description, SymbolInstance s) => s with { Attributes = Set(s.Attributes, Description) },
            (Description, Cable c) => c with { Attributes = Set(c.Attributes, Description) },
            (Description, PlcDevice p) => p with { Attributes = Set(p.Attributes, Description) },
            (Description, TerminalStrip s) => s with { Description = v },
            (Description, IoModule m) => m with { Designation = v },
            (Article, _) => ProjectArticleRefs.Write(e, v),
            (Signal, IoPoint p) => p with { Signal = v },
            (Comment, IoPoint p) => p with { Comment = v },
            (Location, TerminalStrip s) => s with { Location = v },
            (Location, Component c) => c with { Attributes = Set(c.Attributes, TagEngine.LocationAttribute) },
            (Location, SymbolInstance s) => s with { Attributes = Set(s.Attributes, TagEngine.LocationAttribute) },
            (TextContent, TextItem t) => t with { Text = v },
            (WireNumber, Wire w) => w with { Number = v.Length == 0 ? null : v },
            (FolioTitle, Folio f) => f with { Title = v },
            _ => null,
        };
    }
}
