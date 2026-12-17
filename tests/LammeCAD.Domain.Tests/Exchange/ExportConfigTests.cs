using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using Xunit;

namespace LammeCAD.Domain.Tests.Exchange;

/// <summary>Configurations d'export nommées et export d'une sélection (V6).</summary>
public class ExportConfigTests
{
    [Fact]
    public void Configs_round_trip_through_settings()
    {
        var c = new ExportConfig("Boutonnerie", ValueList.Of(ExchangeKind.Terminals, ExchangeKind.Components), Csv: true, SelectionOnly: true);
        var v = ExportConfig.Format(c);
        v.Should().Be("kinds=components,terminals;format=csv;selection=1");
        ExportConfig.Parse("Boutonnerie", v).Should().BeEquivalentTo(c with { Kinds = ValueList.Of(ExchangeKind.Components, ExchangeKind.Terminals) });
        var errors = new List<string>();
        ExportConfig.All(ValueMap.Empty.With(ExportConfig.Prefix + "A", v).With(ExportConfig.Prefix + "B", "kinds=x"), errors).Select(x => x.Name).Should().Equal("A");
        errors.Should().ContainSingle().Which.Should().Contain("inconnue");
    }

    [Theory]
    [InlineData("kinds=components;kinds=cables")]
    [InlineData("kinds=1")]
    [InlineData("kinds=components;format=pdf")]
    [InlineData("kinds=components;selection=yes")]
    [InlineData("format=csv")]
    [InlineData("kinds=components;path=c:/x")]
    public void Invalid_values_are_refused(string value) =>
        FluentActions.Invoking(() => ExportConfig.Parse("A", value)).Should().Throw<FormatException>();

    [Theory]
    [InlineData("")]
    [InlineData(" A")]
    [InlineData("a.b")]
    [InlineData("a;b")]
    public void Invalid_names_are_refused(string name) => ExportConfig.NameError(name).Should().NotBeNull();

    [Fact]
    public void Selection_expands_to_components_terminals_and_cables_of_the_chosen_objects()
    {
        var folio = EntityId.New();
        var k = new Component { Id = EntityId.New(), Tag = "K1" };
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = "x", ComponentId = k.Id };
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var t = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(s.Id) }) };
        var w = new Wire { Id = EntityId.New(), FolioId = folio };
        var cable = new Cable { Id = EntityId.New(), Tag = "W1" };
        var core = new CableCore { Id = EntityId.New(), CableId = cable.Id, Index = 1, Wire = w.Id };
        var other = new Component { Id = EntityId.New(), Tag = "K2" };
        var ids = ExchangeSelection.Expand(new Entity[] { k, s, strip, t, w, cable, core, other }, new[] { s.Id, w.Id });
        ids.Should().Contain(new[] { k.Id, t.Id, cable.Id, core.Id }).And.NotContain(other.Id);
    }
}
