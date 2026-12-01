using FluentAssertions;
using FsCheck;
using Random = System.Random;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>T6 : liste d'implantation (une ligne par élément, cellules au format français).</summary>
public class LayoutTableTests
{
    private static LayoutTable Table(IEnumerable<Entity> es, EntityId? enc = null)
    {
        var ctx = LayoutScenario.Ctx(es);
        return LayoutTable.Build(ctx, LayoutChecker.Check(ctx), enc);
    }

    [Fact]
    public void Columns_are_the_twelve_documented_headers_and_cells_match()
    {
        LayoutTable.Columns.Should().Equal("Armoire", "Face", "Type", "Repère", "Article", "Désignation", "L × H × P (mm)", "X (mm)", "Y (mm)", "Rail", "Quantité", "Anomalies");
        var (es, _, _, _) = G2();
        Table(es).Rows.Should().OnlyContain(r => r.Cells().Count == 12);
    }

    [Fact]
    public void G2_rows_are_ordered_by_enclosure_face_y_x_id_with_issues_and_rail_names()
    {
        var (es, _, rail, _) = G2();
        var t = Table(es);
        t.Rows.Select(r => r.Item).Should().Equal(rail.Id, Id(16), Id(17), Id(18), Id(11), Id(12), Id(13), Id(14), Id(15));
        var q1 = t.Rows.Single(r => r.Item == Id(11));
        q1.Enclosure.Should().Be("+CAB1");
        q1.Face.Should().Be("Plaque");
        q1.Kind.Should().Be("Appareil");
        q1.Tag.Should().Be("Q1");
        q1.Article.Should().Be(Contactor);
        q1.Designation.Should().Be("Contacteur fictif");
        q1.Size.Should().Be("50 × 50 × 50");
        (q1.X, q1.Y).Should().Be(("512", "300"));
        q1.Quantity.Should().Be("1");
        q1.Issues.Should().Be("Hors de la face");
        t.Rows.Single(r => r.Item == Id(12)).Issues.Should().Be("Chevauchement");
        t.Rows.Single(r => r.Item == Id(13)).Issues.Should().Be("Chevauchement; Écart insuffisant");
        t.Rows.Single(r => r.Item == Id(14)).Issues.Should().Be("Écart insuffisant");
        t.Rows.Single(r => r.Item == Id(17)).Issues.Should().BeEmpty();
        t.Rows.Single(r => r.Item == Id(16)).Rail.Should().Be("Rail");
        t.Rows.Single(r => r.Item == rail.Id).Kind.Should().Be("Rail");
        t.Rows.Single(r => r.Item == rail.Id).Size.Should().Be("500 × 35 × 7,5");
    }

    [Fact]
    public void Metre_articles_show_the_length_in_metres_and_unknown_sizes_a_question_mark()
    {
        var (es, enc, _, _) = G2();
        es = es.Select(e => e is LayoutItem { Kind: LayoutItemKind.Rail } r ? r with { ArticleRef = Rail, Label = "Rail 35" } : e).ToList();
        es.Add(Item(200, enc, LayoutItemKind.Duct, null, 20, 650, new Dimensions(1235, 40, 60), article: Duct, label: "=CMD()"));
        var c = Comp(300, "K300", NoSize);
        es.Add(c);
        es.Add(Item(201, enc, LayoutItemKind.Device, c.Id, 300, 700));
        var t = Table(es);
        var rail = t.Rows.Single(r => r.Item == Id(100));
        rail.Quantity.Should().Be("0,500 m");
        rail.Article.Should().Be(Rail);
        t.Rows.Single(r => r.Item == Id(200)).Quantity.Should().Be("1,235 m");
        t.Rows.Single(r => r.Item == Id(200)).Tag.Should().Be("=CMD()", "neutre : la neutralisation anti-formule est faite par l'export");
        t.Rows.Single(r => r.Item == Id(16)).Rail.Should().Be("Rail 35");
        var unknown = t.Rows.Single(r => r.Item == Id(201));
        unknown.Size.Should().Be("?");
        unknown.Issues.Should().Be("Dimension inconnue");
    }

    [Fact]
    public void Table_follows_the_target_without_duplication_and_can_be_filtered_by_enclosure()
    {
        var (es, enc, _, _) = G2();
        var other = Cabinet(2, "CAB2");
        var c = Comp(400, "K400", Contactor);
        es.AddRange(new Entity[] { other, c, Item(400, other, LayoutItemKind.Device, c.Id, 0, 0, new Dimensions(10, 10, 10)) });
        Table(es).Rows.Should().HaveCount(10);
        Table(es, other.Id).Rows.Should().ContainSingle().Which.Tag.Should().Be("K400");
        Table(es, enc.Id).Rows.Should().HaveCount(9);
        var renamed = es.Select(e => e is Component k && k.Id == c.Id ? k with { Tag = "K401" } : e).ToList();
        Table(renamed, other.Id).Rows.Single().Tag.Should().Be("K401");
        Table(es).Rows.Select(r => r.Enclosure).Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    [Fact]
    public void Empty_project_gives_an_empty_table()
    {
        Table(new Entity[] { new ProjectInfo { Id = Id(1) } }).Rows.Should().BeEmpty();
    }
}

/// <summary>Cas limites et invariants complémentaires de la phase 8 (JSON aléatoire, cible symbole).</summary>
public class LayoutInvariantTests
{
    [FsCheck.Xunit.Property(MaxTest = 100)]
    public FsCheck.Property Json_round_trip_of_random_layout_scenarios_is_lossless(FsCheck.DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = LayoutScenario.Make(r, r.Next(3, 30));
        bool ok = es.OfType<Enclosure>().Concat<Entity>(es.OfType<LayoutItem>()).Concat(es.OfType<LayoutView>()).Concat(es.OfType<LayoutDimension>())
            .All(e => DomainJson.Deserialize(DomainJson.Serialize(e)).Equals(e));
        return ok.Label($"graine {graine.Item}");
    }

    [Fact]
    public void Symbol_target_follows_a_change_of_the_equipment_tag_without_touching_the_item()
    {
        var enc = Cabinet();
        var f = new Folio { Id = Id(900) };
        var s = new SymbolInstance { Id = Id(7), FolioId = f.Id, SymbolKey = "k.coil", Tag = "K7" };
        var item = Item(10, enc, LayoutItemKind.Device, s.Id, 0, 0, new Dimensions(20, 20, 20));
        LayoutTable Build(SymbolInstance sym)
        {
            var ctx = LayoutScenario.Ctx(new Entity[] { enc, f, sym, item });
            return LayoutTable.Build(ctx, LayoutChecker.Check(ctx));
        }
        Build(s).Rows.Single().Tag.Should().Be("K7");
        Build(s with { Tag = "K8" }).Rows.Single().Tag.Should().Be("K8");
        item.Should().Be(Item(10, enc, LayoutItemKind.Device, s.Id, 0, 0, new Dimensions(20, 20, 20)));
    }
}
