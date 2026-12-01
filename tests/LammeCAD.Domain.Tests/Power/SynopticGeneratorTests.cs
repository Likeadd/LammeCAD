using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.SingleLine;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Power.PowerKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Power;

/// <summary>Synoptique multi-tableaux (spec 16 § 6) : primitives sur gen.syn, arbre par SupplyCircuit, pagination par sous-arbres.</summary>
public class SynopticGeneratorTests
{
    private const string Banner = "Calculs d'aide à la conception, à valider par une personne compétente";

    private static Circuit Feeder(Board b, string tag, ProtectionKind kind, string curve, double rating, double section, double length, int order = 0) =>
        C(b, tag, 0, n: 3) with
        {
            Order = order,
            Protection = new CircuitProtection { Kind = kind, Curve = curve, Rating = rating, BreakingCapacity = 10 },
            Cable = new CircuitCable { Reference = "U1000 R2V", CrossSection = section, Length = length, InstallationMethod = "E" },
        };

    /// <summary>TGBT → TD1, TD2 ; TD1 → TD11. Départs Q1 (TGBT→TD1), Q2 (TGBT→TD2), Q11 (TD1→TD11).</summary>
    internal static (List<Entity> Es, Dictionary<string, Board> B, Dictionary<string, Circuit> Q) Golden()
    {
        var tgbt = B("TGBT", rated: 630) with { Description = "Tableau général", Location = "LT0", Earthing = EarthingSystem.TNS };
        var q1 = Feeder(tgbt, "Q1", ProtectionKind.CircuitBreaker, "C", 250, 95, 30, 1);
        var q2 = Feeder(tgbt, "Q2", ProtectionKind.Fuse, "gG", 100, 35, 15, 2);
        var td1 = B("TD1", supply: q1.Id) with { Location = "+LT1" };
        var td2 = B("TD2", supply: q2.Id);
        var q11 = Feeder(td1, "Q11", ProtectionKind.CircuitBreaker, "C", 63, 16, 10);
        var td11 = B("TD11", supply: q11.Id);
        var enc = new Enclosure { Id = EntityId.New(), Location = "LA0", Width = 800, Height = 2000, Depth = 400, PlateWidth = 700, PlateHeight = 1900, BoardId = tgbt.Id };
        var leaf = C(td11, "L1", 5, n: 3, kind: LoadKind.Heating);
        var leaf2 = C(td2, "L2", 3, n: 3, kind: LoadKind.Heating);
        var es = new List<Entity> { td11, q11, td2, enc, q2, td1, leaf, q1, tgbt, leaf2 };
        return (es, new[] { tgbt, td1, td2, td11 }.ToDictionary(b => b.Tag), new[] { q1, q2, q11 }.ToDictionary(c => c.Tag));
    }

    private static List<string> TextsOf(GeneratedFolioPlan plan, EntityId? folio = null) =>
        plan.Added.OfType<TextItem>().Where(t => folio == null || t.FolioId == folio).Select(t => t.Text).ToList();

    private static IEnumerable<GraphicShape> Rects(GeneratedFolioPlan plan, EntityId? folio = null) =>
        plan.Added.OfType<GraphicShape>().Where(s => s.Kind == ShapeKind.Rect && (folio == null || s.FolioId == folio));

