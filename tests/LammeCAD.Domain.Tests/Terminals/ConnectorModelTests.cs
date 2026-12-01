using System.Text.RegularExpressions;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Terminals;

/// <summary>Spec 14 A8 (côté Domain) : champs optionnels Jumper, Gender, MateId — valeurs par défaut et JSON sans les champs.</summary>
public class ConnectorModelTests
{
    [Fact]
    public void New_fields_default_to_empty_none_and_null()
    {
        var s = Strip("X1");
        s.Gender.Should().Be(ConnectorGender.None);
        s.MateId.Should().BeNull();
        new TerminalLevel().Jumper.Should().Be("");
    }

    [Fact]
    public void Json_round_trips_the_new_fields()
    {
        var mate = EntityId.New();
        var s = Strip("X10") with { Kind = TerminalStripKind.Connector, Gender = ConnectorGender.Male, MateId = mate };
        var back = (TerminalStrip)DomainJson.Deserialize(DomainJson.Serialize(s));
        back.Should().Be(s);
        var t = T(s) with { Levels = ValueList.Of(new TerminalLevel { Jumper = "C1" }) };
        ((Terminal)DomainJson.Deserialize(DomainJson.Serialize(t))).Should().Be(t);
    }

    [Fact]
    public void A8_json_written_without_the_fields_reads_the_defaults_and_equals_the_default_entity()
    {
        var s = Strip("X1");
        var t = T(s) with { Number = "1" };
        string Strip_(string json) => Regex.Replace(json, ",\"(Jumper|Gender|MateId)\":(\"[^\"]*\"|null|[0-9]+)", "");
        var sj = Strip_(DomainJson.Serialize(s));
        var tj = Strip_(DomainJson.Serialize(t));
        sj.Should().NotContain("MateId").And.NotContain("Gender");
        tj.Should().NotContain("Jumper");
        DomainJson.Deserialize(sj).Should().Be(s);
        DomainJson.Deserialize(tj).Should().Be(t);
    }
}
