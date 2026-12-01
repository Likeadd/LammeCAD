using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Entities;
using Xunit;

namespace LammeCAD.Domain.Tests.Power;

public class NetworkSettingsTests
{
    private static NetworkSettings Valid() => new() { Id = NetworkSettings.SingletonId };

    [Fact]
    public void Absent_values_are_null_and_valid()
    {
        var n = Valid();
        n.NetworkShortCircuitPowerMva.Should().BeNull();
        n.Transformer.Should().BeNull();
        n.EarthResistance.Should().BeNull();
        n.VoltageDropLimitPercent.Should().BeNull();
        n.AmbientTemperature.Should().BeNull();
        n.Circuits.Should().BeNull();
        n.Error().Should().BeNull();
    }

    [Fact]
    public void Full_settings_are_valid_and_survive_json_round_trip()
    {
        var n = Valid() with
        {
            NetworkShortCircuitPowerMva = 50, EarthResistance = 10, VoltageDropLimitPercent = 5, AmbientTemperature = 35, Circuits = 3,
            Transformer = new TransformerData(630, 4, 6500),
        };
        n.Error().Should().BeNull();
        var json = DomainJson.Serialize(n);
        json.Should().Contain("\"$kind\":\"networkSettings\"");
        DomainJson.Deserialize(json).Should().Be(n);
        DomainJson.Deserialize(DomainJson.Serialize(Valid())).Should().Be(Valid());
    }

    public static IEnumerable<object[]> Invalid() => new[]
    {
        new object[] { Valid() with { NetworkShortCircuitPowerMva = double.NaN } },
        new object[] { Valid() with { NetworkShortCircuitPowerMva = double.PositiveInfinity } },
        new object[] { Valid() with { NetworkShortCircuitPowerMva = 0 } },
        new object[] { Valid() with { NetworkShortCircuitPowerMva = -1 } },
        new object[] { Valid() with { NetworkShortCircuitPowerMva = 2e6 } },
        new object[] { Valid() with { EarthResistance = 0 } },
        new object[] { Valid() with { EarthResistance = double.NaN } },
        new object[] { Valid() with { VoltageDropLimitPercent = 101 } },
        new object[] { Valid() with { VoltageDropLimitPercent = -3 } },
        new object[] { Valid() with { AmbientTemperature = -51 } },
        new object[] { Valid() with { AmbientTemperature = 101 } },
        new object[] { Valid() with { Circuits = 0 } },
        new object[] { Valid() with { Circuits = 1001 } },
        new object[] { Valid() with { Transformer = new TransformerData(0, 4, 100) } },
        new object[] { Valid() with { Transformer = new TransformerData(630, 0, 100) } },
        new object[] { Valid() with { Transformer = new TransformerData(630, 4, -1) } },
        new object[] { Valid() with { Transformer = new TransformerData(630, 4, double.NaN) } },
        new object[] { Valid() with { Id = EntityId.New() } },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Invalid_values_are_rejected_with_a_message(NetworkSettings n) => n.Error().Should().NotBeNullOrEmpty();
}
