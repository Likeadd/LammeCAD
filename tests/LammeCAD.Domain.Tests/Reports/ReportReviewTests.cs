using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests.Reports;

/// <summary>Non-régression de la revue P6 (docs/reviews/review-p6-reports-catalog.md) : nomenclature, rapports, folio de rapport, export.</summary>
public class ReportReviewTests
{
    private static ReportTable Run(List<Entity> es, ReportDefinition d, IArticleCatalog? cat = null) => ReportEngine.Run(es, Lib, cat ?? Cat(), Pots(es), null, d);

    // ---- M2 : contenu généré exclu partout ----

    /// <summary>Projet doré + folio 3 « unifilaire généré » : deux symboles sur <c>gen.sld.*</c> (repère vide, l'un portant CT-09).</summary>
    private static (List<Entity> Es, Folio Generated) GoldenWithGeneratedSingleLine()
    {
        var (es, _) = Golden();
        var f3 = F(3) with { Kind = FolioKind.SingleLine };
        es.Add(f3);
        es.Add(S(f3, Dev, 50, 50) with { Layer = "gen.sld.x" });
        es.Add(S(f3, Dev, 90, 50, attrs: ValueMap.Empty.With("article", "CT-09")) with { Layer = "gen.sld.x" });
        es.Add(W(f3, 50, 60, 90, 60) with { Layer = "gen.sld.x" });
        return (es, f3);
    }

    [Fact]
    public void M2_generated_single_line_content_is_excluded_from_every_source()
    {
        var (es, f3) = GoldenWithGeneratedSingleLine();
        var golden = es.Where(e => !(e is FolioEntity fe && fe.Layer.StartsWith("gen.", StringComparison.Ordinal))).ToList();
        Run(es, ReportTemplates.Untagged).Rows.Should().BeEmpty();
        Run(es, ReportTemplates.Components).Rows.Should().HaveCount(Run(golden, ReportTemplates.Components).Rows.Count);
        Run(es, ReportTemplates.Wires).Rows.Should().HaveCount(1);
        BomBuilder.Build(es, Lib, Cat()).Should().Be(BomBuilder.Build(golden, Lib, Cat()));
        var folios = Run(es, ReportTemplates.Folios with { Columns = ValueList.Of(new ReportColumn("number"), new ReportColumn("symbols")) });
        folios.Rows.Select(r => r.Cells[0].Text).Should().Equal("1", "2");
        folios.Rows.SelectMany(r => r.Entities).Should().NotContain(f3.Id);
        ObsoleteArticleDetector.Detect(es, Cat()).Should().Equal(ObsoleteArticleDetector.Detect(golden, Cat()));
        ArticleUpdatePlanner.Plan(es, Cat()).Changes.Should().Equal(ArticleUpdatePlanner.Plan(golden, Cat()).Changes);
        var x = DataExplorerModel.Build(es, Lib, Cat(), Pots(es));
        foreach (var gen in es.OfType<FolioEntity>().Where(GeneratedContent.IsGenerated)) x.Locate(gen.Id).Should().BeEmpty();
        new GoToResolver(es, Lib).Resolve("3").Should().ContainSingle().Which.FolioId.Should().Be(f3.Id, "le folio généré reste atteignable par son numéro");
    }

    [Fact]
    public void Minor13_inserted_folio_report_does_not_cite_itself_and_is_idempotent_in_one_pass()
    {
        var (es, _) = Golden();
        var owner = ReportFolioGenerator.OwnerOf("folios");
        var applied = ReportFolioGenerator.Plan(es, owner, Run(es, ReportTemplates.Folios)).ApplyTo(es).ToList();
        Run(applied, ReportTemplates.Folios).Rows.Should().HaveCount(2);
        ReportFolioGenerator.Plan(applied, owner, Run(applied, ReportTemplates.Folios)).IsEmpty.Should().BeTrue();
    }

    // ---- M8 : total affiché = somme des lignes affichées ----

