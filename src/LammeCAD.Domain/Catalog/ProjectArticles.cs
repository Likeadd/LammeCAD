using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Articles;

/// <summary>Où le projet porte ses références d'articles (le projet ne stocke que des références, jamais les articles).</summary>
public static class ProjectArticleRefs
{
    /// <summary>Attribut de référence d'article des symboles, borniers et automates.</summary>
    public const string Attribute = "article";

    /// <summary>
    /// Texte de référence : <c>Component.ArticleRef</c>, <c>Terminal.ArticleRef</c>, <c>Cable.Reference</c>, attribut
    /// <see cref="Attribute"/> de <c>SymbolInstance</c>/<c>TerminalStrip</c>/<c>PlcDevice</c> ; nul si l'entité n'en porte pas.
    /// </summary>
    public static string? Read(Entity e) => e switch
    {
        Component c => c.ArticleRef,
        Terminal t => t.ArticleRef,
        Cable c => c.Reference,
        SymbolInstance s => Attr(s.Attributes),
        TerminalStrip s => Attr(s.Attributes),
        PlcDevice p => Attr(p.Attributes),
        Enclosure en => en.ArticleRef,
        LayoutItem { Target: null } li => li.ArticleRef,
        _ => null,
    };

    /// <summary>Entité portant la référence <paramref name="text"/> (blanc : référence retirée) ; nul si l'entité ne peut pas en porter.</summary>
    public static Entity? Write(Entity e, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var blank = text.Trim().Length == 0;
        ValueMap Set(ValueMap a) => blank ? a.Without(Attribute) : a.With(Attribute, text);
        return e switch
        {
            Component c => c with { ArticleRef = blank ? null : text },
            Terminal t => t with { ArticleRef = blank ? null : text },
            Cable c => c with { Reference = text },
            SymbolInstance s => s with { Attributes = Set(s.Attributes) },
            TerminalStrip s => s with { Attributes = Set(s.Attributes) },
            PlcDevice p => p with { Attributes = Set(p.Attributes) },
            Enclosure en => en with { ArticleRef = blank ? null : text },
            LayoutItem { Target: null } li => li with { ArticleRef = blank ? null : text },
            _ => null,
        };
    }

    public static bool CanHold(Entity e) => e is Component or Terminal or Cable or SymbolInstance or TerminalStrip or PlcDevice or Enclosure or LayoutItem { Target: null };

    private static string? Attr(ValueMap a) => a.TryGetValue(Attribute, out var v) ? v : null;
}

public enum ArticleIssueKind
{
    /// <summary>Texte de référence mal formé (quantité, caractère de contrôle).</summary>
    InvalidArticleRef,
    /// <summary>Référence absente du catalogue.</summary>
    UnknownArticle,
    /// <summary>Article marqué obsolète (détail : remplacement éventuel).</summary>
    ObsoleteArticle,
    /// <summary>Accessoire d'un article utilisé absent du catalogue.</summary>
    UnknownAccessory,
    /// <summary>Remplacement demandé ou déclaré absent du catalogue.</summary>
    ReplacementUnknown,
    /// <summary>Chaîne de remplacements bouclée ou trop longue.</summary>
    ReplacementCycle,
    /// <summary>Article obsolète sans remplacement utilisable.</summary>
    ReplacementMissing,
    /// <summary>Symbole d'un équipement sans canal libre compatible dans ses articles.</summary>
    SymbolWithoutChannel,
    /// <summary>Même article sur plusieurs symboles d'un équipement avec des quantités différentes (la plus grande est retenue).</summary>
    ArticleConflict,
    /// <summary>Quantité non entière d'un article à la pièce, ou nombre d'emplacements de canaux d'un équipement hors borne.</summary>
    QuantityOutOfRange,
    /// <summary>Repères des broches d'un symbole différents des repères de bornes de son canal d'article (connectivité V6).</summary>
    PinMismatch,
}

public sealed record ArticleIssue(ArticleIssueKind Kind, EntityId Subject, string Detail);

