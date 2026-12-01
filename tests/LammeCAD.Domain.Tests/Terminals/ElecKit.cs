using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Tests.Terminals;

/// <summary>Catalogue et constructeurs communs aux tests borniers / câbles / automates (phase 5).</summary>
internal static class ElecKit
{
    public const string Term = "x.term", Term2 = "x.term2", Dev = "q.dev", Motor = "m.motor", Sensor = "b.sensor",
        PlcIn = "plc.in", PlcOut = "plc.out", PlcDi8 = "plc.di8", Pe = "pe", Coil = "k.coil";

    private static ConnectionPoint Cp(string id, double x, double y, string label = "") => new() { Id = id, Position = new Point2(x, y), Label = label };

    private static SymbolDefinition Def(string key, SymbolRole role, string letter, ConnectionPoint[] pins, params string[][] links) => new()
    {
        Key = key, Role = role, FunctionLetter = letter, ConnectionPoints = pins.ToValueList(),
        InternalLinks = links.Select(l => new InternalLink { Pins = l.ToValueList() }).ToValueList(),
    };

    public static readonly InMemorySymbolCatalog Catalog = new(new[]
    {
        Def(Term, SymbolRole.Terminal, "X", new[] { Cp("1", 0, -5), Cp("2", 0, 5) }, new[] { "1", "2" }),
        Def(Term2, SymbolRole.Terminal, "X", new[] { Cp("1", -5, -5), Cp("2", -5, 5), Cp("3", 5, -5), Cp("4", 5, 5) }, new[] { "1", "2" }, new[] { "3", "4" }),
        Def(Dev, SymbolRole.Generic, "Q", new[] { Cp("1", 0, -10), Cp("2", 0, 10) }),
        Def(Motor, SymbolRole.Motor, "M", new[] { Cp("U", 0, -10, "U") }),
        Def(Sensor, SymbolRole.Sensor, "B", new[] { Cp("1", 0, -10), Cp("2", 0, 10) }),
        Def(PlcIn, SymbolRole.PlcInput, "A", new[] { Cp("1", 0, 0) }),
        Def(PlcOut, SymbolRole.PlcOutput, "A", new[] { Cp("1", 0, 0) }),
        Def(PlcDi8, SymbolRole.PlcModule, "A", Enumerable.Range(0, 8).Select(i => Cp("I" + i, i * 10, 0)).ToArray()),
        Def(Pe, SymbolRole.Earth, "", new[] { Cp("1", 0, 0) }),
        Def(Coil, SymbolRole.Coil, "K", new[] { Cp("A1", 0, -10, "A1"), Cp("A2", 0, 10, "A2") }),
    });

    public static Folio F(int number = 1) => new() { Id = EntityId.New(), Number = number, Name = $"F{number}" };

    public static SymbolInstance S(Folio f, string key, double x, double y, string tag = "") =>
        new() { Id = EntityId.New(), FolioId = f.Id, SymbolKey = key, Position = new Point2(x, y), Tag = tag };

    public static Wire W(Folio f, double x1, double y1, double x2, double y2, string? number = null, string? type = null) =>
        new() { Id = EntityId.New(), FolioId = f.Id, Points = ValueList.Of(new Point2(x1, y1), new Point2(x2, y2)), Number = number, WireType = type };

    public static TerminalStrip Strip(string tag, string first = "1") => new() { Id = EntityId.New(), Tag = tag, FirstNumber = first };

    public static TerminalLevel L(SymbolInstance? s = null, string pin = "", string bridge = "", string name = "") =>
        new() { Symbol = s == null ? null : new SymbolLink(s.Id, pin), Bridge = bridge, Name = name };

    public static Terminal T(TerminalStrip strip, params TerminalLevel[] levels) =>
        new() { Id = EntityId.New(), StripId = strip.Id, Levels = levels.Length == 0 ? ValueList.Of(new TerminalLevel()) : levels.ToValueList() };

    public static PotentialResult Pots(IEnumerable<Entity> es) => new PotentialEngine(Catalog).Compute(es.OfType<FolioEntity>());

    /// <summary>
    /// Bornier doré X1 : 12 bornes créées dans le désordre ; 1-11 dessinées de gauche à droite (y = 100), 12 réservée non dessinée ;
    /// borne 5 à deux niveaux (symbole double) ; ponts B1 = 1-2-3, B2 = 7-8 (niveau 1). Raccordements : 1A → Q1:2, 1B → M1:U,
    /// 5.2B → M2:U, 7A → Q2:2, 8A → Q3:2 (B2 relie deux potentiels distincts).
    /// </summary>
    public static (List<Entity> Es, TerminalStrip X1, Terminal[] T, Folio F) GoldenX1()
    {
        var f = F();
        var x1 = Strip("X1");
        var es = new List<Entity> { f, x1 };
        var t = new Terminal[13];
        double X(int i) => 30 + (20 * i);
        foreach (var i in new[] { 7, 3, 12, 1, 9, 5, 11, 2, 10, 4, 8, 6 })
        {
            if (i == 12) { t[i] = T(x1) with { Reserved = true }; es.Add(t[i]); continue; }
            var s = S(f, i == 5 ? Term2 : Term, X(i), 100);
            es.Add(s);
            var bridge = i is 1 or 2 or 3 ? "B1" : i is 7 or 8 ? "B2" : "";
            t[i] = i == 5 ? T(x1, L(s, "1"), L(s, "3")) : T(x1, L(s, bridge: bridge));
            es.Add(t[i]);
            if (i == 5)
            {
                var m2 = S(f, Motor, X(5) + 5, 130, "M2");
                es.Add(m2);
                es.Add(W(f, X(5) + 5, 105, X(5) + 5, 120));
            }
        }
        var q1 = S(f, Dev, X(1), 70, "Q1");
        var m1 = S(f, Motor, X(1), 130, "M1");
        es.AddRange(new Entity[] { q1, m1, W(f, X(1), 80, X(1), 95, "12"), W(f, X(1), 105, X(1), 120) });
        foreach (var (i, tag) in new[] { (7, "Q2"), (8, "Q3") })
            es.AddRange(new Entity[] { S(f, Dev, X(i), 70, tag), W(f, X(i), 80, X(i), 95) });
        return (es, x1, t, f);
    }
}
