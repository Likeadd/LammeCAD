using FluentAssertions;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Potentials;
using Xunit;
using static VoltCAD.Domain.Tests.Potentials.PotentialTestKit;

namespace VoltCAD.Domain.Tests.Potentials;

public class PotentialEngineTests
{
    private static readonly EntityId F1 = EntityId.New(), F2 = EntityId.New();

    private static IEnumerable<IssueKind> Kinds(PotentialResult r) => r.Issues.Select(i => i.Kind);

    [Fact]
    public void T_junction_connects_and_records_a_dot()
    {
        var a = W(F1, (0, 0), (20, 0));
        var b = W(F1, (10, 0), (10, 20));
        var r = Run(new FolioEntity[] { a, b });
        r.OfWire(a.Id).Should().BeSameAs(r.OfWire(b.Id));
        r.JunctionsOf(F1).Should().Equal(new Point2(10, 0));
    }

    [Fact]
    public void T_on_an_interior_vertex_is_a_junction()
    {
        var a = W(F1, (0, 0), (10, 0), (10, 10));
        var b = W(F1, (10, 0), (20, 0));
        var r = Run(new FolioEntity[] { a, b });
        r.OfWire(a.Id).Should().BeSameAs(r.OfWire(b.Id));
        r.JunctionsOf(F1).Should().Equal(new Point2(10, 0));
    }

    [Fact]
    public void Crossing_without_endpoint_is_not_a_connection()
    {
        var a = W(F1, (0, 10), (20, 10));
        var b = W(F1, (10, 0), (10, 20));
        var r = Run(new FolioEntity[] { a, b });
        r.OfWire(a.Id).Should().NotBeSameAs(r.OfWire(b.Id));
        r.Junctions.Should().BeEmpty();
    }

    [Fact]
    public void Coincident_endpoints_connect_and_three_ends_make_a_dot()
    {
        var a = W(F1, (0, 0), (10, 0));
        var b = W(F1, (10, 0), (10, 10));
        var two = Run(new FolioEntity[] { a, b });
        two.OfWire(a.Id).Should().BeSameAs(two.OfWire(b.Id));
        two.Junctions.Should().BeEmpty();

        var c = W(F1, (10, 0), (20, 0));
        Run(new FolioEntity[] { a, b, c }).JunctionsOf(F1).Should().Equal(new Point2(10, 0));
    }

    [Fact]
    public void Wire_end_on_pin_connects_within_tolerance_only()
    {
        var s = S(F1, Res, 0, 0);
        var near = W(F1, (0.005, -0.005), (0, -20));
        var far = W(F1, (0, 10.02), (0, 30));
        var r = Run(new FolioEntity[] { s, near, far });
        r.OfPin(s.Id, "1").Should().BeSameAs(r.OfWire(near.Id));
        r.OfPin(s.Id, "2").Should().NotBeSameAs(r.OfWire(far.Id));
        r.Issues.Should().Contain(i => i.Kind == IssueKind.UnconnectedPin && i.Subject == new NodeRef(s.Id, "2"));
    }

    [Fact]
    public void Pin_in_the_middle_of_a_wire_is_not_connected()
    {
        var s = S(F1, Res, 10, 0);
        var w = W(F1, (0, 0), (20, 0));
        var r = Run(new FolioEntity[] { s, w });
        r.OfPin(s.Id, "1").Should().NotBeSameAs(r.OfWire(w.Id));
    }

    [Fact]
    public void Rotated_symbol_pins_are_transformed()
    {
        var s = S(F1, Res, 50, 50, rot: Rotation90.R90); // broche 2 (0,10) → (40,50)
        var w = W(F1, (40, 50), (20, 50));
        Run(new FolioEntity[] { s, w }).OfPin(s.Id, "2")!.Members.Should().Contain(new NodeRef(w.Id));
    }

    [Fact]
    public void Coincident_pins_of_two_symbols_connect()
    {
        var a = S(F1, Res, 0, 0);
        var b = S(F1, Res, 0, 10); // b.1 sur a.2
        var r = Run(new FolioEntity[] { a, b });
        r.OfPin(a.Id, "2").Should().BeSameAs(r.OfPin(b.Id, "1"));
        r.Issues.Where(i => i.Kind == IssueKind.UnconnectedPin).Select(i => i.Subject)
            .Should().BeEquivalentTo(new[] { new NodeRef(a.Id, "1"), new NodeRef(b.Id, "2") });
    }

