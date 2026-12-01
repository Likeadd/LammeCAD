using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Terminals;
using Xunit;

namespace LammeCAD.Domain.Tests;

/// <summary>P24 : plan de bornier à bornes à étages (une colonne par étage) et ponts qui franchissent les pages.</summary>
public class TerminalPlanStagesTests
{
    private const double Pitch = 6, LabelZone = 26;

    private static (PageBuilder B, int Pages, int PerPage) Draw(int count, int levels, Func<int, int, string, string>? bridge = null, Func<int, int, string>? wire = null)
    {
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var terms = Enumerable.Range(1, count).Select(i => new Terminal
        {
            Id = EntityId.New(), StripId = strip.Id, Number = i.ToString(), Order = i,
            Levels = Enumerable.Range(1, levels).Select(lv => new TerminalLevel { Bridge = bridge?.Invoke(i, lv, "") ?? "" }).ToValueList(),
        }).ToList();
        var all = new Dictionary<EntityId, Entity> { [strip.Id] = strip };
        foreach (var t in terms) all[t.Id] = t;
        var rows = new List<ConnectionRow>();
        if (wire != null)
            for (int i = 0; i < count; i++)
                for (int lv = 1; lv <= levels; lv++)
                    if (wire(i + 1, lv) is { Length: > 0 } w) rows.Add(new ConnectionRow(terms[i].Id, lv, "A", "", "", w, "", "", "", "", 0));
        var list = new ConnectionList(strip.Id, "X1", rows.ToValueList());
        var o = new GeneratedFolioOptions();
        var b = new PageBuilder(EntityId.New(), "gen.test", FolioKind.Terminal, o);
        int pages = EndFolioDrawing.DrawTerminalPlan(b, all, strip, list, new EndFolioLabels());
        int perPage = (int)((o.Width - (2 * FolioFrame.InnerMargin) - LabelZone) / (Pitch * levels));
        return (b, pages, perPage);
    }

    private static List<TextItem> Texts(PageBuilder b, int page) => b.Content.OfType<TextItem>().Where(t => t.FolioId == b.Folios[page].Id).ToList();

    [Fact]
    public void Single_stage_strip_keeps_the_original_pagination_and_has_no_stage_row()
    {
        var (b, pages, perPage) = Draw(70, 1);
        pages.Should().Be(((70 - 1) / perPage) + 1);
        perPage.Should().Be(EndFolioDrawing.TerminalsPerPage(new GeneratedFolioOptions()));
        b.Content.OfType<TextItem>().Should().NotContain(t => t.Text == new EndFolioLabels().Stage);
    }

    [Fact]
    public void Each_stage_has_its_own_column_with_its_wire_number_and_a_stage_name()
    {
        var (b, pages, _) = Draw(4, 2, wire: (t, lv) => $"{t}{lv}");
        pages.Should().Be(1);
        var texts = Texts(b, 0);
        var w1 = texts.Single(t => t.Text == "11" && t.Angle == 270);
        var w2 = texts.Single(t => t.Text == "12" && t.Angle == 270);
        (w2.Position.X - w1.Position.X).Should().BeApproximately(Pitch, 1e-9, "étage 2 une colonne à droite de l'étage 1");
        w2.Position.Y.Should().BeApproximately(w1.Position.Y, 1e-9);
        var w3 = texts.Single(t => t.Text == "21" && t.Angle == 270);
        (w3.Position.X - w1.Position.X).Should().BeApproximately(2 * Pitch, 1e-9, "borne suivante : deux colonnes plus loin");
        texts.Count(t => t.Text == new EndFolioLabels().Stage).Should().Be(2, "titre de la ligne d'étage, amont et aval");
        texts.Where(t => t.Text is "1" or "2" && t.Angle == 0 && t.Anchor == TextAnchor.Center).Should().NotBeEmpty("noms des étages en tête de colonne");
    }

    [Fact]
    public void A_two_stage_strip_has_fewer_terminals_per_page_than_a_single_stage_one()
    {
        var (_, pages1, _) = Draw(60, 1);
        var (b2, pages2, perPage2) = Draw(60, 2);
        pages2.Should().BeGreaterThan(pages1);
        pages2.Should().Be(((60 - 1) / perPage2) + 1);
        b2.Folios.Should().HaveCount(pages2);
    }

    [Fact]
    public void A_bridge_across_a_page_break_is_drawn_to_the_page_edge_and_resumed_with_page_references()
    {
        var (b, pages, perPage) = Draw(70, 1, bridge: (t, lv, _) => t is 10 or 65 ? "P1" : "");
        pages.Should().BeGreaterThan(1);
        double right = FolioFrame.InnerMargin + LabelZone + (perPage * Pitch);

        Texts(b, 0).Should().Contain(t => t.Text == "P1 → 2");
        Texts(b, 1).Should().Contain(t => t.Text == "← 1 P1");

        var edge = b.Content.OfType<GraphicShape>().Where(s => s.FolioId == b.Folios[0].Id && s.Kind == ShapeKind.Line && s.Points.Count == 2
            && Math.Abs(s.Points[0].Y - s.Points[1].Y) < 1e-9 && Math.Abs(s.Points[1].X - right) < 1e-9
            && s.Points[0].X > FolioFrame.InnerMargin + LabelZone + 1).ToList();
        edge.Should().ContainSingle("le pont va jusqu'au bord droit de la page 1");
        var start = b.Content.OfType<GraphicShape>().Where(s => s.FolioId == b.Folios[1].Id && s.Kind == ShapeKind.Line && s.Points.Count == 2
            && Math.Abs(s.Points[0].X - (FolioFrame.InnerMargin + LabelZone)) < 1e-9 && Math.Abs(s.Points[0].Y - s.Points[1].Y) < 1e-9
            && s.Points[1].X < FolioFrame.InnerMargin + LabelZone + 40).ToList();
        start.Should().NotBeEmpty("le pont reprend au bord gauche de la page 2");
    }

    [Fact]
    public void A_bridge_over_a_whole_page_is_drawn_across_it_and_ids_are_unique_and_stable()
    {
        Func<int, int, string, string> bridge = (t, lv, _) => t is 3 or 195 ? "P1" : "";
        var (b, pages, _) = Draw(200, 1, bridge);
        pages.Should().BeGreaterThan(2);
        Texts(b, 1).Should().Contain(t => t.Text.StartsWith("← 1") && t.Text.Contains("P1") && t.Text.Contains("→ " + pages));
        b.Content.Select(e => e.Id).Should().OnlyHaveUniqueItems();

        var (again, _, _) = Draw(200, 1, bridge);
        again.Content.Select(e => e.Id).Should().HaveCount(b.Content.Count);
    }

    [Fact]
    public void Stage_columns_do_not_break_the_uniqueness_of_identifiers()
    {
        var (b, _, _) = Draw(40, 3, bridge: (t, lv, _) => lv == 1 && t is 2 or 30 ? "P" : "", wire: (t, lv) => $"{t}-{lv}");
        b.Content.Select(e => e.Id).Should().OnlyHaveUniqueItems();
        b.Content.OfType<TextItem>().Count(t => t.Text == "40-3").Should().Be(1);
    }
}
