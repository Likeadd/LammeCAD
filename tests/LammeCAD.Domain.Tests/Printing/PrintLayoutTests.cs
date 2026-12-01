using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Printing;
using Xunit;

namespace LammeCAD.Domain.Tests.Printing;

public class PrintLayoutTests
{
    private static Folio F(double w, double h, int n = 1) => new() { Id = EntityId.New(), Width = w, Height = h, Number = n };
    private static PrintJob Plan(Folio f, PrintSettings s) => PrintLayout.Plan(new[] { f }, s, "Projet");

    [Fact]
    public void G7_fit_on_a4_landscape_gives_scale_and_centered_offset()
    {
        var p = Plan(F(420, 297), new PrintSettings()).Pages.Single();
        p.PaperWidth.Should().Be(297);
        p.PaperHeight.Should().Be(210);
        Math.Round(p.Scale, 6).Should().Be(0.639731);
        Math.Round(p.Offset.X, 6).Should().Be(14.156566);
        p.Offset.Y.Should().BeApproximately(10, 1e-9);
        p.Footer.Should().Be("Projet — folio 1 — page 1/1");
    }

    [Fact]
    public void G7_fixed_scale_one_with_overlap_makes_four_tiles_with_expected_origins()
    {
        var s = new PrintSettings { Scale = ScaleMode.Fixed, Factor = 1, Overlap = 10 };
        var job = Plan(F(420, 297), s);
        job.Pages.Should().HaveCount(4);
        job.Pages.Select(p => (p.TileRow, p.TileColumn)).Should().Equal((0, 0), (0, 1), (1, 0), (1, 1));
        job.Pages.Select(p => 10 - p.Offset.X).Distinct().OrderBy(x => x).Should().Equal(0, 267);
        job.Pages.Select(p => 10 - p.Offset.Y).Distinct().OrderBy(y => y).Should().Equal(0, 180);
        job.Pages[3].Footer.Should().Be("Projet — folio 1 — partie 4/4 — page 4/4");
    }

    [Fact]
    public void G7_fit_reduce_only_never_enlarges_and_centers()
    {
        var p = PrintLayout.Plan(new[] { F(297, 210) }, new PrintSettings { Paper = PaperKind.A3, Scale = ScaleMode.FitReduceOnly, Margins = Margins.Uniform(0) }, "P").Pages.Single();
        p.Scale.Should().Be(1);
        p.Offset.X.Should().Be(61.5);
        p.Offset.Y.Should().Be(43.5);
        p.PaperWidth.Should().Be(420);
        p.PaperHeight.Should().Be(297);
    }

    [Fact]
    public void Folio_size_paper_equals_folio_without_tiles_margins_or_footer()
    {
        var p = Plan(F(400, 300), new PrintSettings { Paper = PaperKind.FolioSize, Scale = ScaleMode.Fixed, Factor = 3 }).Pages.Single();
        (p.PaperWidth, p.PaperHeight, p.Scale, p.Footer).Should().Be((400, 300, 1, ""));
    }

    [Theory]
    [InlineData(PaperOrientation.Auto, 300, 400, 210, 297)]
    [InlineData(PaperOrientation.Auto, 400, 300, 297, 210)]
    [InlineData(PaperOrientation.Portrait, 400, 300, 210, 297)]
    [InlineData(PaperOrientation.Landscape, 300, 400, 297, 210)]
    public void Orientation(PaperOrientation o, double fw, double fh, double pw, double ph)
    {
        var p = Plan(F(fw, fh), new PrintSettings { Orientation = o }).Pages.Single();
        (p.PaperWidth, p.PaperHeight).Should().Be((pw, ph));
    }

    [Fact]
    public void Footer_is_omitted_when_the_bottom_margin_is_below_6_mm_or_disabled()
    {
        Plan(F(420, 297), new PrintSettings { Margins = new Margins(10, 10, 5, 10) }).Pages[0].Footer.Should().BeEmpty();
        Plan(F(420, 297), new PrintSettings { Footer = false }).Pages[0].Footer.Should().BeEmpty();
    }

    [Fact]
    public void Pagination_covers_the_whole_job()
    {
        var job = PrintLayout.Plan(new[] { F(420, 297, 1), F(210, 297, 2) }, new PrintSettings(), "P");
        job.Pages.Select(p => (p.Index, p.Count)).Should().Equal((1, 2), (2, 2));
    }

