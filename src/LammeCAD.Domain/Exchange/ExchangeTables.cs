using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Exchange;

/// <summary>Valeurs d'un équipement (composant, sinon équipement P4 reconstitué depuis ses symboles).</summary>
public sealed record DeviceValues(string Tag, string FunctionCode, string Article, string Description, string Location, ValueMap Attributes);

/// <summary>Tables d'export au schéma d'échange (mêmes colonnes et en-têtes que l'import). Fonction pure.</summary>
public static class ExchangeTables
{
    private static FieldKind KindOf(ExchangeValueKind k) => k switch
    {
        ExchangeValueKind.Integer => FieldKind.Integer,
        ExchangeValueKind.Length3 or ExchangeValueKind.Meters3 or ExchangeValueKind.Section3 or ExchangeValueKind.Kilograms3 => FieldKind.Decimal,
        ExchangeValueKind.Money6 => FieldKind.UnitPrice,
        _ => FieldKind.Text,
    };

    /// <summary>Valeurs d'un équipement P4 : celles du composant s'il existe, sinon celles du symbole d'ancrage.</summary>
    public static DeviceValues ValuesOf(Device d)
    {
        Entity src = d.Component ?? (Entity)d.Anchor.Symbol;
        return new DeviceValues(d.Tag, d.Component?.FunctionCode ?? "", BulkEdit.Read(src, BulkEdit.Article) ?? "", BulkEdit.Read(src, BulkEdit.Description) ?? "",
            BulkEdit.Read(src, BulkEdit.Location) ?? "", ExchangeFields.Attributes(src) ?? ValueMap.Empty);
    }

    /// <summary>Équipements exportables : un par repère non vide (composants sans symbole compris), triés par repère naturel puis Id.</summary>
    public static IReadOnlyList<(string Tag, Component? Component, Device? Device, EntityId Id)> Equipment(IEnumerable<Entity> entities, ISymbolCatalog? symbols)
    {
        var model = DeviceModel.Build(entities.Where(e => !GeneratedContent.IsGenerated(e)), symbols ?? new InMemorySymbolCatalog());
        var list = new List<(string, Component?, Device?, EntityId)>();
        foreach (var d in model.Devices)
            if (d.Tag.Length > 0) list.Add((d.Tag, d.Component, d, d.Id));
        foreach (var c in model.UnusedComponents)
            if (c.Tag.Trim().Length > 0) list.Add((c.Tag.Trim(), c, null, c.Id));
        list.Sort((a, b) =>
        {
            int c = PowerBalance.CompareNatural(a.Item1, b.Item1);
            return c != 0 ? c : a.Item4.Value.CompareTo(b.Item4.Value);
        });
        return list;
    }

