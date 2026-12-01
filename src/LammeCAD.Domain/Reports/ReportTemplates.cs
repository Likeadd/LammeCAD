namespace LammeCAD.Domain.Reports;

/// <summary>Définitions prédéfinies (modifiables par copie <c>with</c>, sérialisables en <c>lammecad-report/1</c>).</summary>
public static class ReportTemplates
{
    private static ReportDefinition Def(string key, string title, ReportSource source, string[] columns, string[]? sort = null,
        string groupBy = "", bool totals = false, ReportFilter[]? filters = null, (string Field, ReportAggregate A)[]? aggregates = null) => new()
    {
        Key = key, Title = title, Source = source, GroupBy = groupBy, Totals = totals,
        Columns = columns.Select(c => new ReportColumn(c, "", aggregates?.FirstOrDefault(a => a.Field == c).A ?? ReportAggregate.None)).ToValueList(),
        Sort = (sort ?? Array.Empty<string>()).Select(s => new ReportSort(s)).ToValueList(),
        Filters = (filters ?? Array.Empty<ReportFilter>()).ToValueList(),
    };

    /// <summary>
    /// Nomenclature générale : une ligne par article, quantités, repères, prix, total des prix ; inconnus/obsolètes marqués (état +
    /// drapeaux). Pas de total des quantités : il additionnerait pièces et mètres.
    /// </summary>
    public static readonly ReportDefinition Bom = Def("bom", "Nomenclature", ReportSource.Bom,
        new[] { "reference", "designation", "manufacturer", "quantity", "unit", "tags", "unitPrice", "totalPrice", "status" },
        new[] { "manufacturer", "reference" }, totals: true,
        aggregates: new[] { ("totalPrice", ReportAggregate.Sum) });

    public static readonly ReportDefinition Components = Def("components", "Liste des composants", ReportSource.Components,
        new[] { "tag", "description", "folio", "position", "article", "manufacturer", "location" }, new[] { "tag" });

    public static readonly ReportDefinition Wires = Def("wires", "Liste des fils", ReportSource.Wires,
        new[] { "number", "potential", "type", "section", "folio", "position", "cable", "color" }, new[] { "number" });

    public static readonly ReportDefinition Cables = Def("cables", "Liste des câbles", ReportSource.Cables,
        new[] { "tag", "designation", "type", "from", "to", "length", "article" }, new[] { "tag" }, totals: true,
        aggregates: new[] { ("length", ReportAggregate.Sum) });

    public static readonly ReportDefinition Terminals = Def("terminals", "Liste des borniers", ReportSource.Terminals,
        new[] { "designation", "kind", "levels", "reserved", "article", "folio", "position" }, groupBy: "strip");

    public static readonly ReportDefinition Io = Def("io", "Liste des entrées/sorties", ReportSource.Io,
        new[] { "plc", "module", "address", "type", "signal", "comment", "device", "position" });

    public static readonly ReportDefinition CrossReferences = Def("crossrefs", "Liste des renvois croisés", ReportSource.CrossReferences,
        new[] { "kind", "tag", "from", "to", "detail" });

    public static readonly ReportDefinition Folios = Def("folios", "Liste des folios", ReportSource.Folios,
        new[] { "label", "name", "title", "kind", "revision" });

    public static readonly ReportDefinition Untagged = Def("untagged", "Symboles non repérés", ReportSource.Symbols,
        new[] { "folio", "position", "symbol", "name" },
        filters: new[] { new ReportFilter("isDevice", FilterOperator.Equals, "oui"), new ReportFilter("tag", FilterOperator.Blank) });

    public static readonly ReportDefinition Errors = Def("errors", "Liste des erreurs", ReportSource.Issues,
        new[] { "module", "kind", "subject", "detail", "folio", "severity", "rule" }, totals: true, aggregates: new[] { ("kind", ReportAggregate.Count) });

    public static readonly ReportDefinition Signals = Def("signals", "Liste des signaux", ReportSource.Signals,
        new[] { "name", "number", "wires", "pins", "folios" });

    public static IReadOnlyList<ReportDefinition> All { get; } = new[] { Bom, Components, Wires, Cables, Terminals, Io, CrossReferences, Folios, Untagged, Errors, Signals };

    public static ReportDefinition? Find(string key) => All.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.Ordinal));
}
