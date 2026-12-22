using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Tests.Terminals;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.TestSupport.LayoutKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>Non-régression de la revue P8 (docs/reviews/review-p8-layout.md) : M3, m1, m5, m6, m7, m8.</summary>
public class LayoutReviewFixesTests
{
    private static string Cell(decimal q) => q.ToString("F3", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + " m";

    /// <summary>M3 : la cellule « Quantité » de la liste d'implantation égale la quantité de nomenclature pour 1 234,5 mm, 1 000,5 mm, 2,5 mm et « 2*REF ».</summary>
    [Theory]
    [InlineData(1234.5, Rail, 1.234)]
    [InlineData(1000.5, Rail, 1.000)]
    [InlineData(2.5, Rail, 0.002)]
    [InlineData(1000, "2*" + Rail, 2.000)]
    [InlineData(1234.5, "2*" + Rail, 2.468)]
    public void M3_table_quantity_and_bom_quantity_share_one_rule(double lengthMm, string article, double expected)
    {
        var enc = Cabinet();
        var rail = RailItem(100, enc, 0, 0, lengthMm, article);
        var es = new List<Entity> { enc, rail };
        var ctx = LayoutScenario.Ctx(es);
        var cell = LayoutTable.Build(ctx, LayoutChecker.Check(ctx)).Rows.Single().Quantity;
        var bom = BomBuilder.Build(es, SymbolCatalog(), ArticleCatalog()).Lines.Single(l => l.Key == CatalogText.Key(Rail)).Quantity;
        bom.Should().Be(StableDecimal.From(expected));
        cell.Should().Be(Cell(bom), "une seule règle de métrage (BomBuilder.MetreQuantity)");
    }

    [Fact]
    public void M3_metre_rule_rounds_to_the_millimetre_and_refuses_non_finite_lengths()
    {
        BomBuilder.MetreQuantity(1.2345).Should().Be(1.234m);
        BomBuilder.MetreQuantity(0).Should().Be(0m);
        BomBuilder.MetreQuantity(double.NaN).Should().Be(0m);
        BomBuilder.MetreQuantity(-1).Should().Be(0m);
        BomBuilder.MetreQuantity(BomBuilder.MaxCableLength * 2).Should().Be(0m);
    }

    /// <summary>m8 : un rail hors bornes ou de longueur non valide produit une erreur nommant l'élément d'implantation, pas « câble ».</summary>
    [Fact]
    public void M8_own_item_with_a_forged_length_gets_an_explicit_layout_error()
    {
        var enc = Cabinet();
        foreach (var bad in new[] { double.NaN, -5d, 0d, double.PositiveInfinity, 3e12 })
        {
            var rail = RailItem(100, enc, 0, 0, bad, Rail);
            var bom = BomBuilder.Build(new List<Entity> { enc, rail }, SymbolCatalog(), ArticleCatalog());
            var line = bom.Lines.Single(l => l.Key == CatalogText.Key(Rail));
            line.Error.Should().Contain("élément d'implantation", $"longueur {bad}").And.NotContain("câble");
        }
    }

    /// <summary>m1 : 2 000 accessoires 500 × 15 mm empilés dans une colonne (même X, aucun chevauchement) : balayage sur Y, pas O(n²).</summary>
    [Fact]
    public void M1_column_of_stacked_elements_is_swept_along_the_long_axis()
    {
        var e = Cabinet(1, "CAB1", 0, 0, 0) with { Height = 100_000, PlateHeight = 100_000 };
        var es = new List<Entity> { e };
        for (int i = 0; i < 2000; i++)
            es.Add(Item(10_000 + i, e, LayoutItemKind.Accessory, null, 10, i * 16, new Dimensions(500, 15, 10)));
        var ctx = LayoutScenario.Ctx(es);
        var report = LayoutChecker.Check(ctx);
        report.Issues.Should().BeEmpty();
        report.Should().Be(LayoutChecker.CheckExhaustive(ctx));
    }

    [Fact]
    public void M1_column_check_time_stays_under_the_documented_budget()
    {
        var e = Cabinet(1, "CAB1", 0, 0, 0) with { Height = 100_000, PlateHeight = 100_000 };
        var es = new List<Entity> { e };
        for (int i = 0; i < 2000; i++)
            es.Add(Item(10_000 + i, e, LayoutItemKind.Accessory, null, 10, i * 16, new Dimensions(500, 15, 10)));
        LayoutChecker.Check(LayoutScenario.Ctx(es));          // échauffement
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 3; i++) LayoutChecker.Check(LayoutScenario.Ctx(es));
        (sw.ElapsedMilliseconds / 3).Should().BeLessThan(200);
    }

    /// <summary>m5 : égalité balayage = exhaustif avec rails, montages, rotations et armoires multiples (LayoutScenario.Make), n = 200.</summary>
    [Property(MaxTest = 40)]
    public Property M5_sweep_equals_the_quadratic_reference_with_rails_mounts_and_rotations(DoNotSize<int> graine)
    {
        var es = LayoutScenario.Make(new Random(graine.Item), 200);
        var ctx = LayoutScenario.Ctx(es);
        return (LayoutChecker.Check(ctx) == LayoutChecker.CheckExhaustive(ctx)).Label($"graine {graine.Item}");
    }

    /// <summary>m6 : coordonnées de cote et origine de vue bornées comme la position d'un élément (10^6 mm).</summary>
    [Fact]
    public void M6_dimension_points_and_view_origin_are_bounded()
    {
        var forged = new LayoutDimension { Id = Id(5), EnclosureId = Id(1), Start = new Point2(1e308, 0), End = new Point2(-1e308, 0) };
        forged.Error().Should().Contain("hors bornes");
        (forged with { Start = new Point2(0, 2e6), End = new Point2(10, 0) }).Error().Should().NotBeNull();
        (forged with { Start = new Point2(-1e6, 0), End = new Point2(1e6, 0) }).Error().Should().BeNull();
        View(4, Cabinet(), Id(900)).Error().Should().BeNull();
        (View(4, Cabinet(), Id(900)) with { Origin = new Point2(2e6, 0) }).Error().Should().Contain("origine");
        (View(4, Cabinet(), Id(900)) with { Origin = new Point2(0, double.NaN) }).Error().Should().NotBeNull();
    }

    /// <summary>m7 : un article au mètre n'est pas un encombrement d'appareil (« 0.5*CABLE » ne donne plus 1 000 mm de largeur).</summary>
    [Fact]
    public void M7_metre_articles_are_ignored_in_device_width_and_alone_give_unknown()
    {
        var enc = Cabinet();
        var alone = Comp(1, "K1", "0.5*" + Rail);
        var mixed = Comp(2, "K2", Contactor + "; 0.5*" + Rail);
        var es = new List<Entity> { enc, alone, mixed, Dev(11, enc, alone, 0, 0, null), Dev(12, enc, mixed, 100, 0, null) };
        var ctx = LayoutScenario.Ctx(es);
        LayoutSizes.Resolve(ctx.Items.Single(i => i.Id == Id(11)), ctx).IsKnown.Should().BeFalse();
        var w = LayoutSizes.Resolve(ctx.Items.Single(i => i.Id == Id(12)), ctx);
        w.IsKnown.Should().BeTrue();
        w.Width.Should().Be(45);
    }
}
