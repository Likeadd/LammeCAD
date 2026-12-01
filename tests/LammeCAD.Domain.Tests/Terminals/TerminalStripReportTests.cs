using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Terminals;

/// <summary>Spec 14 A6 et A9 : plan de bornes doré écrit à la main.</summary>
public class TerminalStripReportTests
{
    /// <summary>
    /// X1 (+CAB1) : 1 pont P1 (1-2), 1 cavalier C1 (1.1 ↔ 3.2), borne 3 à deux niveaux, borne 4 de réserve non dessinée ;
    /// 1A → Q1:2 (fil 12, câble W1), 3.2A → Q2:2 (fil 21).
    /// </summary>
    private static (List<Entity> Es, TerminalStrip X1) Golden()
    {
        var f = F();
        var x1 = Strip("X1") with { Location = "+CAB1" };
        var s1 = S(f, Term, 50, 100);
        var s2 = S(f, Term, 70, 100);
        var s3 = S(f, Term2, 90, 100);
        var t1 = T(x1, L(s1, bridge: "P1")) with { Number = "1", Order = 1 };
        t1 = t1 with { Levels = ValueList.Of(t1.Levels[0] with { Jumper = "C1" }) };
        var t2 = T(x1, L(s2, bridge: "P1")) with { Number = "2", Order = 2 };
        var t3 = T(x1, L(s3, "1"), L(s3, "3")) with { Number = "3", Order = 3, ArticleRef = "ART-3" };
        t3 = t3 with { Levels = ValueList.Of(t3.Levels[0], t3.Levels[1] with { Jumper = "C1" }) };
        var t4 = T(x1) with { Number = "4", Order = 4, Reserved = true };
        var w12 = W(f, 50, 80, 50, 95, "12");
        var w21 = W(f, 95, 80, 95, 95, "21");
        var w1 = new Cable { Id = EntityId.New(), Tag = "W1", CoreCount = 1 };
        var core = new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 1, Wire = w12.Id };
        var es = new List<Entity>
        {
            f, x1, s1, s2, s3, t1, t2, t3, t4, w12, w21, w1, core,
            S(f, Dev, 50, 70, "Q1"), S(f, Dev, 95, 70, "Q2"),
        };
        return (es, x1);
    }

    private static TerminalStripReport Build(List<Entity> es, TerminalStrip x1) =>
        TerminalStripReport.Build(es, x1.Id, ConnectionLists.Build(es, Catalog, Pots(es)));

    [Fact]
    public void A6_golden_strip_plan()
    {
        var (es, x1) = Golden();
        var r = Build(es, x1);
        r.Header.Should().Be(new StripReportHeader("X1", "+CAB1", 4, 1, 1, 1));
        // Borne, Niveau, Nom du niveau, Type, Réserve, Pont, Cavalier, Côté A, Côté B, Fil A, Fil B, Câble A, Câble B, Article
        r.Rows.Select(x => x.Cells().ToArray()).Should().BeEquivalentTo(new[]
        {
            new[] { "X1:1", "1", "1", "Feedthrough", "", "P1", "C1", "Q1:2", "", "12", "", "W1", "", "" },
            new[] { "X1:2", "1", "1", "Feedthrough", "", "P1", "", "", "", "", "", "", "", "" },
            new[] { "X1:3.1", "1", "1", "Feedthrough", "", "", "", "", "", "", "", "", "", "ART-3" },
            new[] { "X1:3.2", "2", "2", "Feedthrough", "", "", "C1", "Q2:2", "", "21", "", "", "", "ART-3" },
            new[] { "X1:4", "1", "1", "Feedthrough", "oui", "", "", "", "", "", "", "", "", "" },
        }, o => o.WithStrictOrdering());
    }

    [Fact]
    public void A6_columns_and_cells_have_the_same_width()
    {
        var (es, x1) = Golden();
        var r = Build(es, x1);
        r.Rows.Should().OnlyContain(x => x.Cells().Count == TerminalStripReport.Columns.Count);
    }

    [Fact]
    public void Several_targets_are_joined_in_report_order_and_an_unknown_strip_is_refused()
    {
        var (es, x1) = Golden();
        var f = es.OfType<Folio>().Single();
        // une seconde cible sur le même fil : Q3 raccordé en T au milieu du fil 12 (même potentiel que X1:1A)
        es.Add(S(f, Dev, 40, 78, "Q3"));
        es.Add(W(f, 40, 88, 50, 88));
        var r = Build(es, x1);
        r.Rows[0].SideA.Should().Be("Q1:2; Q3:2");
        r.Rows[0].WireA.Should().Be("12");
        var report = ConnectionLists.Build(es, Catalog, Pots(es));
        FluentActions.Invoking(() => TerminalStripReport.Build(es, EntityId.New(), report)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A9_report_is_invariant_under_permutation()
    {
        var (es, x1) = Golden();
        string Canon(TerminalStripReport r) => r.Header + string.Join("\n", r.Rows.Select(x => string.Join("|", x.Cells())));
        var reference = Canon(Build(es, x1));
        var shuffled = es.OrderBy(_ => Guid.NewGuid()).ToList();
        Canon(Build(shuffled, x1)).Should().Be(reference);
    }
}
