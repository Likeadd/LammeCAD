using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Power;
using LammeCAD.Domain;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.SingleLine;
using Xunit;
using ProtectionKind = LammeCAD.Domain.Entities.ProtectionKind;

namespace LammeCAD.Application.Tests;

/// <summary>Services P7 : tableaux, circuits, équilibrage, unifilaire (une transaction, undo exact, idempotence), calculs sans plantage.</summary>
public class PowerServiceTests
{
    private static (ProjectDocument Doc, PowerService Svc) New() { var d = ProjectDocument.CreateNew("T"); return (d, new PowerService(d)); }

    private static Circuit Template(EntityId board, string tag, double kw = 1, int n = 1, PhaseSet ph = PhaseSet.None) => new()
    {
        Id = EntityId.New(), BoardId = board, Tag = tag, PhaseCount = n, Phases = ph, Designation = "Départ " + tag,
        Load = new CircuitLoad { Power = kw },
        Protection = new CircuitProtection { Kind = ProtectionKind.CircuitBreaker, Rating = 16, Curve = "C", BreakingCapacity = 6 },
        Cable = new CircuitCable { Reference = "U1000 R2V", CrossSection = 2.5, Length = 20, InstallationMethod = "B1" },
    };

    private static Dictionary<EntityId, Entity> Snap(ProjectDocument d) => d.Entities.ToDictionary(e => e.Id);

    /// <summary>Opération = une étape d'annulation ; annulation et rétablissement exacts.</summary>
    private static void Step(ProjectDocument d, Action op)
    {
        var before = Snap(d);
        int steps = d.UndoHistory.Count;
        op();
        d.UndoHistory.Count.Should().Be(steps + 1);
        var after = Snap(d);
        after.Should().NotEqual(before);
        d.Undo();
        Snap(d).Should().BeEquivalentTo(before);
        d.Redo();
        Snap(d).Should().BeEquivalentTo(after);
    }

