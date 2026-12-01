using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Power;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Persistence;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public class NetworkSettingsPersistenceTests
{
    [Fact]
    public void Network_settings_round_trip_through_the_project_file()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("R");
        var s = new CalcSettings { NetworkShortCircuitPowerMva = 50, EarthResistance = 10, AmbientTemperature = 35, Circuits = 2, Transformer = new TransformerData(630, 4, 6500) };
        new NetworkSettingsService(doc).Write(s);
        var path = t.File("n.vcad");
        ProjectStore.Save(doc, path);

        var loaded = ProjectStore.Open(path);
        loaded.Get(NetworkSettings.SingletonId).Should().Be(doc.Get(NetworkSettings.SingletonId));
        new NetworkSettingsService(loaded).Read().Should().Be(s);
    }

    [Fact]
    public void Older_file_without_network_settings_opens_with_absent_settings()
    {
        using var t = new TempDir();
        var path = t.File("old.vcad");
        ProjectStore.Save(ProjectDocument.CreateNew("Ancien"), path);

        var loaded = ProjectStore.Open(path);
        loaded.All<NetworkSettings>().Should().BeEmpty();
        new NetworkSettingsService(loaded).Read().Should().Be(new CalcSettings());
    }
}
