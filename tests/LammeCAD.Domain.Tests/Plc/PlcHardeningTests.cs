using System.Text.Json;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using Xunit;

namespace LammeCAD.Domain.Tests.Plc;

/// <summary>Non-régression des mineurs de la revue P5 (formats ambigus, fichiers hostiles, bornes).</summary>
public class PlcHardeningTests
{
    private const string OneModule = "\"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"DI\", \"count\": 1 } ] } ]";

    public static IEnumerable<object[]> Ambiguous() => new[]
    {
        new object[] { new PlcAddressFormat("{N}", " {N}", "W{B}", " W{B}") },               // espaces : DI/DO égaux après Trim
        new object[] { new PlcAddressFormat("I{B}{b}", "Q{B}{b}", "IW{B}", "QW{B}", BitsPerByte: 16) }, // {B}{b} collés
        new object[] { new PlcAddressFormat("I{B}1{b}", "Q{B}.{b}", "IW{B}", "QW{B}") },     // séparateur numérique
        new object[] { new PlcAddressFormat("X{N}", "X{N}.", "AX{N}", "AY{N}") },            // même préfixe littéral
        new object[] { new PlcAddressFormat("I{N}", "Q{N}", "I1{N}", "QW{N}") },             // « I15 » = DI 15 = AI 5
        new object[] { new PlcAddressFormat("I{B}.{b}\t", "Q{B}.{b}", "IW{B}", "QW{B}") },   // caractère de contrôle
    };

    [Theory]
    [MemberData(nameof(Ambiguous))]
    public void Ambiguous_address_formats_are_rejected(PlcAddressFormat f) => f.Error().Should().NotBeNull();

    [Fact]
    public void Shipped_presets_remain_valid()
    {
        foreach (var f in new[] { PlcAddressFormat.Iec61131, PlcAddressFormat.Simple, PlcAddressFormat.German,
                     new PlcAddressFormat("X{N}", "Y{N}", "AX{N}", "AY{N}"), new PlcAddressFormat("I{B}.{b}", "Q{B}.{b}", "AIW{B}", "AOW{B}") })
            f.Error().Should().BeNull(f.ToString());
    }

    [Fact]
    public void Format_rejects_invalid_arguments_instead_of_dividing_by_zero()
    {
        FluentActions.Invoking(() => PlcAddressing.Format(PlcAddressFormat.Iec61131 with { AnalogBytes = 0 }, IoType.AI, 0, 0)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => PlcAddressing.Format(PlcAddressFormat.Iec61131, IoType.DI, -3, 0)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => PlcAddressing.Format(PlcAddressFormat.Iec61131, IoType.DI, 0, 8)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => PlcAddressing.Format(PlcAddressFormat.Iec61131, IoType.DI, 0, -1)).Should().Throw<ArgumentException>();
    }

    public static IEnumerable<object[]> Hostile() => new[]
    {
        new object[] { "{ " + OneModule + " }" },                                                               // format absent
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"AI, DO\", \"count\": 1 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"1\", \"count\": 1 } ] } ] }" },
        new object[] { "{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"DI\", \"count\": 4096 }, { \"type\": \"DO\", \"count\": 1 } ] } ] }" },
    };

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Hostile_template_files_are_rejected(string json) =>
        FluentActions.Invoking(() => PlcTemplateJson.Parse(json)).Should().Throw<JsonException>();

    [Fact]
    public void Oversized_template_text_is_rejected_before_parsing()
    {
        var json = "{ \"format\": \"lammecad-plc/1\", " + OneModule + ", \"pad\": \"" + new string('x', PlcTemplateJson.MaxInputLength) + "\" }";
        FluentActions.Invoking(() => PlcTemplateJson.Parse(json)).Should().Throw<JsonException>().WithMessage("*taille*");
    }

    [Fact]
    public void Type_names_stay_case_insensitive()
    {
        var f = PlcTemplateJson.Parse("{ \"format\": \"lammecad-plc/1\", \"modules\": [ { \"key\": \"a\", \"blocks\": [ { \"type\": \"ao\", \"count\": 1 } ] } ] }");
        f.Modules[0].Blocks[0].Type.Should().Be(IoType.AO);
    }

    [Fact]
    public void Huge_channel_on_a_module_without_blocks_is_out_of_range_and_does_not_unaddress_next_modules()
    {
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "A1" };
        var m1 = new IoModule { Id = EntityId.New(), PlcId = plc.Id, Slot = 1 };
        var m2 = new IoModule { Id = EntityId.New(), PlcId = plc.Id, Slot = 2 };
        var big = new IoPoint { Id = EntityId.New(), ModuleId = m1.Id, Type = IoType.AI, Channel = int.MaxValue };
        var ok = new IoPoint { Id = EntityId.New(), ModuleId = m1.Id, Type = IoType.AI, Channel = 0 };
        var next = new IoPoint { Id = EntityId.New(), ModuleId = m2.Id, Type = IoType.DI, Channel = 0 };
        var plan = PlcAddressing.Plan(new Entity[] { plc, m1, m2, big, ok, next });
        var a = plan.ApplyTo(new Entity[] { plc, m1, m2, big, ok, next }).OfType<IoPoint>().ToDictionary(p => p.Id, p => p.Address);
        a[ok.Id].Should().Be("%IW0");
        a[next.Id].Should().Be("%IX2.0");
        plan.Issues.Should().Contain(i => i.Kind == PlcIssueKind.ChannelOutOfRange && i.Subject == big.Id);
    }
}
