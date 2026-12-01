using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

/// <summary>Hauteurs des textes générés réglables par projet : lecture bornée, valeurs par défaut historiques, application au papier.</summary>
public class TextSizesTests
{
    [Fact]
    public void Absent_or_bad_values_keep_the_historic_heights()
    {
        TextSizes.Of(null).Should().Be(TextSizes.Default);
        TextSizes.Default.Should().Be(new TextSizes(3.5, 2.5, 2.5));
        var s = ValueMap.Empty.With(TextSizes.TagKey, "5").With(TextSizes.WireNumberKey, "0.2").With(TextSizes.PinLabelKey, "abc");
        TextSizes.From(s).Should().Be(new TextSizes(5, 2.5, 2.5), "hors [1, 10] ou illisible : défaut");
        TextSizes.Parse("2,8").Should().Be(2.8, "virgule décimale admise");
        TextSizes.Parse("NaN").Should().BeNull();
    }

    [Fact]
    public void Paper_uses_the_project_heights_for_tags_and_wire_numbers()
    {
        var f = new Folio { Id = EntityId.New(), Name = "1", Number = 1 };
        var info = new ProjectInfo { Id = EntityId.New(), Name = "p", Settings = ValueMap.Empty.With(TextSizes.TagKey, "5").With(TextSizes.WireNumberKey, "3") };
        var lib = new InMemorySymbolCatalog(new[]
        {
            new SymbolDefinition
            {
                Key = "t.box", Name = "box",
                Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 10)) }),
            },
        });
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = f.Id, SymbolKey = "t.box", Position = new Point2(100, 100), Tag = "-K1" };
        var wire = new Wire { Id = EntityId.New(), FolioId = f.Id, Points = ValueList.Of(new Point2(10, 10), new Point2(10, 80)), Number = "12" };
        var d = FolioDrawingBuilder.Build(f, new List<Entity> { info, f, sym, wire }, lib, new DrawingInputs(null, null, null, 1, TitleBlocks.Standard));

        d.Items.OfType<DrawText>().Single(t => t.Text == "-K1").Height.Should().Be(5);
        d.Items.OfType<DrawText>().Single(t => t.Text == "12" && t.Layer == DrawPlacement.LayerWireNumber).Height.Should().Be(3);
    }
}
