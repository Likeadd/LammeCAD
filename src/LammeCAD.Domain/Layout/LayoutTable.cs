using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Domain.Layout;

/// <summary>Ligne de la liste d'implantation (cellules texte au format français, neutres : l'export applique la neutralisation anti-formules).</summary>
public sealed record LayoutRow(EntityId Item, string Enclosure, string Face, string Kind, string Tag, string Article, string Designation,
    string Size, string X, string Y, string Rail, string Quantity, string Issues)
{
    /// <summary>Cellules dans l'ordre de <see cref="LayoutTable.Columns"/>.</summary>
    public ValueList<string> Cells() => ValueList.Of(Enclosure, Face, Kind, Tag, Article, Designation, Size, X, Y, Rail, Quantity, Issues);
}

/// <summary>
/// Liste d'implantation : une ligne par élément placé. Fonction pure, déterministe. Le repère, l'article et l'encombrement sont lus sur les
/// cibles (aucune duplication). Ordre : armoire (localisation naturelle, Id), face, Y, X, Id.
/// </summary>
public sealed record LayoutTable(ValueList<LayoutRow> Rows)
{
    public static readonly ValueList<string> Columns = ValueList.Of("Armoire", "Face", "Type", "Repère", "Article", "Désignation",
        "L × H × P (mm)", "X (mm)", "Y (mm)", "Rail", "Quantité", "Anomalies");

    public static LayoutTable Build(LayoutContext ctx, LayoutReport report, EntityId? enclosure = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(report);
        var byItem = new Dictionary<EntityId, List<LayoutIssue>>();
        foreach (var i in report.Issues)
        {
            Add(byItem, i.Subject, i);
            if (i.Other is { } o && i.Kind is LayoutIssueKind.Overlap or LayoutIssueKind.GapViolation) Add(byItem, o, i);
        }
        var items = ctx.Items.ToDictionary(i => i.Id);
        var rows = new List<(Enclosure Enc, LayoutItem Item, LayoutRow Row)>();
        foreach (var it in ctx.Items)
        {
            if (it.Error() != null || (enclosure != null && it.EnclosureId != enclosure)) continue;
            if (ctx.Entities.GetValueOrDefault(it.EnclosureId) is not Enclosure enc) continue;
            var size = LayoutSizes.Resolve(it, ctx);
            string tag, article;
            if (it.IsOwn) { tag = it.Label.Trim(); article = (it.ArticleRef ?? "").Trim(); }
            else { var info = ctx.Target(it); tag = info.Tag; article = info.ArticleText; }
            var entries = ArticleRefText.Parse(article).Entries;
            var first = entries.Select(e => ctx.Articles.Find(e.Reference)).FirstOrDefault(a => a != null);
            string rail = it.MountedOn is { } rid && items.TryGetValue(rid, out var r) ? RailName(r) : "";
            string quantity = it.IsOwn ? OwnQuantity(it, entries, ctx.Articles) : "1";
            var issues = byItem.TryGetValue(it.Id, out var l) ? string.Join("; ", l.Select(Label).Distinct()) : "";
            var row = new LayoutRow(it.Id, Location(enc), FaceCell(enc, it), KindLabel(it.Kind), tag, article,
                first?.Designation.Trim() ?? "",
                size.IsKnown ? $"{LayoutText.Num(size.Width)} × {LayoutText.Num(size.Height)} × {LayoutText.Num(size.Depth)}" : "?",
                LayoutText.Num(it.Position.X), LayoutText.Num(it.Position.Y), rail, quantity, issues);
            rows.Add((enc, it, row));
        }
        rows.Sort((a, b) =>
        {
            int c = PowerBalance.CompareNatural(LayoutText.NormalizeLocation(a.Enc.Location), LayoutText.NormalizeLocation(b.Enc.Location));
            if (c == 0) c = a.Enc.Id.Value.CompareTo(b.Enc.Id.Value);
            if (c == 0) c = a.Item.Face.CompareTo(b.Item.Face);
            if (c == 0) c = a.Item.Sheet.CompareTo(b.Item.Sheet);
            if (c == 0) c = a.Item.Position.Y.CompareTo(b.Item.Position.Y);
            if (c == 0) c = a.Item.Position.X.CompareTo(b.Item.Position.X);
            return c != 0 ? c : a.Item.Id.Value.CompareTo(b.Item.Id.Value);
        });
        return new LayoutTable(rows.Select(r => r.Row).ToValueList());
    }

