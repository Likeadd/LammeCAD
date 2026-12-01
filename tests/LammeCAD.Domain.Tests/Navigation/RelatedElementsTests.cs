using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Navigation;

/// <summary>Spec P12 § 6 (<c>window.goto.related</c>) : schéma ↔ bornier ↔ implantation, fonction pure.</summary>
public class RelatedElementsTests
{
    private static EntityId I(int n) => LayoutKit.Id(n);
    private static readonly EntityId F1 = I(2), F2 = I(3);

    private static InMemorySymbolCatalog Symbols() => new(new[]
    {
        new SymbolDefinition { Key = "coil", Role = SymbolRole.Coil, FunctionLetter = "K", ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "A1", Position = new Point2(0, -5) }) },
        new SymbolDefinition { Key = "no", Role = SymbolRole.ContactNo, FunctionLetter = "K", ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "13", Position = new Point2(0, -5) }) },
        new SymbolDefinition { Key = "x", Role = SymbolRole.Terminal, FunctionLetter = "X", ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }) },
    });

    /// <summary>K1 = bobine (F1) + contact (F2), placé en armoire ; borne X1:1 liée au symbole x (F1), bornier placé ; câble W1 sur le fil 50, de K1 à X1.</summary>
    private static List<Entity> Scene()
    {
        var enc = LayoutKit.Cabinet();
        return new List<Entity>
        {
            new ProjectInfo { Id = I(900) }, new Folio { Id = F1, Number = 1 }, new Folio { Id = F2, Number = 2 }, enc,
            new Component { Id = I(10), Tag = "K1" },
            new SymbolInstance { Id = I(11), FolioId = F1, SymbolKey = "coil", Position = new Point2(50, 50), ComponentId = I(10), Tag = "K1" },
            new SymbolInstance { Id = I(12), FolioId = F2, SymbolKey = "no", Position = new Point2(50, 50), ComponentId = I(10), Tag = "K1" },
            new SymbolInstance { Id = I(20), FolioId = F1, SymbolKey = "x", Position = new Point2(100, 50) },
            new TerminalStrip { Id = I(30), Tag = "X1" },
            new Terminal { Id = I(31), StripId = I(30), Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(I(20)) }) },
            LayoutKit.Item(40, enc, LayoutItemKind.Device, I(10), 100, 100, new Dimensions(40, 80, 50)),
            LayoutKit.Item(41, enc, LayoutItemKind.TerminalStrip, I(30), 200, 100, new Dimensions(20, 40, 40)),
            new Wire { Id = I(50), FolioId = F1, Points = ValueList.Of(new Point2(50, 45), new Point2(50, 20)), Number = "7" },
            new Cable { Id = I(60), Tag = "W1", From = I(10), To = I(30) },
            new CableCore { Id = I(61), CableId = I(60), Index = 1, Wire = I(50) },
        };
    }

    private static IEnumerable<(RelatedKind, EntityId, string)> Of(EntityId source) =>
        RelatedElements.Of(Scene(), Symbols(), source).Select(t => (t.Kind, t.Entity, t.Label));

    [Fact]
    public void From_a_coil_lists_the_other_representations_and_the_layout_item()
    {
        Of(I(11)).Should().Equal((RelatedKind.Schematic, I(12), "K1"), (RelatedKind.Layout, I(40), "K1"));
    }

    [Fact]
    public void From_a_terminal_symbol_lists_the_terminal_and_the_placed_strip_and_back()
    {
        Of(I(20)).Should().Equal((RelatedKind.Terminal, I(31), "X1:1"), (RelatedKind.Layout, I(41), "X1"));
        Of(I(31)).Should().Equal((RelatedKind.Schematic, I(20), "X1:1"), (RelatedKind.Layout, I(41), "X1"));
        Of(I(30)).Should().Equal((RelatedKind.Schematic, I(20), "X1:1"), (RelatedKind.Layout, I(41), "X1"));
        Of(I(41)).Should().Equal((RelatedKind.Schematic, I(20), "X1:1"));
    }

    [Fact]
    public void From_a_layout_item_or_a_cable()
    {
        Of(I(40)).Should().Equal((RelatedKind.Schematic, I(11), "K1"), (RelatedKind.Schematic, I(12), "K1"));
        Of(I(60)).Should().Equal((RelatedKind.Schematic, I(50), "7"), (RelatedKind.Layout, I(40), "K1"), (RelatedKind.Layout, I(41), "X1"));
    }

    [Fact]
    public void Unknown_source_or_unrelated_wire_gives_nothing()
    {
        Of(I(999)).Should().BeEmpty();
        Of(I(50)).Should().BeEmpty();
    }
}
