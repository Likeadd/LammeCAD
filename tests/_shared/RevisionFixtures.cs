using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.TestSupport;

/// <summary>
/// Projet doré G3 de la phase 9 (comparaison) : 3 folios, révision « R1 » = l'état de <see cref="R1"/>, puis un symbole ajouté, un fil
/// supprimé et le composant K1 renommé K2 (<see cref="Current"/>). Id fixes 0x0000000n.
/// </summary>
internal static class RevisionFixtures
{
    public static readonly Guid R1Id = new("11111111-2222-3333-4444-555555555555");

    public static EntityId Id(int n) => new(new Guid(n, 0, 0, new byte[8]));

    public static List<Entity> R1() => new()
    {
        new ProjectInfo { Id = Id(1), Name = "G3" },
        new Folio { Id = Id(2), Number = 1, Name = "Folio 1" },
        new Folio { Id = Id(3), Number = 2, Name = "Folio 2" },
        new Folio { Id = Id(4), Number = 3, Name = "Folio 3" },
        new Component { Id = Id(10), Tag = "K1", FunctionCode = "K" },
        new Component { Id = Id(11), Tag = "Q1", FunctionCode = "Q" },
        new SymbolInstance { Id = Id(20), FolioId = Id(2), SymbolKey = VerificationFixtures.Coil, Position = new Point2(50, 50), Tag = "K1", ComponentId = Id(10) },
        new SymbolInstance { Id = Id(21), FolioId = Id(2), SymbolKey = VerificationFixtures.Dev, Position = new Point2(150, 50), Tag = "Q1", ComponentId = Id(11) },
        new Wire { Id = Id(30), FolioId = Id(2), Points = ValueList.Of(new Point2(60, 50), new Point2(140, 50)) },
        new Wire { Id = Id(31), FolioId = Id(3), Points = ValueList.Of(new Point2(0, 0), new Point2(10, 0)) },
        new TextItem { Id = Id(40), FolioId = Id(4), Position = new Point2(5, 5), Text = "Note" },
    };

    /// <summary>R1 + 1 symbole ajouté (#23), 1 fil supprimé (#31), composant #10 renommé K2.</summary>
    public static List<Entity> Current()
    {
        var es = R1();
        es.RemoveAll(e => e.Id == Id(31));
        es[es.FindIndex(e => e.Id == Id(10))] = new Component { Id = Id(10), Tag = "K2", FunctionCode = "K" };
        es.Add(new SymbolInstance { Id = Id(23), FolioId = Id(3), SymbolKey = VerificationFixtures.Dev, Position = new Point2(20, 20), Tag = "Q2" });
        return es;
    }
}