/// <summary>Articles manquants ou obsolètes d'un projet. Fonction pure.</summary>
public static class ObsoleteArticleDetector
{
    /// <summary>Une anomalie par (entité, entrée) ; triées (type, sujet, détail ordinal).</summary>
    public static IReadOnlyList<ArticleIssue> Detect(IEnumerable<Entity> entities, IArticleCatalog articles)
    {
        ArgumentNullException.ThrowIfNull(articles);
        var all = Snapshot.Index(entities);
        var issues = new List<ArticleIssue>();
        foreach (var e in all.Values.Where(e => !GeneratedContent.IsGenerated(e)))
        {
            var (entries, errors) = ArticleRefText.Parse(ProjectArticleRefs.Read(e));
            foreach (var err in errors) issues.Add(new(ArticleIssueKind.InvalidArticleRef, e.Id, err));
            foreach (var x in entries)
            {
                if (articles.Find(x.Reference) is not { } a) { issues.Add(new(ArticleIssueKind.UnknownArticle, e.Id, x.Reference)); continue; }
                if (a.Unit == ArticleUnit.Piece && x.Quantity != decimal.Truncate(x.Quantity))
                    issues.Add(new(ArticleIssueKind.QuantityOutOfRange, e.Id, $"{ArticleRefText.Quantity(x.Quantity)}*{a.Reference} : quantité non entière d'un article à la pièce"));
                if (a.Obsolete)
                    issues.Add(new(ArticleIssueKind.ObsoleteArticle, e.Id, a.Replacement.Trim().Length > 0 ? $"{a.Reference} → {a.Replacement.Trim()}" : a.Reference));
                foreach (var acc in a.Accessories.Where(acc => articles.Find(acc.Reference) == null))
                    issues.Add(new(ArticleIssueKind.UnknownAccessory, e.Id, $"{a.Reference} : {acc.Reference}"));
            }
        }
        Sort(issues);
        return issues.AsReadOnly();
    }

    internal static void Sort(List<ArticleIssue> issues) => issues.Sort((a, b) =>
    {
        int c = a.Kind.CompareTo(b.Kind);
        if (c == 0) c = a.Subject.Value.CompareTo(b.Subject.Value);
        return c != 0 ? c : string.CompareOrdinal(a.Detail, b.Detail);
    });
}

/// <summary>Changement d'un texte de référence d'article (champ : voir <see cref="ProjectArticleRefs.Read"/>). <see cref="Old"/> = état attendu.</summary>
public sealed record ArticleRefChange(EntityId Entity, string Old, string New);

/// <summary>
/// Plan de mise à jour (aucune écriture). Chaque changement porte l'état attendu (<see cref="ArticleRefChange.Old"/>) : un plan
/// confronté à un état plus récent est <b>périmé</b> (<see cref="Stale"/>) et <see cref="Apply"/>/<see cref="ApplyTo"/> refusent
/// de l'appliquer (<see cref="InvalidOperationException"/>) ; l'Application replanifie.
/// </summary>
public sealed record ArticleUpdatePlan(ValueList<ArticleRefChange> Changes, ValueList<ArticleIssue> Issues)
{
    public bool IsEmpty => Changes.Count == 0;

    /// <summary>Changements dont l'entité a disparu ou dont le texte courant diffère de <see cref="ArticleRefChange.Old"/>.</summary>
    public IReadOnlyList<ArticleRefChange> Stale(IEnumerable<Entity> entities)
    {
        var all = Snapshot.Index(entities);
        return Changes.Where(c => !(all.GetValueOrDefault(c.Entity) is { } e && IsCurrent(e, c))).ToList().AsReadOnly();
    }

    public bool IsStale(IEnumerable<Entity> entities) => Stale(entities).Count > 0;

    private static bool IsCurrent(Entity e, ArticleRefChange c) =>
        ProjectArticleRefs.CanHold(e) && string.Equals(ProjectArticleRefs.Read(e) ?? "", c.Old, StringComparison.Ordinal);

    /// <summary>Entité modifiée ; entité sans référence → <see cref="ArgumentException"/> ; texte courant ≠ <c>Old</c> → <see cref="InvalidOperationException"/>.</summary>
    public static Entity Apply(Entity e, ArticleRefChange c)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(c);
        if (!ProjectArticleRefs.CanHold(e)) throw new ArgumentException($"l'entité {e.Id} ne porte pas de référence d'article");
        if (!IsCurrent(e, c)) throw new InvalidOperationException($"plan périmé : {e.Id} vaut « {ProjectArticleRefs.Read(e)} », attendu « {c.Old} »");
        return ProjectArticleRefs.Write(e, c.New)!;
    }

    /// <summary>Document après application ; plan périmé (<see cref="Stale"/> non vide) → <see cref="InvalidOperationException"/>, rien n'est appliqué.</summary>
    public IReadOnlyList<Entity> ApplyTo(IEnumerable<Entity> entities)
    {
        var list = entities.ToList();
        if (Stale(list) is { Count: > 0 } stale) throw new InvalidOperationException($"plan périmé : {stale.Count} changement(s) ne correspondent plus au document");
        var byId = Changes.ToDictionary(c => c.Entity);
        return list.Select(e => byId.TryGetValue(e.Id, out var c) ? Apply(e, c) : e).ToList().AsReadOnly();
    }
}

