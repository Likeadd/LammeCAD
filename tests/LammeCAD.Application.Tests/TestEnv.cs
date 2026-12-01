using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Tests;

/// <summary>Environnement d'outils : document, index, accrochage, sélection, catalogue avec un symbole de test à deux broches.</summary>
public sealed class TestEnv
{
    public const string SymKey = "t.sym";

    public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("T");
    public EntityId Folio { get; }
    public InMemorySymbolCatalog Catalog { get; } = new();
    public SceneIndex Index { get; }
    public Snapper Snapper { get; }
    public Selection Selection { get; } = new();
    public ToolContext Ctx { get; }

    public TestEnv()
    {
        Folio = Doc.Folios.First().Id;
        Catalog.Add(new SymbolDefinition
        {
            Key = SymKey,
            Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-5, -5), new Point2(5, 5)) }),
            ConnectionPoints = ValueList.Of(
                new ConnectionPoint { Id = "A", Position = new Point2(0, -10) },
                new ConnectionPoint { Id = "B", Position = new Point2(5, 10) }),
        });
        Index = new SceneIndex(Doc, Catalog);
        Snapper = new Snapper(Doc, Index);
        Selection.Attach(Doc);
        Ctx = new ToolContext(Doc, Selection, Index, Snapper, Folio) { Zoom = 3 };
    }

    public static PointerInfo P(double x, double y, bool shift = false, bool ctrl = false) => new(new Point2(x, y), shift, ctrl);

    public static void Click(Tool t, double x, double y, bool shift = false, bool ctrl = false)
    {
        t.PointerMove(P(x, y, shift, ctrl));
        t.PointerDown(P(x, y, shift, ctrl));
        t.PointerUp(P(x, y, shift, ctrl));
    }

    public static void Drag(Tool t, double x0, double y0, double x1, double y1)
    {
        t.PointerDown(P(x0, y0));
        t.PointerMove(P((x0 + x1) / 2, (y0 + y1) / 2));
        t.PointerMove(P(x1, y1));
        t.PointerUp(P(x1, y1));
    }

    public T Add<T>(T e) where T : Entity
    {
        using var tx = Doc.Begin("add");
        tx.Add(e);
        tx.Commit();
        return e;
    }

    public GraphicShape Line(double x0, double y0, double x1, double y1, int z = 0) => Add(new GraphicShape
    {
        Id = EntityId.New(), FolioId = Folio, ZOrder = z, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(x0, y0), new Point2(x1, y1)),
    });

    public Wire Wire(int z, params (double X, double Y)[] pts) => Add(new Wire
    {
        Id = EntityId.New(), FolioId = Folio, ZOrder = z, Points = new ValueList<Point2>(pts.Select(p => new Point2(p.X, p.Y))),
    });

    public SymbolInstance Sym(double x, double y, Rotation90 r = Rotation90.R0, bool mirror = false) => Add(new SymbolInstance
    {
        Id = EntityId.New(), FolioId = Folio, SymbolKey = SymKey, Position = new Point2(x, y), Rotation = r, Mirror = mirror,
    });

    public IEnumerable<T> Of<T>() where T : FolioEntity => Doc.EntitiesOf(Folio).OfType<T>();
}
