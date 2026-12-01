using System.Text.Json;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using Xunit;

namespace LammeCAD.Domain.Tests.Terminals;

public class ElectricalEntityTests
{
    private static readonly EntityId Sym = EntityId.New();

    public static IEnumerable<object[]> Samples() => new[]
    {
        new object[] { new TerminalStrip { Id = EntityId.New(), Tag = "-X1", Kind = TerminalStripKind.Connector, Location = "+CAB1", Description = "Départs", FirstNumber = "01", Attributes = ValueMap.Empty.With("a", "b") } },
        new object[] { new Terminal { Id = EntityId.New(), StripId = EntityId.New(), Number = "5", NumberLocked = true, Order = -3, Kind = TerminalKind.Protective, Reserved = true, ArticleRef = "ART-1",
            Levels = ValueList.Of(new TerminalLevel { Name = "A", Bridge = "B1", Symbol = new SymbolLink(Sym, "1") }, new TerminalLevel()) } },
        new object[] { new Cable { Id = EntityId.New(), Tag = "W1", Reference = "R", Type = "H07RN-F", CoreCount = 4, CrossSection = 2.5, HasProtectiveCore = true, Length = 12.5, From = EntityId.New(), To = EntityId.New() } },
        new object[] { new CableCore { Id = EntityId.New(), CableId = EntityId.New(), Index = 2, Color = "BN", Marking = "2", CrossSection = 1.5, Wire = EntityId.New(), From = new SymbolLink(Sym, "2"), To = new SymbolLink(Sym) } },
        new object[] { new PlcDevice { Id = EntityId.New(), Tag = "-A1", Family = "Générique", Manufacturer = "Générique", Addressing = PlcAddressFormat.German, InputStart = 4, OutputStart = 8 } },
        new object[] { new IoModule { Id = EntityId.New(), PlcId = EntityId.New(), Rack = 1, Slot = 3, Tag = "A1.3", TemplateKey = "gen.di16", Designation = "16 DI",
            Blocks = ValueList.Of(new IoBlock(IoType.DI, 16), new IoBlock(IoType.AI, 2)), InputStart = 10 } },
        new object[] { new IoPoint { Id = EntityId.New(), ModuleId = EntityId.New(), Type = IoType.AO, Channel = 3, Address = "%QW6", AddressLocked = true, Signal = "Vanne", Comment = "0-10 V", Symbol = new SymbolLink(Sym, "I3") } },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void Json_round_trip_is_lossless(Entity e)
    {
        var json = DomainJson.Serialize(e);
        var back = DomainJson.Deserialize(json);
        back.GetType().Should().Be(e.GetType());
        back.Should().Be(e);
        DomainJson.Serialize(back).Should().Be(json);
    }

    [Theory]
    [InlineData("terminalStrip")]
    [InlineData("terminal")]
    [InlineData("cable")]
    [InlineData("cableCore")]
    [InlineData("plc")]
    [InlineData("ioModule")]
    [InlineData("ioPoint")]
    public void Discriminators_are_stable(string kind) =>
        Samples().Select(s => DomainJson.Serialize((Entity)s[0])).Should().Contain(j => j.StartsWith($"{{\"$kind\":\"{kind}\"", StringComparison.Ordinal));

    [Fact]
    public void Defaults_survive_a_minimal_document_and_structural_equality_holds()
    {
        var id = EntityId.New();
        var strip = EntityId.New();
        var t = (Terminal)DomainJson.Deserialize($"{{\"$kind\":\"terminal\",\"Id\":\"{id}\",\"StripId\":\"{strip}\"}}");
        t.Levels.Should().ContainSingle();
        t.Number.Should().BeEmpty();
        (t with { }).Should().Be(new Terminal { Id = id, StripId = strip });
        var p = (PlcDevice)DomainJson.Deserialize($"{{\"$kind\":\"plc\",\"Id\":\"{id}\"}}");
        p.Addressing.Should().Be(PlcAddressFormat.Iec61131);
        FluentActions.Invoking(() => DomainJson.Deserialize($"{{\"$kind\":\"ioPoint\",\"Id\":\"{id}\",\"ModuleId\":\"{strip}\",\"Type\":7}}"))
            .Should().NotThrow("l'énumération invalide est refusée par ProjectDocument.Validate, pas par le JSON du domaine");
        FluentActions.Invoking(() => DomainJson.Deserialize($"{{\"$kind\":\"terminal\",\"Id\":\"{id}\"}}")).Should().Throw<JsonException>("StripId requis");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("%IX{B}")]
    [InlineData("%IX{B}.{c}")]
    [InlineData("%QX{B}.{b}")]
    public void Address_format_errors_are_reported(string? digitalInput)
    {
        (PlcAddressFormat.Iec61131 with { DigitalInput = digitalInput! }).Error().Should().NotBeNull();
        PlcAddressFormat.Iec61131.Error().Should().BeNull();
        PlcAddressFormat.Simple.Error().Should().BeNull();
        PlcAddressFormat.German.Error().Should().BeNull();
        (PlcAddressFormat.Iec61131 with { BitsPerByte = 0 }).Error().Should().NotBeNull();
        new PlcAddressFormat("X{N}", "Y{N}", "AX{N}", "AY{N}").Error().Should().BeNull();
    }
}
