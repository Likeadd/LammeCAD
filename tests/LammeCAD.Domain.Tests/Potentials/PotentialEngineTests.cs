using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using Xunit;
using static LammeCAD.Domain.Tests.Potentials.PotentialTestKit;

namespace LammeCAD.Domain.Tests.Potentials;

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
    public void Short_circuit_when_a_potential_carries_two_strong_names()
    {
        var src = S(F1, Src, 0, 0);               // L (0,0) « L1 », N (10,0) « N »
        var w = W(F1, (0, 0), (0, 20), (10, 20), (10, 0));
        var r = Run(new FolioEntity[] { src, w });
        r.Issues.Should().ContainSingle(i => i.Kind == IssueKind.ShortCircuit).Which.Detail.Should().Be("L1 / N");

        var e = S(F1, Earth, 0, -20);             // L1 sur PE : deux noms forts
        Kinds(Run(new FolioEntity[] { src, e, W(F1, (0, 0), (0, -20)) })).Should().Contain(IssueKind.ShortCircuit);
    }

    [Fact]
    public void Short_circuit_when_a_potential_carries_two_off_page_labels()
    {
        var a = S(F1, OpOut, 0, 0, "A");
        var b = S(F1, OpOut, 20, 0, "B");
        var r = Run(new FolioEntity[] { a, b, W(F1, (0, 0), (20, 0)) });
        r.Issues.Should().ContainSingle(i => i.Kind == IssueKind.ShortCircuit).Which.Detail.Should().Be("A / B");

        var same = Run(new FolioEntity[] { a, S(F1, OpOut, 20, 0, "A"), W(F1, (0, 0), (20, 0)) });
        Kinds(same).Should().NotContain(IssueKind.ShortCircuit);
        Kinds(same).Should().Contain(IssueKind.OffPageUnmatched); // renvois de même sens uniquement
    }

    /// <summary>Non-régression M2 (sonde P9) : un label de renvoi est une adresse, pas un nom concurrent d'une source ou de PE.</summary>
    [Fact]
    public void Off_page_label_next_to_a_source_or_earth_is_not_a_short_circuit()
    {
        var src = S(F1, Src, 0, 0);
        var outA = S(F1, OpOut, 0, 50, "A");
        var inA = S(F2, OpIn, 0, 0, "A");
        var load = S(F2, Res, 0, 20);
        var r = Run(new FolioEntity[] { src, outA, W(F1, (0, 0), (0, 50)), inA, W(F2, (0, 0), (0, 20)), load });
        Kinds(r).Should().NotContain(IssueKind.ShortCircuit);
        r.OfPin(load.Id, "1")!.Names.Should().Equal("A", "L1");

        var pe = S(F1, OpOut, 100, 0, "PE-1");
        Kinds(Run(new FolioEntity[] { pe, S(F1, Earth, 100, 20), W(F1, (100, 0), (100, 20)) })).Should().NotContain(IssueKind.ShortCircuit);

        // le court-circuit réel reste détecté à travers le renvoi : L1 (folio 1) et N (folio 2) sur le même potentiel
        var src2 = S(F2, Src, 50, 0);
        var shorted = Run(new FolioEntity[] { src, outA, W(F1, (0, 0), (0, 50)), inA, W(F2, (0, 0), (60, 0)), src2 });
        shorted.Issues.Should().Contain(i => i.Kind == IssueKind.ShortCircuit && i.Detail == "A / L1 / N");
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

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-0.01)]
    public void Non_finite_or_negative_tolerance_is_rejected(double tol)
    {
        var act = () => new PotentialEngine(Catalog, new PotentialOptions(Tolerance: tol));
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    // ---------------- non-régression de la relecture (docs/reviews/review-p3-potentials.md) ----------------

    /// <summary>M1 (sondes P1, P1b) : géométrie démesurée → InvalidGeometry, jamais d'exception ni de dépendance au runtime.</summary>
    [Fact]
    public void Huge_or_non_finite_coordinates_are_invalid_geometry_without_exception()
    {
        var a = W(F1, (-1e308, 0), (-1e308, 10));
        var b = W(F1, (1e308, 0), (1e308, 10));
        var c = W(F1, (2e9, 0), (2e9, 10));
        var inf = W(F1, (double.PositiveInfinity, 0), (double.PositiveInfinity, 10));
        var edge = W(F1, (1e9, 0), (1e9, 10));                     // borne incluse
        var sym = S(F1, Res, double.NaN, 0);
        var r = Run(new FolioEntity[] { a, b, c, inf, edge, sym });
        r.Issues.Where(i => i.Kind == IssueKind.InvalidGeometry).Select(i => i.Subject.Entity)
            .Should().BeEquivalentTo(new[] { a.Id, b.Id, c.Id, inf.Id, sym.Id });
        r.OfWire(edge.Id).Should().NotBeNull();

        var catalog = new InMemorySymbolCatalog(new[]
        {
            new SymbolDefinition { Key = "huge", Role = SymbolRole.Generic, ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(1e308, 0) }) },
        });
        var huge = S(F1, "huge", 1e308, 0);                         // broche monde = +∞ alors que la position est finie
        var r2 = new PotentialEngine(catalog).Compute(new FolioEntity[] { huge, W(F1, (0, 0), (0, 10)) });
        r2.Issues.Should().ContainSingle(i => i.Kind == IssueKind.InvalidGeometry).Which.Subject.Should().Be(new NodeRef(huge.Id));
        r2.ByNode.Keys.Should().NotContain(n => n.Entity == huge.Id);
    }

    private sealed class FaultyCatalog : ISymbolCatalog
    {
        public SymbolDefinition? Find(string key) => key == "boom" ? throw new InvalidOperationException("panne injectée") : Catalog.Find(key);
        public IEnumerable<SymbolDefinition> All => Catalog.All;
    }

    /// <summary>M1 (sondes P1d, P14) : un calcul qui échoue ne laisse ni cache à moitié remplacé ni résultat incohérent.</summary>
    [Fact]
    public void Compute_and_Update_are_atomic_when_a_failure_is_injected()
    {
        var w1 = W(F1, (0, 0), (0, 10));
        var w2 = W(F2, (0, 0), (0, 10));
        var engine = new PotentialEngine(new FaultyCatalog());
        var before = engine.Compute(new FolioEntity[] { w1, w2 });
        var canon = Canon(before);
        FolioEntity[] NoOp(EntityId _) => Array.Empty<FolioEntity>();

        var newF1 = W(F1, (50, 0), (50, 10));
        var failing = new List<FolioEntity> { newF1, S(F2, "boom", 0, 0) }; // F1 calculé, puis panne sur F2
        engine.Invoking(e => e.Compute(failing)).Should().Throw<InvalidOperationException>();
        engine.Result.Should().BeSameAs(before);
        Canon(engine.Update(Array.Empty<EntityId>(), NoOp)).Should().Be(canon);

        engine.Invoking(e => e.Update(new[] { F1, F2 }, id => id == F1 ? new FolioEntity[] { newF1 } : throw new InvalidOperationException("contenu indisponible")))
            .Should().Throw<InvalidOperationException>();
        engine.Invoking(e => e.Update(new[] { F1, F2 }, id => id == F1 ? Array.Empty<FolioEntity>() : new FolioEntity[] { W(F1, (0, 0), (1, 0)) }))
            .Should().Throw<ArgumentException>();
        engine.Invoking(e => e.Update(new[] { F1, F2 }, id => id == F1 ? new FolioEntity[] { newF1 } : new FolioEntity[] { S(F2, "boom", 0, 0) }))
            .Should().Throw<InvalidOperationException>();
        Canon(engine.Result).Should().Be(canon);
        Canon(engine.Update(Array.Empty<EntityId>(), NoOp)).Should().Be(canon);
    }

    /// <summary>
    /// Étage global incrémental : les composantes seules des folios non touchés sont reprises du calcul précédent (même instance de
    /// <see cref="Potential"/>) ; le résultat reste identique à un calcul complet (ajout, modification, folio vidé ou supprimé). Les renvois et le PE
    /// (groupes de plusieurs composantes, jamais mis en cache) sont couverts par les tests de propriétés du moteur.
    /// </summary>
    [Fact]
    public void Incremental_global_stage_reuses_untouched_potentials_and_equals_a_full_compute()
    {
        var f3 = EntityId.New();
        var content = new Dictionary<EntityId, List<FolioEntity>>
        {
            [F1] = new() { W(F1, (0, 0), (0, 10)), W(F1, (20, 0), (20, 10)) },
            [F2] = new() { W(F2, (0, 0), (0, 10)) },
            [f3] = new() { W(f3, (0, 0), (10, 0)) },
        };
        var engine = new PotentialEngine(Catalog);
        var first = engine.Compute(content.Values.SelectMany(l => l));
        var untouched = first.OfWire(content[F2][0].Id)!;

        void Check(params EntityId[] touched)
        {
            var inc = engine.Update(touched, id => content.TryGetValue(id, out var l) ? l : new List<FolioEntity>());
            var full = new PotentialEngine(Catalog).Compute(content.Values.SelectMany(l => l));
            Canon(inc).Should().Be(Canon(full));
        }

        content[F1].Add(W(F1, (40, 0), (40, 10)));
        Check(F1);
        engine.Result.OfWire(content[F2][0].Id).Should().BeSameAs(untouched, "folio non touché : potentiel repris tel quel");
        content[F1][0] = W(F1, (0, 0), (0, 20)) with { Id = content[F1][0].Id };
        Check(F1);
        content.Remove(f3);
        Check(f3);
        content[F2].Clear();
        Check(F2);
        content[F2].Add(W(F2, (5, 5), (5, 15)));
        Check(F1, F2);
    }

    /// <summary>m4 (sondes P8, P8b) : identifiant en double → ArgumentException (invariant 1), cache intact.</summary>
    [Fact]
    public void Duplicate_entity_ids_are_rejected()
    {
        var w = W(F1, (0, 0), (10, 0));
        var engine = new PotentialEngine(Catalog);
        var before = engine.Compute(new FolioEntity[] { w });
        engine.Invoking(e => e.Compute(new FolioEntity[] { w, w })).Should().Throw<ArgumentException>();
        engine.Invoking(e => e.Update(new[] { F2 }, _ => new FolioEntity[] { w with { FolioId = F2 } })).Should().Throw<ArgumentException>();
        engine.Result.Should().BeSameAs(before);
    }

    /// <summary>m1 (sondes P3, P3b) : un fil quasi orthogonal est testé sur sa droite, avec la tolérance du moteur.</summary>
    [Fact]
    public void Nearly_orthogonal_wire_uses_the_engine_tolerance_consistently()
    {
        var slanted = W(F1, (0, 0), (0.009, 100));
        var off = W(F1, (0.019, 0), (50, 0));                      // à 0,019 mm du fil en y = 0 : non connecté
        var r = Run(new FolioEntity[] { slanted, off });
        r.OfWire(slanted.Id).Should().NotBeSameAs(r.OfWire(off.Id));

        var far = W(F1, (0.015, 50), (50, 50));                    // fil en x = 0,0045 à y = 50 : écart 0,0105 → non
        var near = W(F1, (0.012, 60), (50, 60));                   // fil en x = 0,0054 à y = 60 : écart 0,0066 → T
        var r2 = Run(new FolioEntity[] { slanted, far, near });
        r2.OfWire(slanted.Id).Should().NotBeSameAs(r2.OfWire(far.Id));
        r2.OfWire(slanted.Id).Should().BeSameAs(r2.OfWire(near.Id));

        var tilted = W(F1, (0, 0), (0.5, 100));                    // dans la tolérance de 1 mm : accepté
        Kinds(Run(new FolioEntity[] { tilted }, new PotentialOptions(Tolerance: 1))).Should().NotContain(IssueKind.InvalidGeometry);
    }

    /// <summary>m3 (sonde P5b) : un fil de longueur nulle est une géométrie invalide et ne crée pas de point de jonction.</summary>
    [Fact]
    public void Zero_length_wire_is_invalid_and_draws_no_junction()
    {
        var dot = W(F1, (0, 0), (0, 0), (0.005, 0));
        var r = Run(new FolioEntity[] { W(F1, (0, 0), (10, 0)), W(F1, (0, 0), (0, 10)), dot });
        r.Junctions.Should().BeEmpty();
        r.Issues.Should().ContainSingle(i => i.Kind == IssueKind.InvalidGeometry).Which.Subject.Should().Be(new NodeRef(dot.Id));

        var loop = Run(new FolioEntity[] { W(F1, (0, 0), (10, 0), (10, 10), (0, 10), (0, 0)), W(F1, (0, 0), (-10, 0)) });
        loop.JunctionsOf(F1).Should().Equal(new Point2(0, 0));   // fil fermé + 1 départ : 3 extrémités
    }

    /// <summary>m6 : le résultat partagé ne peut pas être modifié par transtypage.</summary>
    [Fact]
    public void Result_collections_cannot_be_mutated_through_a_cast()
    {
        var r = Run(new FolioEntity[] { S(F1, Res, 0, 0), W(F1, (0, 0), (0, -10)), W(F1, (0, -5), (5, -5)) });
        foreach (var result in new[] { r, PotentialResult.Empty })
        {
            ((ICollection<Potential>)result.Potentials).IsReadOnly.Should().BeTrue();
            ((ICollection<Issue>)result.Issues).IsReadOnly.Should().BeTrue();
            ((ICollection<KeyValuePair<NodeRef, Potential>>)result.ByNode).IsReadOnly.Should().BeTrue();
            ((ICollection<KeyValuePair<EntityId, ValueList<Point2>>>)result.Junctions).IsReadOnly.Should().BeTrue();
        }
        ((IDictionary<NodeRef, Potential>)r.ByNode).Invoking(d => d.Clear()).Should().Throw<NotSupportedException>();
    }

    /// <summary>m5 : broche nulle ≡ broche vide (égalité, hachage, ordre).</summary>
    [Fact]
    public void NodeRef_with_null_pin_equals_the_wire_node()
    {
        var id = EntityId.New();
        var a = new NodeRef(id, null!);
        a.Should().Be(new NodeRef(id));
        a.GetHashCode().Should().Be(new NodeRef(id).GetHashCode());
        a.IsWire.Should().BeTrue();
        a.CompareTo(new NodeRef(id)).Should().Be(0);
    }

    // ---------------- cas limites de la spec sans test dédié ----------------

    [Fact]
    public void Mirrored_symbol_pins_are_transformed()
    {
        var s = S(F1, Mir, 0, 0, mirror: true);                     // broche 1 (5,0) → (-5,0)
        var w = W(F1, (-5, 0), (-5, -10));
        Run(new FolioEntity[] { s, w }).OfPin(s.Id, "1")!.Members.Should().Contain(new NodeRef(w.Id));
    }

    [Fact]
    public void Non_connections_listed_by_the_spec()
    {
        // sommets intérieurs coïncidents sans extrémité
        var a = W(F1, (0, 0), (10, 0), (10, 10));
        var b = W(F1, (20, 0), (10, 0), (10, -10));
        var r = Run(new FolioEntity[] { a, b });
        r.OfWire(a.Id).Should().NotBeSameAs(r.OfWire(b.Id));
        r.Junctions.Should().BeEmpty();

        // extrémité d'un fil sur lui-même : ni connexion ni jonction en T
        Run(new FolioEntity[] { W(F1, (0, 0), (20, 0), (20, 10), (10, 10), (10, 0)) }).Junctions.Should().BeEmpty();

        // broches coïncidentes d'un même symbole ; broche en double : la première gagne
        var d = S(F1, Dup, 0, 0);
        var rd = Run(new FolioEntity[] { d });
        rd.OfPin(d.Id, "1").Should().NotBeSameAs(rd.OfPin(d.Id, "2"));
        rd.ByNode.Count.Should().Be(2);
        var wd = W(F1, (5, 0), (5, 10));                            // sur la broche « 1 » en double, ignorée
        Run(new FolioEntity[] { d, wd }).OfWire(wd.Id)!.Members.Should().Equal(new NodeRef(wd.Id));
    }

    [Fact]
    public void Removing_the_last_matching_off_page_reports_the_orphan()
    {
        var o = S(F1, OpOut, 0, 0, "X");
        var i = S(F2, OpIn, 0, 0, "X");
        var engine = new PotentialEngine(Catalog);
        Kinds(engine.Compute(new FolioEntity[] { o, i })).Should().NotContain(IssueKind.OffPageUnmatched);
        engine.Update(new[] { F2 }, _ => Array.Empty<FolioEntity>()).Issues
            .Should().ContainSingle(x => x.Kind == IssueKind.OffPageUnmatched).Which.Subject.Should().Be(new NodeRef(o.Id));
    }
}