/// <summary>Mise à jour massive des références d'articles d'un projet (plan, aucune écriture). Fonction pure, idempotente.</summary>
public static class ArticleUpdatePlanner
{
    public const int MaxReplacementChain = 16;

    /// <param name="entities">Tout le document (contenu des folios générés ignoré).</param>
    /// <param name="articles">Catalogue.</param>
    /// <param name="replacements">
    /// Remplacements explicites (ancienne → nouvelle référence, clés pliées), prioritaires sur l'obsolescence. La résolution suit
    /// remplacements explicites et chaînes d'obsolescence jusqu'au point fixe (cible explicite obsolète : sa chaîne est suivie) ;
    /// cible inconnue du catalogue : ignorée et signalée, puis règles normales ; boucle ou plus de <see cref="MaxReplacementChain"/> pas :
    /// <see cref="ArticleIssueKind.ReplacementCycle"/>, entrée inchangée.
    /// </param>
    /// <param name="replaceObsolete">Remplace un article obsolète par sa chaîne de <see cref="Article.Replacement"/> jusqu'au premier non obsolète.</param>
    /// <param name="canonicalize">Réécrit une référence connue avec l'orthographe du catalogue (« lc1d09 » → « LC1D09 »).</param>
    public static ArticleUpdatePlan Plan(IEnumerable<Entity> entities, IArticleCatalog articles,
        IReadOnlyDictionary<string, string>? replacements = null, bool replaceObsolete = true, bool canonicalize = true)
    {
        ArgumentNullException.ThrowIfNull(articles);
        var all = Snapshot.Index(entities);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in replacements ?? new Dictionary<string, string>()) map[CatalogText.Key(k)] = v;
        var changes = new List<ArticleRefChange>();
        var issues = new List<ArticleIssue>();
        foreach (var e in all.Values.Where(e => !GeneratedContent.IsGenerated(e)))
        {
            var text = ProjectArticleRefs.Read(e);
            if (string.IsNullOrWhiteSpace(text)) continue;
            var (entries, errors) = ArticleRefText.Parse(text);
            if (errors.Count > 0)
            {
                foreach (var err in errors) issues.Add(new(ArticleIssueKind.InvalidArticleRef, e.Id, err));
                continue; // texte mal formé : laissé intact
            }
            var next = entries.Select(x => x with { Reference = Target(e.Id, x.Reference) }).ToList();
            var newText = ArticleRefText.Format(next);
            bool replaced = next.Zip(entries).Any(p => !string.Equals(p.First.Key, p.Second.Key, StringComparison.Ordinal));
            if ((replaced || canonicalize) && !string.Equals(newText, text, StringComparison.Ordinal))
                changes.Add(new ArticleRefChange(e.Id, text, newText));
        }
        changes.Sort((a, b) => a.Entity.Value.CompareTo(b.Entity.Value));
        ObsoleteArticleDetector.Sort(issues);
        return new ArticleUpdatePlan(changes.ToValueList(), issues.ToValueList());

        string Target(EntityId subject, string reference)
        {
            var first = articles.Find(reference);
            string Unchanged() => canonicalize && first != null ? first.Reference.Trim() : reference;
            var cur = first;
            string curRef = reference;
            var seen = new HashSet<string>(StringComparer.Ordinal) { CatalogText.Key(reference) };
            for (int step = 0; ; step++)
            {
                Article? next = null;
                if (map.TryGetValue(CatalogText.Key(curRef), out var explicitTarget))
                {
                    next = articles.Find(explicitTarget);
                    if (next == null) issues.Add(new(ArticleIssueKind.ReplacementUnknown, subject, $"{curRef} → {explicitTarget.Trim()}"));
                }
                if (next == null && replaceObsolete && cur is { Obsolete: true })
                {
                    if (cur.Replacement.Trim().Length == 0) { issues.Add(new(ArticleIssueKind.ReplacementMissing, subject, cur.Reference)); return Unchanged(); }
                    next = articles.Find(cur.Replacement);
                    if (next == null) { issues.Add(new(ArticleIssueKind.ReplacementUnknown, subject, $"{cur.Reference} → {cur.Replacement.Trim()}")); return Unchanged(); }
                }
                if (next == null) return step > 0 ? cur!.Reference.Trim() : Unchanged();
                if (!seen.Add(next.Key) || step + 1 >= MaxReplacementChain)
                {
                    issues.Add(new(ArticleIssueKind.ReplacementCycle, subject, first?.Reference ?? reference));
                    return Unchanged();
                }
                cur = next;
                curRef = next.Reference;
            }
        }
    }
}

