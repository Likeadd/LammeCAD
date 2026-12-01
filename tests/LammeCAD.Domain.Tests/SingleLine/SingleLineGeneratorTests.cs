using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.SingleLine;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Power.PowerKit;

namespace LammeCAD.Domain.Tests.SingleLine;

public class SingleLineGeneratorTests
{
    /// <summary>TD1 de 6 départs : moteur (disj. moteur), prises (DD 30 mA), éclairage (disj.), chauffage (fusibles), départ vers TD2 (inter.), réserve sans protection.</summary>
    internal static (List<Entity> Es, Board Td, Circuit[] C, Folio F1) GoldenTd6()
    {
        var f1 = new Folio { Id = EntityId.New(), Number = 1, Name = "F1" };
        var td = B("TD1", ks: 0.8) with { Source = "TGBT", Location = "+LT1" };
        var m1 = C(td, "M1", 5.5, n: 3, pf: 0.85, eta: 0.88, kind: LoadKind.Motor, rating: 10) with { Protection = new CircuitProtection { Kind = ProtectionKind.MotorCircuitBreaker, Curve = "C", Rating = 10, BreakingCapacity = 10 } };
        var pc = C(td, "PC", 3.68, ku: 0.5, ph: PhaseSet.L1, kind: LoadKind.Socket, rating: 20) with { Protection = new CircuitProtection { Kind = ProtectionKind.ResidualCurrentBreaker, Curve = "C", Rating = 20, BreakingCapacity = 6, ResidualCurrent = 30 } };
        var ec = C(td, "EC", 1.5, ph: PhaseSet.L2, kind: LoadKind.Lighting, rating: 10) with { Designation = "Éclairage atelier" };
        var ch = C(td, "CH", 6, n: 3, kind: LoadKind.Heating) with { Protection = new CircuitProtection { Kind = ProtectionKind.Fuse, Curve = "gG", Rating = 16 } };
        var q5 = C(td, "Q5", 0, n: 3) with { Protection = new CircuitProtection { Kind = ProtectionKind.SwitchDisconnector, Rating = 40 } };
        var r = C(td, "R", 0) with { Protection = new CircuitProtection { Kind = ProtectionKind.None }, Designation = "Réserve" };
        var td2 = B("TD2", supply: q5.Id);
        var es = new List<Entity> { f1, r, ch, td2, C(td2, "A", 2.3, ph: PhaseSet.L3), q5, ec, td, pc, m1 };
        return (es, td, new[] { m1, pc, ec, ch, q5, r }, f1);
    }

    private static GeneratedFolioPlan Plan(IEnumerable<Entity> es, EntityId board, SingleLineOptions? o = null, IEnumerable<CircuitCalcResult>? calc = null) =>
        SingleLineGenerator.Plan(es, board, o, calc);

    [Fact]
    public void Golden_td_with_6_feeders_generates_one_folio_of_chained_sld_symbols()
    {
        var (es, td, cs, _) = GoldenTd6();
        var plan = Plan(es, td.Id);
        plan.Updated.Should().BeEmpty();
        plan.Removed.Should().BeEmpty();
        var folio = plan.Added.OfType<Folio>().Should().ContainSingle().Subject;
        folio.Should().BeEquivalentTo(new { Kind = FolioKind.SingleLine, Number = 2, Name = "TD1 1/1", Title = "Unifilaire TD1 — page 1/1" });
        plan.Added[0].Should().Be(folio, "folios d'abord");
        var content = plan.Added.OfType<FolioEntity>().ToList();
        content.Should().OnlyContain(e => e.FolioId == folio.Id && e.Layer == SingleLineGenerator.LayerOf(td.Id));
        content.OfType<Wire>().Should().BeEmpty();

        var syms = content.OfType<SymbolInstance>().ToList();
        syms.GroupBy(s => s.SymbolKey).ToDictionary(g => g.Key, g => g.Count()).Should().BeEquivalentTo(new Dictionary<string, int>
        {
            [SingleLineGenerator.Bus] = 7, [SingleLineGenerator.Source] = 1, [SingleLineGenerator.Breaker] = 3, [SingleLineGenerator.Fuse] = 1,
            [SingleLineGenerator.Switch] = 1, [SingleLineGenerator.CableKey] = 6, [SingleLineGenerator.Motor] = 1, [SingleLineGenerator.Load] = 4,
            [SingleLineGenerator.SubBoard] = 1,
        });
        syms.Should().OnlyContain(s => s.Tag == "" && s.ComponentId == null && s.Attributes[TagEngine.LockedAttribute] == "true");
        content.OfType<GraphicShape>().Should().NotContain(s => s.Kind == ShapeKind.Line, "réserve sans protection : câble posé sur la barre, pas de trait");

        var texts = content.OfType<TextItem>().Select(t => t.Text).ToList();
        texts.Should().Contain(new[] { "M1", "Disj. mot. C 10 A", "DD C 20 A", "6 kA / 30 mA", "Fus. gG 16 A", "Inter. 40 A", "TD2", "Éclairage atelier",
            "Réserve", "L1", "L2", "Tri", "TGBT", "TD1 — TT", "Unifilaire TD1  +LT1" });
        texts.Should().Contain(t => t.StartsWith("400/230 V — TT — Pinst ", StringComparison.Ordinal) && t.Contains("Ks 0,8"));
        content.OfType<TextItem>().Single(t => t.Text == "Éclairage atelier").Angle.Should().Be(90);

        // départs dans l'ordre canonique de gauche à droite (Order, repère naturel)
        var protX = syms.Where(s => s.Attributes[SingleLineGenerator.PartAttribute] == "cable")
            .OrderBy(s => s.Position.X).Select(s => s.Attributes[SingleLineGenerator.CircuitAttribute]).ToList();
        protX.Should().Equal(new[] { "CH", "EC", "M1", "PC", "Q5", "R" }.Select(t => cs.Single(c => c.Tag == t).Id.ToString()));
    }