    [Fact]
    public void S1_golden_one_page_four_frames_three_labelled_links()
    {
        var (es, _, _) = Golden();
        var plan = SynopticGenerator.Plan(es);
        plan.Updated.Should().BeEmpty();
        plan.Removed.Should().BeEmpty();
        var folio = plan.Added.OfType<Folio>().Should().ContainSingle().Subject;
        folio.Should().BeEquivalentTo(new { Kind = FolioKind.Synoptic, Title = "Synoptique — page 1", Width = 420.0, Height = 297.0 });
        plan.Added[0].Should().Be(folio, "folios d'abord");
        var content = plan.Added.OfType<FolioEntity>().ToList();
        content.Should().OnlyContain(e => e.FolioId == folio.Id && e.Layer == SynopticGenerator.Layer && (e is GraphicShape || e is TextItem), "primitives seules sur gen.syn");
        content.Should().OnlyContain(e => GeneratedContent.IsGenerated(e));

        // table de coordonnées (coin haut-gauche) : feuilles TD11 (colonne 0) et TD2 (colonne 1), parents centrés
        var rects = Rects(plan).Select(r => (r.Points[0].X, r.Points[0].Y)).OrderBy(p => p.Y).ThenBy(p => p.X).ToList();
        rects.Should().Equal(new[] { (52.5, 45.0), (15.0, 110.0), (90.0, 110.0), (15.0, 175.0) });
        rects.Select(p => p).Should().HaveCount(4);
        content.OfType<GraphicShape>().Count(s => s.Kind == ShapeKind.Polyline).Should().Be(3);

        var texts = TextsOf(plan);
        texts.Should().Contain(new[]
        {
            "Q1 — Disj. C 250 A", "U1000 R2V 95 mm² 30 m", "Q2 — Fus. gG 100 A", "U1000 R2V 35 mm² 15 m", "Q11 — Disj. C 63 A", "U1000 R2V 16 mm² 10 m",
            "TGBT — Tableau général", "+LT0 — armoire +LA0", "400 V — Tri — TN-S", "TD1", "+LT1", "TD11", "TD2", "Synoptique — page 1", Banner,
        });
        texts.Should().Contain(t => t.StartsWith("In 630 A — Ib ", StringComparison.Ordinal));
        // libellés de liaison au pied de chaque enfant
        var q11 = plan.Added.OfType<TextItem>().Single(t => t.Text == "Q11 — Disj. C 63 A");
        (q11.Position.X, q11.Position.Y).Should().Be((15 + 30 + 2, 175 - 9));
    }

    [Fact]
    public void S2_regeneration_is_idempotent_and_a_feeder_edit_only_changes_its_label()
    {
        var (es, _, q) = Golden();
        var applied = SynopticGenerator.Plan(es).ApplyTo(es).ToList();
        SynopticGenerator.Plan(applied).IsEmpty.Should().BeTrue();

        var edited = applied.Select(e => e.Id == q["Q2"].Id ? q["Q2"] with { Protection = q["Q2"].Protection with { Rating = 125 } } : e).ToList();
        var regen = SynopticGenerator.Plan(edited);
        regen.Added.Should().BeEmpty();
        regen.Removed.Should().BeEmpty();
        regen.Updated.Should().ContainSingle().Which.Should().BeOfType<TextItem>().Which.Text.Should().Be("Q2 — Fus. gG 125 A");
    }

    [Fact]
    public void S3_loop_and_dangling_supply_make_roots_with_a_mention_and_no_exception()
    {
        var tgbt = B("TGBT");
        var td1 = B("TD1");
        var td2 = B("TD2");
        var q1 = Feeder(td1, "Q1", ProtectionKind.CircuitBreaker, "C", 16, 2.5, 10);
        var q2 = Feeder(td2, "Q2", ProtectionKind.CircuitBreaker, "C", 16, 2.5, 10);
        td1 = td1 with { SupplyCircuit = q2.Id };
        td2 = td2 with { SupplyCircuit = q1.Id };
        var td3 = B("TD3", supply: EntityId.New());
        var es = new List<Entity> { tgbt, td1, td2, q1, q2, td3 };
        var plan = SynopticGenerator.Plan(es);
        var folio = plan.Added.OfType<Folio>().Should().ContainSingle().Subject;
        Rects(plan).Should().HaveCount(4, "quatre racines");
        plan.Added.OfType<GraphicShape>().Should().NotContain(s => s.Kind == ShapeKind.Polyline);
        var texts = TextsOf(plan, folio.Id);
        texts.Count(t => t.Contains("boucle d'alimentation", StringComparison.Ordinal)).Should().Be(2);
        texts.Count(t => t.Contains("alimentation introuvable", StringComparison.Ordinal)).Should().Be(1);
    }

