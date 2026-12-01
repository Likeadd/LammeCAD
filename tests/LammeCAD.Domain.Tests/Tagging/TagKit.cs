using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Domain.Tests.Tagging;

/// <summary>Catalogue et constructeurs communs aux tests de repérage et de renvois.</summary>
internal static class TagKit
{
    public const string Coil = "k.coil", No = "k.no", Nc = "k.nc", Co = "k.co", Pow = "k.pow", Push = "s.no", Motor = "m.motor",
        Term = "x.term", OpIn = "op.in", OpOut = "op.out", Earth = "pe", Src = "src", Unknown = "nope";

    private static ConnectionPoint Cp(string id, double x, double y, string label = "") => new() { Id = id, Position = new Point2(x, y), Label = label };

    private static SymbolDefinition Def(string key, SymbolRole role, string letter, params ConnectionPoint[] pins) =>
        new() { Key = key, Role = role, FunctionLetter = letter, ConnectionPoints = pins.ToValueList() };

    public static readonly InMemorySymbolCatalog Catalog = new(new[]
    {
        Def(Coil, SymbolRole.Coil, "K", Cp("A1", 0, -10, "A1"), Cp("A2", 0, 10, "A2")),
        Def(No, SymbolRole.ContactNo, "K", Cp("13", 0, -10, "13"), Cp("14", 0, 10, "14")),
        Def(Nc, SymbolRole.ContactNc, "K", Cp("21", 0, -10, "21"), Cp("22", 0, 10, "22")),
        Def(Co, SymbolRole.ContactCo, "K", Cp("11", 0, 10, "11"), Cp("12", -5, -10, "12"), Cp("14", 5, -10, "14")),
        Def(Pow, SymbolRole.PowerContact, "K", Cp("1", -5, -10, "1"), Cp("2", -5, 10, "2"), Cp("3", 0, -10, "3"), Cp("4", 0, 10, "4"), Cp("5", 5, -10, "5"), Cp("6", 5, 10, "6")),
        Def(Push, SymbolRole.ContactNo, "S", Cp("13", 0, -10, "13"), Cp("14", 0, 10, "14")),
        Def(Motor, SymbolRole.Motor, "M", Cp("U", 0, -10, "U"), Cp("V", 5, -10, "V")),
        Def(Term, SymbolRole.Terminal, "X", Cp("1", 0, -5), Cp("2", 0, 5)),
        Def(OpIn, SymbolRole.OffPageIn, "", Cp("1", 0, 0)),
        Def(OpOut, SymbolRole.OffPageOut, "", Cp("1", 0, 0)),
        Def(Earth, SymbolRole.Earth, "", Cp("1", 0, 0)),
        Def(Src, SymbolRole.Source, "G", Cp("L", 0, 0, "L1"), Cp("N", 10, 0, "N")),
    });

    /// <summary>Folio A3 standard : 20 colonnes de 19,5 mm et 8 rangées dans le cadre intérieur (marge 15 mm).</summary>
    public static Folio F(int number) => new() { Id = EntityId.New(), Number = number, Name = $"F{number}" };

    /// <summary>Abscisse du milieu de la colonne <paramref name="col"/> (1-based) d'un folio standard.</summary>
    public static double ColX(int col) => FolioFrame.Of(new Folio { Id = default }).Cell(col, 1).Center.X;

    public static SymbolInstance S(Folio f, string key, int col, double y = 50, string tag = "", EntityId? component = null, bool locked = false, ValueMap? attrs = null)
    {
        var a = attrs ?? ValueMap.Empty;
        if (locked) a = a.With(TagEngine.LockedAttribute, "true");
        return new SymbolInstance { Id = EntityId.New(), FolioId = f.Id, SymbolKey = key, Position = new Point2(ColX(col), y), Tag = tag, ComponentId = component, Attributes = a };
    }

    public static SymbolInstance OffPage(Folio f, string key, int col, string label, double y = 50) =>
        S(f, key, col, y, attrs: ValueMap.Empty.With(PotentialEngine.LabelAttribute, label));

    public static Component C(string tag = "", string function = "", ValueMap? attrs = null) =>
        new() { Id = EntityId.New(), Tag = tag, FunctionCode = function, Attributes = attrs ?? ValueMap.Empty };

    public static ProjectInfo Project(params (string Key, string Value)[] settings) =>
        new() { Id = EntityId.New(), Settings = new ValueMap(settings.Select(s => KeyValuePair.Create(s.Key, s.Value))) };

    public static Wire W(Folio f, params (double X, double Y)[] pts) =>
        new() { Id = EntityId.New(), FolioId = f.Id, Points = pts.Select(p => new Point2(p.X, p.Y)).ToValueList() };

    public static PotentialResult ComputePotentials(IEnumerable<Entity> es) => new PotentialEngine(Catalog).Compute(es.OfType<FolioEntity>());

    /// <summary>Repère final de chaque entité après application du plan.</summary>
    public static Dictionary<EntityId, string> TagsAfter(TagPlan plan, IEnumerable<Entity> es) =>
        plan.ApplyTo(es).Where(e => e is Component or SymbolInstance)
            .ToDictionary(e => e.Id, e => e is Component c ? c.Tag : ((SymbolInstance)e).Tag);
}