    [Fact]
    public void M8_displayed_line_prices_sum_to_the_displayed_total()
    {
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "P1", Price = 0.333m }, new Article { Reference = "P2", Price = 0.333m }, new Article { Reference = "P3", Price = 0.333m },
            new Article { Reference = "CM", Price = 2.105m, Unit = ArticleUnit.Meter },
        });
        var es = new List<Entity>
        {
            new Component { Id = EntityId.New(), ArticleRef = "P1" }, new Component { Id = EntityId.New(), ArticleRef = "P2" },
            new Component { Id = EntityId.New(), ArticleRef = "P3" }, new Cable { Id = EntityId.New(), Tag = "W1", Reference = "CM", Length = 12.5 },
        };
        var bom = BomBuilder.Build(es, Lib, cat);
        bom.Lines.Select(l => l.TotalPrice).Should().Equal(26.31m, 0.33m, 0.33m, 0.33m);
        bom.Total.Should().Be(27.30m);
        var t = Run(es, ReportTemplates.Bom, cat);
        var shown = t.Rows.Sum(r => decimal.Parse(r.Cells[7].Text, System.Globalization.CultureInfo.InvariantCulture));
        t.Totals[7]!.Value.Text.Should().Be(shown.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).And.Be("27.30");
        ReportValue.Of(1.23456m, FieldKind.Quantity).Should().Be(new ReportValue("1.235", 1.235m), "le nombre est la valeur affichée");
    }

    // ---- M9 : aucun débordement ----

    [Theory]
    [InlineData(1e12)]
    [InlineData(1e8)]
    [InlineData(double.PositiveInfinity)]
    public void M9_huge_cable_quantities_flag_the_line_instead_of_overflowing(double length)
    {
        var cat = new InMemoryArticleCatalog(new[] { new Article { Reference = "CAB", Price = ArticleValidator.MaxPrice, Unit = ArticleUnit.Meter } });
        var cable = new Cable { Id = EntityId.New(), Tag = "W1", Reference = string.Concat(Enumerable.Repeat("1000000*CAB;", 100)), Length = length };
        var es = new List<Entity> { cable, cable with { Id = EntityId.New(), Tag = "W2" } };
        var bom = BomBuilder.Build(es, Lib, cat);
        var line = bom.Lines.Should().ContainSingle().Subject;
        line.Error.Should().NotBeEmpty();
        line.TotalPrice.Should().BeNull();
        line.Quantity.Should().BeLessThanOrEqualTo(BomBuilder.MaxLineQuantity);
        var t = Run(es, ReportTemplates.Bom, cat);
        t.Rows.Single().Flags.Should().HaveFlag(ReportRowFlags.Error);
        Run(es, ReportTemplates.Cables, cat).Totals.Should().NotBeEmpty();
    }

    // ---- M6 : texte hostile ----

    [Fact]
    public void M6_lone_surrogates_in_project_texts_do_not_break_reports_or_navigation()
    {
        var (es, by) = Golden();
        es = es.Select(e => e.Id == by["K1"].Id ? ((Component)e) with { ArticleRef = "\uD800", Tag = "K\uD800" } : e).ToList();
        FluentActions.Invoking(() => BomBuilder.Build(es, Lib, Cat())).Should().NotThrow();
        ObsoleteArticleDetector.Detect(es, Cat()).Should().Contain(i => i.Kind == ArticleIssueKind.InvalidArticleRef && i.Subject == by["K1"].Id);
        foreach (var d in ReportTemplates.All) FluentActions.Invoking(() => Run(es, d)).Should().NotThrow(d.Key);
        var g = new GoToResolver(es, Lib);
        g.Resolve("\uD800").Should().BeEmpty();
        g.Resolve("K\uD800").Should().ContainSingle();
        BulkEdit.Plan(es, new[] { by["K1"].Id }, BulkEdit.Article, "\uD800").Rejected.Single().Reason.Should().Be(BulkEditRejection.InvalidValue);
    }

    [Fact]
    public void M1_member_entries_summing_beyond_the_input_bound_do_not_break_the_components_report()
    {
        var f = F(1);
        var es = new List<Entity> { f, S(f, Coil, 10, 10, "K5", attrs: ValueMap.Empty.With("article", "1000000*CT-09; 1000000*ct-09")) };
        Run(es, ReportTemplates.Components).Rows.Single().Flags.Should().HaveFlag(ReportRowFlags.Error, "somme hors bornes de saisie : signalée");
        BomBuilder.Build(es, Lib, Cat()).Lines.Single(l => l.Key == "CT-09").Quantity.Should().Be(2_000_000);
    }

    // ---- Mineurs 7, 8, 17, 18, 19 ----

    [Fact]
    public void Minor8_terminal_without_reference_falls_back_on_its_symbol_and_orphan_terminals_are_counted()
    {
        var f = F(1);
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X2" };
        var ts = S(f, Term, 10, 10, attrs: ValueMap.Empty.With("article", "TB-2.5"));
        var t = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(ts.Id) }) };
        var orphan = new Terminal { Id = EntityId.New(), StripId = EntityId.New(), Number = "7", ArticleRef = "TB-2.5" };
        var line = BomBuilder.Build(new List<Entity> { f, strip, ts, t, orphan }, Lib, Cat()).Lines.Should().ContainSingle().Subject;
        line.Quantity.Should().Be(2);
        line.Tags.Should().Equal("?:7", "X2:1");
    }

    [Fact]
    public void Minor17_attribute_columns_sort_numerically_and_blank_attribute_names_are_invalid()
    {
        var f = F(1);
        var es = new List<Entity> { f };
        foreach (var (rating, i) in new[] { "10", "1.5", "abc", "1.25" }.Select((v, i) => (v, i)))
        {
            var c = new Component { Id = EntityId.New(), Tag = "K" + i, Attributes = ValueMap.Empty.With("rating", rating) };
            es.AddRange(new Entity[] { c, S(f, Coil, 20 + (40 * i), 50, component: c.Id) });
        }
        var def = new ReportDefinition { Key = "t", Source = ReportSource.Components, Columns = ValueList.Of(new ReportColumn("attr.rating")), Sort = ValueList.Of(new ReportSort("attr.rating")) };
        Run(es, def).Rows.Select(r => r.Cells[0].Text).Should().Equal("1.25", "1.5", "10", "abc");
        ReportFields.IsValid(ReportSource.Components, "attr. ").Should().BeFalse();
    }

    [Theory]
    [InlineData("DC+1", "", "")]
    [InlineData("=A1+L2-K1", "A1", "L2")]
    [InlineData("-K1+X2", "", "X2")]
    [InlineData("K1", "", "")]
    public void Minor18_tag_segments_are_read_only_from_a_prefixed_tag(string tag, string section, string location)
    {
        var f = F(1);
        var c = new Component { Id = EntityId.New(), Tag = tag };
        var def = new ReportDefinition { Key = "t", Source = ReportSource.Components, Columns = ValueList.Of(new ReportColumn("section"), new ReportColumn("location")) };
        var row = Run(new List<Entity> { f, c, S(f, Coil, 20, 50, component: c.Id) }, def).Rows.Single();
        (row.Cells[0].Text, row.Cells[1].Text).Should().Be((section, location));
    }

    [Fact]
    public void Minor19_boms_of_different_currencies_are_not_compared()
    {
        var (es, _) = Golden();
        var eur = BomBuilder.Build(es, Lib, new InMemoryArticleCatalog(Cat().All, currency: "EUR"));
        var usd = BomBuilder.Build(es, Lib, new InMemoryArticleCatalog(Cat().All, currency: "USD"));
        eur.Currency.Should().Be("EUR");
        FluentActions.Invoking(() => BomComparer.Compare(eur, usd)).Should().Throw<ArgumentException>();
        BomComparer.Compare(eur, eur).IsEmpty.Should().BeTrue();
    }

    // ---- Mineurs 11, 12 : folio de rapport ----

    [Fact]
    public void Minor11_user_title_starting_with_rapport_is_kept()
    {
        var (es, _) = Golden();
        var owner = ReportFolioGenerator.OwnerOf("bom");
        var t = Run(es, ReportTemplates.Bom);
        var applied = ReportFolioGenerator.Plan(es, owner, t).ApplyTo(es).ToList();
        var folio = applied.OfType<Folio>().Single(f => f.Kind == FolioKind.Bom);
        folio.Title.Should().Be("Rapport Nomenclature — page 1/1");
        var renamed = applied.Select(e => e.Id == folio.Id ? folio with { Title = "Rapport validé par le client" } : e).ToList();
        ReportFolioGenerator.Plan(renamed, owner, t).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Minor12_numbers_are_never_truncated_and_total_label_goes_to_the_first_free_column()
    {
        var cols = Enumerable.Range(0, 31).Select(i => new ReportColumnInfo("n" + i, "N" + i, FieldKind.Decimal, i == 0 ? ReportAggregate.Sum : ReportAggregate.None)).ToValueList();
        var big = new ReportValue("7123456.789", 7123456.789m);
        var table = new ReportTable("wide", "Large", ReportSource.Cables, cols,
            ValueList.Of(new ReportRow(Enumerable.Repeat(big, 31).ToValueList(), ValueList.Of(EntityId.New()), ReportRowFlags.None, null)),
            ValueList<ReportGroup>.Empty, Enumerable.Range(0, 31).Select(i => i == 0 ? (ReportValue?)big : null).ToValueList());
        var texts = ReportFolioGenerator.Plan(Array.Empty<Entity>(), ReportFolioGenerator.OwnerOf("wide"), table).Added.OfType<TextItem>().Select(x => x.Text).ToList();
        texts.Count(x => x == big.Text).Should().Be(32, "31 cellules + le total, jamais tronqués");
        texts.Should().Contain("Total");
    }

    [Fact]
    public void Minor12_group_header_never_ends_a_page_and_subtotals_have_their_own_line()
    {
        var (es, _) = Golden();
        var t = Run(es, ReportTemplates.Bom with { GroupBy = "manufacturer" });
        var options = new GeneratedFolioOptions(Height: 100); // 6 lignes par page
        var plan = ReportFolioGenerator.Plan(es, ReportFolioGenerator.OwnerOf("bom"), t, options);
        var texts = plan.Added.OfType<TextItem>().ToList();
        double lastRowY = FolioFrame.InnerMargin + 30 + ((options.RowsPerPage - 1) * options.RowHeight) + (options.RowHeight / 2);
        texts.Where(x => x.Height == 3).Should().NotBeEmpty().And.OnlyContain(x => x.Position.Y < lastRowY - 1e-9);
        texts.Count(x => x.Text == "Sous-total").Should().Be(t.Groups.Count);
    }

    // ---- Export : neutralisation des cellules ----

    [Theory]
    [InlineData("=cmd|' /C calc'!A0", true)]
    [InlineData("@SUM(1+1)", true)]
    [InlineData("+33 1", true)]
    [InlineData("-K1", true)]
    [InlineData("  =1+1", true)]
    [InlineData("\t1", true)]
    [InlineData("\r1", true)]
    [InlineData("＝1+1", true)]
    [InlineData("K1", false)]
    [InlineData("", false)]
    [InlineData("a=b", false)]
    public void Spreadsheet_cells_starting_with_a_formula_character_are_neutralized(string text, bool dangerous)
    {
        SpreadsheetText.IsDangerous(text).Should().Be(dangerous);
        SpreadsheetText.Neutralize(text).Should().Be(dangerous ? "'" + text : text);
        SpreadsheetText.Neutralize(ReportValue.Of(text)).Should().Be(SpreadsheetText.Neutralize(text));
    }

    [Fact]
    public void Spreadsheet_numbers_are_left_unchanged()
    {
        SpreadsheetText.Neutralize(ReportValue.Of(-5m, FieldKind.Decimal)).Should().Be("-5");
        SpreadsheetText.Neutralize((string?)null).Should().BeEmpty();
    }
}
