using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.TestSupport;

/// <summary>
/// Jeux de données de la phase 8 (implantation d'armoire) : articles fictifs « DEMO- » (aucune donnée de constructeur), armoire G2
/// et constructeurs. Les Id valent 0x0000000n pour que l'ordre des anomalies (tri par Id) soit lisible dans les tests.
/// </summary>
internal static class LayoutKit
{
    public const string Contactor = "DEMO-CT-45", AuxBlock = "DEMO-AUX-9", TermBlock = "DEMO-TB-5.2", EndCap = "DEMO-END-1",
        Enc600 = "DEMO-ENC-600", Rail = "DEMO-RAIL-TS35", Duct = "DEMO-DUCT-40", NoSize = "DEMO-NOSIZE", PlcCpu = "DEMO-PLC-1";

    public static EntityId Id(int n) => new(new Guid(n, 0, 0, new byte[8]));

    public static InMemoryArticleCatalog ArticleCatalog() => new(new[]
    {
        new Article { Reference = Contactor, Designation = "Contacteur fictif", Size = new Dimensions(45, 80, 75), Price = 10m },
        new Article { Reference = AuxBlock, Designation = "Bloc auxiliaire fictif", Size = new Dimensions(9, 80, 75), Price = 2m },
        new Article { Reference = TermBlock, Designation = "Borne fictive", Size = new Dimensions(5.2, 60, 40), Price = 0.5m },
        new Article { Reference = EndCap, Designation = "Plaque d'extrémité fictive", Size = new Dimensions(1, 60, 40), Price = 0.1m },
        new Article { Reference = Enc600, Designation = "Coffret fictif", Price = 100m },
        new Article { Reference = Rail, Designation = "Rail fictif", Unit = ArticleUnit.Meter, Size = new Dimensions(1000, 35, 7.5), Price = 4m },
        new Article { Reference = Duct, Designation = "Goulotte fictive", Unit = ArticleUnit.Meter, Size = new Dimensions(1000, 40, 60), Price = 3m },
        new Article { Reference = NoSize, Designation = "Article sans dimension" },
        new Article { Reference = PlcCpu, Designation = "Automate fictif", Size = new Dimensions(90, 100, 60), Price = 200m },
    });

    public static InMemorySymbolCatalog SymbolCatalog() => new(new[]
    {
        new SymbolDefinition { Key = "k.coil", Name = "k.coil", Role = SymbolRole.Coil, FunctionLetter = "K",
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "A1", Position = new Point2(0, -10) }, new ConnectionPoint { Id = "A2", Position = new Point2(0, 10) }) },
        new SymbolDefinition { Key = "x.term", Name = "x.term", Role = SymbolRole.Terminal, FunctionLetter = "X",
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 5) }) },
    });

    public static Enclosure Cabinet(int id = 1, string location = "CAB1", double minGap = 10, double edgeMargin = 20, double usableDepth = 200) => new()
    {
        Id = Id(id), Location = location, Width = 600, Height = 800, Depth = 250, PlateWidth = 550, PlateHeight = 750, UsableDepth = usableDepth,
        Rules = new LayoutRules(minGap, edgeMargin),
    };

    public static Component Comp(int id, string tag, string? article = null, string? location = null) => new()
    {
        Id = Id(1000 + id), Tag = tag, ArticleRef = article,
        Attributes = location == null ? ValueMap.Empty : ValueMap.Empty.With("location", location),
    };

    public static LayoutItem Item(int id, Enclosure e, LayoutItemKind kind, EntityId? target, double x, double y, Dimensions? size = null,
        EntityId? mountedOn = null, LayoutFace face = LayoutFace.MountingPlate, Rotation90 rotation = Rotation90.R0, string? article = null, string label = "") => new()
    {
        Id = Id(id), EnclosureId = e.Id, Face = face, Kind = kind, Target = target, Position = new Point2(x, y), Size = size, MountedOn = mountedOn,
        Rotation = rotation, ArticleRef = article, Label = label,
    };

    public static LayoutItem Dev(int id, Enclosure e, Component c, double x, double y, Dimensions? size, EntityId? rail = null) =>
        Item(id, e, LayoutItemKind.Device, c.Id, x, y, size, rail);

    public static LayoutItem RailItem(int id, Enclosure e, double x, double y, double length = 500, string? article = null, string label = "") =>
        Item(id, e, LayoutItemKind.Rail, null, x, y, new Dimensions(length, 35, 7.5), article: article, label: label);

    public static LayoutView View(int id, Enclosure e, EntityId folio, LayoutFace face = LayoutFace.MountingPlate, int scale = 5, double ox = 20, double oy = 20) => new()
    {
        Id = Id(id), FolioId = folio, EnclosureId = e.Id, Face = face, ScaleDenominator = scale, Origin = new Point2(ox, oy), Layer = "0",
    };

    /// <summary>
    /// Projet G2 : armoire 600 × 800 × 250 (plaque 550 × 750, écart 10, marge 20, profondeur utile 200), rail 500 × 35 × 7,5 en (25 ; 100) et
    /// 8 appareils posés à la main (Q1…Q8). Anomalies attendues : exactement une OutsideFace (Q1, 12,0), une Overlap (Q2/Q3), une GapViolation
    /// (Q3/Q4, 6,000), une EdgeMarginViolation (Q5), une DepthExceeded (Q6), une NotOnRail (Q8) ; Q6/Q7 jointifs sur le même rail.
    /// </summary>
    public static (List<Entity> Entities, Enclosure Enc, LayoutItem Rail, Folio Folio) G2(bool withArticles = true)
    {
        var enc = Cabinet();
        var folio = new Folio { Id = Id(900), Number = 1, Name = "Implantation", Kind = FolioKind.Layout };
        var rail = RailItem(100, enc, 25, 100);
        var es = new List<Entity> { new ProjectInfo { Id = Id(901) }, folio, enc, rail };
        string? art = withArticles ? Contactor : null;
        void D(int n, double x, double y, double w, double h, double d, bool onRail = false)
        {
            var c = Comp(n, "Q" + n, art);
            es.Add(c);
            es.Add(Dev(10 + n, enc, c, x, y, new Dimensions(w, h, d), onRail ? rail.Id : null));
        }
        D(1, 512, 300, 50, 50, 50);          // dépasse la plaque de 12 mm
        D(2, 100, 400, 60, 60, 50);          // chevauche Q3
        D(3, 140, 420, 60, 60, 50);          // à 6 mm de Q4
        D(4, 206, 420, 40, 60, 50);
        D(5, 10, 600, 40, 40, 50);           // à 10 mm du bord (marge 20)
        D(6, 100, 105, 40, 60, 195, true);   // 195 + 7,5 > 200
        D(7, 140, 105, 40, 60, 30, true);    // jointif de Q6 sur le même rail
        D(8, 300, 200, 40, 40, 30, true);    // axe du rail hors de l'appareil
        return (es, enc, rail, folio);
    }
}
