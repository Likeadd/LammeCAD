using System.Text.Json;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using Xunit;

namespace LammeCAD.Domain.Tests.Plc;

public class PlcTemplateTests
{
    [Fact]
    public void Template_file_parses_instantiates_and_round_trips()
    {
        var file = PlcTemplateJson.Parse(PlcAddressingTests.TemplateJson);
        file.Family.Should().Be("Automate modulaire générique");
        file.Addressing.Should().BeNull();
        file.CreateDevice(EntityId.New(), "A1").Addressing.Should().Be(PlcAddressFormat.Iec61131);
        var mix = file.Find("gen.mix")!;
        mix.Blocks.Should().Equal(new IoBlock(IoType.DI, 8), new IoBlock(IoType.DO, 8), new IoBlock(IoType.AO, 1));
        var plc = EntityId.New();
        var (module, points) = mix.Instantiate(plc, 1, 4);
        (module.PlcId, module.Rack, module.Slot, module.TemplateKey, module.Designation).Should().Be((plc, 1, 4, "gen.mix", "8 DI / 8 DO + 1 AO"));
        points.Should().HaveCount(17);
        points.Where(p => p.Type == IoType.DO).Select(p => p.Channel).Should().Equal(Enumerable.Range(0, 8));
        points.Should().OnlyContain(p => p.ModuleId == module.Id);
        file.Find("absent").Should().BeNull();

        var withFormat = file with { Addressing = PlcAddressFormat.German };
        var back = PlcTemplateJson.Parse(PlcTemplateJson.Write(withFormat));
        back.Should().BeEquivalentTo(withFormat);
        back.Modules.Should().Equal(withFormat.Modules);
        PlcTemplateJson.Write(withFormat).Should().Contain("\"type\": \"DI\"").And.Contain("\"digitalInput\": \"E{B}.{b}\"");
    }

    public static IEnumerable<object[]> Hostile() => new[]
    {
        new object[] { "" },
        new object[] { "null" },
        new object[] { "{ \"format\": \"lammecad-plc/2\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"DI\", \"count\": 1 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": 0, \"count\": 1 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"XX\", \"count\": 1 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"DI\", \"count\": 0 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"DI\", \"count\": 5000 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \" \", \"blocks\": [ { \"type\": \"DI\", \"count\": 1 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"DI\", \"count\": 1 } ] }, { \"key\": \"a\", \"blocks\": [ { \"type\": \"DO\", \"count\": 1 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ null ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ null ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"family\": null, \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"DI\", \"count\": 1 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"addressing\": { \"digitalInput\": \"%I{X}\" }, \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"DI\", \"count\": 1 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"DI\", \"count\": 1 } ] } " },
    };

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Hostile_template_files_are_rejected_with_JsonException(string json) =>
        FluentActions.Invoking(() => PlcTemplateJson.Parse(json)).Should().Throw<JsonException>();
}
