using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Reports;

/// <summary>
/// Folios générés de fin de dossier (P20/b) : liste des folios, plans de borniers, nomenclature, liste des câbles, repères de fils.
/// Fonction pure : le plan est un diff avec l'existant (mêmes règles que les autres folios générés : calque <c>gen.end.*</c>, identifiants
/// dérivés, régénération idempotente), appliqué en UNE transaction par l'application. Un folio généré porte des propriétés
/// (<see cref="EndFolioMarks"/>) : son groupe, son rang, son titre généré et l'empreinte de son contenu ; un contenu modifié ou ajouté à la main
/// change l'empreinte ou sort du calque : le groupe est alors refusé (ou détaché sur demande), jamais écrasé. Les folios dessinés ne sont
/// jamais renumérotés.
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

    private static EntityId FolioId(EntityId owner, int page) => DerivedId.Of(owner, $"folio/{page}");

    /// <summary>Folio de fin de dossier reconnu : marque présente ET identifiant dérivé de son groupe et de son rang (un folio dupliqué à la main n'en est pas un).</summary>
    public static bool IsGeneratedFolio(Folio f) => PageOf(f) != null;

    /// <summary>Rang (1-based) du folio dans son groupe généré, nul si ce n'est pas un folio généré.</summary>
    public static int? PageOf(Folio f)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (EndFolioMarks.GroupOf(f) is not { } g) return null;
        if (!f.Properties.TryGetValue(EndFolioMarks.PageKey, out var text) || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var k) || k < 1) return null;
        return FolioId(OwnerOf(g), k) == f.Id ? k : null;
    }

    /// <summary>Même départage que le document : numéro, nom, identifiant.</summary>
    private static List<Folio> Ordered(IEnumerable<Folio> folios) =>
        folios.OrderBy(f => f.Number).ThenBy(f => f.Name, StringComparer.Ordinal).ThenBy(f => f.Id.Value).ToList();

    /// <summary>Empreinte (hexadécimale) d'un contenu généré : positions, textes, formes (angles compris), identifiants ; toute autre entité par sa sérialisation.</summary>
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
                    sb.Append("S|").Append(s.Kind).Append('|').Append(F(s.Radius)).Append('|').Append(F(s.StartAngle)).Append('|').Append(F(s.SweepAngle)).Append('|')
                        .Append(s.Filled).Append('|').Append(F(s.Stroke.Width)).Append('|').Append(s.Stroke.Color).Append('|').Append(s.Stroke.Dash);
                    foreach (var p in s.Points) sb.Append('|').Append(F(p.X)).Append(',').Append(F(p.Y));
                    break;
                default:
                    sb.Append(DomainJson.Serialize(e));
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
        foreach (var f in Ordered(all.OfType<Folio>().Where(IsGeneratedFolio)))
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

    /// <summary>
    /// Plan complet. Les folios dessinés ne sont JAMAIS renumérotés : les folios générés prennent des numéros libres (dans le trou qui suit le
    /// folio choisi s'il est assez grand, sinon en fin de projet : <see cref="EndFolioResult.PlacedAtEnd"/>) ; les pages existantes gardent leur numéro.
    /// </summary>
    public static EndFolioResult Plan(IEnumerable<Entity> entities, EndFolioOptions o, IEndFolioSource source)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(source);
        var real = Snapshot.Index(entities);
        var L = o.Labels;

        var existing = Ordered(real.Values.OfType<Folio>().Where(IsGeneratedFolio)).GroupBy(f => EndFolioMarks.GroupOf(f)!).ToDictionary(g => g.Key, g => g.OrderBy(f => PageOf(f)).ToList());

        // modifications manuelles : refus ou détachement du groupe entier
        var modified = FindModified(real.Values);
        var detachGroups = modified.Select(m => m.Group).ToHashSet();
        if (modified.Count > 0 && !o.Detach)
            return new EndFolioResult(new GeneratedFolioPlan(default, default, default), modified, Array.Empty<ModifiedGeneratedFolio>(), Array.Empty<EntityId>(), Array.Empty<string>());

        // détachement : le folio et son contenu gardent leurs identifiants (références intactes) ; seul le contenu généré passe sur le calque « 0 »
        var virt = new Dictionary<EntityId, Entity>(real);
        var contentOf = real.Values.OfType<FolioEntity>().ToLookup(e => e.FolioId);
        foreach (var key in detachGroups)
        {
            var layer = LayerOf(OwnerOf(key));
            foreach (var f in existing[key])
            {
                virt[f.Id] = f with { Properties = f.Properties.Without(EndFolioMarks.GroupKey).Without(EndFolioMarks.HashKey).Without(EndFolioMarks.PageKey).Without(EndFolioMarks.TitleKey) };
                foreach (var e in contentOf[f.Id].Where(e => e.Layer == layer)) virt[e.Id] = e with { Layer = "0" };
            }
        }
        var alive = existing.Where(g => !detachGroups.Contains(g.Key)).ToDictionary(g => g.Key, g => g.Value);

        // groupes voulus
        var strips = real.Values.OfType<TerminalStrip>().OrderBy(s => s.Tag, StringComparer.Ordinal).ThenBy(s => s.Id.Value)
            .Where(s => real.Values.OfType<Terminal>().Any(t => t.StripId == s.Id)).ToList();
        var kinds = o.Update ? alive.Keys.Select(EndFolioMarks.KindOf).ToHashSet() : o.Kinds.Union(alive.Keys.Select(EndFolioMarks.KindOf)).ToHashSet();
        string FullKey(string baseKey)
        {
            if (alive.Keys.FirstOrDefault(k => EndFolioMarks.BaseOf(k) == baseKey) is { } a) return a;
            for (int n = 0; ; n++)
            {
                var key = n == 0 ? baseKey : $"{baseKey}~{n}";
                if (!virt.ContainsKey(FolioId(OwnerOf(key), 1))) return key;
            }
        }
        var wanted = new List<Group>();
        if (kinds.Contains(EndFolioKind.Cover)) wanted.Add(new Group(FullKey("cover"), EndFolioKind.Cover, L.Cover, null));
        if (kinds.Contains(EndFolioKind.Summary)) wanted.Add(new Group(FullKey("summary"), EndFolioKind.Summary, L.Summary, null));
        if (kinds.Contains(EndFolioKind.TerminalPlan))
            wanted.AddRange(strips.Select(s => new Group(FullKey("terminal:" + s.Id), EndFolioKind.TerminalPlan, $"{L.TerminalPlan} {s.Tag}".TrimEnd(), s)));
        if (kinds.Contains(EndFolioKind.Bom)) wanted.Add(new Group(FullKey("bom"), EndFolioKind.Bom, L.Bom, null));
        if (kinds.Contains(EndFolioKind.Cables)) wanted.Add(new Group(FullKey("cables"), EndFolioKind.Cables, L.Cables, null));
        if (kinds.Contains(EndFolioKind.Wires)) wanted.Add(new Group(FullKey("wires"), EndFolioKind.Wires, L.Wires, null));
        var wantedKeys = wanted.Select(g => g.Key).ToHashSet();
        var allKeys = wanted.Select(g => g.Key).Concat(alive.Keys.Where(k => !wantedKeys.Contains(k))).ToList();

        // format : demandé, sinon celui des folios déjà générés, sinon A3 paysage
        var firstPage = alive.Values.FirstOrDefault(v => v.Count > 0)?[0];
        var fmt = o.Format ?? (firstPage != null ? new GeneratedFolioOptions(firstPage.Width, firstPage.Height) : new GeneratedFolioOptions());
        int rowsPerPage = EndFolioDrawing.RowsPerPage(fmt);
        if (wanted.Any(g => g.Kind is not (EndFolioKind.TerminalPlan or EndFolioKind.Cover)) && rowsPerPage < 2)
            throw new ArgumentException($"format de folio trop petit pour un tableau : {fmt.Width} × {fmt.Height}, ligne {fmt.RowHeight} ({rowsPerPage} ligne(s) par page, 2 au moins)", nameof(o));

        var pages = allKeys.ToDictionary(k => k, k => wantedKeys.Contains(k) ? (alive.TryGetValue(k, out var g) ? g.Count : 1) : 0);
        var groupOfFolio = alive.SelectMany(g => g.Value.Select(f => (f.Id, g.Key))).ToDictionary(x => x.Id, x => x.Key);
        var drawn = Ordered(virt.Values.OfType<Folio>().Where(f => !groupOfFolio.ContainsKey(f.Id)));
        var summaryKey = wanted.FirstOrDefault(g => g.Kind == EndFolioKind.Summary)?.Key;
        ConnectionReport? connections = null;

        for (int iteration = 0; iteration < MaxIterations; iteration++)
        {
            if (summaryKey != null)
            {
                // le sommaire liste tous les folios, lui compris : plus petit s tel que s·P ≥ M + s, soit s = ⌈M / (P − 1)⌉
                int m = drawn.Count + wanted.Where(g => g.Key != summaryKey).Sum(g => pages[g.Key]);
                pages[summaryKey] = Math.Max(1, (m + rowsPerPage - 2) / (rowsPerPage - 1));
            }
            var layout = Layout(drawn, virt, alive, wanted, pages, o, fmt);
            var work = new Dictionary<EntityId, Entity>(virt);
            foreach (var f in layout.Drawn) work[f.Id] = f;
            foreach (var f in layout.Folios) work[f.Id] = f;
            var list = work.Values.ToList();
            var index = Snapshot.Index(list);
            connections ??= wanted.Any(g => g.Kind is EndFolioKind.TerminalPlan or EndFolioKind.Wires) ? source.Connections(list) : null;
            var allFolios = layout.Drawn.Concat(layout.Folios).ToList();
            var info = index.Values.OfType<ProjectInfo>().FirstOrDefault();
            var numbering = FolioNumbering.Of(info);
            var typeOf = allFolios.ToDictionary(f => f.Id, f => layout.GroupOf.TryGetValue(f.Id, out var gk) ? GroupLabel(EndFolioMarks.KindOf(gk), L) : L.KindName(f.Kind));

            var counts = new Dictionary<string, int>();
            var plans = new List<GeneratedFolioPlan>();
            var skipped = new List<string>();
            foreach (var key in allKeys)
            {
                var owner = OwnerOf(key);
                var g = wanted.FirstOrDefault(x => x.Key == key);
                var b = new PageBuilder(owner, LayerOf(owner), KindOfGroup(g?.Kind), fmt);
                b.TitlesLike(_ => false);   // le titre d'une page existante est décidé par Layout (titre saisi conservé)
                int n = 0;
                if (g != null)
                {
                    switch (g.Kind)
                    {
                        case EndFolioKind.Cover: n = EndFolioDrawing.DrawCover(b, info, g.Label, L, o.Today); break;
                        case EndFolioKind.Summary: n = EndFolioDrawing.DrawTable(b, g.Label, g.Label, SummaryTable(allFolios, typeOf, L, numbering), allowEmpty: true); break;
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
                return Finish(real, work, plans, layout, skipped, modified, detachGroups.Count > 0);
            pages = counts;
        }
        throw new InvalidOperationException("pagination des folios générés instable");
    }

    private static FolioKind KindOfGroup(EndFolioKind? k) => k switch { EndFolioKind.TerminalPlan => FolioKind.Terminal, EndFolioKind.Cover => FolioKind.Cover, _ => FolioKind.Bom };

    private static string GroupLabel(EndFolioKind k, EndFolioLabels l) => k switch
    {
        EndFolioKind.Cover => l.Cover, EndFolioKind.Summary => l.Summary, EndFolioKind.TerminalPlan => l.TerminalPlan, EndFolioKind.Bom => l.Bom, EndFolioKind.Cables => l.Cables, _ => l.Wires,
    };

    private sealed record LayoutResult(List<Folio> Folios, Dictionary<EntityId, string> GroupOf, bool PlacedAtEnd, List<Folio> Drawn);

    /// <summary>Numéros des folios générés : pages existantes inchangées, nouvelles pages dans les numéros libres, jamais de renumérotation d'un folio dessiné.</summary>
    private static LayoutResult Layout(List<Folio> drawn, Dictionary<EntityId, Entity> virt, Dictionary<string, List<Folio>> alive, List<Group> wanted, Dictionary<string, int> pages,
        EndFolioOptions o, GeneratedFolioOptions fmt)
    {
        var genGroup = new Dictionary<EntityId, string>();
        var result = new List<Folio>();
        var used = drawn.Select(f => f.Number).ToHashSet();
        Folio Page(Group g, int k, int n, int number)
        {
            var id = FolioId(OwnerOf(g.Key), k);
            var title = g.Kind == EndFolioKind.Cover ? g.Label : PageTitle(g.Label, k, n);
            var name = g.Kind == EndFolioKind.Cover ? g.Label : $"{(g.Strip != null ? g.Strip.Tag : g.Label)} {k}/{n}";
            var kind = KindOfGroup(g.Kind);
            genGroup[id] = g.Key;
            var existingFolio = virt.GetValueOrDefault(id) as Folio;
            var props = existingFolio?.Properties ?? ValueMap.Empty;
            // titre saisi par l'utilisateur (différent du dernier titre généré) : conservé
            bool mine = existingFolio == null || existingFolio.Title.Trim().Length == 0 || (props.TryGetValue(EndFolioMarks.TitleKey, out var old) && old == existingFolio.Title);
            props = props.With(EndFolioMarks.GroupKey, g.Key).With(EndFolioMarks.PageKey, k.ToString(CultureInfo.InvariantCulture)).With(EndFolioMarks.TitleKey, title);
            var folio = existingFolio ?? new Folio { Id = id };
            return folio with { Name = name, Title = mine ? title : folio.Title, Kind = kind, Width = fmt.Width, Height = fmt.Height, Number = number, Properties = props };
        }

        var needs = new List<(Group G, int From)>();
        foreach (var g in wanted)
        {
            int n = pages[g.Key];
            var old = alive.GetValueOrDefault(g.Key) ?? new List<Folio>();
            int kept = Math.Min(old.Count, n);
            for (int k = 1; k <= kept; k++) { result.Add(Page(g, k, n, old[k - 1].Number)); used.Add(old[k - 1].Number); }
            if (n > kept) needs.Add((g, kept + 1));
        }
        bool atEnd = false;
        List<int>? Free(int after, int count)
        {
            int limit = used.Where(x => x > after).DefaultIfEmpty(int.MaxValue).Min();
            var list = new List<int>();
            for (long x = (long)after + 1; x < limit && list.Count < count; x++) if (!used.Contains((int)x)) list.Add((int)x);
            return list.Count == count ? list : null;
        }
        List<int> End(int count)
        {
            int max = used.Count == 0 ? 0 : used.Max();
            return Enumerable.Range(max + 1, count).ToList();
        }

        // pages ajoutées à un groupe existant : à la suite de sa dernière page si les numéros sont libres
        foreach (var (g, from) in needs.Where(x => alive.ContainsKey(x.G.Key)))
        {
            int n = pages[g.Key], cnt = n - from + 1;
            int last = alive[g.Key].Max(f => f.Number);
            var nums = Free(last, cnt) ?? End(cnt);
            for (int i = 0; i < cnt; i++) { result.Add(Page(g, from + i, n, nums[i])); used.Add(nums[i]); }
        }
        // nouveaux groupes : après le folio choisi (ou le bloc existant en mise à jour) si le trou est assez grand, sinon en fin de projet
        var fresh = needs.Where(x => !alive.ContainsKey(x.G.Key)).ToList();
        if (fresh.Count > 0)
        {
            int total = fresh.Sum(x => pages[x.G.Key]);
            List<int>? nums = null;
            if (o.Update && result.Count > 0) nums = Free(result.Max(f => f.Number), total);
            else if (o.After is { } a && virt.GetValueOrDefault(a) is Folio af)
            {
                int after = genGroup.TryGetValue(af.Id, out var agroup) ? result.Where(f => genGroup[f.Id] == agroup).Max(f => f.Number) : af.Number;
                nums = Free(after, total);
                atEnd = nums == null;
            }
            nums ??= End(total);
            int at = 0;
            foreach (var (g, _) in fresh)
                for (int k = 1; k <= pages[g.Key]; k++) { result.Add(Page(g, k, pages[g.Key], nums[at])); used.Add(nums[at++]); }
        }
        return o.Renumber ? Renumbered(drawn, result, genGroup, atEnd, o.SortSections ? FolioNumbering.Of(virt.Values.OfType<ProjectInfo>().FirstOrDefault()) : null)
            : new LayoutResult(result, genGroup, atEnd, drawn);
    }

    /// <summary>
    /// Dossier complet : tous les folios classés par section (garde, sommaire, schémas…), les folios dessinés avant les folios générés d'une même
    /// section, puis numérotés 1…n. Ordre stable : relancer le plan sur son résultat ne change rien.
    /// </summary>
    private static LayoutResult Renumbered(List<Folio> drawn, List<Folio> generated, Dictionary<EntityId, string> genGroup, bool atEnd, FolioNumbering? sortBy = null)
    {
        var order = drawn.Select(f => (F: f, Gen: 0, Rank: 0)).Concat(generated.Select((f, i) => (F: f, Gen: 1, Rank: i))).ToList();
        var sections = FolioSections.Order(order.Select(x => x.F)).Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i, StringComparer.Ordinal);
        int n = 0;
        var numbers = new Dictionary<EntityId, int>();
        // tri facultatif : dans une section, les folios dessinés suivent leur numéro affiché (ordre naturel : 2 avant 10), le départage reste l'ordre actuel
        var labelOf = sortBy is { } nb ? order.ToDictionary(x => x.F.Id, x => nb.Label(x.F)) : null;
        var comparer = Comparer<string>.Create(FolioNumbering.CompareLabels);
        var sorted = order.Select((x, i) => (x, i)).OrderBy(t => sections[FolioSections.Of(t.x.F)]).ThenBy(t => t.x.Gen);
        var ordered = labelOf == null ? sorted.ThenBy(t => t.x.Rank).ThenBy(t => t.i)
            : sorted.ThenBy(t => t.x.Gen == 0 ? labelOf[t.x.F.Id] : "", comparer).ThenBy(t => t.x.Rank).ThenBy(t => t.i);
        foreach (var x in ordered)
            numbers[x.x.F.Id] = ++n;
        return new LayoutResult(generated.Select(f => f with { Number = numbers[f.Id] }).ToList(), genGroup, atEnd, drawn.Select(f => f with { Number = numbers[f.Id] }).ToList());
    }

    private static EndFolioResult Finish(Dictionary<EntityId, Entity> real, Dictionary<EntityId, Entity> work, List<GeneratedFolioPlan> plans, LayoutResult layout,
        List<string> skipped, IReadOnlyList<ModifiedGeneratedFolio> modified, bool detached)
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
        foreach (var f in layout.Folios)
        {
            if (!target.TryGetValue(f.Id, out var cur) || cur is not Folio tf) continue;
            var layer = LayerOf(OwnerOf(layout.GroupOf[f.Id]));
            target[f.Id] = tf with
            {
                Properties = tf.Properties.With(EndFolioMarks.HashKey, ContentHash(byFolio[f.Id].Where(e => e.Layer == layer))),
                Number = f.Number,
            };
            final.Add(f.Id);
        }

        var added = target.Values.Where(e => !real.ContainsKey(e.Id)).OrderBy(e => e is Folio ? 0 : 1).ThenBy(e => e is Folio fo ? fo.Number : 0).ThenBy(e => e.Id.Value).ToList();
        var updated = target.Values.Where(e => real.TryGetValue(e.Id, out var r) && !r.Equals(e)).OrderBy(e => e.Id.Value).ToList();
        var removed = real.Values.Where(e => !target.ContainsKey(e.Id)).OrderBy(e => e is Folio ? 1 : 0).ThenBy(e => e.Id.Value).Select(e => e.Id).ToList();
        return new EndFolioResult(new GeneratedFolioPlan(added.ToValueList(), updated.ToValueList(), removed.ToValueList()), Array.Empty<ModifiedGeneratedFolio>(),
            detached ? modified : Array.Empty<ModifiedGeneratedFolio>(), final, skipped, layout.PlacedAtEnd);
    }

    // ---------------------------------------------------------------------------------------------------------------- tableaux

    private static EndTable SummaryTable(IReadOnlyList<Folio> folios, IReadOnlyDictionary<EntityId, string> typeOf, EndFolioLabels l, FolioNumbering numbering) => new(
        new[] { l.FolioNumber, l.Designation, l.Section, l.Kind, l.Revision }, new[] { true, false, false, true, true }, new[] { 10, 80, 22, 24, 10 },
        Ordered(folios).Select(f => (IReadOnlyList<string>)new[]
            { numbering.Label(f), f.Title.Trim().Length > 0 ? f.Title.Trim() : f.Name, l.SectionName(FolioSections.Of(f)),
              typeOf.GetValueOrDefault(f.Id) ?? l.KindName(f.Kind), f.Revision }).ToList());

    private static string Cell(ReportTable t, ReportRow r, string field)
    {
        for (int i = 0; i < t.Columns.Count; i++)
            if (t.Columns[i].Field == field) return r.Cells[i].Text;
        return "";
    }

    /// <summary>Découpe « K1, K2, … » en lignes d'au plus <paramref name="width"/> caractères, à la virgule : aucun repère n'est tronqué.</summary>
    internal static List<string> Wrap(string tags, int width)
    {
        var lines = new List<string>();
        var current = new StringBuilder();
        foreach (var part in tags.Split(", ", StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.Length > 0 && current.Length + part.Length + 2 > width) { lines.Add(current.ToString() + ","); current.Clear(); }
            if (current.Length > 0) current.Append(", ");
            current.Append(part);
        }
        lines.Add(current.ToString());
        return lines;
    }

    /// <summary>Nomenclature : une ligne par article ; les repères complets passent sur plusieurs lignes dans leur colonne.</summary>
    private static EndTable BomTable(ReportTable t, EndFolioLabels l)
    {
        const int tagWidth = 36;
        var rows = new List<IReadOnlyList<string>>();
        var continued = new List<bool>();
        foreach (var r in t.Rows)
        {
            var lines = Wrap(Cell(t, r, "tags"), tagWidth);
            var designation = Cell(t, r, "designation");
            if (designation.Length == 0 && Cell(t, r, "status").Length > 0 && !Cell(t, r, "status").StartsWith("obsol", StringComparison.Ordinal)) designation = l.Unknown;
            var quantity = Cell(t, r, "quantity") + (Cell(t, r, "unit") == "m" ? " m" : "");
            rows.Add(new[] { lines[0], Cell(t, r, "folio"), designation, Cell(t, r, "reference"), Cell(t, r, "manufacturer"), quantity });
            continued.Add(false);
            foreach (var extra in lines.Skip(1)) { rows.Add(new[] { extra, "", "", "", "", "" }); continued.Add(true); }
        }
        return new EndTable(new[] { l.Tag, l.Folio, l.Designation, l.Reference, l.Manufacturer, l.Quantity }, new[] { false, true, false, false, false, true },
            new[] { 44, 14, 60, 22, 22, 12 }, rows, continued);
    }

    private static EndTable CableTable(ReportTable t, EndFolioLabels l) => new(
        new[] { l.Tag, l.TypeSection, l.Cores, l.Length, l.Origin, l.Destination }, new[] { false, false, true, true, false, false }, new[] { 20, 28, 8, 12, 28, 28 },
        t.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            Cell(t, r, "tag"), $"{Cell(t, r, "type")} {Cell(t, r, "designation")}".Trim(), Cell(t, r, "cores"),
            Cell(t, r, "length") is var len && decimal.TryParse(len, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v == 0 ? "" : Cell(t, r, "length"),
            Cell(t, r, "from"), Cell(t, r, "to"),
        }).ToList());

    /// <summary>
    /// Repères de fils : un fil par numéro. Origine = extrémité la plus en amont du schéma (folio, colonne, rangée), destination = la suivante
    /// (« … (+n) » au-delà) ; un repère inconnu s'écrit « — » ; section/couleur de l'âme du câble, sinon du type de fil.
    /// </summary>
    private static EndTable WireTable(Dictionary<EntityId, Entity> all, ConnectionReport connections, EndFolioLabels l)
    {
        var ends = new Dictionary<string, Dictionary<string, (int Folio, int Col, int Row)>>(StringComparer.Ordinal);
        (int, int, int) LocationOf(NodeRef? node)
        {
            if (node is not { } nr || all.GetValueOrDefault(nr.Entity) is not SymbolInstance s) return (int.MaxValue, 0, 0);
            var loc = FolioGrid.Locate(all.GetValueOrDefault(s.FolioId) as Folio, s.FolioId, s.Position);
            return (loc.FolioNumber, loc.Column, loc.Row);
        }
        foreach (var r in connections.Components.Concat(connections.Strips).SelectMany(x => x.Rows).Where(r => r.WireNumber.Length > 0))
        {
            if (!ends.TryGetValue(r.WireNumber, out var set)) ends[r.WireNumber] = set = new Dictionary<string, (int, int, int)>(StringComparer.Ordinal);
            foreach (var (name, node) in new[] { (r.From, r.Source), (r.To, r.Target) })
            {
                var clean = EndFolioDrawing.Clean(name);
                if (clean.Length == 0 || clean == "—") continue;
                var loc = LocationOf(node);
                if (!set.TryGetValue(clean, out var prev) || loc.CompareTo(prev) < 0) set[clean] = loc;
            }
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
            var set = ends.GetValueOrDefault(g.Key)?.OrderBy(e => e.Value).ThenBy(e => e.Key, StringComparer.Ordinal).Select(e => e.Key).ToList() ?? new List<string>();
            var dest = set.Count < 2 ? "—" : set.Count == 2 ? set[1] : $"{set[1]} … (+{set.Count - 2})";
            rows.Add(new[]
            {
                g.Key, set.Count > 0 ? set[0] : "—", dest,
                string.Join(" / ", new[] { section is > 0 ? $"{CableCheck.Mm(section.Value)} mm²" : "", color }.Where(s => s.Length > 0)),
                cable == null || core == null ? "" : $"{cable.Tag.Trim()}.{core.Index.ToString(CultureInfo.InvariantCulture)}",
                string.Join(", ", g.Select(FolioNumber).Where(n => n > 0).Distinct().Order().Select(n => n.ToString(CultureInfo.InvariantCulture))),
            });
        }
        return new EndTable(new[] { l.WireNumber, l.Origin, l.Destination, l.SectionColor, l.Cable, l.Folio }, new[] { false, false, false, false, false, true },
            new[] { 22, 34, 34, 22, 18, 14 }, rows);
    }
}