    [Fact]
    public void More_than_2000_pages_is_refused()
    {
        var many = Enumerable.Range(1, 2001).Select(i => F(420, 297, i)).ToList();
        FluentActions.Invoking(() => PrintLayout.Plan(many, new PrintSettings(), "P")).Should().Throw<InvalidOperationException>().WithMessage("*2000*");
        PrintLayout.Plan(many.Take(2000).ToList(), new PrintSettings(), "P").Pages.Should().HaveCount(2000);
    }

    [Fact]
    public void Plan_of_1000_folios_is_fast()
    {
        var many = Enumerable.Range(1, 1000).Select(i => F(420, 297, i)).ToList();
        PrintLayout.Plan(many, new PrintSettings(), "P");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        PrintLayout.Plan(many, new PrintSettings(), "P");
        sw.ElapsedMilliseconds.Should().BeLessThan(200);
    }

    [Property(MaxTest = 300)]
    public Property Invariant8_tiles_cover_the_folio_stay_in_the_printable_area_and_round_trip(PositiveInt fw, PositiveInt fh, byte factor, byte overlap)
    {
        double w = 50 + (fw.Get % 800), h = 50 + (fh.Get % 600);
        var s = new PrintSettings { Scale = ScaleMode.Fixed, Factor = 0.2 + (factor / 255.0 * 1.5), Overlap = overlap % 40 };
        var f = F(w, h);
        var pages = Plan(f, s).Pages;
        // couverture : un échantillon de points du folio est sur au moins une page
        for (int a = 0; a <= 10; a++)
            for (int b = 0; b <= 10; b++)
            {
                var pt = new Point2(w * a / 10, h * b / 10);
                if (!pages.Any(p => p.FolioClip.X - 1e-6 <= pt.X && pt.X <= p.FolioClip.Right + 1e-6 && p.FolioClip.Y - 1e-6 <= pt.Y && pt.Y <= p.FolioClip.Bottom + 1e-6))
                    return false.ToProperty().Label($"point {pt} non couvert");
            }
        foreach (var p in pages)
        {
            var a = PrintLayout.ToPaper(p, new Point2(p.FolioClip.X, p.FolioClip.Y));
            var c = PrintLayout.ToPaper(p, new Point2(p.FolioClip.Right, p.FolioClip.Bottom));
            if (a.X < 10 - 1e-6 || a.Y < 10 - 1e-6 || c.X > p.PaperWidth - 10 + 1e-6 || c.Y > p.PaperHeight - 10 + 1e-6)
                return false.ToProperty().Label("contenu hors de la zone imprimable");
            var back = PrintLayout.ToFolio(p, PrintLayout.ToPaper(p, new Point2(12.5, 7.25)));
            if (Math.Abs(back.X - 12.5) > 1e-9 || Math.Abs(back.Y - 7.25) > 1e-9) return false.ToProperty().Label("aller-retour");
        }
        return true.ToProperty();
    }
}

public class PrintSettingsTests
{
    [Fact]
    public void Defaults_are_valid() => new PrintSettings().Error().Should().BeNull();

    [Theory]
    [InlineData(-1.0, 10.0, 10.0, 10.0)]
    [InlineData(10.0, 51.0, 10.0, 10.0)]
    [InlineData(10.0, 10.0, double.NaN, 10.0)]
    public void Margins_outside_0_50_are_refused(double t, double r, double b, double l) =>
        new PrintSettings { Margins = new Margins(t, r, b, l) }.Error().Should().Contain("marge");