    /// <summary>
    /// Quantité d'un élément propre : somme, sur les entrées d'article au mètre, de n × métrage (règle <see cref="BomBuilder.MetreQuantity"/>,
    /// la même que la nomenclature) ; « 1 » si aucune entrée au mètre.
    /// </summary>
    private static string OwnQuantity(LayoutItem it, IReadOnlyList<ArticleRefEntry> entries, IArticleCatalog articles)
    {
        decimal total = 0;
        bool metre = false;
        foreach (var x in entries)
        {
            if (articles.Find(x.Reference)?.Unit != ArticleUnit.Meter) continue;
            metre = true;
            total += x.Quantity * BomBuilder.MetreQuantity((it.Size?.Width ?? 0) / 1000.0);
        }
        return metre ? total.ToString("F3", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + " m" : "1";
    }

    private static void Add(Dictionary<EntityId, List<LayoutIssue>> d, EntityId id, LayoutIssue i)
    {
        if (!d.TryGetValue(id, out var l)) d[id] = l = new List<LayoutIssue>();
        l.Add(i);
    }

    private static string Location(Enclosure e) => LayoutText.NormalizeLocation(e.Location) is { Length: > 0 } l ? "+" + l : "";

    private static string RailName(LayoutItem rail) =>
        rail.Label.Trim().Length > 0 ? rail.Label.Trim() : (rail.ArticleRef ?? "").Trim().Length > 0 ? rail.ArticleRef!.Trim() : "Rail";

    /// <summary>« Porte » ou « Plaque » suivi de l'indice (« Plaque 2 »).</summary>
    public static string FaceLabel(LayoutFace face, int sheet) => (face == LayoutFace.Front ? "Porte " : "Plaque ") + sheet.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Libellé de la colonne « Face » : « Porte » / « Plaque » tant que l'armoire n'en a qu'une, sinon avec l'indice (« Plaque 2 »).</summary>
    private static string FaceCell(Enclosure enc, LayoutItem it) =>
        enc.SheetCount(it.Face) > 1 ? FaceLabel(it.Face, it.Sheet) : it.Face == LayoutFace.Front ? "Porte" : "Plaque";

    /// <summary>Libellé français du type d'élément.</summary>
    public static string KindLabel(LayoutItemKind k) => k switch
    {
        LayoutItemKind.Device => "Appareil",
        LayoutItemKind.TerminalStrip => "Bornier",
        LayoutItemKind.Plc => "Automate",
        LayoutItemKind.Rail => "Rail",
        LayoutItemKind.Duct => "Goulotte",
        LayoutItemKind.Zone => "Zone",
        _ => "Accessoire",
    };

    /// <summary>Libellé français d'une anomalie d'implantation.</summary>
    public static string Label(LayoutIssue i) => LabelOf(i.Kind);

    public static string LabelOf(LayoutIssueKind k) => k switch
    {
        LayoutIssueKind.MissingEnclosure => "Armoire absente",
        LayoutIssueKind.InvalidEnclosure => "Armoire invalide",
        LayoutIssueKind.InvalidItem => "Élément invalide",
        LayoutIssueKind.MissingTarget => "Cible absente",
        LayoutIssueKind.InvalidTarget => "Cible invalide",
        LayoutIssueKind.UnknownSize => "Dimension inconnue",
        LayoutIssueKind.OutsideFace => "Hors de la face",
        LayoutIssueKind.Overlap => "Chevauchement",
        LayoutIssueKind.GapViolation => "Écart insuffisant",
        LayoutIssueKind.EdgeMarginViolation => "Marge de bord insuffisante",
        LayoutIssueKind.DepthExceeded => "Profondeur utile dépassée",
        LayoutIssueKind.MissingRail => "Rail absent",
        LayoutIssueKind.NotOnRail => "Hors du rail",
        LayoutIssueKind.DuplicatePlacement => "Placé plusieurs fois",
        LayoutIssueKind.LocationConflict => "Localisation différente de l'armoire",
        LayoutIssueKind.DuplicateEnclosureLocation => "Localisation d'armoire en double",
        LayoutIssueKind.DuplicateTag => "Repère en double",
        LayoutIssueKind.Unplaced => "Non placé",
        LayoutIssueKind.MissingBoard => "Tableau absent",
        LayoutIssueKind.DuctFillExceeded => "Goulotte trop remplie",
        LayoutIssueKind.DuctWireOrphan => "Fil rattaché introuvable",
        LayoutIssueKind.DoorOverlap => "Portes qui se chevauchent",
        LayoutIssueKind.HandleMisaligned => "Poignée non alignée sur le sectionneur",
        _ => k.ToString(),
    };
}
