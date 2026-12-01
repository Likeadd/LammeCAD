using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.TestSupport;

/// <summary>Catalogue minimal et dessins de test des phases borniers / câbles / automates (symboles génériques, aucune donnée de constructeur).</summary>
internal static class ElectricalScene
{
    public const string Term = "x.term", Pe = "pe", PlcIn = "plc.in";

    public sealed record Cabling(SymbolInstance[] Top, SymbolInstance[] Bottom, Wire[] Wires);

    private static ConnectionPoint Cp(string id, double x, double y) => new() { Id = id, Position = new Point2(x, y) };

    public static InMemorySymbolCatalog Catalog() => new(new[]
    {
        new SymbolDefinition
        {
            Key = Term, Role = SymbolRole.Terminal, FunctionLetter = "X", ConnectionPoints = ValueList.Of(Cp("1", 0, -5), Cp("2", 0, 5)),
            InternalLinks = ValueList.Of(new InternalLink { Pins = ValueList.Of("1", "2") }),
        },
        new SymbolDefinition { Key = Pe, Role = SymbolRole.Earth, ConnectionPoints = ValueList.Of(Cp("1", 0, 0)) },
        new SymbolDefinition { Key = PlcIn, Role = SymbolRole.PlcInput, FunctionLetter = "A", ConnectionPoints = ValueList.Of(Cp("1", 0, 0)) },
    });

    private static T Add<T>(ProjectDocument doc, T e) where T : Entity
    {
        using var tx = doc.Begin("scène de test");
        tx.Add(e);
        tx.Commit();
        return e;
    }

    /// <summary>n colonnes de bornes (haut y = 100, bas y = 200) reliées par des fils de 2,5 mm² ; la première colonne est reliée à la terre (PE).</summary>
    public static Cabling DrawCabling(ProjectDocument doc, EntityId folio, int n = 4)
    {
        var top = new SymbolInstance[n];
        var bottom = new SymbolInstance[n];
        var wires = new Wire[n];
        for (int i = 0; i < n; i++)
        {
            double x = 50 + (20 * i);
            top[i] = Add(doc, new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = Term, Position = new Point2(x, 100) });
            bottom[i] = Add(doc, new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = Term, Position = new Point2(x, 200) });
            wires[i] = Add(doc, new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(x, 105), new Point2(x, 195)), WireType = "H07V-K 2,5 mm²" });
        }
        Add(doc, new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = Pe, Position = new Point2(50, 80) });
        Add(doc, new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(50, 80), new Point2(50, 95)) });
        return new Cabling(top, bottom, wires);
    }

    /// <summary>n voies d'entrée d'automate dessinées (symbole PlcInput à une broche).</summary>
    public static SymbolInstance[] DrawPlcInputs(ProjectDocument doc, EntityId folio, int n = 4) =>
        Enumerable.Range(0, n).Select(i => Add(doc, new SymbolInstance
        {
            Id = EntityId.New(), FolioId = folio, SymbolKey = PlcIn, Position = new Point2(300 + (20 * i), 100),
        })).ToArray();
}
