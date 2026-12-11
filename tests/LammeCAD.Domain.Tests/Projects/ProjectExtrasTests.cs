using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Projects;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Verification;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests.Projects;

/// <summary>Accessoires de bornier, construction de câble, tensions nommées des potentiels.</summary>
public class ProjectExtrasTests
{
    private static ProjectInfo Info(params (string Key, string Value)[] settings) =>
        new() { Id = EntityId.New(), Settings = settings.Aggregate(ValueMap.Empty, (m, s) => m.With(s.Key, s.Value)) };

    [Fact]
    public void Strip_accessories_use_the_strip_value_then_the_project_default_and_dash_means_none()
    {
        var info = Info((StripAccessories.Setting, "2*BUTEE"));
        StripAccessories.Text(new TerminalStrip { Id = EntityId.New() }, info).Should().Be("2*BUTEE");
        StripAccessories.Text(new TerminalStrip { Id = EntityId.New(), Attributes = ValueMap.Empty.With("accessories", "1*FLASQUE") }, info).Should().Be("1*FLASQUE");
        StripAccessories.Text(new TerminalStrip { Id = EntityId.New(), Attributes = ValueMap.Empty.With("accessories", "-") }, info).Should().BeEmpty();
        StripAccessories.Error("2*BUTEE; 1*FLASQUE").Should().BeEmpty();
        StripAccessories.Error("-").Should().BeEmpty();
        StripAccessories.Error("x*BUTEE").Should().NotBeEmpty();
    }

    [Fact]
    public void Bom_counts_strip_accessories_once_per_non_empty_strip()
    {
        var info = Info((StripAccessories.Setting, "2*SUP-1"));
        var full = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var empty = new TerminalStrip { Id = EntityId.New(), Tag = "X2" };
        var none = new TerminalStrip { Id = EntityId.New(), Tag = "X3", Attributes = ValueMap.Empty.With("accessories", "-") };
        var t1 = new Terminal { Id = EntityId.New(), StripId = full.Id, Number = "1" };
        var t2 = new Terminal { Id = EntityId.New(), StripId = full.Id, Number = "2" };
        var t3 = new Terminal { Id = EntityId.New(), StripId = none.Id, Number = "1" };
        var bom = BomBuilder.Build(new List<Entity> { info, full, empty, none, t1, t2, t3 }, Lib, Cat());
        var line = bom.Lines.Single(l => l.Key == "SUP-1");
        line.Quantity.Should().Be(2, "X1 seul : X2 est vide, X3 refuse les accessoires");
        line.Tags.Should().Equal("X1");
    }

    [Fact]
    public void Cable_construction_reads_known_values_only()
    {
        var c = new Cable { Id = EntityId.New(), Attributes = ValueMap.Empty.With("construction", "twisted-shielded") };
        CableConstruction.Of(c).Should().Be(CableConstruction.TwistedShielded);
        CableConstruction.Label(CableConstruction.Of(c)).Should().Be("paires torsadées blindé");
        CableConstruction.Of(c with { Attributes = ValueMap.Empty.With("construction", "armé") }).Should().Be(CableConstruction.Standard);
    }

    [Fact]
    public void Named_voltages_follow_the_potential_names_and_two_voltages_on_one_potential_are_reported()
    {
        var info = Info((PotentialVoltages.Prefix + "+24V", "+24VDC"), (PotentialVoltages.Prefix + "L1", "400VAC"));
        PotentialVoltages.Of(info, new[] { "+24V" }).Should().Equal("+24VDC");
        PotentialVoltages.Of(info, new[] { "X" }).Should().BeEmpty();
        PotentialVoltages.Error(new string('V', 33)).Should().NotBeEmpty();

        var f = F(1);
        var w = new Wire { Id = EntityId.New(), FolioId = f.Id, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 0)) };
        var p = new Potential(new NodeRef(w.Id), ValueList.Of(new NodeRef(w.Id)), ValueList.Of("+24V", "L1"), null);
        var result = new PotentialResult(new List<Potential> { p }, new Dictionary<NodeRef, Potential> { [new NodeRef(w.Id)] = p },
            new Dictionary<EntityId, ValueList<Point2>>(), new List<Issue>());
        var report = ProjectVerifier.Run(new VerificationContext(new List<Entity> { info, f, w }, new InMemorySymbolCatalog(Array.Empty<SymbolDefinition>()), null, result));
        report.Findings.Should().Contain(x => x.RuleId == "potential.voltage-conflict" && x.Detail == "+24V / L1 : +24VDC / 400VAC");
    }
}
