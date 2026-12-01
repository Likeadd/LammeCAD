using System.Globalization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Exchange;

/// <summary>
/// Planificateur d'import de listes (ADR-0012 § 2, 4-6). Fonction pure : aucune écriture, aucune horloge, aucun aléa hors
/// <see cref="ImportOptions.Seed"/>. Une ligne de données ↔ exactement un <see cref="ImportRow"/>.
/// </summary>
public static class ImportPlanner
{
    public static ImportPlan Plan(TabularTable table, ImportOptions o, IEnumerable<Entity> entities, IArticleCatalog? catalog, ISymbolCatalog? symbols)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(entities);
        if (o.Kind == ExchangeKind.Articles)
            return PlanArticles(table, o, catalog ?? throw new ArgumentException("un catalogue est requis pour importer des articles", nameof(catalog)), symbols);
        var all = new Dictionary<EntityId, Entity>();
        foreach (var e in entities)
        {
            if (e == null) throw new ArgumentException("entité nulle", nameof(entities));
            if (!all.TryAdd(e.Id, e)) throw new ArgumentException($"identifiant d'entité en double : {e.Id}", nameof(entities));
        }
        return new EntityPlanner(table, o, all, catalog, symbols).Run();
    }

    /// <summary>Plan d'import d'articles (aucune écriture).</summary>
    /// <param name="table">Table lue.</param><param name="o">Options.</param><param name="catalog">Catalogue courant.</param>
    /// <param name="symbols">Bibliothèque de symboles : sert à avertir (<c>article.symbol-unknown</c>) des clés de symbole ou de canal inconnues ; nul : aucun contrôle.</param>
    public static ImportPlan PlanArticles(TabularTable table, ImportOptions o, IArticleCatalog catalog, ISymbolCatalog? symbols = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(catalog);
        return new ArticlePlanner(table, o with { Kind = ExchangeKind.Articles }, catalog, symbols).Run();
    }

    // ------------------------------------------------------------------ commun

    internal static string Canon(string field, string s)
    {
        var t = ExchangeText.Nfc((s ?? "").Trim());
        return field == "location" ? LayoutText.NormalizeLocation(t) : t;
    }

    internal static ImportMessage Msg(int line, string column, ImportSeverity sev, string code, string text) => new(line, column, sev, code, text);

    internal sealed class ParsedRow
    {
        public int Line;
        public readonly Dictionary<string, string> V = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> Attr = new(StringComparer.Ordinal);
        public bool Bad;
        public EntityId? Id;
        public string Cell(string f) => V.GetValueOrDefault(f, "");
        public bool Has(string f) => V.ContainsKey(f);
    }

    internal sealed record ParseOutput(List<ParsedRow> Rows, int Blank, ColumnMapping Mapping, List<ImportMessage> Messages);

    internal static ParseOutput Parse(ExchangeKind kind, TabularTable table, ValueMap overrides)
    {
        var mapping = ExchangeSchema.Map(kind, table.Header, overrides);
        var msgs = new List<ImportMessage>(table.Source.ReadMessages);
        msgs.AddRange(mapping.Messages);
        var rows = new List<ParsedRow>();
        int blank = 0;
        if (mapping.HasBlockingError) return new ParseOutput(rows, 0, mapping, msgs);
        var cols = ExchangeSchema.Columns(kind);
        foreach (var line in table.Rows)
        {
            if (line.Cells.All(c => string.IsNullOrWhiteSpace(c))) { blank++; continue; }
            var r = new ParsedRow { Line = line.Line };
            string At(int col) => col >= 0 && col < line.Cells.Count ? line.Cells[col] ?? "" : "";
            for (int i = 0; i < cols.Count; i++)
                if (mapping.FieldToColumn[i] is { } col) ParseCell(r, cols[i], At(col), msgs);
            foreach (var a in mapping.Attributes)
            {
                var c = new ExchangeColumn("attr." + a.Name, ExchangeSchema.AttributeHeaderPrefix + a.Name, ValueList<string>.Empty, ExchangeValueKind.Text, false, true, true,
                    ExchangeSchema.MaxText, null, null, null);
                var t = ExchangeValue.Text(At(a.Column), c);
                Add(r, t.Messages, c, msgs);
                if (t.Ok && !t.Blank) r.Attr[a.Name] = t.Value!;
            }
            rows.Add(r);
        }
        return new ParseOutput(rows, blank, mapping, msgs);
    }

    private static void Add(ParsedRow r, ValueList<ImportMessage> ms, ExchangeColumn c, List<ImportMessage> sink)
    {
        foreach (var m in ms)
        {
            sink.Add(m with { Line = r.Line, Column = m.Column.Length > 0 ? m.Column : c.Header });
            if (m.Severity == ImportSeverity.Error) r.Bad = true;
        }
    }

    private static void Fail(ParsedRow r, ExchangeColumn c, string code, string text, List<ImportMessage> sink)
    {
        sink.Add(Msg(r.Line, c.Header, ImportSeverity.Error, code, text));
        r.Bad = true;
    }

    private static void ParseCell(ParsedRow r, ExchangeColumn c, string cell, List<ImportMessage> sink)
    {
        switch (c.Kind)
        {
            case ExchangeValueKind.Id:
            {
                var t = cell.Trim();
                if (t.Length == 0) return;
                if (t.Length > 64 || !Guid.TryParse(t, out var g)) Fail(r, c, "row.id-unknown", $"identifiant illisible « {(t.Length > 40 ? t[..40] + "…" : t)} »", sink);
                else r.Id = new EntityId(g);
                return;
            }
            case ExchangeValueKind.Integer or ExchangeValueKind.Length3 or ExchangeValueKind.Meters3 or ExchangeValueKind.Section3
                or ExchangeValueKind.Kilograms3 or ExchangeValueKind.Money6:
            {
                var n = ExchangeValue.Number(cell, c);
                Add(r, n.Messages, c, sink);
                if (n.Ok && !n.Blank)
                    r.V[c.Field] = c.Kind == ExchangeValueKind.Integer ? n.Value.ToString("0", CultureInfo.InvariantCulture)
                        : c.Kind == ExchangeValueKind.Money6 ? ExchangeFields.Num(n.Value, FieldKind.UnitPrice) : ExchangeFields.Num(n.Value);
                return;
            }
            case ExchangeValueKind.Bool:
            {
                var b = ExchangeValue.Bool(cell);
                Add(r, b.Messages, c, sink);
                if (b.Ok && !b.Blank) r.V[c.Field] = ExchangeFields.YesNo(b.Value);
                return;
            }
            case ExchangeValueKind.Enum:
            {
                if (c.EnumType == nameof(TerminalKind))
                {
                    var e = ExchangeValue.Enum<TerminalKind>(cell);
                    Add(r, e.Messages, c, sink);
                    if (e.Ok && !e.Blank) r.V[c.Field] = ExchangeLabels.Of(e.Value);
                }
                else
                {
                    var e = ExchangeValue.Enum<ArticleUnit>(cell);
                    Add(r, e.Messages, c, sink);
                    if (e.Ok && !e.Blank) r.V[c.Field] = ExchangeLabels.Of(e.Value);
                }
                return;
            }
            default:
            {
                var t = ExchangeValue.Text(cell, c);
                Add(r, t.Messages, c, sink);
                if (!t.Ok || t.Blank) return;
                var v = t.Value!;
                if (c.Field == "location")
                {
                    var n = LayoutText.NormalizeLocation(v);
                    if (n != v) sink.Add(Msg(r.Line, c.Header, ImportSeverity.Info, "value.normalized", "« + » de tête retiré"));
                    if (n.Length == 0) return;
                    v = n;
                }
                if (c.Kind == ExchangeValueKind.ArticleRef && ArticleRefText.Parse(v).Errors is { Count: > 0 } errs)
                {
                    Fail(r, c, "value.article-ref", string.Join(" ; ", errs), sink);
                    return;
                }
                if (c.Kind == ExchangeValueKind.Url && !(Uri.TryCreate(v, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                        && uri.UserInfo.Length == 0 && !v.Any(char.IsWhiteSpace)))
                {
                    Fail(r, c, "value.url", $"« {c.Header} » : URL http(s) absolue attendue", sink);
                    return;
                }
                r.V[c.Field] = v;
                return;
            }
        }
    }

    internal static EntityId Derived(Guid seed, string kind, string naturalKey) =>
        DerivedId.Of(new EntityId(seed), kind + ":" + CatalogText.Fold(naturalKey));

    internal static string FileMessage(string code) => code;

    internal static ImportPlan Finish(ExchangeKind kind, ImportOptions o, List<ImportRow> rows, List<ImportMessage> msgs, IEnumerable<Entity> added,
        IEnumerable<EntityChange> updated, IEnumerable<Entity> removed, IEnumerable<Article> upserts, IEnumerable<Article?> before, int blank)
    {
        msgs.Sort(ExchangeSchema.CompareMessages);
        var addedList = added.ToList();
        if (addedList.Select(e => e.Id).Distinct().Count() != addedList.Count)
            throw new InvalidOperationException("le plan d'import contient deux entités de même identifiant");
        added = addedList;
        return new ImportPlan(kind, o, rows.OrderBy(r => r.Line).ToValueList(), msgs.Distinct().ToValueList(),
            added.OrderBy(e => e.Id.Value).ToValueList(), updated.OrderBy(u => u.Before.Id.Value).ToValueList(), upserts.ToValueList(), before.ToValueList())
        {
            Removed = removed.OrderBy(e => e.Id.Value).ToValueList(),
            BlankLines = blank,
        };
    }

    // ------------------------------------------------------------------ brouillon de ligne (équipements, bornes, câbles)

    private sealed class Draft
    {
        public required ParsedRow P;
        public string Key = "";
        public RowAction Action = RowAction.Unchanged;
        public EntityId? Subject;
        public readonly List<FieldChange> Changes = new();
        public Entity? Before, After;
        public readonly List<Entity> New = new();
        public readonly List<Entity> Removed = new();
        public readonly List<(string Field, string Value)> Bulk = new();
        public string? NeedStrip;
        public bool Rejected;
        public bool BulkPending;
        public int Line => P.Line;
    }

    private sealed class EntityPlanner
    {
        private readonly TabularTable _table;
        private readonly ImportOptions _o;
        private readonly Dictionary<EntityId, Entity> _all;
        private readonly IArticleCatalog? _catalog;
        private readonly ISymbolCatalog? _symbols;
        private readonly List<ImportMessage> _msgs = new();
        private readonly List<Draft> _drafts = new();
        private readonly Dictionary<string, TerminalStrip> _createdStrips = new(StringComparer.Ordinal);
        private Dictionary<string, List<TerminalStrip>>? _stripsByTag;
        private Dictionary<EntityId, List<Terminal>>? _termsByStrip;
        private Dictionary<string, List<Cable>>? _cablesByTag;
        private Dictionary<EntityId, List<CableCore>>? _coresByCable;
        private Dictionary<string, List<EntityId>>? _linkByTag;

        public EntityPlanner(TabularTable table, ImportOptions o, Dictionary<EntityId, Entity> all, IArticleCatalog? catalog, ISymbolCatalog? symbols)
        {
            _table = table; _o = o; _all = all; _catalog = catalog; _symbols = symbols;
        }

        private void Err(Draft d, string code, string text, string column = "")
        {
            _msgs.Add(Msg(d.Line, column, ImportSeverity.Error, code, text));
            d.Rejected = true;
        }

        private void Info(Draft d, string code, string text, string column = "", ImportSeverity sev = ImportSeverity.Info) =>
            _msgs.Add(Msg(d.Line, column, sev, code, text));

        public ImportPlan Run()
        {
            var parsed = Parse(_o.Kind, _table, _o.ColumnOverrides);
            _msgs.AddRange(parsed.Messages);
            var rows = new List<ImportRow>();
            // lignes refusées par la lecture (formule) : une ligne d'aperçu rejetée chacune
            var seen = parsed.Rows.Select(r => r.Line).ToHashSet();
            var tableLines = _table.Rows.Select(r => r.Line).ToHashSet();
            foreach (var l in _table.Source.ReadMessages.Where(m => m.Line > 0 && m.Severity == ImportSeverity.Error).Select(m => m.Line).Distinct())
                if (!seen.Contains(l) && !tableLines.Contains(l)) rows.Add(new ImportRow(l, RowAction.Rejected, "", null, ValueList<FieldChange>.Empty));
            if (parsed.Mapping.HasBlockingError)
            {
                foreach (var line in _table.Rows) rows.Add(new ImportRow(line.Line, RowAction.Rejected, "", null, ValueList<FieldChange>.Empty));
                return Finish(_o.Kind, _o, rows, _msgs, [], [], [], [], [], 0);
            }
            if (parsed.Rows.Count == 0 && parsed.Blank >= 0 && rows.Count == 0)
                _msgs.Add(Msg(0, "", ImportSeverity.Info, "file.no-rows", "aucune ligne de données"));

            foreach (var p in parsed.Rows)
            {
                var d = new Draft { P = p };
                _drafts.Add(d);
                if (p.Bad) { d.Rejected = true; continue; }
                switch (_o.Kind)
                {
                    case ExchangeKind.Components: ResolveComponent(d); break;
                    case ExchangeKind.Terminals: ResolveTerminal(d); break;
                    default: ResolveCable(d); break;
                }
            }
            CheckDuplicates();
            CheckCreatedStrips();
            RunBulk();
            ApplyModes();

            // validation sur l'état résultant, jusqu'à stabilité
            // point fixe : chaque passe qui renvoie vrai rejette au moins une ligne acceptée (au plus N passes)
            while (ValidateResult()) { }

            return Assemble(rows, parsed.Blank);
        }

        // -------------------------------------------------------------- équipements

        private IReadOnlyList<(string Tag, Component? Component, Device? Device, EntityId Id)>? _equipment;
        private Dictionary<string, List<(string Tag, Component? Component, Device? Device, EntityId Id)>>? _equipmentByTag;

        private Dictionary<string, List<(string Tag, Component? Component, Device? Device, EntityId Id)>> EquipmentByTag
        {
            get
            {
                if (_equipmentByTag != null) return _equipmentByTag;
                _equipment = ExchangeTables.Equipment(_all.Values, _symbols);
                return _equipmentByTag = _equipment.GroupBy(e => e.Tag, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            }
        }

        private void ResolveComponent(Draft d)
        {
            var p = d.P;
            var tag = p.Cell("tag");
            d.Key = tag;
            Component? existing = null;
            Device? deviceOnly = null;
            if (p.Id is { } id)
            {
                if (_all.GetValueOrDefault(id) is not Component c) { Err(d, "row.id-unknown", "cet identifiant ne désigne aucun équipement du projet", "Identifiant"); return; }
                existing = c;
                if (tag.Length == 0) d.Key = c.Tag.Trim();
            }
            else
            {
                if (tag.Length == 0) { Err(d, "row.key-missing", "repère de l'équipement manquant", "Repère"); return; }
                if (EquipmentByTag.TryGetValue(tag, out var list))
                {
                    if (list.Count > 1) { Err(d, "row.key-ambiguous", $"repère « {tag} » porté par {list.Count} équipements du projet"); return; }
                    existing = list[0].Component;
                    deviceOnly = list[0].Device is { Component: null } dv ? dv : null;
                }
            }

            if (existing != null)
            {
                d.Subject = existing.Id; d.Before = existing;
                if (p.Has("functionCode") && Canon("", p.Cell("functionCode")) != Canon("", existing.FunctionCode))
                    Info(d, "value.immutable", "« Code fonction » ne peut pas être modifié par import : ignoré", "Code fonction", ImportSeverity.Warning);
                var cells = new List<(string, string)>();
                if (p.Id != null && p.Has("tag")) cells.Add(("tag", tag));
                foreach (var f in new[] { "article", "description", "location" }) if (p.Has(f)) cells.Add((f, p.Cell(f)));
                foreach (var (n, v) in p.Attr) cells.Add(("attr." + n, v));
                foreach (var (f, v) in cells)
                    if (Canon(f, BulkEdit.Read(existing, f) ?? "") != Canon(f, v)) d.Bulk.Add((f, v));
                d.Action = d.Bulk.Count > 0 ? RowAction.Update : RowAction.Unchanged;
                d.BulkPending = d.Bulk.Count > 0;
            }
            else if (deviceOnly != null)
            {
                var dv = ExchangeTables.ValuesOf(deviceOnly);
                bool same = true;
                if (p.Has("functionCode")) same = false;
                foreach (var f in new[] { "article", "description", "location" })
                    if (p.Has(f) && Canon(f, f switch { "article" => dv.Article, "description" => dv.Description, _ => dv.Location }) != Canon(f, p.Cell(f))) same = false;
                foreach (var (n, v) in p.Attr)
                    if (Canon("", dv.Attributes.TryGetValue(n, out var cur) ? cur : "") != Canon("", v)) same = false;
                if (same) { d.Action = RowAction.Unchanged; return; }
                CreateComponent(d, tag);
                Info(d, "row.component-for-device", $"équipement « {tag} » sans composant : un composant est créé");
            }
            else CreateComponent(d, tag);
        }

        private void CreateComponent(Draft d, string tag)
        {
            var p = d.P;
            var attrs = new List<KeyValuePair<string, string>>();
            if (p.Has("description")) attrs.Add(new(BulkEdit.Description, p.Cell("description")));
            if (p.Has("location")) attrs.Add(new(Tagging.TagEngine.LocationAttribute, p.Cell("location")));
            foreach (var (n, v) in p.Attr) attrs.Add(new(n, v));
            var c = new Component
            {
                Id = Derived(_o.Seed, "component", tag), Tag = tag, FunctionCode = p.Cell("functionCode"),
                ArticleRef = p.Has("article") ? p.Cell("article") : null, Attributes = new ValueMap(attrs),
            };
            d.Action = RowAction.Create; d.Subject = c.Id; d.New.Add(c); d.Key = tag;
            foreach (var f in new[] { "tag", "functionCode", "article", "description", "location" }) if (f == "tag" || p.Has(f)) d.Changes.Add(new FieldChange(f, "", f == "tag" ? tag : p.Cell(f)));
            foreach (var (n, v) in p.Attr) d.Changes.Add(new FieldChange("attr." + n, "", v));
        }

        // -------------------------------------------------------------- bornes

        private Dictionary<string, List<TerminalStrip>> StripsByTag => _stripsByTag ??= _all.Values.OfType<TerminalStrip>().Where(s => s.Tag.Trim().Length > 0)
            .GroupBy(s => s.Tag.Trim(), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        private Dictionary<EntityId, List<Terminal>> TermsByStrip => _termsByStrip ??= _all.Values.OfType<Terminal>().GroupBy(t => t.StripId).ToDictionary(g => g.Key, g => g.ToList());

        private void ResolveTerminal(Draft d)
        {
            var p = d.P;
            string stripTag = p.Cell("strip"), number = p.Cell("number");
            d.Key = $"{stripTag}:{number}";
            Terminal? existing = null;
            TerminalStrip? strip = null;
            if (p.Id is { } id)
            {
                if (_all.GetValueOrDefault(id) is not Terminal t) { Err(d, "row.id-unknown", "cet identifiant ne désigne aucune borne du projet", "Identifiant"); return; }
                existing = t;
                var ownStrip = _all.GetValueOrDefault(t.StripId) as TerminalStrip;
                d.Key = $"{(stripTag.Length > 0 ? stripTag : ownStrip?.Tag.Trim() ?? "")}:{(number.Length > 0 ? number : t.Number.Trim())}";
                if (stripTag.Length > 0 && !string.Equals(stripTag, ownStrip?.Tag.Trim(), StringComparison.Ordinal))
                {
                    var other = StripsByTag.TryGetValue(stripTag, out var sl) && sl.Count == 1 ? sl[0] : null;
                    var clash = other != null && number.Length > 0 && TermsByStrip.GetValueOrDefault(other.Id)?.Any(x => x.Id != t.Id && x.Number.Trim() == number) == true;
                    if (clash) Err(d, "row.id-key-conflict", $"l'identifiant désigne la borne {ownStrip?.Tag.Trim()}:{t.Number.Trim()} mais la clé « {stripTag}:{number} » désigne une autre borne");
                    else Err(d, "value.immutable", "« Bornier » ne peut pas être modifié par import", "Bornier");
                    return;
                }
            }
            else
            {
                if (stripTag.Length == 0 || number.Length == 0) { Err(d, "row.key-missing", "repère du bornier ou numéro de borne manquant", stripTag.Length == 0 ? "Bornier" : "Numéro"); return; }
                if (StripsByTag.TryGetValue(stripTag, out var list))
                {
                    if (list.Count > 1) { Err(d, "row.key-ambiguous", $"repère de bornier « {stripTag} » porté par {list.Count} borniers"); return; }
                    strip = list[0];
                    var found = TermsByStrip.GetValueOrDefault(strip.Id)?.Where(t => t.Number.Trim() == number).ToList();
                    if (found is { Count: > 1 }) { Err(d, "row.key-ambiguous", $"numéro « {number} » porté par {found.Count} bornes de {stripTag}"); return; }
                    existing = found is { Count: 1 } ? found[0] : null;
                }
                else if (_o.CreateMissingStrips)
                {
                    if (!_createdStrips.ContainsKey(stripTag))
                        _createdStrips[stripTag] = new TerminalStrip { Id = Derived(_o.Seed, "strip", stripTag), Tag = stripTag };
                    d.NeedStrip = stripTag;
                    Info(d, "row.parent-created", $"bornier « {stripTag} » créé", "Bornier");
                }
                else { Err(d, "row.parent-missing", $"bornier « {stripTag} » introuvable", "Bornier"); return; }
            }

            if (existing != null)
            {
                d.Subject = existing.Id; d.Before = existing;
                var after = existing;
                foreach (var f in new[] { "number", "kind", "order", "reserved" })
                {
                    if (!p.Has(f)) continue;
                    var old = ExchangeFields.Read(after, f) ?? "";
                    var nv = p.Cell(f);
                    if (Canon("", old) == Canon("", nv)) continue;
                    after = (Terminal?)ExchangeFields.Write(after, f, nv) ?? after;
                    d.Changes.Add(new FieldChange(f, old, nv));
                }
                foreach (var f in new[] { "levels", "bridge" })
                    if (p.Has(f) && Canon("", ExchangeFields.Read(existing, f) ?? "") != Canon("", p.Cell(f)))
                        Info(d, "value.immutable", $"« {(f == "levels" ? "Niveaux" : "Pont")} » ne peut pas être modifié par import : ignoré", f == "levels" ? "Niveaux" : "Pont", ImportSeverity.Warning);
                foreach (var f in new[] { "article" }) if (p.Has(f) && Canon(f, BulkEdit.Read(existing, f) ?? "") != Canon(f, p.Cell(f))) d.Bulk.Add((f, p.Cell(f)));
                foreach (var (n, v) in p.Attr) if (Canon("", BulkEdit.Read(existing, "attr." + n) ?? "") != Canon("", v)) d.Bulk.Add(("attr." + n, v));
                d.After = after;
                d.Action = d.Changes.Count > 0 || d.Bulk.Count > 0 ? RowAction.Update : RowAction.Unchanged;
                d.BulkPending = d.Bulk.Count > 0;
                return;
            }

            // création
            var sid = strip?.Id ?? _createdStrips[stripTag].Id;
            var levels = p.Cell("levels").Length > 0 ? p.Cell("levels").Split(';').Select(s => s.Trim()).ToList() : new List<string>();
            var bridges = p.Cell("bridge").Length > 0 ? p.Cell("bridge").Split(';').Select(s => s.Trim()).ToList() : new List<string>();
            int n2 = Math.Max(1, Math.Max(levels.Count, bridges.Count));
            if (n2 > 16) { Err(d, "value.range", "« Niveaux » : 16 niveaux au plus", "Niveaux"); return; }
            var lv = Enumerable.Range(0, n2).Select(i => new TerminalLevel { Name = i < levels.Count ? levels[i] : "", Bridge = i < bridges.Count ? bridges[i] : "" }).ToValueList();
            var kind = p.Has("kind") ? ExchangeValue.Enum<TerminalKind>(p.Cell("kind")).Value : TerminalKind.Feedthrough;
            var term = new Terminal
            {
                Id = Derived(_o.Seed, "terminal", stripTag + "\u001f" + number), StripId = sid, Number = number, Kind = kind, Levels = lv,
                Reserved = p.Cell("reserved") == ExchangeFields.Yes, ArticleRef = p.Has("article") ? p.Cell("article") : null,
                Order = p.Has("order") ? int.Parse(p.Cell("order"), CultureInfo.InvariantCulture) : int.MinValue,
                Attributes = new ValueMap(p.Attr.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value))),
            };
            d.Action = RowAction.Create; d.Subject = term.Id; d.New.Add(term);
            foreach (var f in new[] { "strip", "number", "kind", "order", "reserved", "levels", "bridge", "article" }) if (p.Has(f)) d.Changes.Add(new FieldChange(f, "", p.Cell(f)));
            foreach (var (n, v) in p.Attr) d.Changes.Add(new FieldChange("attr." + n, "", v));
        }

        // -------------------------------------------------------------- câbles

        private Dictionary<string, List<Cable>> CablesByTag => _cablesByTag ??= _all.Values.OfType<Cable>().Where(c => c.Tag.Trim().Length > 0)
            .GroupBy(c => c.Tag.Trim(), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        private Dictionary<EntityId, List<CableCore>> CoresByCable => _coresByCable ??= _all.Values.OfType<CableCore>().GroupBy(k => k.CableId)
            .ToDictionary(g => g.Key, g => g.OrderBy(k => k.Index).ThenBy(k => k.Id.Value).ToList());

        private Dictionary<string, List<EntityId>> LinkByTag
        {
            get
            {
                if (_linkByTag != null) return _linkByTag;
                var d = new Dictionary<string, List<EntityId>>(StringComparer.Ordinal);
                foreach (var e in _all.Values)
                {
                    var t = e switch { TerminalStrip s => s.Tag, Component c => c.Tag, PlcDevice p => p.Tag, _ => null };
                    if (t == null || t.Trim().Length == 0) continue;
                    if (!d.TryGetValue(t.Trim(), out var l)) d[t.Trim()] = l = new List<EntityId>();
                    l.Add(e.Id);
                }
                return _linkByTag = d;
            }
        }

        private string TagOfLink(EntityId? id) => id is { } i ? _all.GetValueOrDefault(i) switch { TerminalStrip s => s.Tag.Trim(), Component c => c.Tag.Trim(), PlcDevice p => p.Tag.Trim(), _ => "" } : "";

        private bool Link(Draft d, string field, string header, out EntityId? target)
        {
            target = null;
            var tag = d.P.Cell(field);
            if (tag.Length == 0) return true;
            if (!LinkByTag.TryGetValue(tag, out var l)) { Err(d, "row.link-unknown", $"« {header} » : repère « {tag} » introuvable (bornier, équipement ou automate)", header); return false; }
            if (l.Count > 1) { Err(d, "row.link-ambiguous", $"« {header} » : repère « {tag} » ambigu ({l.Count} objets)", header); return false; }
            target = l[0];
            return true;
        }

        private void ResolveCable(Draft d)
        {
            var p = d.P;
            var tag = p.Cell("tag");
            d.Key = tag;
            Cable? existing = null;
            if (p.Id is { } id)
            {
                if (_all.GetValueOrDefault(id) is not Cable c) { Err(d, "row.id-unknown", "cet identifiant ne désigne aucun câble du projet", "Identifiant"); return; }
                existing = c;
                if (tag.Length == 0) d.Key = c.Tag.Trim();
            }
            else
            {
                if (tag.Length == 0) { Err(d, "row.key-missing", "repère du câble manquant", "Repère"); return; }
                if (CablesByTag.TryGetValue(tag, out var list))
                {
                    if (list.Count > 1) { Err(d, "row.key-ambiguous", $"repère de câble « {tag} » porté par {list.Count} câbles"); return; }
                    existing = list[0];
                }
            }
            // une cellule inchangée garde l'extrémité actuelle sans résolution (un repère ambigu d'origine ne bloque pas l'aller-retour)
            EntityId? from = null, to = null;
            bool okFrom = existing != null && p.Cell("from") == TagOfLink(existing.From) ? true : Link(d, "from", "Origine", out from);
            bool okTo = existing != null && p.Cell("to") == TagOfLink(existing.To) ? true : Link(d, "to", "Destination", out to);
            if (!okFrom || !okTo) return;

            if (existing != null) { UpdateCable(d, existing, from, to); return; }

            // création (règle P5 : couleurs IEC 60757, conducteur de protection)
            var colors = new List<string>();
            foreach (var tok in p.Cell("colors").Split([' ', ',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (CoreColors.Normalize(tok) is { Length: > 0 } n) colors.Add(n);
                else { Err(d, "value.enum", $"couleur invalide « {tok} » (code IEC 60757 attendu)", "Couleurs"); return; }
            }
            int cores = p.Has("cores") ? int.Parse(p.Cell("cores"), CultureInfo.InvariantCulture) : Math.Max(1, colors.Count);
            if (colors.Count > 0 && colors.Count != cores) { Err(d, "value.range", $"{colors.Count} couleur(s) pour {cores} âme(s)", "Couleurs"); return; }
            bool protective = p.Has("protective") ? p.Cell("protective") == ExchangeFields.Yes : colors.Any(c => CoreColors.IsProtective(c));
            if (colors.Count == 0) colors.AddRange(CoreColors.DefaultSequence(cores, protective));
            var cable = new Cable
            {
                Id = Derived(_o.Seed, "cable", tag), Tag = tag, Reference = p.Cell("reference"), Type = p.Cell("type"), CoreCount = cores,
                CrossSection = p.Has("section") ? double.Parse(p.Cell("section"), CultureInfo.InvariantCulture) : 1.5,
                Length = p.Has("length") ? double.Parse(p.Cell("length"), CultureInfo.InvariantCulture) : 0, HasProtectiveCore = protective,
                From = from, To = to, Attributes = new ValueMap(p.Attr.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value))),
            };
            d.Action = RowAction.Create; d.Subject = cable.Id; d.New.Add(cable);
            for (int i = 0; i < colors.Count; i++)
                d.New.Add(new CableCore { Id = DerivedId.Of(cable.Id, $"core:{i + 1}"), CableId = cable.Id, Index = i + 1, Color = colors[i] });
            foreach (var f in new[] { "tag", "reference", "type", "cores", "section", "protective", "length", "colors", "from", "to" }) if (f == "tag" || p.Has(f)) d.Changes.Add(new FieldChange(f, "", f == "tag" ? tag : p.Cell(f)));
            foreach (var (n, v) in p.Attr) d.Changes.Add(new FieldChange("attr." + n, "", v));
        }

        private void UpdateCable(Draft d, Cable existing, EntityId? from, EntityId? to)
        {
            var p = d.P;
            d.Subject = existing.Id; d.Before = existing;
            var after = existing;
            static string Tokens(IEnumerable<string> colors) => string.Join(" ", colors.Select(c => CoreColors.Normalize(c) ?? c.Trim().ToUpperInvariant()).Where(c => c.Length > 0));
            var currentColors = Tokens((CoresByCable.GetValueOrDefault(existing.Id) ?? new List<CableCore>()).Select(k => k.Color));
            if (p.Has("colors") && Tokens(p.Cell("colors").Split([' ', ',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries)) != currentColors)
                Info(d, "value.immutable", "« Couleurs » ne peut pas être modifié par import : ignoré", "Couleurs", ImportSeverity.Warning);
            foreach (var f in new[] { "type", "section", "protective", "length" })
            {
                if (!p.Has(f)) continue;
                var old = ExchangeFields.Read(after, f) ?? "";
                if (Canon("", old) == Canon("", p.Cell(f))) continue;
                after = (Cable?)ExchangeFields.Write(after, f, p.Cell(f)) ?? after;
                d.Changes.Add(new FieldChange(f, old, p.Cell(f)));
            }
            if (from != null && from != existing.From) { d.Changes.Add(new FieldChange("from", TagOfLink(existing.From), p.Cell("from"))); after = after with { From = from }; }
            if (to != null && to != existing.To) { d.Changes.Add(new FieldChange("to", TagOfLink(existing.To), p.Cell("to"))); after = after with { To = to }; }
            if (p.Has("cores") && int.Parse(p.Cell("cores"), CultureInfo.InvariantCulture) is var newCount && newCount != existing.CoreCount)
            {
                var cores = CoresByCable.GetValueOrDefault(existing.Id) ?? new List<CableCore>();
                if (newCount > existing.CoreCount)
                {
                    var seq = CoreColors.DefaultSequence(newCount, after.HasProtectiveCore);
                    int top = Math.Max(existing.CoreCount, cores.Count == 0 ? 0 : cores.Max(k => k.Index));
                    for (int i = top + 1; i <= newCount; i++)
                        d.New.Add(new CableCore { Id = DerivedId.Of(existing.Id, $"core:{i}"), CableId = existing.Id, Index = i, Color = seq[Math.Min(i - 1, seq.Count - 1)] });
                }
                else
                {
                    var gone = cores.Where(k => k.Index > newCount).ToList();
                    var used = gone.Where(k => k.Wire != null || k.From != null || k.To != null).ToList();
                    if (used.Count > 0)
                    {
                        Err(d, "row.cores-in-use", $"« Âmes » : l'âme {string.Join(", ", used.Select(k => k.Index))} est affectée (fil ou extrémité) : suppression refusée", "Âmes");
                        return;
                    }
                    d.Removed.AddRange(gone);
                }
                d.Changes.Add(new FieldChange("cores", existing.CoreCount.ToString(CultureInfo.InvariantCulture), p.Cell("cores")));
                after = after with { CoreCount = newCount };
            }
            // repère, référence d'article et attributs : mêmes règles que l'édition en masse
            if (p.Id != null && p.Has("tag") && Canon("", existing.Tag) != Canon("", p.Cell("tag"))) d.Bulk.Add(("tag", p.Cell("tag")));
            if (p.Has("reference") && Canon("", existing.Reference) != Canon("", p.Cell("reference"))) d.Bulk.Add(("article", p.Cell("reference")));
            foreach (var (n, v) in p.Attr) if (Canon("", BulkEdit.Read(existing, "attr." + n) ?? "") != Canon("", v)) d.Bulk.Add(("attr." + n, v));
            d.After = after;
            d.Action = d.Changes.Count > 0 || d.Bulk.Count > 0 || d.Removed.Count > 0 || d.New.Count > 0 ? RowAction.Update : RowAction.Unchanged;
            d.BulkPending = d.Bulk.Count > 0;
        }

        // -------------------------------------------------------------- phases communes

        private void CheckDuplicates()
        {
            var bySubject = _drafts.Where(d => !d.Rejected && d.Subject != null).GroupBy(d => d.Subject!.Value).Where(g => g.Count() > 1);
            foreach (var g in bySubject)
                foreach (var d in g) Err(d, "row.key-duplicate", $"la clé « {d.Key} » figure sur {g.Count()} lignes du fichier");
            // créations dont l'identifiant dérivé coïncide (clés différant seulement par la casse ou les accents)
            var byKey = _drafts.Where(d => !d.Rejected && d.Action == RowAction.Create).GroupBy(d => d.Subject!.Value).Where(g => g.Count() > 1);
            foreach (var g in byKey)
                foreach (var d in g) Err(d, "row.key-duplicate", $"la clé « {d.Key} » figure sur {g.Count()} lignes du fichier");
        }

        /// <summary>Borniers à créer dont les repères ne diffèrent que par la casse ou les accents (même Id dérivé) : ambigus.</summary>
        private void CheckCreatedStrips()
        {
            var groups = _drafts.Where(d => !d.Rejected && d.NeedStrip != null)
                .GroupBy(d => Derived(_o.Seed, "strip", d.NeedStrip!))
                .Where(g => g.Select(d => d.NeedStrip).Distinct(StringComparer.Ordinal).Count() > 1);
            foreach (var g in groups)
                foreach (var d in g)
                    Err(d, "row.key-ambiguous", $"le repère de bornier « {d.NeedStrip} » ne diffère d'un autre repère du fichier que par la casse ou les accents", "Bornier");
        }

        private void RunBulk()
        {
            var pending = _drafts.Where(d => !d.Rejected && d.BulkPending).ToList();
            if (pending.Count == 0) return;
            var cells = pending.SelectMany(d => d.Bulk.Select(b => (d.Subject!.Value, b.Field, b.Value))).ToList();
            var plan = BulkEdit.PlanCells(_all.Values, cells, _catalog, _symbols);
            var bySubject = pending.ToDictionary(d => d.Subject!.Value);
            foreach (var r in plan.Rejected)
            {
                if (!bySubject.TryGetValue(r.Entity, out var d) || d.Rejected) continue;
                var (code, text) = r.Reason switch
                {
                    BulkEditRejection.Locked => ("row.locked", $"repère verrouillé « {r.Detail} » : renommage refusé"),
                    BulkEditRejection.AmbiguousTag => ("row.tag-ambiguous", $"le repère « {r.Detail} » est demandé pour plusieurs objets"),
                    BulkEditRejection.Missing => ("row.id-unknown", "objet introuvable"),
                    _ => ("row.invalid-entity", r.Detail),
                };
                Err(d, code, text);
            }
            foreach (var w in plan.RowWarnings)
                if (bySubject.TryGetValue(w.Row, out var d) && !d.Rejected) _msgs.Add(Msg(d.Line, "", ImportSeverity.Warning, "row.bulk-warning", w.Text));
            var changesBySubject = plan.Changes.GroupBy(c => c.Entity).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var d in pending.Where(d => !d.Rejected))
            {
                var list = changesBySubject.GetValueOrDefault(d.Subject!.Value) ?? new List<BulkEditChange>();
                var entity = d.After ?? d.Before!;
                foreach (var c in list)
                {
                    entity = BulkEditPlan.Apply(entity, c);
                    d.Changes.Add(new FieldChange(c.Field, c.Old, c.New));
                }
                d.After = entity;
                d.Action = d.Changes.Count > 0 || d.Removed.Count > 0 || d.New.Count > 0 ? RowAction.Update : RowAction.Unchanged;
            }
        }

        private void ApplyModes()
        {
            foreach (var d in _drafts.Where(d => !d.Rejected))
            {
                bool isNew = d.Action == RowAction.Create;
                bool exists = !isNew && d.Subject != null;
                if (_o.Mode == ImportMode.CreateOnly && exists || _o.Mode == ImportMode.UpdateOnly && isNew)
                {
                    d.Action = RowAction.Skipped;
                    d.Changes.Clear(); d.New.Clear(); d.Removed.Clear(); d.After = null; d.NeedStrip = null;
                    _msgs.Add(Msg(d.Line, "", ImportSeverity.Info, "row.mode-skip", isNew ? "ligne nouvelle ignorée (mode « mise à jour seulement »)" : "ligne existante ignorée (mode « création seulement »)"));
                }
            }
        }

        private IEnumerable<Draft> Accepted => _drafts.Where(d => !d.Rejected && d.Action is RowAction.Create or RowAction.Update);

        /// <summary>Valide l'état résultant ; vrai si une ligne a été rejetée (il faut recommencer).</summary>
        private bool ValidateResult()
        {
            var accepted = Accepted.ToList();
            var state = new Dictionary<EntityId, Entity>(_all);
            foreach (var d in accepted)
            {
                foreach (var r in d.Removed) state.Remove(r.Id);
                if (d.After != null) state[d.After.Id] = d.After;
                foreach (var n in d.New) state[n.Id] = n;
                if (d.NeedStrip != null) { var s = _createdStrips[d.NeedStrip]; state[s.Id] = s; }
            }
            bool again = false;
            foreach (var d in accepted)
            {
                string? err = null;
                foreach (var e in d.New.Concat(d.After != null ? new[] { d.After } : Array.Empty<Entity>()))
                    if ((err = Check(e, state)) != null) break;
                if (err != null) { Err(d, "row.invalid-entity", err); again = true; }
            }
            // numéros de borne uniques par bornier (sur l'état résultant)
            var touched = accepted.SelectMany(d => d.New.Concat(d.After != null ? new[] { d.After } : Array.Empty<Entity>())).OfType<Terminal>().ToList();
            if (touched.Count > 0)
            {
                var strips = touched.Select(t => t.StripId).ToHashSet();
                var counts = new Dictionary<(EntityId, string), int>();
                foreach (var t in state.Values.OfType<Terminal>().Where(t => strips.Contains(t.StripId)))
                {
                    var n = t.Number.Trim();
                    if (n.Length == 0) continue;
                    counts[(t.StripId, n)] = counts.GetValueOrDefault((t.StripId, n)) + 1;
                }
                foreach (var d in accepted.Where(d => !d.Rejected))
                    foreach (var t in d.New.Concat(d.After != null ? new[] { d.After } : Array.Empty<Entity>()).OfType<Terminal>())
                        if (t.Number.Trim() is { Length: > 0 } n && counts.GetValueOrDefault((t.StripId, n)) > 1)
                        {
                            Err(d, "row.invalid-entity", $"numéro « {n} » en double dans le bornier");
                            again = true;
                            break;
                        }
            }
            return again;
        }

        private static string? Check(Entity e, Dictionary<EntityId, Entity> state)
        {
            switch (e)
            {
                case Component c when c.Tag == null || c.Tag.Trim().Length == 0: return "repère vide";
                case TerminalStrip s when s.Tag.Trim().Length == 0: return "repère de bornier vide";
                case Terminal t:
                    if (state.GetValueOrDefault(t.StripId) is not TerminalStrip) return "bornier inconnu";
                    if (t.Levels.Count is < 1 or > 16) return "nombre de niveaux hors [1, 16]";
                    if (t.Number == null) return "numéro nul";
                    return null;
                case Cable c:
                    if (c.Tag.Trim().Length == 0) return "repère de câble vide";
                    if (c.CoreCount is < 1 or > 1000) return $"nombre d'âmes hors [1, 1000] : {c.CoreCount}";
                    if (!(double.IsFinite(c.CrossSection) && c.CrossSection >= 0 && double.IsFinite(c.Length) && c.Length >= 0)) return "section ou longueur invalide";
                    if (c.From is { } f && !state.ContainsKey(f) || c.To is { } t2 && !state.ContainsKey(t2)) return "extrémité inconnue";
                    return null;
                case CableCore k when state.GetValueOrDefault(k.CableId) is not Cable: return "câble inconnu";
                default: return null;
            }
        }

        private ImportPlan Assemble(List<ImportRow> rows, int blank)
        {
            var accepted = Accepted.ToList();
            var added = new List<Entity>();
            var updated = new List<EntityChange>();
            var removed = new List<Entity>();
            var strips = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in accepted)
            {
                added.AddRange(d.New);
                if (d.NeedStrip != null) strips.Add(d.NeedStrip);
                if (d.Action == RowAction.Update && d.Before != null && d.After != null && !d.After.Equals(d.Before)) updated.Add(new EntityChange(d.Before, d.After));
                removed.AddRange(d.Removed);
            }
            foreach (var s in strips) added.Add(_createdStrips[s]);
            // ordre indépendant de l'ordre des lignes : bornes créées sans « Ordre » numérotées à la suite, triées par numéro naturel
            var orderless = added.OfType<Terminal>().Where(t => t.Order == int.MinValue).GroupBy(t => t.StripId).ToList();
            foreach (var g in orderless)
            {
                int next = (TermsByStrip.GetValueOrDefault(g.Key)?.Select(t => t.Order).DefaultIfEmpty(-1).Max() ?? -1) + 1;
                var ordered = g.OrderBy(t => t.Number.Trim(), Comparer<string>.Create(PowerBalance.CompareNatural)).ThenBy(t => t.Number, StringComparer.Ordinal).ToList();
                foreach (var t in ordered)
                {
                    int idx = added.FindIndex(x => x.Id == t.Id);
                    added[idx] = t with { Order = next++ };
                }
            }
            foreach (var d in _drafts)
            {
                var action = d.Rejected ? RowAction.Rejected : d.Action;
                var changes = action is RowAction.Rejected or RowAction.Skipped ? ValueList<FieldChange>.Empty : d.Changes.ToValueList();
                rows.Add(new ImportRow(d.Line, action, d.Key, d.Subject, changes));
            }
            return Finish(_o.Kind, _o, rows, _msgs, added, updated, removed, [], [], blank);
        }
    }

    // ------------------------------------------------------------------ articles

    private sealed class ArticlePlanner
    {
        private readonly TabularTable _table;
        private readonly ImportOptions _o;
        private readonly IArticleCatalog _catalog;
        private readonly List<ImportMessage> _msgs = new();

        private readonly ISymbolCatalog? _symbols;

        public ArticlePlanner(TabularTable table, ImportOptions o, IArticleCatalog catalog, ISymbolCatalog? symbols) { _table = table; _o = o; _catalog = catalog; _symbols = symbols; }

        public ImportPlan Run()
        {
            var parsed = Parse(ExchangeKind.Articles, _table, _o.ColumnOverrides);
            _msgs.AddRange(parsed.Messages);
            var rows = new List<ImportRow>();
            var seen = parsed.Rows.Select(r => r.Line).ToHashSet();
            var tableLines = _table.Rows.Select(r => r.Line).ToHashSet();
            foreach (var l in _table.Source.ReadMessages.Where(m => m.Line > 0 && m.Severity == ImportSeverity.Error).Select(m => m.Line).Distinct())
                if (!seen.Contains(l) && !tableLines.Contains(l)) rows.Add(new ImportRow(l, RowAction.Rejected, "", null, ValueList<FieldChange>.Empty));
            if (parsed.Mapping.HasBlockingError)
            {
                foreach (var line in _table.Rows) rows.Add(new ImportRow(line.Line, RowAction.Rejected, "", null, ValueList<FieldChange>.Empty));
                return Finish(ExchangeKind.Articles, _o, rows, _msgs, [], [], [], [], [], 0);
            }
            if (parsed.Rows.Count == 0 && rows.Count == 0) _msgs.Add(Msg(0, "", ImportSeverity.Info, "file.no-rows", "aucune ligne de données"));

            var dupKeys = parsed.Rows.Where(r => !r.Bad && r.Cell("reference").Length > 0).GroupBy(r => CatalogText.Key(r.Cell("reference"))).Where(g => g.Count() > 1)
                .SelectMany(g => g.Select(r => r.Line)).ToHashSet();
            var upserts = new List<Article>();
            var before = new List<Article?>();
            var upLines = new List<int>();
            foreach (var p in parsed.Rows)
            {
                var refText = p.Cell("reference");
                bool rejected = p.Bad;
                ImportRow Row(RowAction a, ValueList<FieldChange> ch) => new(p.Line, rejected ? RowAction.Rejected : a, refText, null, rejected ? ValueList<FieldChange>.Empty : ch);
                void Err(string code, string text, string col = "")
                {
                    _msgs.Add(Msg(p.Line, col, ImportSeverity.Error, code, text));
                    rejected = true;
                }
                if (rejected) { rows.Add(Row(RowAction.Rejected, ValueList<FieldChange>.Empty)); continue; }
                if (refText.Length == 0) { Err("row.key-missing", "référence de l'article manquante", "Référence"); rows.Add(Row(RowAction.Rejected, ValueList<FieldChange>.Empty)); continue; }
                if (dupKeys.Contains(p.Line)) { Err("row.key-duplicate", $"la référence « {refText} » figure sur plusieurs lignes du fichier"); rows.Add(Row(RowAction.Rejected, ValueList<FieldChange>.Empty)); continue; }
                if (p.Has("currency") && !string.Equals(p.Cell("currency"), _catalog.Currency, StringComparison.Ordinal))
                    Err("value.currency", $"devise « {p.Cell("currency")} » différente de celle du catalogue « {(_catalog.Currency.Length == 0 ? "(aucune)" : _catalog.Currency)} »", "Devise");
                var existing = _catalog.Find(refText);
                bool isNew = existing == null;
                if (_o.Mode == ImportMode.CreateOnly && !isNew || _o.Mode == ImportMode.UpdateOnly && isNew)
                {
                    _msgs.Add(Msg(p.Line, "", ImportSeverity.Info, "row.mode-skip", isNew ? "ligne nouvelle ignorée (mode « mise à jour seulement »)" : "ligne existante ignorée (mode « création seulement »)"));
                    rows.Add(new ImportRow(p.Line, rejected ? RowAction.Rejected : RowAction.Skipped, refText, null, ValueList<FieldChange>.Empty));
                    continue;
                }
                var cur = existing ?? new Article { Reference = refText };
                var merged = cur;
                var changes = new List<FieldChange>();
                foreach (var col in ExchangeSchema.Columns(ExchangeKind.Articles))
                {
                    if (col.Field is "reference" or "currency" || !p.Has(col.Field)) continue;
                    var old = ExchangeFields.ReadArticle(merged, col.Field);
                    var nv = p.Cell(col.Field);
                    if (!isNew && Canon("", old) == Canon("", nv)) continue;
                    merged = ExchangeFields.WriteArticle(merged, col.Field, nv);
                    changes.Add(new FieldChange(col.Field, isNew ? "" : old, nv));
                }
                foreach (var (name, val) in p.Attr.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    var oldKey = merged.Characteristics.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
                    var old = oldKey != null ? merged.Characteristics[oldKey] : "";
                    if (oldKey != null && Canon("", old) == Canon("", val)) continue;
                    merged = merged with { Characteristics = (oldKey != null ? merged.Characteristics.Without(oldKey) : merged.Characteristics).With(oldKey ?? name, val) };
                    changes.Add(new FieldChange("attr." + name, old, val));
                }
                if (merged.Size is { } sz)
                {
                    int given = new[] { sz.Width, sz.Height, sz.Depth }.Count(x => x > 0);
                    if (given is > 0 and < 3 || (given == 0 && (p.Has("width") || p.Has("height") || p.Has("depth"))))
                        Err("value.size-partial", "« Largeur », « Hauteur » et « Profondeur » vont ensemble : les trois ou aucune", "Largeur");
                    else if (given == 0) merged = merged with { Size = null };
                }
                if (!rejected && ArticleValidator.Error(merged) is { } verr) Err("row.invalid-entity", verr);
                if (rejected) { rows.Add(Row(RowAction.Rejected, ValueList<FieldChange>.Empty)); continue; }
                if (!isNew && changes.Count == 0) { rows.Add(Row(RowAction.Unchanged, ValueList<FieldChange>.Empty)); continue; }
                upserts.Add(merged); before.Add(existing); upLines.Add(p.Line);
                rows.Add(Row(isNew ? RowAction.Create : RowAction.Update, changes.ToValueList()));
            }
            if (_symbols != null)
                for (int i = 0; i < upserts.Count; i++)
                    foreach (var k in ArticleSymbolCheck.Unknown(upserts[i], _symbols))
                        _msgs.Add(Msg(upLines[i], "", ImportSeverity.Warning, "article.symbol-unknown", $"clé de symbole inconnue « {k} » (article « {upserts[i].Reference} »)"));
            var lineOf = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var p in parsed.Rows) if (p.Cell("reference").Length > 0) lineOf.TryAdd(CatalogText.Key(p.Cell("reference")), p.Line);
            foreach (var g in ArticleDuplicates.FindAgainst(_catalog, upserts))
                _msgs.Add(Msg(g.Keys.Select(k => lineOf.GetValueOrDefault(k)).FirstOrDefault(l => l > 0), "", ImportSeverity.Warning, "article.probable-duplicate",
                    $"doublon probable ({(g.Reason == DuplicateReason.CompactReference ? "référence compacte" : "fournisseur et référence fournisseur")} « {g.Signature} ») : {string.Join(", ", g.Keys)}"));
            if (_o.ObsoleteMissingOfManufacturer)
            {
                var fileKeys = parsed.Rows.Where(r => r.Cell("reference").Length > 0).Select(r => CatalogText.Key(r.Cell("reference"))).ToHashSet(StringComparer.Ordinal);
                var manufacturers = parsed.Rows.Where(r => !r.Bad && r.Has("manufacturer")).Select(r => CatalogText.Fold(r.Cell("manufacturer"))).Where(m => m.Length > 0).ToHashSet(StringComparer.Ordinal);
                var gone = _catalog.All.Where(a => !a.Obsolete && !fileKeys.Contains(a.Key) && manufacturers.Contains(CatalogText.Fold(a.Manufacturer))).OrderBy(a => a.Key, StringComparer.Ordinal).ToList();
                foreach (var a in gone) { upserts.Add(a with { Obsolete = true }); before.Add(a); upLines.Add(0); }
                if (gone.Count > 0)
                    _msgs.Add(Msg(0, "", ImportSeverity.Info, "article.obsoleted", $"{gone.Count} article(s) rendu(s) obsolète(s) (absents du fichier, même fabricant) : {string.Join(", ", gone.Take(10).Select(a => a.Reference))}{(gone.Count > 10 ? ", …" : "")}"));
                else if (manufacturers.Count == 0)
                    _msgs.Add(Msg(0, "", ImportSeverity.Info, "article.obsoleted-none", "option « obsolètes absents » sans effet : aucun fabricant renseigné dans le fichier"));
            }
            var order = Enumerable.Range(0, upserts.Count).OrderBy(i => upserts[i].Key, StringComparer.Ordinal).ToList();
            return Finish(ExchangeKind.Articles, _o, rows, _msgs, [], [], [], order.Select(i => upserts[i]), order.Select(i => before[i]), parsed.Blank);
        }
    }
}
