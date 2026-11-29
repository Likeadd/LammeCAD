using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using VoltCAD.Domain.Cables;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Domain.Reports;

/// <summary>
/// Folios générés de fin de dossier (P20/b) : liste des folios, plans de borniers, nomenclature, liste des câbles, repères de fils.
/// Fonction pure : le plan est un diff avec l'existant (mêmes règles que les autres folios générés : calque <c>gen.end.*</c>, identifiants
/// dérivés, régénération idempotente), appliqué en UNE transaction par l'application. Un folio généré porte deux propriétés
/// (<see cref="EndFolioMarks"/>) : son groupe et l'empreinte de son contenu généré ; un contenu modifié ou ajouté à la main change
/// l'empreinte ou sort du calque : le groupe est alors refusé (ou détaché sur demande), jamais écrasé.
/// </summary>
public static class EndFolioGenerator
{
    private static readonly EntityId Namespace = new(new Guid("3c8e5a17-92d4-4b6f-8a0e-5d1f7b2c9e43"));
    private const int MaxIterations = 8;

    /// <summary>Propriétaire stable des folios d'un groupe (dérivé de sa clé).</summary>
    public static EntityId OwnerOf(string group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return DerivedId.Of(Namespace, "end/" + group);
    }

    public static string LayerOf(EntityId owner) => $"gen.end.{owner}";

    internal static string PageTitle(string label, int page, int pages) => $"{label} — {page}/{pages}";

    private static readonly Regex GeneratedTitle = new(@"^.+ — \d+/\d+$", RegexOptions.CultureInvariant);

    private static EntityId FolioId(EntityId owner, int page) => DerivedId.Of(owner, $"folio/{page}");

    /// <summary>Folio de fin de dossier reconnu : marque présente ET identifiant dérivé de son groupe (un folio dupliqué à la main n'en est pas un).</summary>
    public static bool IsGeneratedFolio(Folio f) => PageOf(f) != null;