    [Property(MaxTest = 80)]
    public Property S4_plan_is_invariant_by_permutation_and_idempotent(DoNotSize<int> seed)
    {
        var r = new Random(seed.Item);
        var boards = Enumerable.Range(0, r.Next(1, 13)).Select(i => B($"T{r.Next(1, 30)}", ks: 1) with { Location = r.Next(2) == 0 ? "" : "L" + i }).ToList();
        var circuits = boards.SelectMany(b => Enumerable.Range(0, r.Next(1, 4)).Select(k => Feeder(b, $"Q{k}", ProtectionKind.CircuitBreaker, "C", 16 + k, 2.5, 5 + k, r.Next(3)))).ToList();
        boards = boards.Select(b => r.Next(4) == 0 ? b : b with { SupplyCircuit = r.Next(10) == 0 ? EntityId.New() : circuits[r.Next(circuits.Count)].Id }).ToList();
        var es = boards.Cast<Entity>().Concat(circuits).ToList();
        var o = new SynopticOptions(297 + (r.Next(3) * 60), 210 + (r.Next(2) * 87));
        var plan = SynopticGenerator.Plan(es, o);
        var errs = new List<string>();
        if (plan != SynopticGenerator.Plan(es.OrderBy(_ => r.Next()).ToList(), o)) errs.Add("dépend de l'ordre");
        if (!SynopticGenerator.Plan(plan.ApplyTo(es).ToList(), o).IsEmpty) errs.Add("non idempotent");
        var folios = plan.Added.OfType<Folio>().ToList();
        foreach (var f in folios)
            if (!TextsOf(plan, f.Id).Contains(Banner)) errs.Add("bandeau absent");
        return (errs.Count == 0).Label($"graine {seed.Item} : {string.Join(", ", errs)}");
    }

    private static (List<Entity> Es, Board Root) Comb(int children)
    {
        var tgbt = B("TGBT");
        var es = new List<Entity> { tgbt };
        for (int i = 1; i <= children; i++)
        {
            var q = Feeder(tgbt, $"Q{i}", ProtectionKind.CircuitBreaker, "C", 32, 6, 20, i);
            es.Add(q);
            es.Add(B($"TD{i}", supply: q.Id));
        }
        return (es, tgbt);
    }

    [Fact]
    public void S5_comb_under_the_root_spills_on_a_second_page_with_a_recall_frame_and_a_page_reference()
    {
        var (es, _) = Comb(8);                                         // A3 : 5 feuilles par page
        var plan = SynopticGenerator.Plan(es);
        var folios = plan.Added.OfType<Folio>().OrderBy(f => f.Number).ToList();
        folios.Select(f => f.Title).Should().Equal("Synoptique — page 1", "Synoptique — page 2");
        var p1 = TextsOf(plan, folios[0].Id);
        var p2 = TextsOf(plan, folios[1].Id);
        p1.Should().Contain("→ page 2").And.NotContain("suite de TGBT");
        p2.Should().Contain("suite de TGBT").And.NotContain("→ page 2");
        Rects(plan, folios[0].Id).Should().HaveCount(6);                // TGBT + TD1…TD5
        var recall = Rects(plan, folios[1].Id).ToList();
        recall.Should().HaveCount(4);                                   // rappel + TD6…TD8
        recall.Count(r => r.Stroke.Dash == DashStyle.Dash).Should().Be(1, "cadre de rappel en tirets");
        p2.Should().Contain(new[] { "TD6", "TD7", "TD8" });
        p1.Should().NotContain("TD6");
        folios.Should().OnlyContain(f => TextsOf(plan, f.Id).Contains(Banner));
    }

    [Fact]
    public void Eighteen_children_chain_the_recall_frames_over_four_pages()
    {
        var (es, _) = Comb(18);
        var plan = SynopticGenerator.Plan(es);
        plan.Added.OfType<Folio>().Should().HaveCount(4);
        TextsOf(plan).Count(t => t == "suite de TGBT").Should().Be(3);
        TextsOf(plan).Should().Contain(new[] { "→ page 2", "→ page 3", "→ page 4" });
    }

    [Fact]
    public void A_too_deep_chain_is_cut_with_a_recall_of_the_cut_board()
    {
        var boards = Enumerable.Range(0, 5).Select(i => B($"R{i}")).ToList();
        var es = new List<Entity>();
        for (int i = 0; i < 5; i++)
        {
            if (i > 0) boards[i] = boards[i] with { SupplyCircuit = ((Circuit)es[^1]).Id };
            es.Add(boards[i]);
            es.Add(Feeder(boards[i], "Q", ProtectionKind.CircuitBreaker, "C", 16, 2.5, 5));
        }
        // es = R0,Q0,R1,Q1… : R_i alimenté par le départ du tableau précédent
        var plan = SynopticGenerator.Plan(es);
        var folios = plan.Added.OfType<Folio>().OrderBy(f => f.Number).ToList();
        folios.Should().HaveCount(2);
        TextsOf(plan, folios[0].Id).Should().Contain("→ page 2");
        TextsOf(plan, folios[1].Id).Should().Contain(new[] { "suite de R2", "R3", "R4" });
    }

