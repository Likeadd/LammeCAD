using System.Globalization;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Reports;

/// <summary>Enregistrement brut d'une source (avant filtres, tri, regroupement).</summary>
internal sealed class ReportRecord
{
    public Dictionary<string, ReportValue> Values { get; } = new(StringComparer.Ordinal);
    public ValueMap Attributes { get; set; } = ValueMap.Empty;
    public List<EntityId> Entities { get; } = new();
    private readonly HashSet<EntityId> _cited = new();
    public ReportRowFlags Flags { get; set; }
    public EntityId? Folio { get; set; }

    public ReportValue Get(string field) =>
        Values.TryGetValue(field, out var v) ? v
        : field.StartsWith(ReportFields.AttributePrefix, StringComparison.Ordinal) && Attributes.TryGetValue(field[ReportFields.AttributePrefix.Length..], out var a) ? ReportValue.Of(a)
        : ReportValue.Blank;

    public ReportRecord S(string field, string? text) { Values[field] = ReportValue.Of(text?.Trim()); return this; }
    public ReportRecord N(string field, decimal n, FieldKind kind) { Values[field] = ReportValue.Of(n, kind); return this; }
    public ReportRecord N(string field, decimal? n, FieldKind kind) { Values[field] = n is { } x ? ReportValue.Of(x, kind) : ReportValue.Blank; return this; }

    public ReportRecord With(params EntityId[] ids)
    {
        foreach (var id in ids) if (_cited.Add(id)) Entities.Add(id);
        return this;
    }
}

/// <summary>Collecteurs : un enregistrement par objet, dans un ordre déterministe indépendant de l'ordre d'entrée.</summary>
internal static class ReportSources
{
    /// <summary>Décimal arrondi ; valeur non finie ou hors ±1e12 → 0 (jamais d'exception de conversion).</summary>
    public static decimal Dec(double v, int digits) => double.IsFinite(v) && Math.Abs(v) <= 1e12 ? Math.Round(StableDecimal.From(v), digits) : 0m;

    private static string YesNo(bool b) => b ? "oui" : "non";