    [Fact]
    public void Feed_through_terminal_and_bridge_merge_their_pins()
    {
        var t = S(F1, Term, 0, 0);
        var br = S(F1, Bridge, 100, 0);
        var w1 = W(F1, (0, 0), (0, -10));
        var w2 = W(F1, (0, 10), (0, 20));
        var w3 = W(F1, (100, 0), (100, -10));
        var w4 = W(F1, (110, 0), (110, -10));
        var r = Run(new FolioEntity[] { t, br, w1, w2, w3, w4 });
        r.OfWire(w1.Id).Should().BeSameAs(r.OfWire(w2.Id));
        r.OfWire(w3.Id).Should().BeSameAs(r.OfWire(w4.Id));
        r.OfWire(w1.Id).Should().NotBeSameAs(r.OfWire(w3.Id));
    }

    [Fact]
    public void Off_page_references_with_same_label_merge_across_folios()
    {
        var src = S(F1, Res, 0, 0);
        var outp = S(F1, OpOut, 50, 0, "X");
        var w1 = W(F1, (0, 0), (50, 0));
        var inp = S(F2, OpIn, 0, 0, " X ");
        var load = S(F2, Res, 30, 0);
        var w2 = W(F2, (0, 0), (30, 0));
        var lone = S(F2, OpOut, 0, 100, "Y");
        var nolabel = S(F2, OpIn, 0, 200);
        var r = Run(new FolioEntity[] { src, outp, w1, inp, load, w2, lone, nolabel });
        r.OfWire(w1.Id).Should().BeSameAs(r.OfWire(w2.Id));
        r.OfWire(w1.Id)!.Names.Should().Equal("X");
        r.Issues.Where(i => i.Kind == IssueKind.OffPageUnmatched).Select(i => (i.Subject.Entity, i.Detail))
            .Should().BeEquivalentTo(new[] { (lone.Id, "Y"), (nolabel.Id, "renvoi sans label") });
    }

    [Fact]
    public void Earth_symbols_merge_into_PE_unless_disabled()
    {
        var e1 = S(F1, Earth, 0, 0);
        var e2 = S(F2, Earth, 0, 0);
        var r = Run(new FolioEntity[] { e1, e2 });
        r.OfPin(e1.Id, "1").Should().BeSameAs(r.OfPin(e2.Id, "1"));
        r.OfPin(e1.Id, "1")!.Names.Should().Equal(PotentialEngine.EarthName);

        var off = Run(new FolioEntity[] { e1, e2 }, new PotentialOptions(MergeEarth: false));
        off.OfPin(e1.Id, "1").Should().NotBeSameAs(off.OfPin(e2.Id, "1"));
    }

    [Fact]
    public void Short_circuit_when_a_potential_carries_two_names()
    {
        var src = S(F1, Src, 0, 0);               // L (0,0) « L1 », N (10,0) « N »
        var w = W(F1, (0, 0), (0, 20), (10, 20), (10, 0));
        var r = Run(new FolioEntity[] { src, w });
        r.Issues.Should().ContainSingle(i => i.Kind == IssueKind.ShortCircuit).Which.Detail.Should().Be("L1 / N");

        var a = S(F1, OpOut, 0, 0, "L1");
        var b = S(F1, OpOut, 20, 0, "L1");
        var ok = Run(new FolioEntity[] { a, b, W(F1, (0, 0), (20, 0)) });
        Kinds(ok).Should().NotContain(IssueKind.ShortCircuit);
        Kinds(ok).Should().Contain(IssueKind.OffPageUnmatched); // aucun OffPageIn « L1 »

        var e = S(F1, Earth, 40, 0);
        Kinds(Run(new FolioEntity[] { a, e, W(F1, (0, 0), (40, 0)) })).Should().Contain(IssueKind.ShortCircuit);
    }

    [Fact]
    public void Floating_wire_has_no_pin_in_its_potential()
    {
        var s = S(F1, Res, 0, 0);
        var stub = W(F1, (0, 0), (0, -10));
        var branch = W(F1, (0, -5), (10, -5));     // T sur stub : relié à une broche via stub
        var alone = W(F1, (100, 0), (100, 10));
        var r = Run(new FolioEntity[] { s, stub, branch, alone });
        r.Issues.Where(i => i.Kind == IssueKind.FloatingWire).Select(i => i.Subject).Should().Equal(new NodeRef(alone.Id));
    }