    [Fact]
    public void Board_and_circuit_crud_is_one_undo_step_each_with_exact_undo()
    {
        var (d, s) = New();
        Board b = null!;
        Step(d, () => b = s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1" }));
        Circuit c = null!;
        Step(d, () => c = s.CreateCircuit(Template(b.Id, "C1", 2.3)));
        c.Order.Should().Be(1);
        s.CreateCircuit(Template(b.Id, "C2")).Order.Should().Be(2, "fin de tableau");
        Step(d, () => s.UpdateCircuit(c with { Designation = "Prises" }));
        Step(d, () => s.UpdateBoard(b with { Ks = 0.8 }));
        Step(d, () => s.RemoveCircuit(c.Id));
        s.Boards.Should().ContainSingle();
        s.CircuitsOf(b.Id).Select(x => x.Tag).Should().Equal("C2");
    }

    [Fact]
    public void Refusals_are_french_and_write_nothing()
    {
        var (d, s) = New();
        var b = s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1" });
        var c = s.CreateCircuit(Template(b.Id, "C1"));
        int steps = d.UndoHistory.Count;
        var before = Snap(d);
        FluentActions.Invoking(() => s.CreateBoard(new Board { Id = EntityId.New(), Tag = " " })).Should().Throw<ArgumentException>().WithMessage("*vide*");
        FluentActions.Invoking(() => s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1" })).Should().Throw<InvalidOperationException>().WithMessage("*existe déjà*");
        FluentActions.Invoking(() => s.CreateBoard(new Board { Id = EntityId.New(), Tag = "X", Ks = 0 })).Should().Throw<ArgumentException>().WithMessage("tableau invalide*");
        FluentActions.Invoking(() => s.CreateCircuit(Template(b.Id, "C1"))).Should().Throw<InvalidOperationException>().WithMessage("*existe déjà*");
        FluentActions.Invoking(() => s.CreateCircuit(Template(b.Id, "C9") with { PhaseCount = 7 })).Should().Throw<ArgumentException>().WithMessage("circuit invalide*");
        FluentActions.Invoking(() => s.CreateCircuit(Template(EntityId.New(), "C9"))).Should().Throw<InvalidOperationException>().WithMessage("tableau introuvable");
        FluentActions.Invoking(() => s.UpdateCircuit(c with { Load = new CircuitLoad { PowerFactor = double.NaN } })).Should().Throw<ArgumentException>();
        d.UndoHistory.Count.Should().Be(steps);
        Snap(d).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Phase_plan_applies_in_one_transaction_is_idempotent_and_previewed_without_writing()
    {
        var (d, s) = New();
        var b = s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1" });
        foreach (var i in Enumerable.Range(1, 9)) s.CreateCircuit(Template(b.Id, $"C{i}", i));
        var before = Snap(d);
        var plan = s.PlanPhases();
        plan.IsEmpty.Should().BeFalse();
        var preview = s.Preview(plan);
        Snap(d).Should().BeEquivalentTo(before, "l'aperçu n'écrit rien");
        preview.Changes.Should().HaveCount(plan.Changes.Count);
        preview.Boards.Single().After.Should().BeLessThan(15, "9 circuits répartis sur 3 phases");

        Step(d, () => s.ApplyPhases(plan).Should().Be(plan.Changes.Count));
        s.PlanPhases().IsEmpty.Should().BeTrue();
        int steps = d.UndoHistory.Count;
        s.ApplyPhases(s.PlanPhases()).Should().Be(0);
        d.UndoHistory.Count.Should().Be(steps, "plan vide : aucune étape d'annulation");
        s.Report().Issues.Should().NotContain(i => i.Kind == PowerIssueKind.PhaseUnassigned);
    }

    [Fact]
    public void Stale_phase_changes_for_deleted_circuits_are_ignored()
    {
        var (d, s) = New();
        var b = s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1" });
        var c1 = s.CreateCircuit(Template(b.Id, "C1", 3));
        s.CreateCircuit(Template(b.Id, "C2", 2));
        var plan = s.PlanPhases();
        s.RemoveCircuit(c1.Id);
        s.ApplyPhases(plan).Should().Be(plan.Changes.Count - 1);
    }

    private static (ProjectDocument Doc, PowerService Svc, Board Td, Folio User) WithTd(int circuits = 3)
    {
        var (d, s) = New();
        var td = s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1", Source = "TGBT" });
        foreach (var i in Enumerable.Range(1, circuits)) s.CreateCircuit(Template(td.Id, $"C{i}", i, ph: PhaseSet.L1));
        return (d, s, td, d.Folios.First());
    }

    [Fact]
    public void Single_line_generation_is_one_step_idempotent_and_never_touches_user_folios()
    {
        var (d, s, td, user) = WithTd();
        var note = new TextItem { Id = EntityId.New(), FolioId = user.Id, Text = "mon dessin" };
        using (var tx = d.Begin("note")) { tx.Add(note); tx.Commit(); }
        var userBefore = Snap(d);

        int steps = d.UndoHistory.Count;
        var r = s.GenerateSingleLine(td.Id);
        r.Success.Should().BeTrue();
        r.Changes.Should().BeGreaterThan(0);
        d.UndoHistory.Count.Should().Be(steps + 1);
        d.Folios.Count(f => f.Kind == FolioKind.SingleLine).Should().Be(1);
        d.Get(user.Id).Should().Be(user);
        d.Get(note.Id).Should().Be(note);

        var generated = Snap(d);
        var again = s.GenerateSingleLine(td.Id);
        again.Should().Be(new SingleLineOutcome(true, 0, "Unifilaire déjà à jour."));
        d.UndoHistory.Count.Should().Be(steps + 1, "idempotent : aucune nouvelle étape");
        Snap(d).Should().BeEquivalentTo(generated);

        d.Undo();
        Snap(d).Should().BeEquivalentTo(userBefore);
        d.Redo();
        Snap(d).Should().BeEquivalentTo(generated);
    }

    [Fact]
    public void Single_line_on_a_too_small_folio_is_a_message_not_an_exception()
    {
        var (d, s, td, _) = WithTd();
        int steps = d.UndoHistory.Count;
        var a4Landscape = new SingleLineOptions(Width: 297, Height: 210);
        var r = s.GenerateSingleLine(td.Id, a4Landscape);
        r.Success.Should().BeFalse();
        r.Message.Should().Contain("265");
        d.UndoHistory.Count.Should().Be(steps);
        d.Folios.Should().HaveCount(1);
        s.GenerateSingleLine(EntityId.New()).Success.Should().BeFalse();
    }

    [Fact]
    public void Single_line_keeps_user_content_placed_on_a_generated_folio_and_removes_stale_pages()
    {
        var (d, s, td, _) = WithTd(10);
        var o = new SingleLineOptions(Width: 200);                      // 3 départs par page : 4 pages
        s.GenerateSingleLine(td.Id, o).Success.Should().BeTrue();
        var pages = d.Folios.Where(f => f.Kind == FolioKind.SingleLine).OrderBy(f => f.Number).ToList();
        pages.Should().HaveCount(4);
        var note = new TextItem { Id = EntityId.New(), FolioId = pages[2].Id, Text = "à vérifier" };
        using (var tx = d.Begin("note")) { tx.Add(note); tx.Commit(); }
        foreach (var c in s.CircuitsOf(td.Id).Skip(2)) s.RemoveCircuit(c.Id);
        s.GenerateSingleLine(td.Id, o).Success.Should().BeTrue();
        var left = d.Folios.Where(f => f.Kind == FolioKind.SingleLine).Select(f => f.Id).ToList();
        left.Should().HaveCount(2).And.Contain(pages[2].Id, "contenu utilisateur conservé");
        d.EntitiesOf(pages[2].Id).Should().Equal(note);
        s.GenerateSingleLine(td.Id, o).Changes.Should().Be(0);
    }

    [Fact]
    public void Removing_a_board_removes_its_circuits_and_generated_pages_in_the_same_step_and_spares_other_boards_and_user_folios()
    {
        var (d, s, td, user) = WithTd();
        var td2 = s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD2" });
        s.CreateCircuit(Template(td2.Id, "A", 1));
        s.GenerateSingleLine(td.Id);
        s.GenerateSingleLine(td2.Id);
        d.Folios.Count(f => f.Kind == FolioKind.SingleLine).Should().Be(2);
        var before = Snap(d);
        int steps = d.UndoHistory.Count;

        s.RemoveBoard(td.Id);
        d.UndoHistory.Count.Should().Be(steps + 1);
        d.Contains(td.Id).Should().BeFalse();
        d.All<Circuit>().Should().OnlyContain(c => c.BoardId == td2.Id);
        d.Folios.Where(f => f.Kind == FolioKind.SingleLine).Should().ContainSingle().Which.Name.Should().StartWith("TD2");
        d.All<FolioEntity>().Where(e => GeneratedContent.IsGenerated(e)).Select(e => e.Layer).Distinct().Should().Equal(SingleLineGenerator.LayerOf(td2.Id));
        d.Get(user.Id).Should().Be(user);
        SingleLineGenerator.Plan(d.Entities, td.Id).IsEmpty.Should().BeTrue("aucune page orpheline");

        d.Undo();
        Snap(d).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Generated_content_is_recognised_and_a_pasted_copy_is_detached_from_the_generated_layer()
    {
        var (d, s, td, user) = WithTd();
        s.GenerateSingleLine(td.Id);
        var gen = d.All<TextItem>().First(t => GeneratedContent.IsGenerated(t));
        var page = d.Get<Folio>(gen.FolioId)!;
        GeneratedContent.IsGeneratedFolio(d, page.Id).Should().BeTrue();
        GeneratedContent.IsGeneratedFolio(d, user.Id).Should().BeFalse();
        GeneratedContent.IsExcluded(d, gen.Id, page.Id).Should().BeTrue();
        var copy = GeneratedContent.Detach(gen with { Id = EntityId.New() });
        copy.Layer.Should().Be("0");
        GeneratedContent.IsGenerated(copy).Should().BeFalse();
        GeneratedContent.Detach(copy).Should().Be(copy);
        using (var tx = d.Begin("coller")) { tx.Add(copy); tx.Commit(); }
        s.GenerateSingleLine(td.Id).Changes.Should().Be(0, "la copie hors calque gen.* survit à la régénération");
        d.Contains(copy.Id).Should().BeTrue();
        GeneratedContent.IsGeneratedFolio(d, page.Id).Should().BeFalse("un contenu utilisateur y est posé");
    }

    // ---------- calculs ----------

    private static (ProjectDocument Doc, PowerService Svc, CircuitCalcService Calc, Board Td, Circuit C) CalcScene(Func<Circuit, Circuit>? tweak = null)
    {
        var (d, s) = New();
        var td = s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1" });
        var c = s.CreateCircuit(tweak?.Invoke(Template(td.Id, "C1", 3)) ?? Template(td.Id, "C1", 3));
        return (d, s, new CircuitCalcService(d), td, c);
    }

    [Fact]
    public void Calculation_without_network_data_is_not_evaluable_with_a_reason_and_default_assumptions_are_traced()
    {
        var (d, _, calc, _, c) = CalcScene();
        var snapshot = Snap(d);
        var r = calc.Calculate().Single();
        Snap(d).Should().BeEquivalentTo(snapshot, "lecture seule");
        r.Disclaimer.Should().Be(CalcConstants.CalcDisclaimer);
        r.Lines.Single(l => l.Name == "Dimensionnement du câble").Verdict.Should().Be(Verdict.Compliant);
        r.Lines.Single(l => l.Name == "Chute de tension").Verdict.Should().Be(Verdict.Compliant);
        var sc = r.Lines.Single(l => l.Name == "Court-circuit et pouvoir de coupure");
        sc.Verdict.Should().Be(Verdict.NotEvaluable);
        sc.Reasons.Should().Contain(x => x.Contains("MVA", StringComparison.Ordinal));
        r.Summary.Verdict.Should().Be(CalcVerdict.Warning, "ni conforme ni non conforme affirmé : à vérifier");
        r.Summary.CrossSection.Should().Be(1.5, "section minimale pour In 16 A en B1 PVC (tableau B.52.2 simplifié), le câble installé fait 2,5 mm²");
        r.Summary.VoltageDrop.Should().BeGreaterThan(0);
        r.Summary.Assumptions.Should().Contain(a => a.Contains("(défaut)", StringComparison.Ordinal), "limite 3/5 % et cos φ tracés");
        r.Summary.Source.Should().Contain("indicatif");
        r.Circuit.Should().Be(c.Id);
    }

    [Fact]
    public void Calculation_with_network_data_runs_every_engine()
    {
        var (_, _, calc, _, _) = CalcScene(c => c with { Protection = c.Protection with { ResidualCurrent = 30 } });
        var r = calc.Calculate(new CalcSettings { NetworkShortCircuitPowerMva = 50, EarthResistance = 10 }).Single();
        r.Lines.Select(l => l.Name).Should().Contain(new[]
        {
            "Dimensionnement du câble", "Section calculée", "Chute de tension", "Court-circuit et pouvoir de coupure", "Choix du dispositif de protection",
            "Contrainte thermique", "Protection contre les contacts indirects",
        });
        r.Lines.Single(l => l.Name == "Court-circuit et pouvoir de coupure").Value.Should().Contain("Ik3max").And.Contain("Ikmin");
        r.Lines.Single(l => l.Name == "Protection contre les contacts indirects").Verdict.Should().Be(Verdict.Compliant, "TT : RA 10 Ω × 30 mA = 0,3 V ≤ 50 V");
        r.HasRefusedInput.Should().BeFalse();
    }

    [Fact]
    public void Engine_validation_exceptions_become_french_refused_lines_never_a_crash()
    {
        // Icc max (0,001 MVA ≈ 1,4 A) < Ib : BreakerSelection refuse l'entrée (ArgumentOutOfRangeException)
        var (_, _, calc, _, _) = CalcScene();
        var r = calc.Calculate(new CalcSettings { NetworkShortCircuitPowerMva = 0.001 }).Single();
        var line = r.Lines.Single(l => l.Name == "Choix du dispositif de protection");
        line.Refused.Should().BeTrue();
        line.Reasons.Single().Should().StartWith("Entrée refusée par le calcul");
        r.HasRefusedInput.Should().BeTrue();
        // réglage de réseau absurde : aucune exception non plus
        FluentActions.Invoking(() => calc.Calculate(new CalcSettings { NetworkShortCircuitPowerMva = -5, AmbientTemperature = 900, Circuits = -2 })).Should().NotThrow();
    }

    [Theory]
    [InlineData("E", "hors périmètre")]
    [InlineData("", "non renseignée")]
    public void Unsupported_installation_method_is_not_evaluable(string method, string reason)
    {
        var (_, _, calc, _, _) = CalcScene(c => c with { Cable = c.Cable with { InstallationMethod = method } });
        var line = calc.Calculate().Single().Lines.Single(l => l.Name == "Dimensionnement du câble");
        line.Verdict.Should().Be(Verdict.NotEvaluable);
        line.Reasons.Single().Should().Contain(reason);
    }

    [Fact]
    public void Undersized_cable_is_flagged_and_results_feed_the_table_and_the_single_line_without_duplicates()
    {
        var (d, s, calc, td, _) = CalcScene(c => c with { Load = new CircuitLoad { Power = 10 }, Cable = c.Cable with { Length = 60 } });
        var r = calc.Calculate().Single();
        r.Summary.Verdict.Should().Be(CalcVerdict.Fail);
        r.Summary.CrossSection.Should().BeGreaterThan(2.5);
        var results = calc.Results();
        results.Should().ContainSingle();
        s.Table(null, results).Rows.Single().Verdict.Should().Be(CalcVerdict.Fail);
        var o = s.GenerateSingleLine(td.Id, null, results);
        o.Success.Should().BeTrue();
        d.All<TextItem>().Select(t => t.Text).Should().Contain(t => t.StartsWith("2,5 mm² (calc.", StringComparison.Ordinal));
    }

    [Fact]
    public void Provisional_current_is_signalled_on_the_calculation_of_a_feeder()
    {
        var (d, s) = New();
        var tgbt = s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TGBT" });
        var feeder = s.CreateCircuit(Template(tgbt.Id, "Q1", 0, 3));
        var td = s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1", SupplyCircuit = feeder.Id });
        s.CreateCircuit(Template(td.Id, "C1", 5));                      // mono sans phase : courant provisoire
        var calc = new CircuitCalcService(d);
        var all = calc.Calculate();
        all.Single(c => c.Tag == "Q1").ProvisionalCurrent.Should().BeTrue();
        all.Single(c => c.Tag == "C1").ProvisionalCurrent.Should().BeTrue();
        all.Single(c => c.Tag == "Q1").Summary.Assumptions.Should().Contain(CalcText.ProvisionalNote);
    }
}
