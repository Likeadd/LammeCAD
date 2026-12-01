using FluentAssertions;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Cables;

/// <summary>Spec P13 L3-c, critère C6 : liste de conducteurs d'un câble.</summary>
public class ConductorListTests
{
    /// <summary>Câble W1 déclaré 4G2,5 : âmes 1 (GNYE, fil PE), 2 (BN, fil numéroté), 3 (BK, libre) ; âme 4 absente.</summary>
    private static (List<Entity> Es, Cable W1) Golden()
    {
        var f = F();
        var x1 = Strip("X1");
        var x2 = Strip("X2");
        var es = new List<Entity> { f, x1, x2 };
        var wires = new Wire[2];
        for (int i = 0; i < 2; i++)
        {
            double x = 50 + (20 * i);
            var a = S(f, Term, x, 100);
            var b = S(f, Term, x, 200);
            wires[i] = W(f, x, 105, x, 195, number: i == 1 ? "102" : null, type: "H07V-K 2,5 mm²");
            es.AddRange(new Entity[] { a, b, wires[i], T(x1, L(a)) with { Number = (i + 1).ToString() }, T(x2, L(b)) with { Number = (i + 1).ToString() } });
        }
        es.Add(S(f, Pe, 50, 80));
        es.Add(W(f, 50, 80, 50, 95));
        var w1 = new Cable { Id = EntityId.New(), Tag = "W1", CoreCount = 4, CrossSection = 2.5, HasProtectiveCore = true, From = x1.Id, To = x2.Id };
        es.Add(w1);
        es.Add(new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 1, Color = "GNYE", Wire = wires[0].Id });
        es.Add(new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 2, Color = "BN", Marking = "L1", Wire = wires[1].Id });
        es.Add(new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 3, Color = "BK" });
        return (es, w1);
    }

    [Fact]
    public void C6_golden_list_has_two_used_one_spare_and_one_missing_core()
    {
        var (es, w1) = Golden();
        var list = ConductorList.Build(es, w1.Id, ConnectionLists.Build(es, Catalog, Pots(es)));
        list.Cable.Should().Be(w1.Id);
        list.Rows.Select(r => (r.Index, r.Color, r.Marking, r.Section, r.WireNumber, r.Potential, r.From, r.To, r.Spare)).Should().Equal(
            (1, "GNYE", "", 2.5, "", "PE", "X1:1", "X2:1", false),
            (2, "BN", "L1", 2.5, "102", "", "X1:2", "X2:2", false),
            (3, "BK", "", 2.5, "", "", "", "", true),
            (4, "", "", 0.0, "", "", "", "", true));
        (list.Used, list.Spare).Should().Be((2, 1));
        list.Missing.Should().Equal(4);
        ConductorList.Columns.Should().HaveCount(list.Rows[0].Cells().Count);
        list.Rows[0].Cells().Should().Contain("GNYE").And.Contain("X1:1");
    }

    [Fact]
    public void Unknown_cable_is_an_argument_error_and_list_is_deterministic_under_permutation()
    {
        var (es, w1) = Golden();
        var report = ConnectionLists.Build(es, Catalog, Pots(es));
        Action act = () => ConductorList.Build(es, EntityId.New(), report);
        act.Should().Throw<ArgumentException>();
        var first = ConductorList.Build(es, w1.Id, report).Rows.Select(r => r.Cells().ToArray()).ToList();
        var shuffled = es.OrderBy(e => e.Id.Value).Reverse().ToList();
        var second = ConductorList.Build(shuffled, w1.Id, ConnectionLists.Build(shuffled, Catalog, Pots(shuffled))).Rows.Select(r => r.Cells().ToArray()).ToList();
        second.Should().BeEquivalentTo(first, o => o.WithStrictOrdering());
    }
}