    [Fact]
    public void Locked_number_propagates_and_conflicts_are_reported()
    {
        var a = W(F1, (0, 0), (10, 0)) with { Number = "12", NumberLocked = true };
        var b = W(F1, (10, 0), (20, 0)) with { Number = "99", NumberLocked = false };
        var r = Run(new FolioEntity[] { a, b });
        r.OfWire(b.Id)!.Number.Should().Be("12");

        var c = W(F1, (20, 0), (30, 0)) with { Number = "13", NumberLocked = true };
        var conflict = Run(new FolioEntity[] { a, b, c });
        conflict.OfWire(a.Id)!.Number.Should().BeNull();
        conflict.Issues.Should().ContainSingle(i => i.Kind == IssueKind.WireNumberConflict).Which.Detail.Should().Be("12 / 13");

        var d = W(F2, (0, 0), (10, 0)) with { Number = "12", NumberLocked = true };
        Run(new FolioEntity[] { a, d }).Issues.Count(i => i.Kind == IssueKind.WireNumberDuplicate).Should().Be(2);
    }

    [Fact]
    public void Potential_id_is_the_smallest_member_and_every_node_has_one_potential()
    {
        var es = new FolioEntity[] { S(F1, Res, 0, 0), W(F1, (0, 0), (0, -10)), S(F1, Term, 50, 0), W(F1, (100, 0), (100, 5)) };
        var r = Run(es);
        foreach (var p in r.Potentials)
        {
            p.Id.Should().Be(p.Members.Min());
            p.Members.Should().BeInAscendingOrder();
            foreach (var m in p.Members) r.ByNode[m].Should().BeSameAs(p);
        }
        r.ByNode.Count.Should().Be(r.Potentials.Sum(p => p.Members.Count));
        r.ByNode.Count.Should().Be(2 + 2 + 2);
    }

    [Fact]
    public void Unknown_symbol_and_invalid_geometry_are_reported_not_ignored_silently()
    {
        var u = S(F1, "nope", 0, 0);
        var diag = new Wire { Id = EntityId.New(), FolioId = F1, Points = ValueList.Of(new Point2(0, 0), new Point2(5, 5)) };
        var nan = W(F1, (double.NaN, 0), (double.NaN, 10));
        var r = Run(new FolioEntity[] { u, diag, nan, new TextItem { Id = EntityId.New(), FolioId = F1 } });
        Kinds(r).Should().BeEquivalentTo(new[] { IssueKind.UnknownSymbol, IssueKind.InvalidGeometry, IssueKind.InvalidGeometry });
        r.Potentials.Should().BeEmpty();
    }

    [Fact]
    public void Update_recomputes_touched_folios_and_global_labels()
    {
        var outp = S(F1, OpOut, 0, 0, "X");
        var w1 = W(F1, (0, 0), (0, 10));
        var inp = S(F2, OpIn, 0, 0, "Z");
        var w2 = W(F2, (0, 0), (0, 10));
        var engine = new PotentialEngine(Catalog);
        var first = engine.Compute(new FolioEntity[] { outp, w1, inp, w2 });
        first.OfWire(w1.Id).Should().NotBeSameAs(first.OfWire(w2.Id));

        var inpX = inp with { Attributes = inp.Attributes.With("label", "X") };
        var folio2 = new FolioEntity[] { inpX, w2 };
        var upd = engine.Update(new[] { F2 }, _ => folio2);
        upd.OfWire(w1.Id).Should().BeSameAs(upd.OfWire(w2.Id));
        Canon(upd).Should().Be(Canon(Run(new FolioEntity[] { outp, w1, inpX, w2 })));
        engine.Result.Should().BeSameAs(upd);

        var gone = engine.Update(new[] { F2 }, _ => Array.Empty<FolioEntity>());
        Canon(gone).Should().Be(Canon(Run(new FolioEntity[] { outp, w1 })));
    }

    [Fact]
    public void Update_rejects_an_entity_from_another_folio()
    {
        var engine = new PotentialEngine(Catalog);
        var act = () => engine.Update(new[] { F1 }, _ => new FolioEntity[] { W(F2, (0, 0), (1, 0)) });
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Invalid_tolerance_is_rejected()
    {
        var act = () => new PotentialEngine(Catalog, new PotentialOptions(Tolerance: 0));
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