    /// <summary>Rang (1-based) du folio dans son groupe généré, nul si ce n'est pas un folio généré.</summary>
    public static int? PageOf(Folio f)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (EndFolioMarks.GroupOf(f) is not { } g) return null;
        var owner = OwnerOf(g);
        for (int k = 1; k <= 500; k++)
            if (FolioId(owner, k) == f.Id) return k;
        return null;
    }

    /// <summary>Empreinte (hexadécimale) d'un contenu généré : positions, textes, formes, identifiants.</summary>
    public static string ContentHash(IEnumerable<FolioEntity> content)
    {
        static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        foreach (var e in content.OrderBy(e => e.Id.Value))
        {
            sb.Append(e.Id).Append('|').Append(e.Layer).Append('|').Append(e.ZOrder).Append('|');
            switch (e)
            {
                case TextItem t:
                    sb.Append("T|").Append(F(t.Position.X)).Append('|').Append(F(t.Position.Y)).Append('|').Append(t.Text).Append('|')
                        .Append(F(t.Height)).Append('|').Append(F(t.Angle)).Append('|').Append(t.Anchor).Append('|').Append(t.Color);
                    break;
                case GraphicShape s:
                    sb.Append("S|").Append(s.Kind).Append('|').Append(F(s.Radius)).Append('|').Append(s.Filled).Append('|').Append(F(s.Stroke.Width)).Append('|')
                        .Append(s.Stroke.Color).Append('|').Append(s.Stroke.Dash);
                    foreach (var p in s.Points) sb.Append('|').Append(F(p.X)).Append(',').Append(F(p.Y));
                    break;
                default:
                    sb.Append(e.GetType().Name);
                    break;
            }
            sb.Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())).AsSpan(0, 8));
    }

    /// <summary>Folios générés dont le contenu a été modifié (empreinte différente) ou complété à la main (entité hors du calque du groupe).</summary>
    public static IReadOnlyList<ModifiedGeneratedFolio> FindModified(IEnumerable<Entity> entities)
    {
        var all = entities as IReadOnlyCollection<Entity> ?? entities.ToList();
        var byFolio = all.OfType<FolioEntity>().ToLookup(e => e.FolioId);
        var result = new List<ModifiedGeneratedFolio>();
        foreach (var f in all.OfType<Folio>().Where(IsGeneratedFolio).OrderBy(f => f.Number).ThenBy(f => f.Id.Value))
        {
            var group = EndFolioMarks.GroupOf(f)!;
            var layer = LayerOf(OwnerOf(group));
            var content = byFolio[f.Id].ToList();
            if (content.Any(e => e.Layer != layer)) result.Add(new ModifiedGeneratedFolio(f.Id, f.Number, group, "added"));
            else if (!f.Properties.TryGetValue(EndFolioMarks.HashKey, out var hash) || hash != ContentHash(content)) result.Add(new ModifiedGeneratedFolio(f.Id, f.Number, group, "modified"));
        }
        return result;
    }

    // ---------------------------------------------------------------------------------------------------------------- plan

    private sealed record Group(string Key, EndFolioKind Kind, string Label, TerminalStrip? Strip);

    public static EndFolioResult Plan(IEnumerable<Entity> entities, EndFolioOptions o, IEndFolioSource source)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(source);
        var real = Snapshot.Index(entities);
        var L = o.Labels;

        var realFolios = real.Values.OfType<Folio>().OrderBy(f => f.Number).ThenBy(f => f.Id.Value).ToList();
        var existing = realFolios.Where(IsGeneratedFolio).GroupBy(f => EndFolioMarks.GroupOf(f)!).ToDictionary(g => g.Key, g => g.OrderBy(PageOf).ToList());

        // modifications manuelles : refus ou détachement du groupe entier
        var modified = FindModified(real.Values);
        var detachGroups = modified.Select(m => m.Group).ToHashSet();
        if (modified.Count > 0 && !o.Detach)
            return new EndFolioResult(new GeneratedFolioPlan(default, default, default), modified, Array.Empty<ModifiedGeneratedFolio>(), Array.Empty<EntityId>(), Array.Empty<string>());

        var virt = new Dictionary<EntityId, Entity>(real);
        var moved = new Dictionary<EntityId, EntityId>();
        foreach (var key in detachGroups)
            foreach (var f in existing[key])
            {
                var nid = EntityId.New();
                moved[f.Id] = nid;
                virt.Remove(f.Id);
                virt[nid] = f with { Id = nid, Properties = f.Properties.Without(EndFolioMarks.GroupKey).Without(EndFolioMarks.HashKey) };
                foreach (var e in real.Values.OfType<FolioEntity>().Where(e => e.FolioId == f.Id))
                {
                    virt.Remove(e.Id);
                    var ne = EntityId.New();
                    virt[ne] = e with { Id = ne, FolioId = nid, Layer = "0" };
                }
            }
        var alive = existing.Where(g => !detachGroups.Contains(g.Key)).ToDictionary(g => g.Key, g => g.Value);

        // groupes voulus
        var strips = real.Values.OfType<TerminalStrip>().OrderBy(s => s.Tag, StringComparer.Ordinal).ThenBy(s => s.Id.Value)
            .Where(s => real.Values.OfType<Terminal>().Any(t => t.StripId == s.Id)).ToList();
        var kinds = o.Update ? alive.Keys.Select(EndFolioMarks.KindOf).ToHashSet() : o.Kinds.Union(alive.Keys.Select(EndFolioMarks.KindOf)).ToHashSet();
        var wanted = new List<Group>();
        if (kinds.Contains(EndFolioKind.Summary)) wanted.Add(new Group("summary", EndFolioKind.Summary, L.Summary, null));
        if (kinds.Contains(EndFolioKind.TerminalPlan))
            wanted.AddRange(strips.Select(s => new Group("terminal:" + s.Id, EndFolioKind.TerminalPlan, $"{L.TerminalPlan} {s.Tag}".TrimEnd(), s)));
        if (kinds.Contains(EndFolioKind.Bom)) wanted.Add(new Group("bom", EndFolioKind.Bom, L.Bom, null));
        if (kinds.Contains(EndFolioKind.Cables)) wanted.Add(new Group("cables", EndFolioKind.Cables, L.Cables, null));
        if (kinds.Contains(EndFolioKind.Wires)) wanted.Add(new Group("wires", EndFolioKind.Wires, L.Wires, null));
        var wantedKeys = wanted.Select(g => g.Key).ToHashSet();
        var allKeys = wanted.Select(g => g.Key).Concat(alive.Keys.Where(k => !wantedKeys.Contains(k))).ToList();

        var pages = allKeys.ToDictionary(k => k, k => wantedKeys.Contains(k) ? (alive.TryGetValue(k, out var g) ? g.Count : 1) : 0);
        var baseOrder = virt.Values.OfType<Folio>().OrderBy(f => f.Number).ThenBy(f => f.Id.Value).ToList();
        EntityId? after = o.After is { } a ? (moved.TryGetValue(a, out var m) ? m : a) : null;
        var groupOfFolio = alive.SelectMany(g => g.Value.Select(f => (f.Id, g.Key))).ToDictionary(x => x.Id, x => x.Key);
        ConnectionReport? connections = null;

        for (int iteration = 0; iteration < MaxIterations; iteration++)
        {
            var layout = Layout(baseOrder, virt, groupOfFolio, alive, wanted, pages, after, o);
            var work = new Dictionary<EntityId, Entity>(virt);
            foreach (var f in layout.Folios) work[f.Id] = f;
            var list = work.Values.ToList();
            var index = Snapshot.Index(list);
            connections ??= wanted.Any(g => g.Kind is EndFolioKind.TerminalPlan or EndFolioKind.Wires) ? source.Connections(list) : null;

            var counts = new Dictionary<string, int>();
            var plans = new List<GeneratedFolioPlan>();
            var skipped = new List<string>();
            foreach (var key in allKeys)
            {
                var owner = OwnerOf(key);
                var g = wanted.FirstOrDefault(x => x.Key == key);
                var b = new PageBuilder(owner, LayerOf(owner), g?.Kind == EndFolioKind.TerminalPlan ? FolioKind.Terminal : FolioKind.Bom, o.Format);
                b.TitlesLike(t => GeneratedTitle.IsMatch(t));
                int n = 0;
                if (g != null)
                {
                    switch (g.Kind)
                    {
                        case EndFolioKind.Summary: n = EndFolioDrawing.DrawTable(b, g.Label, g.Label, SummaryTable(layout.Folios, L), allowEmpty: true); break;
                        case EndFolioKind.TerminalPlan: n = EndFolioDrawing.DrawTerminalPlan(b, index, g.Strip!, connections!.ForStrip(g.Strip!.Id), L); break;
                        case EndFolioKind.Bom: n = EndFolioDrawing.DrawTable(b, g.Label, g.Label, BomTable(source.Bom(list), L)); break;
                        case EndFolioKind.Cables: n = EndFolioDrawing.DrawTable(b, g.Label, g.Label, CableTable(source.Cables(list), L)); break;
                        default: n = EndFolioDrawing.DrawTable(b, g.Label, g.Label, WireTable(index, connections!, L)); break;
                    }
                    if (n == 0) skipped.Add(key);
                }
                counts[key] = n;
                plans.Add(b.Diff(index));
            }
            if (counts.All(c => pages[c.Key] == c.Value))
                return Finish(real, virt, work, plans, layout, wanted, counts, skipped, modified, detachGroups.Count > 0);
            pages = counts;
        }
        throw new InvalidOperationException("pagination des folios générés instable");
    }

    private sealed record LayoutResult(List<Folio> Folios, Dictionary<EntityId, string> GroupOf);

    /// <summary>
    /// Ordre final des folios : les groupes existants gardent leur place (pages ajoutées ou retirées en bout de groupe), les nouveaux
    /// groupes sont placés après <paramref name="after"/> (ou à la suite du bloc existant en mise à jour, ou en fin de projet).
    /// Numérotation : si les folios générés terminent le projet, les autres numéros sont conservés ; sinon renumérotation continue.
    /// </summary>
    private static LayoutResult Layout(List<Folio> order, Dictionary<EntityId, Entity> virt, Dictionary<EntityId, string> groupOf, Dictionary<string, List<Folio>> alive,
        List<Group> wanted, Dictionary<string, int> pages, EntityId? after, EndFolioOptions o)
    {
        var genGroup = new Dictionary<EntityId, string>();
        Folio Page(Group g, int k, int n)
        {
            var owner = OwnerOf(g.Key);
            var id = FolioId(owner, k);
            var title = PageTitle(g.Label, k, n);
            var name = $"{(g.Strip != null ? g.Strip.Tag : g.Label)} {k}/{n}";
            var kind = g.Kind == EndFolioKind.TerminalPlan ? FolioKind.Terminal : FolioKind.Bom;
            genGroup[id] = g.Key;
            if (virt.GetValueOrDefault(id) is Folio ex)
                return ex with
                {
                    Name = name, Kind = kind, Width = o.Format.Width, Height = o.Format.Height,
                    Title = ex.Title.Trim().Length == 0 || GeneratedTitle.IsMatch(ex.Title) ? title : ex.Title,
                    Properties = ex.Properties.With(EndFolioMarks.GroupKey, g.Key),
                };
            return new Folio
            {
                Id = id, Name = name, Title = title, Kind = kind, Width = o.Format.Width, Height = o.Format.Height,
                Properties = ValueMap.Empty.With(EndFolioMarks.GroupKey, g.Key),
            };
        }

        var byKey = wanted.ToDictionary(g => g.Key);
        var result = new List<Folio>();
        var emitted = new HashSet<string>();
        foreach (var f in order)
        {
            if (!groupOf.TryGetValue(f.Id, out var key)) { result.Add(f); continue; }
            if (!emitted.Add(key) || !byKey.TryGetValue(key, out var g)) continue;
            for (int k = 1; k <= pages[key]; k++) result.Add(Page(g, k, pages[key]));
        }

        var added = wanted.Where(g => !emitted.Contains(g.Key) && pages[g.Key] > 0).ToList();
        if (added.Count > 0)
        {
            int at = result.Count;
            if (o.Update && result.Any(f => genGroup.ContainsKey(f.Id))) at = result.FindLastIndex(f => genGroup.ContainsKey(f.Id)) + 1;
            else if (after is { } a && result.FindIndex(f => f.Id == a) is var i && i >= 0)
            {
                at = i + 1;
                if (genGroup.TryGetValue(result[i].Id, out var group))
                    while (at < result.Count && genGroup.GetValueOrDefault(result[at].Id) == group) at++;
            }
            var pagesToAdd = added.SelectMany(g => Enumerable.Range(1, pages[g.Key]).Select(k => Page(g, k, pages[g.Key]))).ToList();
            result.InsertRange(at, pagesToAdd);
        }

        int firstGenerated = result.FindIndex(f => genGroup.ContainsKey(f.Id));
        bool tail = firstGenerated < 0 || result.Skip(firstGenerated).All(f => genGroup.ContainsKey(f.Id));
        int next = tail ? result.Where(f => !genGroup.ContainsKey(f.Id)).Select(f => f.Number).DefaultIfEmpty(0).Max() : 0;
        for (int i = 0; i < result.Count; i++)
        {
            if (tail && !genGroup.ContainsKey(result[i].Id)) continue;
            result[i] = result[i] with { Number = ++next };
        }
        return new LayoutResult(result, genGroup);
    }

    private static EndFolioResult Finish(Dictionary<EntityId, Entity> real, Dictionary<EntityId, Entity> virt, Dictionary<EntityId, Entity> work, List<GeneratedFolioPlan> plans,
        LayoutResult layout, List<Group> wanted, Dictionary<string, int> counts, List<string> skipped, IReadOnlyList<ModifiedGeneratedFolio> modified, bool detached)
    {
        var target = new Dictionary<EntityId, Entity>(work);
        foreach (var p in plans)
        {
            foreach (var id in p.Removed) target.Remove(id);
            foreach (var e in p.Added) target[e.Id] = e;
            foreach (var e in p.Updated) target[e.Id] = e;
        }

        var byFolio = target.Values.OfType<FolioEntity>().ToLookup(e => e.FolioId);
        var final = new List<EntityId>();
        foreach (var f in layout.Folios.Where(f => layout.GroupOf.ContainsKey(f.Id)))
        {
            if (!target.TryGetValue(f.Id, out var cur) || cur is not Folio tf) continue;
            var key = layout.GroupOf[f.Id];
            var layer = LayerOf(OwnerOf(key));
            target[f.Id] = tf with
            {
                Properties = tf.Properties.With(EndFolioMarks.GroupKey, key).With(EndFolioMarks.HashKey, ContentHash(byFolio[f.Id].Where(e => e.Layer == layer))),
                Number = f.Number,
            };
            final.Add(f.Id);
        }

        var added = target.Values.Where(e => !real.ContainsKey(e.Id)).OrderBy(e => e is Folio ? 0 : 1).ThenBy(e => e is Folio fo ? fo.Number : 0).ThenBy(e => e.Id.Value).ToList();
        var updated = target.Values.Where(e => real.TryGetValue(e.Id, out var r) && !r.Equals(e)).OrderBy(e => e.Id.Value).ToList();
        var removed = real.Values.Where(e => !target.ContainsKey(e.Id)).OrderBy(e => e is Folio ? 1 : 0).ThenBy(e => e.Id.Value).Select(e => e.Id).ToList();
        _ = virt; _ = wanted; _ = counts;
        return new EndFolioResult(new GeneratedFolioPlan(added.ToValueList(), updated.ToValueList(), removed.ToValueList()), Array.Empty<ModifiedGeneratedFolio>(),
            detached ? modified : Array.Empty<ModifiedGeneratedFolio>(), final, skipped);
    }

    // ---------------------------------------------------------------------------------------------------------------- tableaux

    private static readonly IReadOnlyList<IReadOnlyList<string>> NoRows = Array.Empty<IReadOnlyList<string>>();

    private static EndTable SummaryTable(IReadOnlyList<Folio> folios, EndFolioLabels l) => new(
        new[] { l.FolioNumber, l.Designation, l.Kind, l.Revision }, new[] { true, false, true, true }, new[] { 8, 90, 18, 10 },
        folios.OrderBy(f => f.Number).ThenBy(f => f.Id.Value)
            .Select(f => (IReadOnlyList<string>)new[] { f.Number.ToString(CultureInfo.InvariantCulture), f.Title.Trim().Length > 0 ? f.Title.Trim() : f.Name, l.KindName(f.Kind), f.Revision }).ToList());

    private static string Cell(ReportTable t, ReportRow r, string field)
    {
        for (int i = 0; i < t.Columns.Count; i++)
            if (t.Columns[i].Field == field) return r.Cells[i].Text;
        return "";
    }

    private static EndTable BomTable(ReportTable t, EndFolioLabels l) => new(
        new[] { l.Tag, l.Folio, l.Designation, l.Reference, l.Manufacturer, l.Quantity }, new[] { false, true, false, false, false, true }, new[] { 24, 14, 70, 22, 22, 8 },
        t.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            Cell(t, r, "tags"), Cell(t, r, "folio"), Cell(t, r, "designation"), Cell(t, r, "reference"), Cell(t, r, "manufacturer"), Cell(t, r, "quantity"),
        }).ToList());

    private static EndTable CableTable(ReportTable t, EndFolioLabels l) => new(
        new[] { l.Tag, l.TypeSection, l.Cores, l.Length, l.Origin, l.Destination }, new[] { false, false, true, true, false, false }, new[] { 20, 28, 8, 12, 28, 28 },
        t.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            Cell(t, r, "tag"), $"{Cell(t, r, "type")} {Cell(t, r, "designation")}".Trim(), Cell(t, r, "cores"),
            Cell(t, r, "length") is var len && decimal.TryParse(len, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v == 0 ? "" : Cell(t, r, "length"),
            Cell(t, r, "from"), Cell(t, r, "to"),
        }).ToList());

    /// <summary>
    /// Repères de fils : un fil par numéro. Origine/destination = extrémités (broches désignées) relevées dans les listes de raccordement
    /// (les deux premières par ordre alphabétique, « … (+n) » au-delà) ; section/couleur de l'âme du câble, sinon du type de fil.
    /// </summary>
    private static EndTable WireTable(Dictionary<EntityId, Entity> all, ConnectionReport connections, EndFolioLabels l)
    {
        var ends = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var r in connections.Components.Concat(connections.Strips).SelectMany(x => x.Rows).Where(r => r.WireNumber.Length > 0))
        {
            if (!ends.TryGetValue(r.WireNumber, out var set)) ends[r.WireNumber] = set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var e in new[] { r.From, r.To }) if (e.Length > 0 && e != "?") set.Add(e);
        }
        var cores = all.Values.OfType<CableCore>().Where(k => k.Wire != null).OrderBy(k => k.Id.Value).GroupBy(k => k.Wire!.Value).ToDictionary(g => g.Key, g => g.First());
        int FolioNumber(Wire w) => (all.GetValueOrDefault(w.FolioId) as Folio)?.Number ?? 0;
        var rows = new List<IReadOnlyList<string>>();
        foreach (var g in all.Values.OfType<Wire>().Where(w => w.Number is { } n && n.Trim().Length > 0).GroupBy(w => w.Number!.Trim(), StringComparer.Ordinal)
            .OrderBy(g => g.Key, NaturalOrder.Comparer))
        {
            var w = g.OrderBy(FolioNumber).ThenBy(x => x.Id.Value).First();
            var core = g.Select(x => cores.GetValueOrDefault(x.Id)).FirstOrDefault(k => k != null);
            var cable = core == null ? null : all.GetValueOrDefault(core.CableId) as Cable;
            double? section = core != null && cable != null ? CableCheck.EffectiveSection(cable, core) : CableCheck.WireSection(w.WireType);
            var color = core?.Color is { Length: > 0 } c ? c : w.Color;
            var set = ends.GetValueOrDefault(g.Key)?.ToList() ?? new List<string>();
            var dest = set.Count < 2 ? "" : set.Count == 2 ? set[1] : $"{set[1]} … (+{set.Count - 2})";
            rows.Add(new[]
            {
                g.Key, set.Count > 0 ? set[0] : "", dest,
                string.Join(" / ", new[] { section is > 0 ? $"{CableCheck.Mm(section.Value)} mm²" : "", color }.Where(s => s.Length > 0)),
                cable == null || core == null ? "" : $"{cable.Tag.Trim()}.{core.Index.ToString(CultureInfo.InvariantCulture)}",
                string.Join(", ", g.Select(FolioNumber).Where(n => n > 0).Distinct().Order().Select(n => n.ToString(CultureInfo.InvariantCulture))),
            });
        }
        return new EndTable(new[] { l.WireNumber, l.Origin, l.Destination, l.SectionColor, l.Cable, l.Folio }, new[] { false, false, false, false, false, true },
            new[] { 22, 34, 34, 22, 18, 14 }, rows);
    }
}