/// <summary>Liaison d'un symbole à un canal d'article.</summary>
/// <summary>Symbole lié à un canal ; <see cref="Pins"/> : repères attendus par broche (dans l'ordre des broches du symbole), vide = non contrôlé.</summary>
public sealed record ChannelLink(EntityId Symbol, string Article, string Channel, ValueList<string> Pins = default);

/// <summary>Emplacements de canal libres d'un équipement (<see cref="Device"/> : <c>Device.Id</c>), agrégés par (article, canal).</summary>
public sealed record ChannelSlot(EntityId Device, string Article, string Channel, long Count = 1);

public sealed record ChannelReport(ValueList<ChannelLink> Links, ValueList<ChannelSlot> Free, ValueList<ArticleIssue> Issues);

/// <summary>Liaison symboles ↔ canaux d'articles (« channels »). Fonction pure ; mémoire bornée (compteurs, aucun emplacement matérialisé).</summary>
public static class ChannelLinker
{
    /// <summary>Emplacements de canaux au-delà desquels un équipement est signalé (<see cref="ArticleIssueKind.QuantityOutOfRange"/>).</summary>
    public const long MaxSlotsPerDevice = 4096;

    /// <summary>
    /// Par équipement (<see cref="DeviceModel"/>, contenu des folios générés ignoré) : articles = <see cref="DeviceArticles(Device)"/> ;
    /// emplacements = compteur par (entrée, canal) = ⌈quantité⌉ × <c>Count</c>. Membres dans l'ordre de l'équipement : premier canal
    /// (ordre des entrées puis des canaux) ayant un emplacement libre de même clé de symbole, sinon sans clé et de même rôle ; sinon
    /// <see cref="ArticleIssueKind.SymbolWithoutChannel"/> (seulement si l'équipement a ≥ 1 canal). Total &gt; <see cref="MaxSlotsPerDevice"/> :
    /// anomalie (liaison effectuée quand même). Conflits de quantités entre membres : <see cref="ArticleIssueKind.ArticleConflict"/>.
    /// Liens triés par Id de symbole.
    /// </summary>
    public static ChannelReport Link(IEnumerable<Entity> entities, ISymbolCatalog symbols, IArticleCatalog articles)
    {
        ArgumentNullException.ThrowIfNull(articles);
        return Link(DeviceModel.Build(Snapshot.Index(entities).Values.Where(e => !GeneratedContent.IsGenerated(e)), symbols), articles);
    }