    [Fact]
    public void S6_user_content_on_a_generated_page_survives_regeneration_and_board_removal()
    {
        var (es, b, _) = Golden();
        var applied = SynopticGenerator.Plan(es).ApplyTo(es).ToList();
        var folio = applied.OfType<Folio>().Single(f => f.Kind == FolioKind.Synoptic);
        var note = new TextItem { Id = EntityId.New(), FolioId = folio.Id, Layer = "Notes", Text = "ma note", Position = new Point2(300, 250) };
        applied.Add(note);

        var regen = SynopticGenerator.Plan(applied);
        regen.IsEmpty.Should().BeTrue();

        var noBoards = applied.Where(e => e is not (Board or Circuit)).ToList();
        var removal = SynopticGenerator.Plan(noBoards);
        removal.Removed.Should().NotContain(note.Id).And.NotContain(folio.Id, "folio portant du contenu utilisateur conservé");
        removal.Removed.Should().Contain(applied.OfType<GraphicShape>().Select(s => s.Id));
        b.Should().NotBeEmpty();
    }

    [Fact]
    public void Without_board_no_page_and_existing_pages_are_removed()
    {
        var (es, _, _) = Golden();
        SynopticGenerator.Plan(Array.Empty<Entity>()).IsEmpty.Should().BeTrue();
        var applied = SynopticGenerator.Plan(es).ApplyTo(es).ToList();
        var removal = SynopticGenerator.Plan(applied.Where(e => e is not (Board or Circuit or Enclosure)).ToList());
        removal.Added.Should().BeEmpty();
        removal.Removed.Should().Contain(applied.OfType<Folio>().Select(f => f.Id));
    }

    [Fact]
    public void Folio_user_data_is_not_touched_and_format_below_a4_landscape_is_refused()
    {
        var (es, _, _) = Golden();
        es.Add(new Folio { Id = EntityId.New(), Number = 1, Name = "F1", Title = "Mon folio" });
        var plan = SynopticGenerator.Plan(es);
        plan.Added.OfType<Folio>().Single().Number.Should().Be(2);
        plan.Updated.Should().BeEmpty();
        FluentActions.Invoking(() => SynopticGenerator.Plan(es, new SynopticOptions(290, 210))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => SynopticGenerator.Plan(es, new SynopticOptions(297, 200))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => SynopticGenerator.Plan(es, new SynopticOptions(double.NaN, 210))).Should().Throw<ArgumentException>();
        SynopticGenerator.Plan(es, new SynopticOptions(297, 210)).Added.OfType<Folio>().Should().NotBeEmpty();
    }

    private static List<Entity> Chain(int n)
    {
        var es = new List<Entity>();
        Circuit? prev = null;
        for (int i = 0; i < n; i++)
        {
            var b = B($"R{i}");
            if (prev != null) b = b with { SupplyCircuit = prev.Id };
            prev = Feeder(b, "Q", ProtectionKind.CircuitBreaker, "C", 16, 2.5, 5);
            es.Add(b);
            es.Add(prev);
        }
        return es;
    }

    [Fact]
    public void Revue_M2_a_chain_of_2000_boards_is_refused_cleanly_without_overflowing_the_stack()
    {
        var act = () => SynopticGenerator.Plan(Chain(2000));
        act.Should().Throw<SynopticLimitException>().Which.Message.Should().Contain(SynopticGenerator.MaxPages.ToString());
        var ok = SynopticGenerator.Plan(Chain(60));
        ok.Added.OfType<Folio>().Should().HaveCountGreaterThan(20, "pages chaînées");
    }

    [Fact]
    public void Revue_m4_page_count_is_capped_and_refusal_leaves_nothing()
    {
        var (es, _) = Comb(4);
        SynopticGenerator.Plan(es).Added.OfType<Folio>().Should().HaveCount(1);
        var act = () => SynopticGenerator.Plan(Chain(1200));
        act.Should().Throw<SynopticLimitException>();
    }
}