    [Fact]
    public void Generated_symbols_exist_in_the_library_and_chain_by_coincident_pins()
    {
        var (es, td, cs, _) = GoldenTd6();
        var catalog = SldCatalog();
        var content = Plan(es, td.Id).Added.OfType<FolioEntity>().ToList();
        var syms = content.OfType<SymbolInstance>().ToList();
        syms.Should().OnlyContain(s => catalog.Find(s.SymbolKey) != null);
        var pots = new PotentialEngine(catalog).Compute(content);
        SymbolInstance Part(Circuit c, string part) => syms.Single(s => s.Attributes[SingleLineGenerator.CircuitAttribute] == c.Id.ToString() && s.Attributes[SingleLineGenerator.PartAttribute] == part);

        var source = syms.Single(s => s.SymbolKey == SingleLineGenerator.Source);
        var bus = pots.OfPin(source.Id, "2");
        bus.Should().NotBeNull();
        foreach (var b in syms.Where(s => s.SymbolKey == SingleLineGenerator.Bus)) pots.OfPin(b.Id, "1").Should().Be(bus, "tuiles jointives");
        foreach (var c in cs)
        {
            if (c.Protection.Kind == ProtectionKind.None)
            {
                syms.Should().NotContain(s => s.Attributes[SingleLineGenerator.CircuitAttribute] == c.Id.ToString() && s.Attributes[SingleLineGenerator.PartAttribute] == "protection");
                pots.OfPin(Part(c, "cable").Id, "1").Should().Be(bus, "réserve sans protection : câble chaîné à la barre (revue m1)");
                continue;
            }
            var p = Part(c, "protection");
            pots.OfPin(p.Id, "1").Should().Be(bus);
            pots.OfPin(p.Id, "2").Should().Be(pots.OfPin(Part(c, "cable").Id, "1")).And.NotBe(bus);
        }
        foreach (var c in cs)
            pots.OfPin(Part(c, "cable").Id, "2").Should().NotBeNull().And.Be(pots.OfPin(Part(c, "load").Id, "1"));
        pots.Issues.Should().NotContain(i => i.Kind == IssueKind.ShortCircuit || i.Kind == IssueKind.UnknownSymbol || i.Kind == IssueKind.OffPageUnmatched);
    }

    [Fact]
    public void Calc_results_are_shown_in_the_value_block()
    {
        var (es, td, cs, _) = GoldenTd6();
        var calc = new[] { new CircuitCalcResult(cs[1].Id, 4, 1.5, CalcVerdict.Fail) };
        var texts = Plan(es, td.Id, calc: calc).Added.OfType<TextItem>().Select(t => t.Text).ToList();
        texts.Should().Contain(new[] { "2,5 mm² (calc. 4)", "1,5 %", "critère non satisfait" });
    }

