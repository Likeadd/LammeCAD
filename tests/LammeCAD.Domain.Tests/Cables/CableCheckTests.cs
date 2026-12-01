using FluentAssertions;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Cables;

public class CableCheckTests
{
    /// <summary>Câble W1 4G2,5 de X1 vers X2 : âmes 1…4 (GNYE BN BK GY) sur les fils X1:n → X2:n ; X1:1 relié à la terre (PE).</summary>
    private static (List<Entity> Es, Cable W1, CableCore[] Cores, Wire[] Wires) Golden()
    {
        var f = F();
        var x1 = Strip("X1");
        var x2 = Strip("X2");
        var es = new List<Entity> { f, x1, x2 };
        var wires = new Wire[4];
        for (int i = 0; i < 4; i++)
        {
            double x = 50 + (20 * i);
            var a = S(f, Term, x, 100);
            var b = S(f, Term, x, 200);
            wires[i] = W(f, x, 105, x, 195, type: "H07V-K 2,5 mm²");
            es.AddRange(new Entity[] { a, b, wires[i], T(x1, L(a)) with { Number = (i + 1).ToString() }, T(x2, L(b)) with { Number = (i + 1).ToString() } });
        }
        es.Add(S(f, Pe, 50, 80));
        es.Add(W(f, 50, 80, 50, 95));
        var w1 = new Cable { Id = EntityId.New(), Tag = "W1", CoreCount = 4, CrossSection = 2.5, HasProtectiveCore = true, From = x1.Id, To = x2.Id, Length = 15 };
        var colors = CoreColors.DefaultSequence(4, protective: true);
        var cores = Enumerable.Range(0, 4).Select(i => new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = i + 1, Color = colors[i], Wire = wires[i].Id }).ToArray();
        es.Add(w1);
        es.AddRange(cores);
        return (es, w1, cores, wires);
    }

    [Fact]
    public void Golden_W1_4G2_5_is_clean_and_listed_from_X1_to_X2()
    {
        var (es, w1, _, _) = Golden();
        CableCheck.Designation(w1).Should().Be("4G2,5");
        CoreColors.DefaultSequence(4, true).Should().Equal("GNYE", "BN", "BK", "GY");
        var pots = Pots(es);
        CableCheck.Run(es, pots).Should().BeEmpty();
        var rows = ConnectionLists.Build(es, Catalog, pots).ForCable(w1.Id)!.Rows;
        rows.Select(r => (r.Level, r.From, r.To, r.Color, r.Section, r.Potential)).Should().Equal(
            (1, "X1:1", "X2:1", "GNYE", 2.5, "PE"), (2, "X1:2", "X2:2", "BN", 2.5, ""), (3, "X1:3", "X2:3", "BK", 2.5, ""), (4, "X1:4", "X2:4", "GY", 2.5, ""));
        var strip = ConnectionLists.Build(es, Catalog, pots).Strips.Single(l => l.Title == "X1").Rows;
        strip.Where(r => r.Side == "B").Select(r => (r.To, r.Cable, r.Core, r.Color)).Should().Equal(
            ("X2:1", "W1", "1", "GNYE"), ("X2:2", "W1", "2", "BN"), ("X2:3", "W1", "3", "BK"), ("X2:4", "W1", "4", "GY"));
    }

    [Fact]
    public void Core_anomalies_are_reported()
    {
        var (es, w1, cores, wires) = Golden();
        es.Remove(cores[1]);
        es.Remove(cores[2]);
        es.Remove(cores[3]);
        var twice = cores[1] with { Wire = wires[0].Id, Color = "BN" };                        // 2 âmes sur le fil 1
        var unassigned = new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 3, Color = "vert" };
        var outOfRange = new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 5, Color = "gn/ye", Wire = wires[3].Id }; // vert-jaune hors PE
        var dupIndex = new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 3, Color = "BK", CrossSection = 1.5, Wire = EntityId.New() };
        var section = new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 4, Color = "GY", Wire = wires[2].Id };
        var noEnds = new Cable { Id = EntityId.New(), Tag = "W1", CoreCount = 2, HasProtectiveCore = true, From = wires[0].Id };
        es.Remove(wires[2]);
        es.Add(wires[2] with { WireType = "1,5mm2" });
        es.AddRange(new Entity[] { twice, unassigned, outOfRange, dupIndex, section, noEnds });
        var got = CableCheck.Run(es, Pots(es)).Select(i => (i.Kind, i.Subject)).ToList();
        got.Should().BeEquivalentTo(new[]
        {
            (CableIssueKind.CoreUnassigned, unassigned.Id),
            (CableIssueKind.CoreAssignedTwice, cores[0].Id), (CableIssueKind.CoreAssignedTwice, twice.Id),
            (CableIssueKind.CoreIndexDuplicate, unassigned.Id), (CableIssueKind.CoreIndexDuplicate, dupIndex.Id),
            (CableIssueKind.CoreIndexOutOfRange, outOfRange.Id),
            (CableIssueKind.MissingWire, dupIndex.Id),
            (CableIssueKind.SectionMismatch, dupIndex.Id), (CableIssueKind.SectionMismatch, section.Id),
            (CableIssueKind.CableWithoutEnds, noEnds.Id), (CableIssueKind.CableWithoutEnds, noEnds.Id),
            (CableIssueKind.InvalidColor, unassigned.Id),
            (CableIssueKind.ProtectiveColorMisuse, outOfRange.Id),
            (CableIssueKind.ProtectiveCoreMissing, noEnds.Id), (CableIssueKind.ProtectiveCoreMissing, twice.Id),
            (CableIssueKind.DuplicateCableTag, w1.Id), (CableIssueKind.DuplicateCableTag, noEnds.Id),
            (CableIssueKind.CoresMissing, noEnds.Id),
        });
    }

    [Theory]
    [InlineData("bk", "BK")]
    [InlineData("gn/ye", "GNYE")]
    [InlineData(" GN-YE ", "GNYE")]
    [InlineData("WHBN", "WHBN")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("vert", null)]
    [InlineData("BKBK", null)]
    [InlineData("XX", null)]
    public void Colors_are_normalized_against_IEC_60757(string? input, string? expected) => CoreColors.Normalize(input).Should().Be(expected);

    [Theory]
    [InlineData("H07V-K 1,5 mm²", 1.5)]
    [InlineData("2.5MM2", 2.5)]
    [InlineData("24VDC", null)]
    [InlineData("1.5555 mm²", null)]
    [InlineData("12345mm²", null)]
    [InlineData("3G1,5mm²", 1.5)]
    [InlineData("H07V-K 2,5mm2", 2.5)]
    [InlineData(null, null)]
    public void Wire_section_is_read_from_the_wire_type(string? type, double? expected) => CableCheck.WireSection(type).Should().Be(expected);

    [Fact]
    public void Default_sequences_and_designations()
    {
        CoreColors.DefaultSequence(5, false).Should().Equal("BU", "BN", "BK", "GY", "BK");
        CoreColors.DefaultSequence(7, true).Should().Equal("GNYE", "BK", "BK", "BK", "BK", "BK", "BK");
        CableCheck.Designation(new Cable { Id = EntityId.New(), CoreCount = 3, CrossSection = 1.5 }).Should().Be("3x1,5");
        CoreColors.Source.Should().Contain("IEC 60757");
        FluentActions.Invoking(() => CoreColors.DefaultSequence(0, false)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Missing_cores_are_reported_with_their_indices()
    {
        var c = new Cable { Id = EntityId.New(), Tag = "W3", CoreCount = 7 };
        var k = new CableCore { Id = EntityId.New(), CableId = c.Id, Index = 2, Color = "BK" };
        var issues = CableCheck.Run(new Entity[] { c, k }, Pots(Array.Empty<Entity>()));
        issues.Should().ContainSingle(i => i.Kind == CableIssueKind.CoresMissing).Which.Detail.Should().Be("W3 : âmes 1, 3, 4, 5, 6, 7 absentes");
    }
}