    [Fact]
    public void Each_rule_has_a_refusal()
    {
        new PrintSettings { Paper = PaperKind.Custom, CustomWidth = 50, CustomHeight = 60, Margins = Margins.Uniform(20) }.Error().Should().Contain("zone imprimable");
        new PrintSettings { Paper = PaperKind.Custom, CustomWidth = 10, CustomHeight = 300 }.Error().Should().Contain("personnalisé");
        new PrintSettings { Paper = PaperKind.Custom, CustomWidth = 6000, CustomHeight = 300 }.Error().Should().Contain("personnalisé");
        new PrintSettings { Scale = ScaleMode.Fixed, Factor = 0.01 }.Error().Should().Contain("facteur");
        new PrintSettings { Scale = ScaleMode.Fixed, Factor = 4.1 }.Error().Should().Contain("facteur");
        new PrintSettings { Overlap = -1 }.Error().Should().Contain("recouvrement");
        new PrintSettings { Scale = ScaleMode.Fixed, Margins = Margins.Uniform(50), Overlap = 60 }.Error().Should().NotBeNull();
        new PrintSettings { Scale = ScaleMode.Fixed, Overlap = 200 }.Error().Should().Contain("recouvrement");
        new PrintSettings { Paper = (PaperKind)99 }.Error().Should().Contain("format");
        new PrintSettings { Orientation = (PaperOrientation)9 }.Error().Should().Contain("orientation");
        new PrintSettings { Scale = (ScaleMode)9 }.Error().Should().Contain("échelle");
        FluentActions.Invoking(() => PrintLayout.Plan(Array.Empty<Folio>(), new PrintSettings { Overlap = -1 }, "P")).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Write_then_read_round_trips_and_only_touches_print_keys()
    {
        var info = new ProjectInfo { Id = EntityId.New(), Settings = ValueMap.Empty.With("autre", "x") };
        var s = new PrintSettings { Paper = PaperKind.A3, Orientation = PaperOrientation.Landscape, Margins = new Margins(5, 6, 7.5, 8), Scale = ScaleMode.Fixed, Factor = 0.5, Overlap = 12, Monochrome = true, Footer = false };
        var written = s.Write(info);
        written.Settings["autre"].Should().Be("x");
        written.Settings.Keys.Where(k => k != "autre").Should().OnlyContain(k => k.StartsWith("print."));
        written.Settings["print.margins"].Should().Be("5;6;7.5;8");
        var (back, warnings) = PrintSettings.Read(written);
        back.Should().Be(s);
        warnings.Should().BeEmpty();
    }

    [Fact]
    public void Unreadable_values_fall_back_to_defaults_with_a_warning()
    {
        var info = new ProjectInfo { Id = EntityId.New(), Settings = ValueMap.Empty.With("print.paper", "A9").With("print.margins", "1;2").With("print.overlap", "abc").With("print.footer", "peut-être") };
        var (s, w) = PrintSettings.Read(info);
        s.Should().Be(new PrintSettings());
        w.Should().HaveCount(4);
        PrintSettings.Read(null).Warnings.Should().BeEmpty();
    }
}

public class FolioSelectionTests
{
    private static List<Folio> Folios(params int[] numbers) => numbers.Select(n => new Folio { Id = EntityId.New(), Number = n, Name = "F" + n }).ToList();

    [Fact]
    public void G7_selection_1_3_5_7_open()
    {
        var folios = Folios(1, 2, 3, 4, 5, 6, 7, 8, 8);
        var (sel, _, err) = FolioSelection.Parse("1-3;5;7-");
        err.Should().BeNull();
        var res = sel.Resolve(folios);
        res.Select(f => f.Number).Should().Equal(1, 2, 3, 5, 7, 8, 8);
        res.Where(f => f.Number == 8).Select(f => f.Id.Value).Should().BeInAscendingOrder();
    }

    [Theory]
    [InlineData("5-1")] [InlineData("")] [InlineData("a")] [InlineData("1-x")] [InlineData("99999999999")] [InlineData(";")] [InlineData("-3")]
    public void Refusals(string text) => FolioSelection.Parse(text).Error.Should().NotBeNull();

    [Fact]
    public void Text_longer_than_1000_is_refused() => FolioSelection.Parse(new string('1', 1001)).Error.Should().Contain("1000");

    [Fact]
    public void Absent_number_is_a_warning_then_empty_result_is_an_error()
    {
        var (sel, _, _) = FolioSelection.Parse("9");
        var (list, warnings, error) = sel.Check(Folios(1, 2));
        list.Should().BeEmpty();
        warnings.Should().ContainSingle();
        error.Should().NotBeNull();
    }

    [Fact]
    public void All_and_ids_and_separators()
    {
        var folios = Folios(3, 1, 2);
        FolioSelection.Parse(" TOUS ").Sel.Resolve(folios).Select(f => f.Number).Should().Equal(1, 2, 3);
        FolioSelection.Parse("1 , 3").Sel.Resolve(folios).Select(f => f.Number).Should().Equal(1, 3);
        FolioSelection.Of(new[] { folios[0].Id }).Resolve(folios).Should().ContainSingle().Which.Number.Should().Be(3);
    }
}