    [Fact]
    public void Regeneration_is_idempotent_keeps_user_content_and_never_touches_user_folios()
    {
        var (es, td, cs, f1) = GoldenTd6();
        var small = new SingleLineOptions(Width: 200);                 // ⌊(200 − 30 − 50) / 40⌋ = 3 départs par page → 2 pages
        small.FeedersPerPage.Should().Be(3);
        var applied = Plan(es, td.Id, small).ApplyTo(es).ToList();
        Plan(applied, td.Id, small).IsEmpty.Should().BeTrue();
        var pages = applied.OfType<Folio>().Where(f => f.Kind == FolioKind.SingleLine).OrderBy(f => f.Number).ToList();
        pages.Select(f => f.Name).Should().Equal("TD1 1/2", "TD1 2/2");

        // l'utilisateur annote la page 2, retitre la page 1, et pose une copie de texte généré sur son folio F1
        var note = new TextItem { Id = EntityId.New(), FolioId = pages[1].Id, Text = "annotation" };
        var stray = new TextItem { Id = EntityId.New(), FolioId = f1.Id, Layer = SingleLineGenerator.LayerOf(td.Id), Text = "copie" };
        var edited = applied.Select(e => e.Id == pages[0].Id ? pages[0] with { Title = "Mon titre", Revision = "B" } : e)
            .Append(note).Append(stray).ToList();
        // on retire 4 départs → 1 page : la page 2 (annotée) est conservée, son contenu généré retiré
        var removedIds = cs.Skip(2).Select(c => c.Id).ToHashSet();
        var shrunk = edited.Where(e => !removedIds.Contains(e.Id) && !(e is Board b && b.Tag == "TD2") && !(e is Circuit c && c.Tag == "A")).ToList();
        var plan = Plan(shrunk, td.Id, small);
        plan.Removed.Should().NotContain(new[] { pages[1].Id, note.Id, stray.Id, f1.Id });
        var after = plan.ApplyTo(shrunk).ToList();
        after.Should().Contain(note).And.Contain(stray);
        after.OfType<Folio>().Single(f => f.Id == pages[0].Id).Should().BeEquivalentTo(new { Title = "Mon titre", Revision = "B", Name = "TD1 1/1", Number = pages[0].Number });
        after.OfType<FolioEntity>().Where(e => e.FolioId == pages[1].Id).Should().Equal(note);
        Plan(after, td.Id, small).IsEmpty.Should().BeTrue();

        // tableau supprimé : pages générées vides retirées, page annotée et folio utilisateur conservés
        var gone = after.Where(e => e is not (Board { Tag: "TD1" } or Circuit)).ToList();
        var last = Plan(gone, td.Id, small);
        last.Removed.Should().Contain(pages[0].Id).And.NotContain(new[] { pages[1].Id, f1.Id, stray.Id });
        last.ApplyTo(gone).OfType<Folio>().Select(f => f.Id).Should().BeEquivalentTo(new[] { f1.Id, pages[1].Id });
    }

    [Fact]
    public void Board_without_circuits_gets_one_page_and_options_are_validated()
    {
        var td = B("TD");
        var plan = Plan(new Entity[] { td }, td.Id);
        plan.Added.OfType<Folio>().Should().ContainSingle().Which.Number.Should().Be(1);
        plan.Added.OfType<SymbolInstance>().Select(s => s.SymbolKey).Should().BeEquivalentTo(new[] { SingleLineGenerator.Bus, SingleLineGenerator.Source });
        foreach (var bad in new[] { new SingleLineOptions(199), new SingleLineOptions(420, double.NaN), new SingleLineOptions(2e5), new SingleLineOptions(420, SingleLineOptions.MinHeight - 1) })
            FluentActions.Invoking(() => Plan(new Entity[] { td }, td.Id, bad)).Should().Throw<ArgumentException>();
        Plan(new Entity[] { td }, EntityId.New()).IsEmpty.Should().BeTrue("tableau inconnu, rien à retirer");
        new SingleLineOptions().FeedersPerPage.Should().Be(8);
        SingleLineGenerator.ColumnX(1).Should().Be(FolioFrame.InnerMargin + 70);
    }

    [Fact]
    public void Upstream_text_uses_validated_links_and_long_designations_are_truncated()
    {
        var x = B("X");
        var y = B("Y");
        var cx = C(x, "CX", 1, ph: PhaseSet.L1) with { Designation = new string('d', 200) };
        var cy = C(y, "CY", 1, ph: PhaseSet.L1);
        var es = new List<Entity> { x with { SupplyCircuit = cy.Id }, y with { SupplyCircuit = cx.Id }, cx, cy };
        var texts = Plan(es, x.Id).Added.OfType<TextItem>().ToList();
        texts.Should().NotContain(t => t.Text.StartsWith("Alimenté par", StringComparison.Ordinal), "boucle : lien ignoré par le bilan (revue m7)");
        var designation = texts.Single(t => t.Angle == 90).Text;
        designation.Should().EndWith("…").And.HaveLength(40, "(297 − 15 − 210) / 1,76 mm par caractère");

        var t2 = B("T2");
        var q = C(t2, "Q", 0, n: 3);
        var fed = B("F", supply: q.Id);
        Plan(new Entity[] { t2, q, fed }, fed.Id).Added.OfType<TextItem>().Select(t => t.Text).Should().Contain("Alimenté par T2 / Q");
        var shortest = Plan(es, x.Id, new SingleLineOptions(420, SingleLineOptions.MinHeight)).Added.OfType<TextItem>().Single(t => t.Angle == 90);
        (SingleLineGenerator.RowsY + (SingleLineGenerator.RowStep * 11) + (shortest.Text.Length * 0.8 * 2.2)).Should().BeLessThanOrEqualTo(SingleLineOptions.MinHeight - FolioFrame.InnerMargin);
    }
}