    public static ReportTable Build(ExchangeKind k, IEnumerable<Entity> entities, IArticleCatalog? catalog, ISymbolCatalog? symbols)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var list = entities.ToList();
        var seen = new HashSet<EntityId>();
        foreach (var e in list)
        {
            if (e == null) throw new ArgumentException("entité nulle", nameof(entities));
            if (!seen.Add(e.Id)) throw new ArgumentException($"identifiant d'entité en double : {e.Id}", nameof(entities));
        }
        var live = list.Where(e => !GeneratedContent.IsGenerated(e)).ToList();
        return k switch
        {
            ExchangeKind.Components => Components(live, symbols),
            ExchangeKind.Terminals => Terminals(live),
            ExchangeKind.Cables => Cables(live),
            ExchangeKind.Articles => Articles(live, catalog),
            _ => throw new ArgumentOutOfRangeException(nameof(k)),
        };
    }

    private static (ValueList<ReportColumnInfo> Columns, List<string> AttrNames) Header(ExchangeKind k, IEnumerable<ValueMap> attributes)
    {
        var cols = ExchangeSchema.Columns(k).Select(c => new ReportColumnInfo(c.Field, c.Header, KindOf(c.Kind), ReportAggregate.None)).ToList();
        var names = new List<string>();
        if (ExchangeSchema.HasAttributes(k))
        {
            names = attributes.SelectMany(a => a.Keys).Where(n => ExchangeFields.IsExchangeAttribute(n) && ExchangeSchema.AttributeName(ExchangeSchema.AttributeHeaderPrefix + n) == n)
                .Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
            foreach (var n in names) cols.Add(new ReportColumnInfo("attr." + n, ExchangeSchema.AttributeHeaderPrefix + n, FieldKind.Text, ReportAggregate.None));
        }
        return (cols.ToValueList(), names);
    }

    private static ReportValue Txt(string? s) => ReportValue.Of(s);
    private static ReportValue Dec(double v) => ReportValue.Of(StableDecimal.From(v), FieldKind.Decimal);

    private static ReportTable Make(ExchangeKind k, ReportSource source, ValueList<ReportColumnInfo> cols, List<ReportRow> rows) =>
        new(k.ToString().ToLowerInvariant(), ExchangeSchema.SheetName(k), source, cols, rows.ToValueList(), ValueList<ReportGroup>.Empty, ValueList<ReportValue?>.Empty);

    private static ReportRow Row(List<ReportValue> cells, params EntityId[] ids) => new(cells.ToValueList(), ids.ToValueList(), ReportRowFlags.None, null);

    private static ReportTable Components(List<Entity> all, ISymbolCatalog? symbols)
    {
        var equipment = Equipment(all, symbols);
        var values = equipment.Select(e => (E: e, V: e.Device != null ? ValuesOf(e.Device) : ValuesOf(e.Component!))).ToList();
        var (cols, names) = Header(ExchangeKind.Components, values.Select(v => v.V.Attributes));
        var rows = new List<ReportRow>();
        foreach (var (e, v) in values)
        {
            var cells = new List<ReportValue>
            {
                Txt(e.Component?.Id.ToString() ?? ""), Txt(v.Tag), Txt(v.FunctionCode), Txt(v.Article), Txt(v.Description), Txt(Layout.LayoutText.NormalizeLocation(v.Location)),
            };
            foreach (var n in names) cells.Add(Txt(v.Attributes.TryGetValue(n, out var a) ? a : ""));
            rows.Add(Row(cells, e.Id));
        }
        return Make(ExchangeKind.Components, ReportSource.Components, cols, rows);
    }

    private static DeviceValues ValuesOf(Component c) =>
        new(c.Tag.Trim(), c.FunctionCode, BulkEdit.Read(c, BulkEdit.Article) ?? "", BulkEdit.Read(c, BulkEdit.Description) ?? "",
            BulkEdit.Read(c, BulkEdit.Location) ?? "", c.Attributes);

    private static ReportTable Terminals(List<Entity> live)
    {
        var all = live.ToDictionary(e => e.Id);
        var rowsData = new List<(TerminalStrip Strip, Terminal T)>();
        foreach (var s in live.OfType<TerminalStrip>().OrderBy(s => s.Tag.Trim(), NaturalOrderComparer.Instance).ThenBy(s => s.Id.Value))
            foreach (var t in TerminalNumbering.Ordered(all, live.OfType<Terminal>().Where(t => t.StripId == s.Id))) rowsData.Add((s, t));
        var (cols, names) = Header(ExchangeKind.Terminals, rowsData.Select(r => r.T.Attributes));
        var rows = new List<ReportRow>();
        foreach (var (s, t) in rowsData)
        {
            var cells = new List<ReportValue>
            {
                Txt(t.Id.ToString()), Txt(s.Tag.Trim()), Txt(t.Number), Txt(ExchangeFields.Read(t, "kind")), ReportValue.Of(t.Order, FieldKind.Integer),
                Txt(ExchangeFields.YesNo(t.Reserved)), Txt(ExchangeFields.Read(t, "levels")), Txt(ExchangeFields.Read(t, "bridge")),
                Txt(ProjectArticleRefs.Read(t) ?? ""),
            };
            foreach (var n in names) cells.Add(Txt(t.Attributes.TryGetValue(n, out var a) ? a : ""));
            rows.Add(Row(cells, t.Id));
        }
        return Make(ExchangeKind.Terminals, ReportSource.Terminals, cols, rows);
    }

    private sealed class NaturalOrderComparer : IComparer<string>
    {
        public static readonly NaturalOrderComparer Instance = new();
        public int Compare(string? x, string? y) => PowerBalance.CompareNatural(x, y);
    }

    private static ReportTable Cables(List<Entity> live)
    {
        var all = live.ToDictionary(e => e.Id);
        string TagOf(EntityId id) => all.GetValueOrDefault(id) switch
        {
            TerminalStrip s => s.Tag.Trim(), Component c => c.Tag.Trim(), PlcDevice p => p.Tag.Trim(), _ => "",
        };
        var cables = live.OfType<Cable>().OrderBy(c => c.Tag.Trim(), NaturalOrderComparer.Instance).ThenBy(c => c.Id.Value).ToList();
        var cores = live.OfType<CableCore>().GroupBy(k => k.CableId).ToDictionary(g => g.Key, g => g.OrderBy(k => k.Index).ThenBy(k => k.Id.Value).ToList());
        var (cols, names) = Header(ExchangeKind.Cables, cables.Select(c => c.Attributes));
        var rows = new List<ReportRow>();
        foreach (var c in cables)
        {
            var cells = new List<ReportValue>
            {
                Txt(c.Id.ToString()), Txt(c.Tag.Trim()), Txt(c.Reference), Txt(c.Type), ReportValue.Of(c.CoreCount, FieldKind.Integer), Dec(c.CrossSection),
                Txt(ExchangeFields.YesNo(c.HasProtectiveCore)), Dec(c.Length), Txt(string.Join(" ", cores.GetValueOrDefault(c.Id)?.Select(k => k.Color) ?? Enumerable.Empty<string>())),
                Txt(c.From is { } f ? TagOf(f) : ""), Txt(c.To is { } t ? TagOf(t) : ""),
            };
            foreach (var n in names) cells.Add(Txt(c.Attributes.TryGetValue(n, out var a) ? a : ""));
            rows.Add(Row(cells, c.Id));
        }
        return Make(ExchangeKind.Cables, ReportSource.Cables, cols, rows);
    }

    private static ReportTable Articles(List<Entity> live, IArticleCatalog? catalog)
    {
        var (cols, _) = Header(ExchangeKind.Articles, Enumerable.Empty<ValueMap>());
        var rows = new List<ReportRow>();
        if (catalog != null)
        {
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var e in live)
                if (ProjectArticleRefs.Read(e) is { Length: > 0 } text)
                    foreach (var x in ArticleRefText.Parse(text).Entries) keys.Add(x.Key);
            foreach (var key in keys)
            {
                if (catalog.Find(key) is not { } a) continue;
                var cells = new List<ReportValue>
                {
                    Txt(a.Reference), Txt(a.Manufacturer), Txt(a.Family), Txt(a.Designation), Txt(a.Supplier), Txt(a.SupplierReference),
                    Txt(ExchangeLabels.Of(a.Unit)),
                    a.Price is { } p ? ReportValue.Of(p, FieldKind.UnitPrice) : ReportValue.Blank,
                    Txt(catalog.Currency),
                    a.Weight is { } w ? Dec(w) : ReportValue.Blank,
                    a.Size is { } s ? Dec(s.Width) : ReportValue.Blank, a.Size is { } s2 ? Dec(s2.Height) : ReportValue.Blank, a.Size is { } s3 ? Dec(s3.Depth) : ReportValue.Blank,
                    Txt(a.DatasheetUrl), Txt(ExchangeFields.YesNo(a.Obsolete)), Txt(a.Replacement),
                };
                rows.Add(Row(cells));
            }
        }
        return Make(ExchangeKind.Articles, ReportSource.Bom, cols, rows);
    }
}
