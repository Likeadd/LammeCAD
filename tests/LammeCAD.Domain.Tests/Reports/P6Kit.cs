using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Tests.Reports;

/// <summary>Catalogues et projet doré de la phase 6 (références d'articles fictives, aucune donnée de constructeur).</summary>
internal static class P6Kit
{
    public const string Coil = "k.coil", No = "k.no", Pow = "k.pow", Motor = "m.motor", Term = "x.term", OffOut = "off.out", OffIn = "off.in", Dev = "q.dev";

    private static ConnectionPoint Cp(string id, double x, double y) => new() { Id = id, Position = new Point2(x, y), Label = id };

    private static SymbolDefinition Def(string key, SymbolRole role, string letter, params ConnectionPoint[] pins) => new()
    {
        Key = key, Name = key, Role = role, FunctionLetter = letter, ConnectionPoints = pins.ToValueList(),
    };

    public static readonly InMemorySymbolCatalog Lib = new(new[]
    {
        Def(Coil, SymbolRole.Coil, "K", Cp("A1", 0, -10), Cp("A2", 0, 10)),
        Def(No, SymbolRole.ContactNo, "K", Cp("13", 0, -10), Cp("14", 0, 10)),
        Def(Pow, SymbolRole.PowerContact, "K", Cp("1", -10, -10), Cp("2", -10, 10), Cp("3", 0, -10), Cp("4", 0, 10), Cp("5", 10, -10), Cp("6", 10, 10)),
        Def(Motor, SymbolRole.Motor, "M", Cp("U", 0, -10)),
        Def(Dev, SymbolRole.Generic, "Q", Cp("1", 0, -10), Cp("2", 0, 10)),
        Def(Term, SymbolRole.Terminal, "X", Cp("1", 0, -5), Cp("2", 0, 5)) with { InternalLinks = ValueList.Of(new InternalLink { Pins = ValueList.Of("1", "2") }) },
        Def(OffOut, SymbolRole.OffPageOut, "", Cp("1", 0, 0)),
        Def(OffIn, SymbolRole.OffPageIn, "", Cp("1", 0, 0)),
    });

    public static readonly DateTimeOffset Day = new(2026, 11, 12, 0, 0, 0, TimeSpan.Zero);

    public static InMemoryArticleCatalog Cat() => new(new[]
    {
        new Article
        {
            Reference = "CT-09", Manufacturer = "Fabricant A", Family = "Contacteurs", Designation = "Contacteur 9 A 3P+1NO", Price = 25.40m,
            Supplier = "Distributeur 1", Accessories = ValueList.Of(new ArticleAccessory("SUP-1")), Updated = Day,
            Channels = ValueList.Of(new ArticleChannel("coil", Role: SymbolRole.Coil), new ArticleChannel("main", Pow), new ArticleChannel("aux", "", SymbolRole.ContactNo, 1)),
        },
        new Article { Reference = "SUP-1", Manufacturer = "Fabricant A", Family = "Accessoires", Designation = "Antiparasite", Price = 5m, Updated = Day },
        new Article { Reference = "MPCB-10", Manufacturer = "Fabricant A", Family = "Disjoncteurs", Designation = "Disjoncteur moteur 10 A", Price = 48m, Obsolete = true, Replacement = "MPCB-10N", Updated = Day },
        new Article { Reference = "MPCB-10N", Manufacturer = "Fabricant A", Family = "Disjoncteurs", Designation = "Disjoncteur moteur 10 A (nouveau)", Price = 51m, Updated = Day },
        new Article { Reference = "TB-2.5", Manufacturer = "Fabricant B", Family = "Bornes", Designation = "Borne 2,5 mm²", Price = 0.85m, Supplier = "Distributeur 2", Updated = Day },
        new Article { Reference = "CAB-3G2.5", Manufacturer = "Fabricant C", Family = "Câbles", Designation = "Câble 3G2,5", Price = 2.10m, Unit = ArticleUnit.Meter, Updated = Day },
    });