    public static List<ReportRecord> Collect(ReportContext ctx, ReportSource source) => source switch
    {
        ReportSource.Bom => BomOccurrences(ctx),
        ReportSource.Components => Components(ctx),
        ReportSource.Symbols => Symbols(ctx),
        ReportSource.Wires => Wires(ctx),
        ReportSource.Cables => Cables(ctx),
        ReportSource.Terminals => Terminals(ctx),
        ReportSource.Io => Io(ctx),
        ReportSource.CrossReferences => CrossReferences(ctx),
        ReportSource.Folios => Folios(ctx),
        ReportSource.Signals => Signals(ctx),
        ReportSource.Issues => Issues(ctx),
        ReportSource.Connections => Connections(ctx),
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    private static void ArticleColumns(ReportContext ctx, ReportRecord r, string? refText)
    {
        var (entries, errors) = ArticleRefText.Parse(refText);
        if (errors.Count > 0) r.Flags |= ReportRowFlags.Error;
        var found = entries.Select(e => ctx.Articles.Find(e.Reference)).ToList();
        var a = found.FirstOrDefault(x => x != null);
        r.S("article", refText).S("manufacturer", a?.Manufacturer).S("supplier", a?.Supplier).S("family", a?.Family);
        if (found.Any(x => x == null)) r.Flags |= ReportRowFlags.Unknown | ReportRowFlags.Warning;
        if (found.Any(x => x?.Obsolete == true)) r.Flags |= ReportRowFlags.Obsolete | ReportRowFlags.Warning;
    }

    private static void Place(ReportContext ctx, ReportRecord r, SymbolInstance? s)
    {
        r.S("position", s == null ? "" : ctx.Position(s));
        if (s != null && ctx.Folios.TryGetValue(s.FolioId, out var f))
        {
            r.N("folio", f.Number, FieldKind.Integer);
            r.Folio = f.Id;
        }
        else r.S("folio", "");
    }

    // ---- Nomenclature : occurrences (pré-filtrées), regroupées par ReportEngine ----
    internal static readonly HashSet<string> BomOccurrenceFields = new(StringComparer.Ordinal)
        { "folio", "location", "section", "tag", "reference", "designation", "manufacturer", "family", "supplier" };

    /// <summary>
    /// Nomenclature : les filtres portant sur un champ d'occurrence (<see cref="BomOccurrenceFields"/>) s'appliquent <b>avant</b>
    /// regroupement (« folio = 3 » compte ce qui est sur le folio 3) ; les autres, sur les lignes regroupées.
    /// </summary>
    public static List<ReportRecord> Bom(ReportContext ctx, IReadOnlyList<ReportFilter> preFilters)
    {
        var kept = BomBuilder.Occurrences(ctx).Where(o =>
        {
            if (preFilters.Count == 0) return true;
            var a = ctx.Articles.Find(o.Reference);
            var r = new ReportRecord()
                .S("folio", o.Folio).S("location", o.Location).S("section", o.Section).S("tag", o.Tag).S("reference", a?.Reference ?? o.Reference)
                .S("designation", a?.Designation).S("manufacturer", a?.Manufacturer).S("family", a?.Family).S("supplier", a?.Supplier);
            return preFilters.All(f => ReportEngine.Matches(r, f));
        });
        return BomLines(BomBuilder.Aggregate(kept, ctx.Articles));
    }

    private static List<ReportRecord> BomOccurrences(ReportContext ctx) => Bom(ctx, Array.Empty<ReportFilter>());

    public static List<ReportRecord> BomLines(Bom bom) => bom.Lines.Select(l =>
    {
        var a = l.Article;
        var r = new ReportRecord()
            .S("reference", l.Reference).S("designation", a?.Designation).S("manufacturer", a?.Manufacturer).S("family", a?.Family)
            .S("supplier", a?.Supplier).S("supplierReference", a?.SupplierReference).N("quantity", l.Quantity, FieldKind.Quantity)
            .S("unit", l.Unit == ArticleUnit.Meter ? "m" : "pc").S("tags", string.Join(", ", l.Tags)).S("tag", string.Join(", ", l.Tags))
            .N("unitPrice", l.UnitPrice, FieldKind.Currency).N("totalPrice", l.TotalPrice, FieldKind.Currency)
            .N("weight", a?.Weight is { } w ? Dec(w, 3) : null, FieldKind.Decimal)
            .N("totalWeight", a?.Weight is { } w2 ? Dec(w2, 3) * l.Quantity : null, FieldKind.Decimal)
            .S("status", l.Status switch { BomStatus.Unknown => "inconnu", BomStatus.Obsolete => "obsolète", _ => "" })
            .S("replacement", a?.Replacement).S("datasheet", a?.DatasheetUrl)
            .S("folio", string.Join(", ", l.Folios)).S("location", string.Join(", ", l.Locations)).S("section", string.Join(", ", l.Sections));
        r.Flags = l.Status switch
        {
            BomStatus.Unknown => ReportRowFlags.Unknown | ReportRowFlags.Warning,
            BomStatus.Obsolete => ReportRowFlags.Obsolete | ReportRowFlags.Warning,
            _ => ReportRowFlags.None,
        };
        if (l.Error.Length > 0) { r.Flags |= ReportRowFlags.Error; r.S("status", "erreur : " + l.Error); }
        r.With(l.Sources.ToArray());
        return r;
    }).ToList();

    // ---- Composants ----
    private static List<ReportRecord> Components(ReportContext ctx)
    {
        var list = new List<ReportRecord>();
        foreach (var d in ctx.Devices.Devices)
        {
            var anchor = d.Anchor.Symbol;
            var (sec, loc) = ctx.Aspects(d.Component?.Attributes, anchor.Attributes, d.Tag, anchor.FolioId);
            var r = new ReportRecord { Attributes = d.Component?.Attributes ?? anchor.Attributes }
                .S("tag", d.Tag).S("section", sec).S("location", loc).S("symbol", anchor.SymbolKey).S("name", d.Anchor.Definition?.Name)
                .S("description", Description(d.Component?.Attributes) ?? Description(anchor.Attributes))
                .N("members", d.Members.Count, FieldKind.Integer);
            Place(ctx, r, anchor);
            ArticleColumns(ctx, r, d.Component?.ArticleRef is { } cr && cr.Trim().Length > 0 ? cr : ArticleRefText.Display(ChannelLinker.DeviceArticles(d)));
            if (d.Tag.Length == 0) r.Flags |= ReportRowFlags.Warning;
            r.With(d.Id).With(d.Members.Select(m => m.Symbol.Id).ToArray());
            list.Add(r);
        }
        foreach (var c in ctx.Devices.UnusedComponents)
        {
            var (sec, loc) = ctx.Aspects(c.Attributes, null, c.Tag, null);
            var r = new ReportRecord { Attributes = c.Attributes }.S("tag", c.Tag).S("section", sec).S("location", loc)
                .S("description", Description(c.Attributes)).N("members", 0, FieldKind.Integer);
            Place(ctx, r, null);
            ArticleColumns(ctx, r, c.ArticleRef);
            list.Add(r.With(c.Id));
        }
        return list;
    }

    private static string? Description(ValueMap? a) => a is { } m && m.TryGetValue("description", out var v) && v.Trim().Length > 0 ? v : null;

    private static IEnumerable<SymbolInstance> OrderedSymbols(ReportContext ctx) =>
        ctx.All.Values.OfType<SymbolInstance>().Select(s => (s, l: ctx.Locate(s.FolioId, s.Position)))
            .OrderBy(x => x.l).ThenBy(x => x.s.Position.Y).ThenBy(x => x.s.Position.X).ThenBy(x => x.s.Id.Value).Select(x => x.s);

    // ---- Symboles ----
    private static List<ReportRecord> Symbols(ReportContext ctx)
    {
        var list = new List<ReportRecord>();
        foreach (var s in OrderedSymbols(ctx))
        {
            var def = ctx.Symbols.Find(s.SymbolKey);
            var d = ctx.Devices.DeviceOf(s.Id);
            var (sec, loc) = ctx.Aspects(d?.Component?.Attributes, s.Attributes, d?.Tag ?? s.Tag, s.FolioId);
            var r = new ReportRecord { Attributes = s.Attributes }
                .S("tag", d?.Tag ?? s.Tag).S("symbol", s.SymbolKey).S("name", def?.Name).S("role", def?.Role.ToString() ?? "?")
                .S("isDevice", YesNo(d != null)).S("section", sec).S("location", loc);
            Place(ctx, r, s);
            ArticleColumns(ctx, r, d?.Component?.ArticleRef is { } cr && cr.Trim().Length > 0 ? cr : ProjectArticleRefs.Read(s));
            if (def == null) r.Flags |= ReportRowFlags.Unknown | ReportRowFlags.Warning;
            list.Add(r.With(s.Id));
        }
        return list;
    }

    // ---- Fils ----
    private static List<ReportRecord> Wires(ReportContext ctx)
    {
        var cores = ctx.All.Values.OfType<CableCore>().Where(k => k.Wire != null).OrderBy(k => k.Id.Value)
            .GroupBy(k => k.Wire!.Value).ToDictionary(g => g.Key, g => g.First());
        var list = new List<ReportRecord>();
        foreach (var w in ctx.All.Values.OfType<Wire>().Where(w => w.Points.Count > 0)
            .Select(w => (w, l: ctx.Locate(w.FolioId, w.Points[0])))
            .OrderBy(x => x.l).ThenBy(x => x.w.Points[0].Y).ThenBy(x => x.w.Points[0].X).ThenBy(x => x.w.Id.Value).Select(x => x.w)
            .Concat(ctx.All.Values.OfType<Wire>().Where(w => w.Points.Count == 0).OrderBy(w => w.Id.Value)))
        {
            double len = 0;
            for (int i = 1; i < w.Points.Count; i++) len += w.Points[i].DistanceTo(w.Points[i - 1]);
            var core = cores.GetValueOrDefault(w.Id);
            var cable = core == null ? null : ctx.All.GetValueOrDefault(core.CableId) as Cable;
            var r = new ReportRecord()
                .S("number", w.Number).S("type", w.WireType)
                .N("section", CableCheck.WireSection(w.WireType) is { } sec ? Dec(sec, 3) : null, FieldKind.Decimal)
                .N("length", Dec(len, 3), FieldKind.Decimal)
                .S("potential", ctx.Potentials?.OfWire(w.Id) is { } p ? string.Join(" / ", p.Names) : "")
                .S("cable", core == null ? "" : $"{cable?.Tag.Trim()}.{core.Index.ToString(CultureInfo.InvariantCulture)}").S("color", core?.Color)
                .S("voltage", Voltage(ctx, w));
            r.S("position", w.Points.Count > 0 && ctx.Folios.ContainsKey(w.FolioId) ? CrossRefText.Location(ctx.Locate(w.FolioId, w.Points[0]), ctx.XrefFormat, ctx.FolioLabels) : "");
            if (ctx.Folios.TryGetValue(w.FolioId, out var f)) { r.S("folio", ctx.FolioLabels.Of(f.Id)); r.Folio = f.Id; } else r.S("folio", "");
            r.With(w.Id);
            if (core != null) r.With(core.Id, core.CableId);
            list.Add(r);
        }
        return list;
    }

    // ---- Raccordements (câblage, étiquettes) ----
    /// <summary>
    /// Une ligne par extrémité : chaque liaison broche → broche des listes de raccordement des équipements et des borniers, vue depuis chacun de ses bouts.
    /// <c>first</c> = « oui » pour le bout de plus petit libellé (une ligne par liaison pour la liste de câblage). Sans potentiels : aucune ligne.
    /// </summary>
    private static List<ReportRecord> Connections(ReportContext ctx)
    {
        var list = new List<ReportRecord>();
        if (ctx.Potentials == null) return list;
        var report = ConnectionLists.Build(ctx.All.Values, ctx.Symbols, ctx.Potentials);
        var seen = new HashSet<(string, string, string)>();
        foreach (var l in report.Components.Concat(report.Strips))
            foreach (var row in l.Rows.Where(r => r.From.Trim().Length > 0 && r.To.Trim().Length > 0))
            {
                // une même liaison n'est listée qu'une fois par extrémité
                if (!seen.Add((row.From, row.To, row.WireNumber))) continue;
                var r = new ReportRecord()
                    .S("number", row.WireNumber).S("from", row.From).S("to", row.To).S("potential", row.Potential).S("cable", row.Cable).S("core", row.Core)
                    .S("color", row.Color).N("section", row.Section > 0 ? Dec(row.Section, 3) : null, FieldKind.Decimal)
                    .S("first", YesNo(string.CompareOrdinal(row.From, row.To) <= 0));
                r.With(row.Item);
                list.Add(r);
            }
        return list;
    }

    /// <summary>Tension d'un fil : tension nommée de son potentiel, sinon tension de sa classe de fil.</summary>
    private static string Voltage(ReportContext ctx, Wire w)
    {
        if (ctx.Potentials?.OfWire(w.Id) is { } p && Projects.PotentialVoltages.Of(ctx.Info, p.Names) is { Count: > 0 } named) return string.Join(" / ", named);
        return w.Class.Length > 0 && Wiring.WireClasses.Find(Wiring.WireClasses.Of(ctx.Info), w.Class) is { } c ? c.Voltage : "";
    }

    // ---- Câbles ----
    private static List<ReportRecord> Cables(ReportContext ctx)
    {
        var cores = ctx.All.Values.OfType<CableCore>().GroupBy(k => k.CableId).ToDictionary(g => g.Key, g => g.OrderBy(k => k.Index).ThenBy(k => k.Id.Value).ToList());
        var list = new List<ReportRecord>();
        foreach (var c in ctx.All.Values.OfType<Cable>().OrderBy(c => c.Tag.Trim(), NaturalOrder.Comparer).ThenBy(c => c.Id.Value))
        {
            var r = new ReportRecord { Attributes = c.Attributes }
                .S("tag", c.Tag).S("designation", CableCheck.Designation(c)).S("type", c.Type).N("cores", c.CoreCount, FieldKind.Integer)
                .N("section", Dec(c.CrossSection, 3), FieldKind.Decimal).N("length", Dec(c.Length, 3), FieldKind.Decimal)
                .S("from", ctx.TagOf(c.From)).S("to", ctx.TagOf(c.To)).S("fromLocation", ctx.LocationOf(c.From)).S("toLocation", ctx.LocationOf(c.To))
                .S("construction", Projects.CableConstruction.Label(Projects.CableConstruction.Of(c)));
            ArticleColumns(ctx, r, c.Reference);
            r.With(c.Id);
            foreach (var k in cores.GetValueOrDefault(c.Id) ?? new()) r.With(k.Wire is { } w ? new[] { k.Id, w } : new[] { k.Id });
            list.Add(r);
        }
        return list;
    }

    // ---- Bornes ----
    private static List<ReportRecord> Terminals(ReportContext ctx)
    {
        var list = new List<ReportRecord>();
        foreach (var (strip, terms) in ctx.Strips)
            foreach (var t in terms)
            {
                var symbols = t.Levels.Select(l => l?.Symbol is { } sl ? ctx.All.GetValueOrDefault(sl.Symbol) as SymbolInstance : null).Where(s => s != null).Select(s => s!).ToList();
                var tag = strip.Tag.Trim().Length > 0 ? strip.Tag.Trim() : "?";
                var num = t.Number.Trim().Length > 0 ? t.Number.Trim() : "?";
                var r = new ReportRecord { Attributes = t.Attributes }
                    .S("strip", strip.Tag).S("number", t.Number).S("designation", $"{tag}:{num}").N("levels", t.Levels.Count, FieldKind.Integer)
                    .S("kind", t.Kind.ToString()).S("reserved", YesNo(t.Reserved)).S("location", strip.Location);
                Place(ctx, r, symbols.FirstOrDefault());
                ArticleColumns(ctx, r, t.ArticleRef);
                if (t.Number.Trim().Length == 0) r.Flags |= ReportRowFlags.Warning;
                list.Add(r.With(t.Id, strip.Id).With(symbols.Select(s => s.Id).ToArray()));
            }
        return list;
    }

    // ---- E/S ----
    private static List<ReportRecord> Io(ReportContext ctx)
    {
        var table = IoTable.Build(ctx.All.Values, ctx.Symbols, ctx.Potentials ?? PotentialResult.Empty);
        return table.Rows.Select(row =>
        {
            var r = new ReportRecord()
                .S("plc", row.PlcTag).S("module", row.ModuleTag).S("address", row.Address).S("type", row.Type.ToString())
                .N("channel", row.Channel, FieldKind.Integer).S("signal", row.Signal).S("comment", row.Comment).S("device", row.Device)
                .S("position", row.Location).S("deviceLocation", row.DeviceLocation);
            r.With(row.Point, row.Module, row.Plc);
            if (ctx.All.GetValueOrDefault(row.Point) is IoPoint { Symbol: { } link } && ctx.All.GetValueOrDefault(link.Symbol) is SymbolInstance s)
            {
                r.With(s.Id);
                if (ctx.Folios.ContainsKey(s.FolioId)) r.Folio = s.FolioId;
            }
            if (row.Address.Trim().Length == 0) r.Flags |= ReportRowFlags.Warning;
            return r;
        }).ToList();
    }

    // ---- Renvois croisés ----
    private static List<ReportRecord> CrossReferences(ReportContext ctx)
    {
        var list = new List<ReportRecord>();
        var x = ctx.CrossRefs;
        foreach (var c in x.Coils)
        {
            if (c.Contacts.Count == 0)
            {
                list.Add(new ReportRecord().S("kind", "bobine").S("tag", c.Tag).S("from", CrossRefText.Location(c.Location, x.Format, ctx.FolioLabels)).S("to", "").S("detail", "")
                    .S("folio", ctx.FolioLabels.Of(c.Location)).With(c.Coil, c.DeviceId));
                continue;
            }
            foreach (var k in c.Contacts)
                list.Add(new ReportRecord().S("kind", "contact").S("tag", c.Tag).S("from", CrossRefText.Location(c.Location, x.Format, ctx.FolioLabels))
                    .S("to", CrossRefText.Contact(k, x.Format, ctx.FolioLabels)).S("detail", CrossReferenceEngine.Code(k.Kind))
                    .S("folio", ctx.FolioLabels.Of(k.Location)).With(k.Symbol, c.Coil, c.DeviceId));
        }
        foreach (var o in x.OffPages)
        {
            var r = new ReportRecord().S("kind", "renvoi").S("tag", o.Label).S("from", CrossRefText.Ends(o.Sources, x.Format, ctx.FolioLabels)).S("to", CrossRefText.Ends(o.Destinations, x.Format, ctx.FolioLabels)).S("detail", "");
            var first = o.Sources.Concat(o.Destinations).First();
            r.S("folio", ctx.FolioLabels.Of(first.Location));
            r.With(o.Sources.Concat(o.Destinations).Select(e => e.Symbol).ToArray());
            if (o.Sources.Count == 0 || o.Destinations.Count == 0) r.Flags |= ReportRowFlags.Warning;
            list.Add(r);
        }
        foreach (var r in list)
            if (r.Entities.Count > 0 && ctx.All.GetValueOrDefault(r.Entities[0]) is FolioEntity fe && ctx.Folios.ContainsKey(fe.FolioId)) r.Folio = fe.FolioId;
        return list;
    }

    // ---- Folios ----
    private static List<ReportRecord> Folios(ReportContext ctx)
    {
        var symbols = ctx.All.Values.OfType<SymbolInstance>().GroupBy(s => s.FolioId).ToDictionary(g => g.Key, g => g.Count());
        var wires = ctx.All.Values.OfType<Wire>().GroupBy(s => s.FolioId).ToDictionary(g => g.Key, g => g.Count());
        // Folios générés (borniers, unifilaire, automates, rapports insérés) exclus : un rapport Folios inséré ne se cite pas lui-même.
        return ctx.Folios.Values.Where(f => !ctx.GeneratedFolios.Contains(f.Id)).OrderBy(f => f.Number).ThenBy(f => f.Id.Value).Select(f =>
        {
            var r = new ReportRecord().N("number", f.Number, FieldKind.Integer).S("label", ctx.FolioLabels.Of(f.Id)).S("name", f.Name).S("title", f.Title).S("kind", f.Kind.ToString())
                .S("revision", f.Revision).N("symbols", symbols.GetValueOrDefault(f.Id), FieldKind.Integer).N("wires", wires.GetValueOrDefault(f.Id), FieldKind.Integer);
            r.Folio = f.Id;
            return r.With(f.Id);
        }).ToList();
    }

    // ---- Signaux (potentiels) ----
    private static List<ReportRecord> Signals(ReportContext ctx)
    {
        var list = new List<ReportRecord>();
        if (ctx.Potentials == null) return list;
        foreach (var p in ctx.Potentials.Potentials)
        {
            // membres hors instantané filtré (contenu généré) ignorés ; potentiel sans autre membre : pas de ligne
            var members = p.Members.Where(m => ctx.All.ContainsKey(m.Entity)).ToList();
            if (members.Count == 0) continue;
            var wires = members.Where(m => m.IsWire).Select(m => ctx.All.GetValueOrDefault(m.Entity) as Wire).Where(w => w != null).Select(w => w!).ToList();
            var pins = members.Where(m => !m.IsWire).ToList();
            var folioIds = members.Select(m => ctx.All.GetValueOrDefault(m.Entity) as FolioEntity).Where(e => e != null && ctx.Folios.ContainsKey(e.FolioId))
                .Select(e => e!.FolioId).Distinct().ToList();
            var r = new ReportRecord().S("name", string.Join(" / ", p.Names)).S("voltage", string.Join(" / ", Projects.PotentialVoltages.Of(ctx.Info, p.Names)))
                .S("number", p.Number ?? wires.Select(w => w.Number?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "")
                .N("wires", wires.Count, FieldKind.Integer).N("pins", pins.Count, FieldKind.Integer)
                .S("folios", string.Join(", ", folioIds.Select(f => ctx.Folios[f].Number).Distinct().Order().Select(n => n.ToString(CultureInfo.InvariantCulture))));
            r.Folio = folioIds.OrderBy(f => ctx.Folios[f].Number).ThenBy(f => f.Value).Cast<EntityId?>().FirstOrDefault();
            r.With(wires.Select(w => w.Id).ToArray()).With(pins.Select(m => m.Entity).ToArray());
            list.Add(r);
        }
        return list;
    }

    // ---- Anomalies ----
    // Une ligne par constat du vérificateur de projet (ProjectVerifier) : il n'existe plus qu'un agrégateur (ADR-0011 § 1).
    private static List<ReportRecord> Issues(ReportContext ctx)
    {
        var list = new List<ReportRecord>();
        var report = Verification.ProjectVerifier.Run(new Verification.VerificationContext(ctx));
        foreach (var f in report.Findings)
        {
            var r = new ReportRecord().S("module", f.Module).S("kind", f.RuleId).S("subject", f.Subject is { } s ? Describe(ctx, s) : "")
                .S("detail", f.Detail).S("severity", Verification.VerificationReport.Label(f.Severity)).S("rule", f.RuleId).S("fingerprint", f.Fingerprint);
            if (f.FolioId is { } fid && ctx.Folios.TryGetValue(fid, out var fo)) { r.S("folio", ctx.FolioLabels.Of(fo.Id)); r.Folio = fid; } else r.S("folio", "");
            r.Flags = f.Severity switch { Verification.Severity.Error => ReportRowFlags.Error, Verification.Severity.Warning => ReportRowFlags.Warning, _ => ReportRowFlags.None };
            if (f.Subject is { } sid) r.With(sid);
            r.With(f.Related.ToArray());
            list.Add(r);
        }
        return list;
    }

    /// <summary>Désignation lisible d'une entité (repère, n° de fil, désignation de borne…), sinon son Id.</summary>
    internal static string Describe(ReportContext ctx, EntityId id) => ctx.All.GetValueOrDefault(id) switch
    {
        SymbolInstance s => (ctx.Devices.DeviceOf(s.Id)?.Tag ?? s.Tag) is { Length: > 0 } t ? t : s.SymbolKey,
        Component c => c.Tag.Trim().Length > 0 ? c.Tag.Trim() : id.ToString(),
        Terminal t => TerminalNumbering.Designation(ctx.All.GetValueOrDefault(t.StripId) as TerminalStrip, t),
        TerminalStrip s => s.Tag,
        Cable c => c.Tag,
        CableCore k => $"{(ctx.All.GetValueOrDefault(k.CableId) as Cable)?.Tag}.{k.Index.ToString(CultureInfo.InvariantCulture)}",
        Wire w => w.Number is { Length: > 0 } n ? $"fil {n}" : "fil",
        Folio f => $"folio {ctx.FolioLabels.Of(f.Id)}",
        PlcDevice p => p.Tag,
        IoModule m => PlcAddressing.ModuleLabel(m),
        IoPoint p => p.Address.Trim().Length > 0 ? p.Address.Trim() : $"{p.Type}{p.Channel.ToString(CultureInfo.InvariantCulture)}",
        _ => id.ToString(),
    };
}