    /// <summary>Liaison sur des équipements déjà calculés (hors contenu généré).</summary>
    internal static ChannelReport Link(DeviceModel model, IArticleCatalog articles)
    {
        var links = new List<ChannelLink>();
        var free = new List<ChannelSlot>();
        var issues = new List<ArticleIssue>();
        foreach (var d in model.Devices)
        {
            var entries = DeviceArticles(d, out var conflicts);
            foreach (var c in conflicts) issues.Add(new(ArticleIssueKind.ArticleConflict, d.Id, $"{d.Tag} : {c}"));
            var slots = new List<(Article A, ArticleChannel C, long Free)>();
            long total = 0;
            foreach (var x in entries)
                if (articles.Find(x.Reference) is { } a)
                {
                    long copies = (long)Math.Ceiling(x.Quantity); // quantité ≤ 1e6, Count ≤ 1 024 : pas de débordement
                    foreach (var c in a.Channels)
                    {
                        slots.Add((a, c, copies * c.Count));
                        total += copies * c.Count;
                    }
                }
            if (total == 0) continue;
            var slotTotals = slots.Select(s => s.Free).ToList();
            if (total > MaxSlotsPerDevice) issues.Add(new(ArticleIssueKind.QuantityOutOfRange, d.Id, $"{d.Tag} : {total} emplacements de canaux (> {MaxSlotsPerDevice})"));
            foreach (var m in d.Members)
            {
                int i = slots.FindIndex(s => s.Free > 0 && s.C.SymbolKey.Trim().Length > 0 && string.Equals(s.C.SymbolKey.Trim(), m.Symbol.SymbolKey, StringComparison.Ordinal));
                if (i < 0) i = slots.FindIndex(s => s.Free > 0 && s.C.SymbolKey.Trim().Length == 0 && s.C.Role == m.Role);
                if (i < 0) { issues.Add(new(ArticleIssueKind.SymbolWithoutChannel, m.Symbol.Id, $"{d.Tag} : {m.Symbol.SymbolKey}")); continue; }
                var (art, ch, left) = slots[i];
                slots[i] = slots[i] with { Free = left - 1 };
                // connectivité (V6) : emplacement = rang dans le canal (modulo Count : plusieurs exemplaires de l'article)
                long used = slotTotals[i] - left;
                var expected = m.Definition is { } def ? ch.PinsFor((int)(used % ch.Count), def.ConnectionPoints.Count) : null;
                links.Add(new ChannelLink(m.Symbol.Id, art.Reference, ch.Id, expected?.ToValueList() ?? default));
                if (m.Definition is { } d2 && ch.Pins.Count > 0)
                {
                    if (expected == null)
                        issues.Add(new(ArticleIssueKind.PinMismatch, m.Symbol.Id,
                            $"{d.Tag} : symbole à {d2.ConnectionPoints.Count} broche(s), canal {ch.Id} de {art.Reference} à {ch.Pins.Count} repère(s)"));
                    else
                    {
                        var actual = d2.ConnectionPoints.Select(cp => PinLabelOverrides.LabelOf(d2, m.Symbol, cp.Id)).ToList();
                        if (!actual.SequenceEqual(expected.Select(x => x.Trim()), StringComparer.Ordinal))
                            issues.Add(new(ArticleIssueKind.PinMismatch, m.Symbol.Id,
                                $"{d.Tag} : broches {string.Join("-", actual)}, article {art.Reference} {string.Join("-", expected)}"));
                    }
                }
            }
            free.AddRange(slots.Where(s => s.Free > 0).Select(s => new ChannelSlot(d.Id, s.A.Reference, s.C.Id, s.Free)));
        }
        links.Sort((a, b) => a.Symbol.Value.CompareTo(b.Symbol.Value));
        ObsoleteArticleDetector.Sort(issues);
        return new ChannelReport(links.ToValueList(), free.ToValueList(), issues.ToValueList());
    }

    /// <summary>
    /// Articles d'un équipement : <c>Component.ArticleRef</c> s'il est non blanc (prioritaire, attributs des membres ignorés, entrées
    /// telles quelles) ; sinon attributs <c>article</c> des membres, <b>dédoublonnés par clé pliée</b> : dans un membre, les entrées de
    /// même clé s'additionnent ; entre membres, une clé compte une fois avec la plus grande quantité (« CT-09 », « ct-09 »,
    /// « 1*CT-09; » sur deux symboles = une fois). Ordre de première apparition. Entrées mal formées ignorées (signalées par
    /// <see cref="ObsoleteArticleDetector"/>).
    /// </summary>
    public static IReadOnlyList<ArticleRefEntry> DeviceArticles(Device d) => DeviceArticles(d, out _);

    /// <param name="d">Équipement.</param>
    /// <param name="conflicts">Clés portées par plusieurs membres avec des quantités différentes (détail lisible, ordre des clés).</param>
    public static IReadOnlyList<ArticleRefEntry> DeviceArticles(Device d, out IReadOnlyList<string> conflicts)
    {
        ArgumentNullException.ThrowIfNull(d);
        conflicts = Array.Empty<string>();
        if (d.Component?.ArticleRef is { } r && r.Trim().Length > 0) return ArticleRefText.Parse(r).Entries;
        var merged = new List<ArticleRefEntry>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var conflicting = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var m in d.Members)
        {
            var mine = new List<ArticleRefEntry>();
            foreach (var x in ArticleRefText.Parse(ProjectArticleRefs.Read(m.Symbol)).Entries)
                if (mine.FindIndex(y => y.Key == x.Key) is var k and >= 0) mine[k] = mine[k] with { Quantity = mine[k].Quantity + x.Quantity };
                else mine.Add(x);
            foreach (var x in mine)
                if (!index.TryGetValue(x.Key, out var i)) { index[x.Key] = merged.Count; merged.Add(x); }
                else if (merged[i].Quantity != x.Quantity)
                {
                    conflicting.Add(x.Key);
                    if (x.Quantity > merged[i].Quantity) merged[i] = merged[i] with { Quantity = x.Quantity };
                }
        }
        if (conflicting.Count > 0)
            conflicts = conflicting.Select(k => $"quantités différentes pour {merged[index[k]].Reference} (retenu : {ArticleRefText.Quantity(merged[index[k]].Quantity)})").ToList().AsReadOnly();
        return merged.AsReadOnly();
    }
}