    public static Folio F(int number) => new() { Id = EntityId.New(), Number = number, Name = $"F{number}" };

    public static SymbolInstance S(Folio f, string key, double x, double y, string tag = "", EntityId? component = null, ValueMap? attrs = null) =>
        new() { Id = EntityId.New(), FolioId = f.Id, SymbolKey = key, Position = new Point2(x, y), Tag = tag, ComponentId = component, Attributes = attrs ?? ValueMap.Empty };

    public static Wire W(Folio f, double x1, double y1, double x2, double y2, string? number = null) =>
        new() { Id = EntityId.New(), FolioId = f.Id, Points = ValueList.Of(new Point2(x1, y1), new Point2(x2, y2)), Number = number };

    public static PotentialResult Pots(IEnumerable<Entity> es) => new PotentialEngine(Lib).Compute(es.OfType<FolioEntity>());

    /// <summary>
    /// Projet doré : K1, K2, K3 = composants « CT-09 » (casse/espaces variés) avec bobine + contact (K1 : contact sur le folio 2) ;
    /// Q1 = « MPCB-10 » (obsolète) ; M1 = symbole seul d'article inconnu « REF-INCONNUE » ; bornier X1 de 2 bornes « TB-2.5 » ;
    /// câble W1 « CAB-3G2.5 » de 12,5 m (article au mètre).
    /// </summary>
    public static (List<Entity> Es, Dictionary<string, Entity> By) Golden()
    {
        var f1 = F(1);
        var f2 = F(2);
        var es = new List<Entity> { new ProjectInfo { Id = EntityId.New() }, f1, f2 };
        var by = new Dictionary<string, Entity> { ["F1"] = f1, ["F2"] = f2 };
        var refs = new[] { "CT-09", "ct-09", " CT-09 " };
        for (int i = 1; i <= 3; i++)
        {
            var c = new Component { Id = EntityId.New(), Tag = "K" + i, ArticleRef = refs[i - 1] };
            var coil = S(f1, Coil, 40 * i, 60, component: c.Id);
            var contact = S(i == 1 ? f2 : f1, No, 40 * i, 150, component: c.Id);
            es.AddRange(new Entity[] { c, coil, contact });
            by["K" + i] = c;
            by["K" + i + ".coil"] = coil;
            by["K" + i + ".no"] = contact;
        }
        var q1 = new Component { Id = EntityId.New(), Tag = "Q1", ArticleRef = "MPCB-10" };
        var q1s = S(f1, Dev, 200, 60, component: q1.Id);
        var m1 = S(f1, Motor, 260, 60, "M1", attrs: ValueMap.Empty.With("article", "REF-INCONNUE"));
        var x1 = new TerminalStrip { Id = EntityId.New(), Tag = "X1", Location = "CAB1" };
        var t1s = S(f1, Term, 300, 100);
        var t1 = new Terminal { Id = EntityId.New(), StripId = x1.Id, Number = "1", ArticleRef = "TB-2.5", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(t1s.Id) }) };
        var t2 = new Terminal { Id = EntityId.New(), StripId = x1.Id, Number = "2", ArticleRef = "TB-2.5" };
        var w1 = new Cable { Id = EntityId.New(), Tag = "W1", Reference = "CAB-3G2.5", Length = 12.5, CoreCount = 3, HasProtectiveCore = true, CrossSection = 2.5 };
        var wire = W(f1, 300, 105, 300, 130, "101");
        es.AddRange(new Entity[] { q1, q1s, m1, x1, t1s, t1, t2, w1, wire });
        by["Q1"] = q1; by["Q1.s"] = q1s; by["M1"] = m1; by["X1"] = x1; by["X1:1"] = t1; by["X1:2"] = t2; by["W1"] = w1; by["wire"] = wire; by["X1:1.s"] = t1s;
        return (es, by);
    }

    public static List<T> Shuffle<T>(IEnumerable<T> xs, Random r) => xs.OrderBy(_ => r.Next()).ToList();
}
