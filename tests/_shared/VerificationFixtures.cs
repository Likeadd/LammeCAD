using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.TestSupport;

/// <summary>
/// Projet doré G1 de la phase 9 (vérificateur) : Id fixes 0x0000000n (ordre des constats lisible), construit en code, symboles génériques
/// (aucune donnée de constructeur). Contient exactement : deux composants K1 (contacteurs, articles DEMO-), une borne X1:3 non réservée sans
/// raccordement, un câble W1 (3 âmes déclarées, aucune créée), deux broches de source « L1 » et « N » reliées par un fil, un composant Q1 sans
/// article, un élément d'implantation dont la cible a été supprimée, un bornier K1 (repère identique à celui d'un équipement).
/// </summary>
internal static class VerificationFixtures
{
    public const string Coil = "g1.coil", Dev = "g1.dev", Src = "g1.src", Term = "g1.term";

    public static EntityId Id(int n) => new(new Guid(n, 0, 0, new byte[8]));

    private static readonly ValueList<SymbolPrimitive> Box = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-5, -5), new Point2(5, 5)) });

    /// <summary>Symboles sans broche (sauf la source et la borne) : aucune anomalie de broche libre parasite. Valides pour l'import en bibliothèque (--symbols).</summary>
    public static InMemorySymbolCatalog Symbols() => new(new[]
    {
        new SymbolDefinition { Key = Coil, Name = Coil, Category = "test", Role = SymbolRole.Generic, FunctionLetter = "K", Primitives = Box },
        new SymbolDefinition { Key = Dev, Name = Dev, Category = "test", Role = SymbolRole.Generic, FunctionLetter = "Q", Primitives = Box },
        new SymbolDefinition
        {
            Key = Src, Name = Src, Category = "test", Role = SymbolRole.Source, Primitives = Box,
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "L", Position = new Point2(0, 0), Label = "L1" }, new ConnectionPoint { Id = "N", Position = new Point2(10, 0), Label = "N" }),
        },
        new SymbolDefinition
        {
            Key = Term, Name = Term, Category = "test", Role = SymbolRole.Terminal, FunctionLetter = "X", Primitives = Box,
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 5) }),
            InternalLinks = ValueList.Of(new InternalLink { Pins = ValueList.Of("1", "2") }),
        },
    });

    public static List<Entity> G1()
    {
        var folio = new Folio { Id = Id(2), Number = 1, Name = "Folio 1" };
        var enclosure = new Enclosure
        {
            Id = Id(15), Location = "CAB1", Width = 600, Height = 800, Depth = 250, PlateWidth = 550, PlateHeight = 750,
        };
        return new List<Entity>
        {
            new ProjectInfo { Id = Id(1), Name = "G1" },
            folio,
            new Component { Id = Id(3), Tag = "K1", FunctionCode = "K", ArticleRef = "DEMO-CT-45" },
            new Component { Id = Id(4), Tag = "K1", FunctionCode = "K", ArticleRef = "DEMO-CT-45" },
            new Component { Id = Id(5), Tag = "Q1", FunctionCode = "Q" },
            new SymbolInstance { Id = Id(6), FolioId = folio.Id, SymbolKey = Coil, Position = new Point2(50, 50), Tag = "K1", ComponentId = Id(3) },
            new SymbolInstance { Id = Id(7), FolioId = folio.Id, SymbolKey = Coil, Position = new Point2(50, 150), Tag = "K1", ComponentId = Id(4) },
            new SymbolInstance { Id = Id(8), FolioId = folio.Id, SymbolKey = Dev, Position = new Point2(150, 50), Tag = "Q1", ComponentId = Id(5) },
            new SymbolInstance { Id = Id(9), FolioId = folio.Id, SymbolKey = Src, Position = new Point2(200, 100) },
            new Wire { Id = Id(10), FolioId = folio.Id, Points = ValueList.Of(new Point2(200, 100), new Point2(210, 100)) },
            new TerminalStrip { Id = Id(11), Tag = "X1" },
            new Terminal { Id = Id(12), StripId = Id(11), Number = "3" },
            new TerminalStrip { Id = Id(13), Tag = "K1" },
            new Cable { Id = Id(14), Tag = "W1", CoreCount = 3, From = Id(11), To = Id(3) },
            enclosure,
            // cible 99 absente : l'élément visait un composant supprimé
            new LayoutItem
            {
                Id = Id(16), EnclosureId = enclosure.Id, Face = LayoutFace.MountingPlate, Kind = LayoutItemKind.Device, Target = Id(99),
                Position = new Point2(100, 100), Size = new Dimensions(50, 50, 50),
            },
        };
    }
}
